using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using GameTranslatorOverlay.Core.Translation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace GameTranslatorOverlay.Infrastructure.Providers;

/// <summary>
/// Model językowy przez API zgodne z OpenAI (/chat/completions): OpenAI, OpenRouter, Groq,
/// a także lokalne serwery (Ollama, LM Studio) — wtedy tekst nie opuszcza komputera.
/// Klucz jest opcjonalny (serwery lokalne go nie wymagają), nigdy nie jest logowany
/// i trafia wyłącznie do serwera, dla którego go zapisano (<paramref name="keyHostAccessor"/>).
/// </summary>
public sealed class OpenAiCompatibleTranslationProvider(
    HttpClient httpClient,
    Func<string?> apiKeyAccessor,
    Func<string?> keyHostAccessor,
    Func<string?> endpointAccessor,
    Func<string?> modelAccessor,
    LlmProviderOptions? options = null,
    ILogger<OpenAiCompatibleTranslationProvider>? logger = null,
    Func<LlmServerOptions?>? serverOptionsAccessor = null)
    : LlmTranslationProviderBase(options, logger ?? NullLogger<OpenAiCompatibleTranslationProvider>.Instance),
      IWarmableTranslationProvider
{
    public const string ProviderName = "LLM";

    public LlmUsageTotals Usage { get; } = new();

    public bool UsesLocalServer =>
        LlmEndpoint.TryNormalize(endpointAccessor(), out var baseUri, out _) && LlmEndpoint.IsLoopback(baseUri!);

    public LlmServerOptions? ActiveServerOptions() =>
        LlmEndpoint.TryNormalize(endpointAccessor(), out var baseUri, out _) ? ServerOptionsFor(baseUri!) : null;

    private LlmServerOptions? ServerOptionsFor(Uri baseUri) =>
        serverOptionsAccessor?.Invoke() is { } configured && configured.AppliesTo(baseUri) && configured.HasRequestFields
            ? configured.Sanitized()
            : null;

    /// <summary>Czy klucz zapisany dla <paramref name="keyHost"/> może być wysłany na <paramref name="endpoint"/>.</summary>
    public static bool KeyBelongsTo(string? keyHost, Uri endpoint) =>
        !string.IsNullOrWhiteSpace(keyHost)
        && keyHost.Trim().Equals(endpoint.Authority, StringComparison.OrdinalIgnoreCase);

    public override string Name => ProviderName;
    public override bool RequiresApiKey => false;

    protected override void EnsureConfigured()
    {
        _ = ResolveEndpoint();
        _ = ResolveModel();
    }

    private Uri ResolveEndpoint()
    {
        if (!LlmEndpoint.TryNormalize(endpointAccessor(), out var baseUri, out var error))
        {
            throw new TranslationException(TranslationFailureKind.InvalidConfiguration, error);
        }
        return baseUri!;
    }

    private string ResolveModel()
    {
        var model = modelAccessor()?.Trim();
        if (string.IsNullOrEmpty(model))
        {
            throw new TranslationException(TranslationFailureKind.InvalidConfiguration,
                "Podaj nazwę modelu LLM w ustawieniach (np. gpt-4o-mini albo nazwę modelu z Ollamy).");
        }
        return model;
    }

    protected override async Task<string?> CompleteAsync(
        string systemPrompt, string userMessage, Action? beforeSend, CancellationToken cancellationToken)
    {
        var call = PrepareCall(systemPrompt, userMessage, stream: false);
        var response = await SendChatAsync(call, HttpCompletionOption.ResponseContentRead, beforeSend, cancellationToken).ConfigureAwait(false);
        using (response)
        {
            return await ReadChatResponseAsync(response, cancellationToken).ConfigureAwait(false);
        }
    }

    private readonly ConcurrentDictionary<string, byte> _streamRejected = new(StringComparer.OrdinalIgnoreCase);

    protected override async Task<string?> CompleteStreamingAsync(
        string systemPrompt, string userMessage, LlmTranslationStreamParser stream, Action? beforeSend, CancellationToken cancellationToken)
    {
        var call = PrepareCall(systemPrompt, userMessage, stream: true);
        if (_streamRejected.ContainsKey(call.BaseUri.Authority))
        {
            return await CompleteAsync(systemPrompt, userMessage, beforeSend, cancellationToken).ConfigureAwait(false);
        }

        HttpResponseMessage response;
        try
        {
            response = await SendChatAsync(call, HttpCompletionOption.ResponseHeadersRead, beforeSend, cancellationToken).ConfigureAwait(false);
        }
        catch (TranslationException ex) when (ex.Kind is TranslationFailureKind.InvalidRequest or TranslationFailureKind.Unknown)
        {
            var result = await CompleteAsync(systemPrompt, userMessage, beforeSend, cancellationToken).ConfigureAwait(false);
            _streamRejected.TryAdd(call.BaseUri.Authority, 0);
            Logger.LogInformation("{Provider}: serwer {Server} odrzucił odpowiedź strumieniowaną — dalej bez strumienia",
                ProviderName, call.BaseUri.Authority);
            return result;
        }

        using (response)
        {
            if (response.Content.Headers.ContentType?.MediaType is { } mediaType
                && !mediaType.Equals("text/event-stream", StringComparison.OrdinalIgnoreCase))
            {
                return await ReadChatResponseAsync(response, cancellationToken).ConfigureAwait(false);
            }

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(Options.RequestTimeout);
            try
            {
                return await ReadStreamAsync(response, stream, deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
            {
                throw new TranslationException(TranslationFailureKind.Timeout,
                    $"{ProviderName} nie odpowiedział w ciągu {Options.RequestTimeout.TotalSeconds:0} s.");
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException)
            {
                throw new TranslationException(TranslationFailureKind.NetworkError,
                    $"Połączenie z serwerem LLM ({call.BaseUri.Authority}) zostało przerwane w trakcie odpowiedzi.", ex);
            }
        }
    }

    private async Task<string?> ReadStreamAsync(
        HttpResponseMessage response, LlmTranslationStreamParser stream, CancellationToken cancellationToken)
    {
        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(body, Encoding.UTF8);
        var content = new StringBuilder();
        var refusal = new StringBuilder();
        var data = new StringBuilder();
        string? finishReason = null;
        ChatUsage? usage = null;
        var events = 0;
        var done = false;

        void Dispatch()
        {
            if (data.Length == 0) return;
            var payload = data.ToString();
            data.Clear();
            if (payload.Trim() == "[DONE]")
            {
                done = true;
                return;
            }
            ChatStreamChunk? chunk;
            try
            {
                chunk = JsonSerializer.Deserialize<ChatStreamChunk>(payload);
            }
            catch (JsonException ex)
            {
                throw new TranslationException(TranslationFailureKind.NetworkError,
                    $"{ProviderName} zwrócił odpowiedź w nieoczekiwanym formacie (przechwycenie przez portal/proxy sieci?).", ex);
            }
            events++;
            if (chunk?.Error is { ValueKind: not JsonValueKind.Null })
            {
                throw new TranslationException(TranslationFailureKind.ServiceUnavailable,
                    "Serwer LLM przerwał odpowiedź z błędem.");
            }
            if (chunk?.Usage is { } reported) usage = reported;
            if (chunk?.Choices is not { Count: > 0 } choices) return;
            var choice = choices[0];
            if (choice.Delta?.Content is { Length: > 0 } piece)
            {
                content.Append(piece);
                stream.Append(piece);
            }
            if (choice.Delta?.Refusal is { Length: > 0 } refused) refusal.Append(refused);
            if (choice.FinishReason is { } reason) finishReason = reason;
        }

        while (!done && await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (line.Length == 0)
            {
                Dispatch();
                continue;
            }
            if (line[0] == ':' || !line.StartsWith("data:", StringComparison.Ordinal)) continue;
            if (data.Length > 0) data.Append('\n');
            data.Append(line.AsSpan(line.Length > 5 && line[5] == ' ' ? 6 : 5));
        }
        Dispatch();

        if (events == 0)
        {
            throw new TranslationException(TranslationFailureKind.NetworkError,
                $"{ProviderName} zwrócił odpowiedź w nieoczekiwanym formacie (przechwycenie przez portal/proxy sieci?).");
        }
        RecordUsage(usage);
        if (refusal.Length > 0 || finishReason == "content_filter")
        {
            throw new TranslationException(TranslationFailureKind.ContentRefused,
                "Model odmówił przetłumaczenia tekstu (filtr treści dostawcy).");
        }
        return content.ToString();
    }

    private sealed record ChatCall(Uri BaseUri, ChatRequest Request, string? ApiKey, bool KeyWithheld);

    private ChatCall PrepareCall(string systemPrompt, string userMessage, bool stream)
    {
        var baseUri = ResolveEndpoint();
        var model = ResolveModel();
        var storedKey = apiKeyAccessor()?.Trim();
        // Klucz zapisany dla innego serwera nie wychodzi pod nowy adres (np. klucz OpenAI
        // po zmianie adresu na inny serwis albo na lokalny proces nasłuchujący na porcie).
        var keyWithheld = !string.IsNullOrEmpty(storedKey) && !KeyBelongsTo(keyHostAccessor(), baseUri);
        var apiKey = keyWithheld ? null : storedKey;
        var serverOptions = ServerOptionsFor(baseUri);
        var request = new ChatRequest(model, [new ChatMessage("system", systemPrompt), new ChatMessage("user", userMessage)], stream)
        {
            Thinking = serverOptions?.Thinking is { } thinking ? new ThinkingOption(thinking) : null,
            ReasoningEffort = serverOptions?.ReasoningEffort,
            MaxTokens = serverOptions?.MaxTokens,
            ResponseFormat = serverOptions?.ResponseFormat is { } format ? new ResponseFormatOption(format) : null,
            StreamOptions = stream ? new StreamOptionsOption(IncludeUsage: true) : null,
        };
        return new ChatCall(baseUri, request, apiKey, keyWithheld);
    }

    private async Task<string?> ReadChatResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var payload = await ProviderHttp.ReadJsonAsync<ChatResponse>(response, ProviderName, cancellationToken)
            .ConfigureAwait(false);
        RecordUsage(payload?.Usage);
        var choice = payload?.Choices is { Count: > 0 } choices ? choices[0] : null;
        if (!string.IsNullOrWhiteSpace(choice?.Message?.Refusal) || choice?.FinishReason == "content_filter")
        {
            throw new TranslationException(TranslationFailureKind.ContentRefused,
                "Model odmówił przetłumaczenia tekstu (filtr treści dostawcy).");
        }
        return choice?.Message?.Content;
    }

    private async Task<HttpResponseMessage> SendChatAsync(
        ChatCall call, HttpCompletionOption completionOption, Action? beforeSend, CancellationToken cancellationToken)
    {
        var (baseUri, request, apiKey, keyWithheld) = call;
        HttpResponseMessage response;
        try
        {
            response = await ProviderHttp.SendAsync(
                httpClient,
                () =>
                {
                    var message = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, "chat/completions"))
                    {
                        Content = JsonContent.Create(request),
                    };
                    if (!string.IsNullOrEmpty(apiKey))
                    {
                        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                    }
                    return message;
                },
                ProviderName,
                Options,
                MapError,
                Logger,
                cancellationToken,
                isRetryable: static failure =>
                    (failure.StatusCode == 429 && !IsQuotaExhausted(failure)) || failure.StatusCode >= 500,
                completionOption: completionOption, beforeSend: beforeSend).ConfigureAwait(false);
        }
        catch (TranslationException ex) when (ex.Kind == TranslationFailureKind.NetworkError && LlmEndpoint.IsLoopback(baseUri))
        {
            throw new TranslationException(TranslationFailureKind.NetworkError,
                $"Serwer LLM na tym komputerze ({baseUri.Authority}) nie odpowiada. Uruchom Ollamę albo LM Studio i spróbuj ponownie.",
                ex.InnerException);
        }
        catch (TranslationException ex) when (ex.Kind == TranslationFailureKind.InvalidApiKey && keyWithheld)
        {
            var owner = keyHostAccessor()?.Trim() is { Length: > 0 } host ? $" ({host})" : string.Empty;
            throw new TranslationException(TranslationFailureKind.InvalidConfiguration,
                $"Serwer {baseUri.Authority} wymaga klucza, a zapisany klucz należy do innego serwera{owner}. " +
                "Zapisz klucz ponownie dla tego adresu.");
        }
        return response;
    }

    public Task WarmUpAsync(CancellationToken cancellationToken = default)
    {
        // Serwer lokalny nie wymaga DNS ani TLS — nie ma czego rozgrzewać.
        if (!LlmEndpoint.TryNormalize(endpointAccessor(), out var baseUri, out _) || LlmEndpoint.IsLoopback(baseUri!))
        {
            return Task.CompletedTask;
        }
        return ProviderHttp.WarmUpAsync(httpClient, new Uri(baseUri!.GetLeftPart(UriPartial.Authority) + "/"), cancellationToken);
    }

    private void RecordUsage(ChatUsage? usage)
    {
        var tokens = usage?.ToTokenUsage();
        Usage.Add(tokens);
        if (tokens is null) return;
        Logger.LogInformation(
            "{Provider}: tokeny wejścia {PromptTokens} (z cache {CachedTokens}), wyjścia {CompletionTokens} (rozumowanie {ReasoningTokens})",
            ProviderName, tokens.PromptTokens, tokens.CachedPromptTokens, tokens.CompletionTokens, tokens.ReasoningTokens);
    }

    private static bool IsQuotaExhausted(ProviderHttpFailure failure) =>
        failure.BodyContains("insufficient_quota") || failure.BodyContains("quota exceeded");

    private static bool MentionsMissingModel(ProviderHttpFailure failure) =>
        failure.BodyContains("model") && (failure.BodyContains("not found") || failure.BodyContains("does not exist")
            || failure.BodyContains("not exist") || failure.BodyContains("try pulling"));

    private static TranslationException MapError(ProviderHttpFailure failure) => failure.StatusCode switch
    {
        401 or 403 => new TranslationException(TranslationFailureKind.InvalidApiKey,
            $"Serwer LLM odrzucił klucz API (HTTP {failure.StatusCode})."),
        402 => new TranslationException(TranslationFailureKind.QuotaExceeded,
            "Na koncie dostawcy LLM zabrakło środków (HTTP 402)."),
        429 when IsQuotaExhausted(failure) => new TranslationException(TranslationFailureKind.QuotaExceeded,
            "Limit lub środki na koncie dostawcy LLM zostały wyczerpane (HTTP 429)."),
        429 => new TranslationException(TranslationFailureKind.RateLimited, "Serwer LLM ogranicza liczbę zapytań (HTTP 429)."),
        404 or 400 when MentionsMissingModel(failure) => new TranslationException(TranslationFailureKind.ModelNotFound,
            "Serwer LLM nie zna wskazanego modelu — sprawdź nazwę (w Ollamie: ollama pull <model>)."),
        404 => new TranslationException(TranslationFailureKind.InvalidConfiguration,
            "Serwer LLM nie obsługuje tego adresu (HTTP 404). Sprawdź, czy adres kończy się na /v1."),
        400 => new TranslationException(TranslationFailureKind.InvalidRequest, "Serwer LLM odrzucił żądanie (HTTP 400)."),
        413 => new TranslationException(TranslationFailureKind.TextTooLong, "Tekst jest zbyt długi dla serwera LLM."),
        >= 500 => new TranslationException(TranslationFailureKind.ServiceUnavailable,
            $"Serwer LLM jest chwilowo niedostępny (HTTP {failure.StatusCode})."),
        _ => new TranslationException(TranslationFailureKind.Unknown,
            $"Serwer LLM zwrócił nieoczekiwany status HTTP {failure.StatusCode}."),
    };

    public override Task<ProviderStatus> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        var where = LlmEndpoint.TryNormalize(endpointAccessor(), out var baseUri, out _) ? baseUri!.Authority : "serwer LLM";
        var local = baseUri is not null && LlmEndpoint.IsLoopback(baseUri) ? " (lokalnie)" : string.Empty;
        var extras = baseUri is not null && ServerOptionsFor(baseUri) is { } serverOptions
            ? $", opcje serwera: {serverOptions.Describe()}"
            : string.Empty;
        return ProbeTranslationAsync($"Połączono z {where}{local}, model {modelAccessor()?.Trim()}{extras}", cancellationToken);
    }

    private sealed record ChatRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("messages")] IReadOnlyList<ChatMessage> Messages,
        [property: JsonPropertyName("stream")] bool Stream = false)
    {
        [JsonPropertyName("thinking")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ThinkingOption? Thinking { get; init; }

        [JsonPropertyName("reasoning_effort")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ReasoningEffort { get; init; }

        [JsonPropertyName("max_tokens")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? MaxTokens { get; init; }

        [JsonPropertyName("response_format")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ResponseFormatOption? ResponseFormat { get; init; }

        [JsonPropertyName("stream_options")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public StreamOptionsOption? StreamOptions { get; init; }
    }

    private sealed record StreamOptionsOption([property: JsonPropertyName("include_usage")] bool IncludeUsage);

    private sealed record ChatStreamChunk(
        [property: JsonPropertyName("choices")] List<ChatStreamChoice>? Choices,
        [property: JsonPropertyName("usage")] ChatUsage? Usage = null,
        [property: JsonPropertyName("error")] JsonElement? Error = null);

    private sealed record ChatStreamChoice(
        [property: JsonPropertyName("delta")] ChatResponseMessage? Delta,
        [property: JsonPropertyName("finish_reason")] string? FinishReason);

    private sealed record ThinkingOption([property: JsonPropertyName("type")] string Type);

    private sealed record ResponseFormatOption([property: JsonPropertyName("type")] string Type);

    private sealed record ChatMessage(
        [property: JsonPropertyName("role")] string Role,
        [property: JsonPropertyName("content")] string Content);

    private sealed record ChatResponse(
        [property: JsonPropertyName("choices")] List<ChatChoice>? Choices,
        [property: JsonPropertyName("usage")] ChatUsage? Usage = null);

    private sealed record ChatUsage(
        [property: JsonPropertyName("prompt_tokens")] long? PromptTokens,
        [property: JsonPropertyName("completion_tokens")] long? CompletionTokens,
        [property: JsonPropertyName("prompt_cache_hit_tokens")] long? PromptCacheHitTokens,
        [property: JsonPropertyName("prompt_tokens_details")] PromptTokenDetails? PromptDetails,
        [property: JsonPropertyName("completion_tokens_details")] CompletionTokenDetails? CompletionDetails)
    {
        public LlmTokenUsage? ToTokenUsage() =>
            PromptTokens is null && CompletionTokens is null
                ? null
                : new LlmTokenUsage(
                    Math.Max(0, PromptTokens ?? 0),
                    Math.Max(0, CompletionTokens ?? 0),
                    Math.Max(0, CompletionDetails?.ReasoningTokens ?? 0),
                    Math.Max(0, PromptCacheHitTokens ?? PromptDetails?.CachedTokens ?? 0));
    }

    private sealed record PromptTokenDetails([property: JsonPropertyName("cached_tokens")] long? CachedTokens);

    private sealed record CompletionTokenDetails([property: JsonPropertyName("reasoning_tokens")] long? ReasoningTokens);

    private sealed record ChatChoice(
        [property: JsonPropertyName("message")] ChatResponseMessage? Message,
        [property: JsonPropertyName("finish_reason")] string? FinishReason);

    private sealed record ChatResponseMessage(
        [property: JsonPropertyName("content")] string? Content,
        [property: JsonPropertyName("refusal")] string? Refusal);
}
