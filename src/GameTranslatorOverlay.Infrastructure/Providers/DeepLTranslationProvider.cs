using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using GameTranslatorOverlay.Core.Translation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace GameTranslatorOverlay.Infrastructure.Providers;

public sealed class DeepLOptions : HttpProviderOptions
{
    public int MaxBatchSize { get; set; } = 50;

    /// <summary>
    /// Forma zwracania się do gracza. Lokalizacje gier używają formy „ty”, a nie „Pan/Pani”;
    /// wariant „prefer_less” nie zgłasza błędu dla języków bez obsługi formalności.
    /// Null = domyślne zachowanie DeepL.
    /// </summary>
    public string? Formality { get; set; } = "prefer_less";

    /// <summary>
    /// Glosariusz DeepL ze słownika użytkownika, gdy tłumaczony tekst zawiera jego terminy.
    /// Glosariusz jest przechowywany na koncie DeepL użytkownika (patrz PRIVACY.md).
    /// </summary>
    public bool UseGlossary { get; set; } = true;

    /// <summary>
    /// Ile najwyżej tłumaczenie czeka na przygotowanie glosariusza (lista + utworzenie na
    /// koncie DeepL). Przygotowanie trwa w tle — po tym czasie ta partia idzie bez glosariusza,
    /// a kolejne już go użyją. Gracz nie czeka sekund na napis przez glosariusz.
    /// </summary>
    public TimeSpan GlossaryWaitBudget { get; set; } = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// Limit czasu pojedynczego zapytania o glosariusze (lista, utworzenie, usunięcie). Bez
    /// ponawiania: błąd oznacza przerwę w używaniu glosariusza, a nie kolejne próby.
    /// </summary>
    public TimeSpan GlossaryRequestTimeout { get; set; } = TimeSpan.FromSeconds(5);
}

