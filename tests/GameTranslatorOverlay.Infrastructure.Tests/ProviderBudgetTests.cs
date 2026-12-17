using System.Net.Http.Headers;
using System.Text.Json;
using GameTranslatorOverlay.Core.Caching;
using GameTranslatorOverlay.Core.Glossary;
using GameTranslatorOverlay.Core.Translation;
using GameTranslatorOverlay.Core.Usage;
using GameTranslatorOverlay.Infrastructure.Providers;

namespace GameTranslatorOverlay.Infrastructure.Tests;

public class ProviderBudgetTests
{
    private static TranslationPipeline Model(FakeHttpHandler handler, UsageTracker usage, LlmProviderOptions? options = null)
    {
        var provider = new OpenAiCompatibleTranslationProvider(new HttpClient(handler), () => null, () => null,
            () => "https://example.invalid/v1", () => "test", options ?? new LlmProviderOptions { MaxRetries = 0 });
        return new TranslationPipeline(new GlossaryService(), new InMemoryTranslationCache(), provider, usage, new());
    }

    private static HttpResponseMessage Reply(params string[] translations)
    {
        var content = JsonSerializer.Serialize(new { translations });
        return FakeHttpHandler.Json(JsonSerializer.Serialize(new { choices = new[] { new { message = new { role = "assistant", content } } } }));
    }

    [Theory]
    [InlineData(11, 1, 11)]
    [InlineData(15, 2, 15)]
    [InlineData(22, 3, 22)]
    public async Task Nieczytelna_partia_rezerwuje_takze_ponowienia_pojedyncze(int limit, int calls, int expectedCharacters)
    {
        var handler = new FakeHttpHandler((_, attempt) => Task.FromResult(Reply(attempt == 2 ? "Zbadaj" : "Otwórz")));
        var usage = new UsageTracker { SessionCharacterLimit = limit };
        var pipeline = Model(handler, usage);

        var result = await pipeline.TranslateAsync(["Open", "Inspect"], "en", "pl");

        Assert.Equal(calls, handler.Calls);
        Assert.Equal(calls, usage.ApiRequests);
        Assert.Equal(expectedCharacters, usage.ApiCharacters);
        Assert.Equal(0, usage.ReservedApiCharacters);
        Assert.Equal(0, usage.FailedRequests);
        Assert.False(pipeline.ProviderPause.IsPaused);
        if (calls == 3)
        {
            Assert.Equal(["Otwórz", "Zbadaj"], result.Select(static r => r.TranslatedText));
            Assert.Equal(1, usage.CompletedBatches);
            Assert.Equal(11, usage.CompletedBatchCharacters);
        }
        else
        {
            Assert.All(result, r => Assert.Equal(OutcomeIssue.SessionLimit, r.Issue));
            Assert.Equal(0, usage.CompletedBatches);
        }
    }

    [Fact]
    public async Task Podzial_na_pol_liczy_obie_polowy()
    {
        var usage = new UsageTracker { SessionCharacterLimit = 22 };
        var handler = new FakeHttpHandler((_, n) => Task.FromResult(n == 0 ? Reply("Zły format") : Reply(n == 1 ? "Otwórz" : "Zbadaj")));
        var result = await Model(handler, usage, new LlmProviderOptions { MaxIndividualFallback = 1 })
            .TranslateAsync(["Open", "Inspect"], "en", "pl");

        Assert.Equal(["Otwórz", "Zbadaj"], result.Select(static r => r.TranslatedText));
        Assert.Equal(3, usage.ApiRequests);
        Assert.Equal(22, usage.ApiCharacters);
        Assert.Equal(0, usage.ReservedApiCharacters);
    }

    [Theory]
    [InlineData(4, 1)]
    [InlineData(8, 2)]
    public async Task Retry_http_po_503_podlega_limitowi(int limit, int calls)
    {
        var usage = new UsageTracker { SessionCharacterLimit = limit };
        var handler = new FakeHttpHandler((_, n) =>
        {
            if (n != 0) return Task.FromResult(Reply("Otwórz"));
            var busy = FakeHttpHandler.Status(503);
            busy.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
            return Task.FromResult(busy);
        });

        var result = await Model(handler, usage, new LlmProviderOptions { MaxRetries = 1 }).TranslateAsync(["Open"], "en", "pl");

        Assert.Equal(calls, handler.Calls);
        Assert.Equal(calls, usage.ApiRequests);
        Assert.Equal(limit, usage.ApiCharacters);
        Assert.Equal(0, usage.ReservedApiCharacters);
        Assert.Equal(limit == 4 ? OutcomeIssue.SessionLimit : OutcomeIssue.None, result[0].Issue);
    }

    [Fact]
    public async Task Ponowienie_bez_strumienia_nie_spala_rezerwacji_niewyslanej_czesci()
    {
        var usage = new UsageTracker { SessionCharacterLimit = 11 };
        var handler = new FakeHttpHandler((_, _) => Task.FromResult(FakeHttpHandler.Status(400)));
        var pipeline = Model(handler, usage, new LlmProviderOptions { MaxBatchSize = 1 });
        var result = await pipeline.TranslateAsync(["Open", "Inspect"], "en", "pl", null, static (_, _) => { });

        Assert.All(result, r => Assert.Equal(OutcomeIssue.SessionLimit, r.Issue));
        Assert.Equal(1, handler.Calls);
        Assert.Equal(4, usage.ApiCharacters);
        Assert.Equal(0, usage.ReservedApiCharacters);
        Assert.False(usage.WouldExceedSessionLimit(7));
    }

    [Fact]
    public async Task Podzial_zgodnie_z_limitem_dostawcy_liczy_zapytania_bez_podwojnego_liczenia_znakow()
    {
        var usage = new UsageTracker { SessionCharacterLimit = 11 };
        var handler = new FakeHttpHandler((_, n) => Task.FromResult(Reply(n == 0 ? "Otwórz" : "Zbadaj")));
        var pipeline = Model(handler, usage, new LlmProviderOptions { MaxBatchSize = 1 });
        var result = await pipeline.TranslateAsync(["Open", "Inspect"], "en", "pl");

        Assert.Equal(["Otwórz", "Zbadaj"], result.Select(static r => r.TranslatedText));
        Assert.Equal(2, usage.ApiRequests);
        Assert.Equal(11, usage.ApiCharacters);
        Assert.Equal(11, usage.CompletedBatchCharacters);
        Assert.Equal(0, usage.ReservedApiCharacters);
    }
}
