using GameTranslatorOverlay.Core.Caching;
using GameTranslatorOverlay.Core.Corpus;
using GameTranslatorOverlay.Core.Glossary;
using GameTranslatorOverlay.Core.Profiles;
using GameTranslatorOverlay.Core.Translation;
using GameTranslatorOverlay.Core.Usage;
using GameTranslatorOverlay.Infrastructure.Content;
using GameTranslatorOverlay.Infrastructure.Corpus;
using GameTranslatorOverlay.Infrastructure.Settings;

namespace GameTranslatorOverlay.CorpusTool.Tests;

public class GamePreparationTests
{
    private static GameProfile Offline() => new()
    {
        Id = "game", Name = "Game", Online = false, ProcessNames = ["game.exe"],
        Corpus = new CorpusRecipe { Format = "unity-textasset" },
    };

    [Fact]
    public void Kopia_gry_offline_korzysta_wylacznie_z_recepty_w_paczce()
    {
        var root = Path.Combine(Path.GetTempPath(), "profiles");
        var offline = Offline();
        var bundled = new CatalogProfile(offline, Path.Combine(root, "game", "profile.json"));
        var outside = new CatalogProfile(Offline(), Path.Combine(root + "-custom", "game", "profile.json"));
        var copy = new GameProfile { Id = "custom", BasedOn = "game" };
        Assert.Same(bundled, GamePreparation.FindRecipe(copy, [outside, bundled], root));
        Assert.Null(GamePreparation.FindRecipe(copy, [outside], root));
        Assert.Null(GamePreparation.FindRecipe(null, [bundled], root));
        copy.Online = true;
        Assert.Null(GamePreparation.FindRecipe(copy, [bundled], root));
        offline.Online = null;
        Assert.False(GamePreparation.Supports(offline));
    }