/// <summary>
/// Dostawca DeepL API. Klucze z sufiksem „:fx” trafiają na api-free.deepl.com,
/// pozostałe na api.deepl.com. Klucz nigdy nie jest logowany.
/// </summary>
public sealed class DeepLTranslationProvider(
    HttpClient httpClient,
    Func<string?> apiKeyAccessor,
    DeepLOptions? options = null,
    ILogger<DeepLTranslationProvider>? logger = null,
    TimeProvider? timeProvider = null)
    : IContextualTranslationProvider, IWarmableTranslationProvider
{
    public const string ProviderName = "DeepL";

    private readonly DeepLOptions _options = options ?? new DeepLOptions();
    private readonly ILogger _logger = logger ?? NullLogger<DeepLTranslationProvider>.Instance;
    private DeepLGlossaryManager? _glossaries;

    private DeepLGlossaryManager Glossaries =>
        LazyInitializer.EnsureInitialized(ref _glossaries, () => new DeepLGlossaryManager(httpClient, _options, _logger, timeProvider));

    /// <summary>Ustawienia zmieniane w locie (np. glosariusz wyłączony w trybie prywatnym).</summary>
    public DeepLOptions Options => _options;

    public void CancelGlossaryPreparation() => Volatile.Read(ref _glossaries)?.CancelPending();

    public string Name => ProviderName;
    public bool RequiresApiKey => true;

    internal static string GetBaseUrl(string apiKey) =>
        apiKey.TrimEnd().EndsWith(":fx", StringComparison.OrdinalIgnoreCase)
            ? "https://api-free.deepl.com"
            : "https://api.deepl.com";

    internal static string MapLanguage(string language) => language.Trim().ToUpperInvariant();

    public Task<IReadOnlyList<string>> TranslateBatchAsync(
        IReadOnlyList<string> texts,
        string sourceLanguage,
        string targetLanguage,
        CancellationToken cancellationToken = default) =>
        TranslateWithContextAsync(texts, sourceLanguage, targetLanguage, TranslationContext.Empty, cancellationToken);

    public async Task<IReadOnlyList<string>> TranslateWithContextAsync(
        IReadOnlyList<string> texts,
        string sourceLanguage,
        string targetLanguage,
        TranslationContext translationContext,
        CancellationToken cancellationToken = default)
    {
        if (texts.Count == 0) return [];

        var apiKey = apiKeyAccessor();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new TranslationException(TranslationFailureKind.MissingApiKey, "Nie skonfigurowano klucza API DeepL.");
        }

        // Teksty z jednej klatki i ostatnie kwestie są dla siebie kontekstem: krótka kwestia
        // („Fine.”, „I'm ready.”) tłumaczona w izolacji bywa losowa albo w złym rodzaju,
        // a z sąsiednimi liniami trafia w sens. DeepL nie tłumaczy ani nie bilinguje context.
        var context = BuildContext(texts, translationContext.RecentTexts, translationContext.Scene);

        // Terminy słownika w tej partii → glosariusz DeepL (spójne, odmienione nazwy także
        // w środku zdań). Brak glosariusza nigdy nie blokuje tłumaczenia.
        var glossaryId = _options.UseGlossary && translationContext.GlossaryTerms.Count > 0
            ? await Glossaries.GetGlossaryIdAsync(
                translationContext.GlossaryTerms, apiKey, GetBaseUrl(apiKey), sourceLanguage, targetLanguage, cancellationToken)
                .ConfigureAwait(false)
            : null;

        var results = new List<string>(texts.Count);
        foreach (var chunk in texts.Chunk(Math.Max(1, _options.MaxBatchSize)))
        {
            var beforeSend = translationContext.Budget?.ForRequest(chunk.Sum(static t => t.Length));
            IReadOnlyList<string> translated;
            try
            {
                translated = await TranslateChunkAsync(chunk, context, glossaryId, apiKey, sourceLanguage, targetLanguage, beforeSend, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (TranslationException ex) when (glossaryId is not null
                && ex.Kind is TranslationFailureKind.InvalidRequest or TranslationFailureKind.Unknown)
            {
                // Glosariusz mógł zostać usunięty z konta albo DeepL go nie przyjął —
                // ta sama partia jeszcze raz bez niego; glosariusz wraca po przerwie.
                _logger.LogWarning("DeepL odrzucił tłumaczenie z glosariuszem ({Kind}) — ponawiam bez glosariusza", ex.Kind);
                Glossaries.Invalidate(glossaryId);
                glossaryId = null;
                translated = await TranslateChunkAsync(chunk, context, null, apiKey, sourceLanguage, targetLanguage, beforeSend, cancellationToken)
                    .ConfigureAwait(false);
            }
            results.AddRange(translated);
        }
        return results;
    }

    public Task WarmUpAsync(CancellationToken cancellationToken = default)
    {
        // Klucz wybiera tylko host (Free/Pro) — nie jest wysyłany.
        var apiKey = apiKeyAccessor();
        return string.IsNullOrWhiteSpace(apiKey)
            ? Task.CompletedTask
            : ProviderHttp.WarmUpAsync(httpClient, new Uri(GetBaseUrl(apiKey) + "/"), cancellationToken);
    }

    private const int MaxContextChars = 1500;

    internal static string? BuildContext(IReadOnlyList<string> texts, IReadOnlyList<string> recentTexts, string? scene = null)
    {
        var sceneLine = string.IsNullOrWhiteSpace(scene) ? null : OneLine(scene);
        if (sceneLine is { Length: > MaxSceneChars }) sceneLine = sceneLine[..MaxSceneChars].TrimEnd();
        if (sceneLine is null && texts.Count + recentTexts.Count < 2) return null;

        // Najpierw bieżąca klatka; z pozostałego miejsca najnowsze wcześniejsze linie.
        var current = new List<string>();
        var used = sceneLine is null ? 0 : sceneLine.Length + 1;
        foreach (var text in texts)
        {
            var line = OneLine(text);
            if (line.Length == 0) continue;
            if (used + line.Length + 1 > MaxContextChars) break;
            current.Add(line);
            used += line.Length + 1;
        }

        var earlier = new List<string>();
        for (var i = recentTexts.Count - 1; i >= 0; i--)
        {
            var line = OneLine(recentTexts[i]);
            if (line.Length == 0) continue;
            if (used + line.Length + 1 > MaxContextChars) break;
            earlier.Insert(0, line);
            used += line.Length + 1;
        }

        var lines = earlier.Concat(current).ToList();
        var useful = texts.Count > 1 || earlier.Count > 0;
        if (sceneLine is not null) return useful ? string.Join('\n', lines.Prepend(sceneLine)) : sceneLine;
        return lines.Count > 0 && (texts.Count > 1 || earlier.Count > 0) ? string.Join('\n', lines) : null;
    }

    private const int MaxSceneChars = 300;

    private static string OneLine(string text) => text.Replace('\n', ' ').Trim();

    private async Task<IReadOnlyList<string>> TranslateChunkAsync(
        string[] chunk, string? context, string? glossaryId, string apiKey, string sourceLanguage, string targetLanguage,
        Action? beforeSend, CancellationToken cancellationToken)
    {
        var request = new DeepLTranslateRequest(chunk, MapLanguage(sourceLanguage), MapLanguage(targetLanguage), context)
        {
            Formality = string.IsNullOrWhiteSpace(_options.Formality) ? null : _options.Formality,
            GlossaryId = glossaryId,
        };
        var url = $"{GetBaseUrl(apiKey)}/v2/translate";

        using var response = await ProviderHttp.SendAsync(
            httpClient,
            () =>
            {
                var message = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(request) };
                message.Headers.Authorization = new AuthenticationHeaderValue("DeepL-Auth-Key", apiKey);
                return message;
            },
            ProviderName,
            _options,
            MapError,
            _logger,
            cancellationToken, beforeSend: beforeSend).ConfigureAwait(false);

        var payload = await ProviderHttp.ReadJsonAsync<DeepLTranslateResponse>(response, ProviderName, cancellationToken)
            .ConfigureAwait(false);
        var translations = payload?.Translations?.Select(static t => t.Text ?? string.Empty).ToList();

        if (translations is null || translations.Count != chunk.Length)
        {
            throw new TranslationException(TranslationFailureKind.Unknown,
                "DeepL zwrócił niekompletną odpowiedź.");
        }
        return translations;
    }

    private static TranslationException MapError(ProviderHttpFailure failure) => failure.StatusCode switch
    {
        401 or 403 => new TranslationException(TranslationFailureKind.InvalidApiKey, "DeepL odrzucił klucz API (HTTP 403)."),
        456 => new TranslationException(TranslationFailureKind.QuotaExceeded, "Limit znaków DeepL został wyczerpany (HTTP 456)."),
        429 => new TranslationException(TranslationFailureKind.RateLimited, "DeepL ogranicza liczbę zapytań (HTTP 429)."),
        400 => new TranslationException(TranslationFailureKind.InvalidRequest, "DeepL odrzucił żądanie (HTTP 400)."),
        413 or 414 => new TranslationException(TranslationFailureKind.TextTooLong, "Tekst jest zbyt długi dla DeepL."),
        >= 500 => new TranslationException(TranslationFailureKind.ServiceUnavailable, $"DeepL jest chwilowo niedostępny (HTTP {failure.StatusCode})."),
        _ => new TranslationException(TranslationFailureKind.Unknown, $"DeepL zwrócił nieoczekiwany status HTTP {failure.StatusCode}."),
    };

    public async Task<ProviderStatus> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        var apiKey = apiKeyAccessor();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return new ProviderStatus(false, "Brak klucza API DeepL. Wpisz klucz i zapisz go, zanim przetestujesz połączenie.");
        }

        return await ProviderHttp.TestAsync(async () =>
        {
            using var response = await ProviderHttp.SendAsync(
                httpClient,
                () =>
                {
                    var message = new HttpRequestMessage(HttpMethod.Get, $"{GetBaseUrl(apiKey)}/v2/usage");
                    message.Headers.Authorization = new AuthenticationHeaderValue("DeepL-Auth-Key", apiKey);
                    return message;
                },
                ProviderName,
                _options,
                MapError,
                _logger,
                cancellationToken,
                allowRetry: false).ConfigureAwait(false);

            var usage = await ProviderHttp.ReadJsonAsync<DeepLUsageResponse>(response, ProviderName, cancellationToken)
                .ConfigureAwait(false);
            return new ProviderStatus(
                true,
                $"Połączono z DeepL. Zużycie: {usage?.CharacterCount:N0} / {usage?.CharacterLimit:N0} znaków.",
                usage?.CharacterCount,
                usage?.CharacterLimit);
        }).ConfigureAwait(false);
    }

    private sealed record DeepLTranslateRequest(
        [property: JsonPropertyName("text")] IReadOnlyList<string> Text,
        [property: JsonPropertyName("source_lang")] string SourceLang,
        [property: JsonPropertyName("target_lang")] string TargetLang,
        [property: JsonPropertyName("context")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Context = null)
    {
        [JsonPropertyName("formality")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Formality { get; init; }

        [JsonPropertyName("glossary_id")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? GlossaryId { get; init; }
    }

    private sealed record DeepLTranslateResponse(
        [property: JsonPropertyName("translations")] List<DeepLTranslationItem>? Translations);

    private sealed record DeepLTranslationItem(
        [property: JsonPropertyName("detected_source_language")] string? DetectedSourceLanguage,
        [property: JsonPropertyName("text")] string? Text);

    private sealed record DeepLUsageResponse(
        [property: JsonPropertyName("character_count")] long CharacterCount,
        [property: JsonPropertyName("character_limit")] long CharacterLimit);
}
