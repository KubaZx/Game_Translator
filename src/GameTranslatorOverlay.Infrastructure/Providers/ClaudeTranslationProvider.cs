using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;
using GameTranslatorOverlay.Core.Translation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace GameTranslatorOverlay.Infrastructure.Providers;

/// <summary>
/// Claude (Anthropic) przez oficjalne SDK. Odpowiedź wymuszona schematem JSON (structured
/// outputs), niski poziom effort dla krótkich tekstów gry, a dla modeli z obsługą — serwerowy
/// fallback na inny model, gdy filtr bezpieczeństwa odrzuci zapytanie. Klucz nigdy nie jest logowany.
/// </summary>
public sealed class ClaudeTranslationProvider(
    HttpClient httpClient,
    Func<string?> apiKeyAccessor,
    Func<string?> modelAccessor,
    LlmProviderOptions? options = null,
    ILogger<ClaudeTranslationProvider>? logger = null)
    : LlmTranslationProviderBase(options, logger ?? NullLogger<ClaudeTranslationProvider>.Instance),
      IWarmableTranslationProvider
{
    public const string ProviderName = "Claude";
    public const string DefaultModel = "claude-opus-5-5";
    public const string ApiBaseUrl = "https://api.anthropic.com";

    private const string DefaultFallbacksBeta = "server-side-fallback-2026-07-01";

    // Modele, dla których serwerowy fallback „default” jest zalecany i dostępny w Claude API.
    private static readonly string[] DefaultFallbackModels =
        ["claude-fable-5-1", "claude-opus-5-5", "claude-opus-5", "claude-sonnet-5-5"];

    // Rodziny przyjmujące output_config.effort (np. Haiku 4.5 i Sonnet 4.5 zwracają na nim 400).
    private static readonly string[] EffortModelPrefixes =
    [
        "claude-fable-", "claude-mythos-", "claude-opus-5", "claude-opus-4-5", "claude-opus-4-6",
        "claude-opus-4-7", "claude-opus-4-8", "claude-sonnet-5", "claude-sonnet-4-6",
    ];

    private static readonly IReadOnlyDictionary<string, JsonElement> TranslationsSchema = new Dictionary<string, JsonElement>
    {
        ["type"] = JsonSerializer.SerializeToElement("object"),
        ["properties"] = JsonSerializer.SerializeToElement(new
        {
            translations = new { type = "array", items = new { type = "string" } },
        }),
        ["required"] = JsonSerializer.SerializeToElement(new[] { "translations" }),
        ["additionalProperties"] = JsonSerializer.SerializeToElement(false),
    };

    public override string Name => ProviderName;
    public override bool RequiresApiKey => true;

    public static bool UsesDefaultFallbacks(string model) =>
        DefaultFallbackModels.Contains(model, StringComparer.OrdinalIgnoreCase);

    public static bool SupportsEffort(string model) =>
        EffortModelPrefixes.Any(prefix => model.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private string ResolveModel()
    {
        var model = modelAccessor()?.Trim();
        return string.IsNullOrEmpty(model) ? DefaultModel : model;
    }

    private string ResolveApiKey()
    {
        var apiKey = apiKeyAccessor()?.Trim();
        if (string.IsNullOrEmpty(apiKey))
        {
            throw new TranslationException(TranslationFailureKind.MissingApiKey, "Nie skonfigurowano klucza API Anthropic (Claude).");
        }
        return apiKey;
    }

    protected override void EnsureConfigured() => _ = ResolveApiKey();

    public Task WarmUpAsync(CancellationToken cancellationToken = default) =>
        string.IsNullOrWhiteSpace(apiKeyAccessor())
            ? Task.CompletedTask
            : ProviderHttp.WarmUpAsync(httpClient, new Uri(ApiBaseUrl + "/"), cancellationToken);

    private sealed record ClientForKey(string ApiKey, int Retries, AnthropicClient Client);

    private ClientForKey? _client;

    /// <summary>Jeden klient SDK na klucz — zmiana klucza w ustawieniach tworzy nowego.</summary>
    private AnthropicClient CreateClient(string apiKey, bool metered = false)
    {
        // SDK nie raportuje osobno swoich ponowień. Przy rezerwacji każda próba
        // musi przejść przez bramkę budżetu, również po 429 i przekroczeniu czasu.
        var retries = metered ? 0 : Math.Min(Options.MaxRetries, 1);
        var current = Volatile.Read(ref _client);
        if (current is not null && current.ApiKey == apiKey && current.Retries == retries) return current.Client;

        var created = new ClientForKey(apiKey, retries, new AnthropicClient
        {
            HttpClient = httpClient,
            // Adres i dane logowania ustawiamy jawnie: SDK czytałby inaczej ANTHROPIC_BASE_URL
            // i ANTHROPIC_AUTH_TOKEN ze środowiska — klucz i tekst z ekranu mogłyby trafić
            // pod obcy adres (także przez zwykłe http) razem z niezwiązanym tokenem.
            BaseUrl = ApiBaseUrl,
            ApiKey = apiKey,
            AuthToken = null,
            // SDK ponawia także timeouty; przy 60 s na próbę więcej niż jedna powtórka
            // blokowałaby miejsce tłumaczenia w trybie live na minuty.
            MaxRetries = retries,
            Timeout = Options.RequestTimeout,
        });
        Volatile.Write(ref _client, created);
        return created.Client;
    }

    protected override async Task<string?> CompleteAsync(
        string systemPrompt, string userMessage, Action? beforeSend, CancellationToken cancellationToken)
    {
        var model = ResolveModel();
        var client = CreateClient(ResolveApiKey(), metered: beforeSend is not null);
        var parameters = BuildParameters(model, systemPrompt, userMessage);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            beforeSend?.Invoke();
            var response = await client.Beta.Messages.Create(parameters, cancellationToken).ConfigureAwait(false);

            // SDK sprawdza pola odpowiedzi leniwie — odczyt też może rzucić (np. portal Wi-Fi
            // zwrócił HTML z kodem 200), więc zostaje w tym samym bloku mapowania wyjątków.
            if (response.StopReason == "refusal")
            {
                throw new TranslationException(TranslationFailureKind.ContentRefused,
                    "Claude odmówił przetłumaczenia tekstu (filtr bezpieczeństwa).");
            }

            // Po fallbacku odpowiedź modelu zastępczego jest ostatnim blokiem tekstu.
            string? text = null;
            foreach (var block in response.Content)
            {
                if (block.TryPickText(out var textBlock))
                {
                    text = textBlock.Text;
                }
            }
            return text;
        }
        catch (Exception ex) when (MapException(ex, cancellationToken) is { } mapped)
        {
            throw mapped;
        }
    }

    protected override async Task<string?> CompleteStreamingAsync(
        string systemPrompt, string userMessage, LlmTranslationStreamParser stream, Action? beforeSend, CancellationToken cancellationToken)
    {
        var model = ResolveModel();
        var client = CreateClient(ResolveApiKey(), metered: beforeSend is not null);
        var parameters = BuildParameters(model, systemPrompt, userMessage);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(Options.RequestTimeout * (Math.Min(Options.MaxRetries, 1) + 1));
        var texts = new List<(long Index, StringBuilder Text)>();
        var fallback = false;
        string? stopReason = null;
        try
        {
            deadline.Token.ThrowIfCancellationRequested();
            beforeSend?.Invoke();
            await foreach (var streamEvent in client.Beta.Messages.CreateStreaming(parameters, deadline.Token)
                               .WithCancellation(deadline.Token).ConfigureAwait(false))
            {
                if (streamEvent.TryPickContentBlockStart(out var start))
                {
                    if (start.ContentBlock.TryPickBetaText(out var opened))
                    {
                        texts.Add((start.Index, new StringBuilder(opened.Text)));
                        if (!fallback) stream.Append(opened.Text);
                    }
                    else if (start.ContentBlock.TryPickBetaFallback(out _))
                    {
                        fallback = true;
                        stream.Stop();
                    }
                }
                else if (streamEvent.TryPickContentBlockDelta(out var delta) && delta.Delta.TryPickText(out var piece))
                {
                    if (texts.Count == 0 || texts[^1].Index != delta.Index) continue;
                    texts[^1].Text.Append(piece.Text);
                    if (!fallback) stream.Append(piece.Text);
                }
                else if (streamEvent.TryPickDelta(out var messageDelta) && messageDelta.Delta.StopReason is { } reason)
                {
                    stopReason = reason.Raw();
                }
            }

            if (stopReason == "refusal")
            {
                throw new TranslationException(TranslationFailureKind.ContentRefused,
                    "Claude odmówił przetłumaczenia tekstu (filtr bezpieczeństwa).");
            }
            return FinalStreamedText(texts.Select(static t => t.Text.ToString()).ToList(), fallback);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new TranslationException(TranslationFailureKind.Timeout, "Claude nie odpowiedział w wyznaczonym czasie.");
        }
        catch (Exception ex) when (MapException(ex, cancellationToken) is { } mapped)
        {
            throw mapped;
        }
    }

    private static string? FinalStreamedText(IReadOnlyList<string> texts, bool fallback)
    {
        if (texts.Count == 0) return null;
        if (!fallback || texts.Count == 1 || IsJsonDocument(texts[^1])) return texts[^1];
        return string.Concat(texts);
    }

    private static bool IsJsonDocument(string text)
    {
        try
        {
            using var _ = JsonDocument.Parse(text);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private MessageCreateParams BuildParameters(string model, string systemPrompt, string userMessage)
    {
        var outputConfig = SupportsEffort(model)
            ? new BetaOutputConfig { Format = new BetaJsonOutputFormat { Schema = TranslationsSchema }, Effort = Effort.Low }
            : new BetaOutputConfig { Format = new BetaJsonOutputFormat { Schema = TranslationsSchema } };

        return UsesDefaultFallbacks(model)
            ? new MessageCreateParams
            {
                Model = model,
                MaxTokens = Options.MaxOutputTokens,
                System = systemPrompt,
                Messages = [new() { Role = Role.User, Content = userMessage }],
                OutputConfig = outputConfig,
                // Odmowa filtra bezpieczeństwa jest ponawiana po stronie serwera na modelu
                // wybranym przez Anthropic dla danej kategorii — gracz nie traci tłumaczenia.
                Fallbacks = new Default(),
                Betas = [DefaultFallbacksBeta],
            }
            : new MessageCreateParams
            {
                Model = model,
                MaxTokens = Options.MaxOutputTokens,
                System = systemPrompt,
                Messages = [new() { Role = Role.User, Content = userMessage }],
                OutputConfig = outputConfig,
            };
    }

    /// <summary>
    /// Mapuje wyjątki SDK na <see cref="TranslationException"/>. Anulowanie przez użytkownika
    /// zwraca null (wyjątek leci dalej bez zmian). Treść błędów API nie jest dołączana —
    /// log dostaje tylko rodzaj i status.
    /// </summary>
    private static TranslationException? MapException(Exception ex, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested && ex is OperationCanceledException) return null;

        return ex switch
        {
            AnthropicSseException sse when sse.Message.Contains("rate_limit_error", StringComparison.OrdinalIgnoreCase) =>
                new(TranslationFailureKind.RateLimited, "Anthropic przerwał odpowiedź — limit zapytań (rate limit)."),
            AnthropicSseException => new(TranslationFailureKind.ServiceUnavailable,
                "Claude przerwał odpowiedź w trakcie (przeciążenie albo błąd serwera)."),
            AnthropicUnauthorizedException => new(TranslationFailureKind.InvalidApiKey, "Anthropic odrzucił klucz API (HTTP 401)."),
            AnthropicForbiddenException => new(TranslationFailureKind.InvalidApiKey,
                "Anthropic odmówił dostępu (HTTP 403) — sprawdź uprawnienia klucza i organizacji."),
            AnthropicNotFoundException => new(TranslationFailureKind.ModelNotFound,
                "Anthropic nie zna wskazanego modelu albo nie jest on dostępny dla tego klucza (HTTP 404)."),
            AnthropicRateLimitException => new(TranslationFailureKind.RateLimited, "Anthropic ogranicza liczbę zapytań (HTTP 429)."),
            Anthropic5xxException => new(TranslationFailureKind.ServiceUnavailable, "Claude jest chwilowo niedostępny lub przeciążony."),
            AnthropicBadRequestException bad when bad.Message.Contains("credit balance", StringComparison.OrdinalIgnoreCase) =>
                new(TranslationFailureKind.QuotaExceeded, "Na koncie Anthropic zabrakło środków."),
            AnthropicBadRequestException => new(TranslationFailureKind.InvalidRequest, "Anthropic odrzucił żądanie (HTTP 400)."),
            AnthropicApiException { StatusCode: var status } when (int)status == 402 =>
                new(TranslationFailureKind.QuotaExceeded, "Na koncie Anthropic zabrakło środków (HTTP 402)."),
            AnthropicApiException { StatusCode: var status } when (int)status == 413 =>
                new(TranslationFailureKind.TextTooLong, "Tekst jest zbyt długi dla Claude."),
            AnthropicApiException { StatusCode: var status } =>
                new(TranslationFailureKind.Unknown, $"Anthropic zwrócił nieoczekiwany status HTTP {(int)status}."),
            AnthropicIOException { InnerException.InnerException: OperationCanceledException or TimeoutException }
                or OperationCanceledException or TimeoutException =>
                new(TranslationFailureKind.Timeout, "Claude nie odpowiedział w wyznaczonym czasie."),
            AnthropicIOException or HttpRequestException =>
                new(TranslationFailureKind.NetworkError, "Nie udało się połączyć z Anthropic. Sprawdź połączenie z internetem.", ex),
            IOException => new(TranslationFailureKind.NetworkError,
                "Połączenie z Anthropic zostało przerwane w trakcie odpowiedzi.", ex),
            AnthropicInvalidDataException or JsonException => new(TranslationFailureKind.NetworkError,
                "Anthropic zwrócił odpowiedź w nieoczekiwanym formacie (przechwycenie przez portal/proxy sieci?)."),
            FormatException => new(TranslationFailureKind.InvalidConfiguration,
                "Klucz API Anthropic zawiera niedozwolone znaki."),
            _ => null,
        };
    }

    public override async Task<ProviderStatus> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        var apiKey = apiKeyAccessor()?.Trim();
        if (string.IsNullOrEmpty(apiKey))
        {
            return new ProviderStatus(false, "Brak klucza API Anthropic. Wpisz klucz i zapisz go, zanim przetestujesz połączenie.");
        }

        var model = ResolveModel();
        return await ProviderHttp.TestAsync(async () =>
        {
            try
            {
                // Odczyt opisu modelu nic nie kosztuje, a sprawdza jednocześnie klucz i nazwę modelu.
                var info = await CreateClient(apiKey).Models.Retrieve(model, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                return new ProviderStatus(true, $"Połączono z Anthropic. Model {info.DisplayName} ({info.ID}) jest dostępny.");
            }
            catch (Exception ex) when (MapException(ex, cancellationToken) is { } mapped)
            {
                throw mapped;
            }
        }).ConfigureAwait(false);
    }
}