    [Fact]
    public async Task Wycena_jest_lokalna_i_wymaga_osobnej_zgody_zgodnych_ustawien_i_budzetu()
    {
        var settings = new AppSettings();
        var provider = new RecordingProvider("DeepL", static (_, _) => "Otwórz");
        var cache = new FakeCorpusStore();
        var usage = new UsageTracker { SessionCharacterLimit = 3 };
        Task<GamePreparation> Preview() => GamePreparation.PreviewAsync(Offline(),
            [Corpus.Ui("open", "Open"), Corpus.Ui("close", "Close"), Corpus.Dialog("1", "Hello", "level", 1)],
            settings, provider, new GlossaryService(), cache, usage, CorpusEntryKind.Ui, 1);
        var plan = await Preview();
        Assert.Equal(4, plan.Estimate.Characters);
        Assert.Equal(1, plan.Plan.ToTranslate);
        Assert.Equal(1, plan.Plan.BeyondLimit);
        Assert.NotNull(plan.BlockReason());
        await Assert.ThrowsAsync<InvalidOperationException>(() => plan.TranslateAsync(true, null, default));
        usage.SessionCharacterLimit = 4;
        Assert.Null(plan.BlockReason());
        await Assert.ThrowsAsync<InvalidOperationException>(() => plan.TranslateAsync(false, null, default));
        settings.CacheOnlyMode = true;
        var local = await Preview();
        await Assert.ThrowsAsync<InvalidOperationException>(() => local.TranslateAsync(true, null, default));
        settings.CacheOnlyMode = false;
        settings.PrivateMode = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => Preview());
        await Assert.ThrowsAsync<InvalidOperationException>(() => plan.TranslateAsync(true, null, default));
        settings.PrivateMode = false;
        settings.TargetLanguage = "de";
        await Assert.ThrowsAsync<InvalidOperationException>(() => plan.TranslateAsync(true, null, default));
        settings.TargetLanguage = "pl";
        settings.Provider = "typo";
        var mismatched = await Preview();
        await Assert.ThrowsAsync<InvalidOperationException>(() => mismatched.TranslateAsync(true, null, default));
        settings.Provider = "DeepL";
        Assert.Empty(provider.Calls);
        Assert.Empty(cache.Stored);
        Assert.Equal(1, (await plan.TranslateAsync(true, null, default)).Stored);
        var call = Assert.Single(provider.Calls);
        Assert.NotNull(call.Context.Budget);
        Assert.Empty(call.Context.GlossaryTerms);
        Assert.Equal(4, usage.ApiCharacters);
        Assert.Equal(0, usage.ReservedApiCharacters);
        await Assert.ThrowsAsync<InvalidOperationException>(() => plan.TranslateAsync(true, null, default));
    }

    [Fact]
    public async Task Oslona_liczb_i_limitu_dziala_takze_przy_ponowieniu_w_kreatorze()
    {
        var provider = new GenderAwareRecordingProvider("LLM", static (_, _) => "Obrażenia -20%");
        var cache = new FakeCorpusStore();
        var settings = new AppSettings { Provider = "LLM", LlmEndpoint = "https://example.invalid/v1", LlmModel = "test" };
        var usage = new UsageTracker { SessionCharacterLimit = "Damage +20%".Length };
        var preview = await GamePreparation.PreviewAsync(Offline(), [Corpus.Ui("item", "Damage +20%")],
            settings, provider, new GlossaryService(), cache, usage, null, null);
        Assert.True(preview.Estimate.InputTokens > 0);
        Assert.Null(preview.Estimate.HighUsd);
        var outcome = await preview.TranslateAsync(true, null, default);
        Assert.Single(provider.Calls);
        Assert.Empty(cache.Stored);
        Assert.Equal(1, outcome.QualityFlagged);
        Assert.Equal(0, usage.ReservedApiCharacters);
    }

    [Fact]
    public async Task Kolizja_mowcow_ma_dwa_odrebne_warianty_i_zachowuje_prefiks_oraz_korekty()
    {
        const string line = "I was there.";
        CorpusEntry[] entries =
        [
            Corpus.Dialog("a", line, "scene", 1, "Anna"),
            Corpus.Dialog("a2", line, "scene", 2, "ANNA"),
            Corpus.Dialog("b", line, "scene", 3, "John"),
        ];
        var provider = new RecordingProvider("DeepL", static (_, n) => n == 0 ? "Byłam tam." : "Byłem tam.");
        var glossary = new GlossaryService();
        var store = new FakeCorpusStore();
        var usage = new UsageTracker();
        var preview = await GamePreparation.PreviewAsync(Offline(), entries, new AppSettings(), provider, glossary, store, usage, null, null);
        Assert.Equal(2, preview.Plan.ToTranslate);
        Assert.Equal(2 * line.Length, preview.Plan.Characters);
        var report = await preview.TranslateAsync(true, null, default);
        Assert.Equal(2, report.Stored);
        Assert.Equal(2, store.Stored.Select(e => e.NormalizedText).Distinct().Count());
        Assert.All(provider.Calls, p => Assert.Equal(line, Assert.Single(p.Texts)));
        Assert.Contains("Anna", provider.Calls[0].Context.Scene);
        Assert.Contains("John", provider.Calls[1].Context.Scene);

        var cache = new InMemoryTranslationCache();
        foreach (var row in store.Stored) await cache.StoreAsync(row);
        var snapper = new CorpusSnapper(CorpusIndex.Build(entries));
        var pipeline = new TranslationPipeline(glossary, cache, provider, usage, new TranslationPipelineOptions
        {
            GameProfile = "game", Corpus = snapper, CacheOnlyMode = true,
        });
        var lines = await pipeline.TranslateAsync(["Anna: I was there.", "[John] I was there.", line], "en", "pl");
        Assert.Equal("Anna: Byłam tam.", lines[0].TranslatedText);
        Assert.Equal("[John] Byłem tam.", lines[1].TranslatedText);
        Assert.Null(lines[2].TranslatedText);
        await cache.SaveManualCorrectionAsync(new NewCacheEntry(line, line, "en", "pl", "To było tam.", "manual", "game"));
        var corrected = await pipeline.TranslateLocalAsync(["Anna: I was there."], "en", "pl");
        Assert.Equal("Anna: To było tam.", corrected[0]?.TranslatedText);
        Assert.Equal(2, provider.Calls.Count);
        store.Add(Corpus.Cached(line, "To było tam.", manual: true));
        var next = await GamePreparation.PreviewAsync(Offline(), entries, new AppSettings(), provider, glossary, store, usage, null, null);
        Assert.Equal(0, next.Plan.ToTranslate);
        Assert.Equal(2, next.Plan.Skipped[CorpusSkip.Manual]);
    }
}
