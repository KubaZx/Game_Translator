using GameTranslatorOverlay.Core.Corpus;
using GameTranslatorOverlay.Core.Glossary;
using GameTranslatorOverlay.Core.Profiles;
using GameTranslatorOverlay.Core.Translation;
using GameTranslatorOverlay.Core.Usage;
using GameTranslatorOverlay.Infrastructure.Content;
using GameTranslatorOverlay.Infrastructure.Providers;
using GameTranslatorOverlay.Infrastructure.Settings;

namespace GameTranslatorOverlay.Infrastructure.Corpus;

/// <summary>Plan generated from an already extracted local corpus. No game files or network calls during preview.</summary>
public sealed class GamePreparation
{
    private readonly CorpusTranslator _translator;
    private readonly AppSettings _settings;
    private readonly UsageTracker _usage;
    private readonly string _snapshot;
    private int _started;

    private GamePreparation(CorpusPlan plan, CorpusCostEstimate estimate, CorpusTranslator translator,
        AppSettings settings, UsageTracker usage, string snapshot, string destination, bool supported)
    {
        Plan = plan;
        Estimate = estimate;
        _translator = translator;
        _settings = settings;
        _usage = usage;
        _snapshot = snapshot;
        Destination = destination;
        Supported = supported;
    }

    public CorpusPlan Plan { get; }
    public CorpusCostEstimate Estimate { get; }
    public string Destination { get; }
    public bool Supported { get; }

    public static bool Supports(GameProfile? profile) =>
        profile is { Online: false, Corpus.Format: "unity-textasset", BasedOn: null }
        && ProfileTuningRules.IsContentId(profile.Id) && profile.ProcessNames.Count > 0;

    public static CatalogProfile? FindRecipe(GameProfile? active, IEnumerable<CatalogProfile> catalog, string bundledDirectory)
    {
        if (active is null || active.Online == true) return null;
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(bundledDirectory)) + Path.DirectorySeparatorChar;
        return catalog.FirstOrDefault(e => Supports(e.Profile) && e.Profile.Id == active.ContentId
            && Path.GetFullPath(e.FilePath).StartsWith(root, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
    }

    public string? BlockReason()
    {
        if (_settings.PrivateMode) return "Tryb prywatny wyklucza zapisywanie tekstów gry.";
        if (_settings.CacheOnlyMode) return "W trybie Cache-only możesz przygotować lokalne teksty. Tłumaczenie u dostawcy jest wyłączone.";
        if (_snapshot != _settings.PipelineSnapshot()) return "Zmieniono ustawienia. Przelicz plan przed tłumaczeniem.";
        if (Plan.ToTranslate == 0) return "Wszystkie wybrane teksty są już dostępne lokalnie.";
        if (!Supported) return "Do tłumaczenia z wyprzedzeniem wybierz DeepL lub skonfigurowany serwer zgodny z OpenAI.";
        if (Plan.Characters > int.MaxValue || _usage.WouldExceedSessionLimit((int)Plan.Characters))
            return "Plan przekracza pozostały limit sesji. Wybierz mniejszy zakres lub zmniejsz liczbę tekstów.";
        if (Volatile.Read(ref _started) != 0) return "Przelicz plan, aby pominąć zapisane tłumaczenia.";
        return null;
    }

    public static async Task<GamePreparation> PreviewAsync(
        GameProfile profile, IReadOnlyList<CorpusEntry> entries, AppSettings settings, ITranslationProvider provider,
        IGlossaryService glossary, ICorpusCacheStore cache, UsageTracker usage, CorpusEntryKind? kind,
        int? limit, CancellationToken token = default)
    {
        if (settings.PrivateMode || !Supports(profile)) throw new InvalidOperationException("Profil lub tryb prywatności wyklucza przygotowanie gry.");
        if (limit is <= 0) throw new ArgumentOutOfRangeException(nameof(limit));
        var snapshot = settings.PipelineSnapshot();
        var matches = provider.Name.Equals(settings.Provider?.Trim(), StringComparison.OrdinalIgnoreCase);
        var deepL = matches && provider.Name == DeepLTranslationProvider.ProviderName;
        var llm = matches && provider.Name == OpenAiCompatibleTranslationProvider.ProviderName;
        Uri? endpoint = null;
        var usableLlm = llm && LlmEndpoint.TryNormalize(settings.LlmEndpoint, out endpoint, out _)
            && !string.IsNullOrWhiteSpace(settings.LlmModel);
        var local = usableLlm && LlmEndpoint.IsLoopback(endpoint!);
        var destination = deepL ? "DeepL" : usableLlm ? $"{settings.LlmModel} · {endpoint!.Authority}" : "Tylko lokalne przygotowanie";
        var options = new CorpusTranslatorSettings
        {
            ProfileId = profile.Id,
            GameName = profile.Name,
            SourceLanguage = settings.SourceLanguage,
            TargetLanguage = settings.TargetLanguage,
            PlayerGender = PlayerGenders.Parse(settings.PlayerGender),
            BatchSize = deepL ? 50 : 25,
            Limit = limit,
            Kinds = kind is { } scope ? new HashSet<CorpusEntryKind> { scope } : null,
            // Preparation never publishes the user's glossary to an external account.
            AllowAccountGlossary = false,
        };
        var traits = CorpusProviderTraits.Of(provider, options.BatchSize);
        var plan = await CorpusTranslationPlanning.PlanAsync(entries, traits, glossary, cache, options, token).ConfigureAwait(false);
        var estimate = deepL ? CorpusCostEstimate.ForDeepL(plan, null)
            : usableLlm ? CorpusCostEstimate.ForLlm(plan, options, glossary,
                settings.LlmModel?.Equals("deepseek-flash", StringComparison.OrdinalIgnoreCase) == true ? endpoint!.Host : null, local, null, null)
            : CorpusCostEstimate.ForMock(plan);
        return new GamePreparation(plan, estimate, new CorpusTranslator(provider, glossary, cache, options, usage),
            settings, usage, snapshot, destination, deepL || usableLlm);
    }

    public Task<CorpusRunReport> TranslateAsync(bool consent, IProgress<CorpusBatchProgress>? progress, CancellationToken token)
    {
        if (!consent) throw new InvalidOperationException("Brak zgody na przekazanie tekstów.");
        if (BlockReason() is { } reason) throw new InvalidOperationException(reason);
        token.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref _started, 1) != 0) throw new InvalidOperationException("Ten plan został już uruchomiony.");
        return _translator.RunAsync(Plan, progress, token);
    }
}
