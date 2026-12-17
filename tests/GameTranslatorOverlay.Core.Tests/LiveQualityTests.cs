using GameTranslatorOverlay.Core.Ocr;
using GameTranslatorOverlay.Core.Profiles;
using GameTranslatorOverlay.Core.Text;
using GameTranslatorOverlay.Core.Usage;
using GameTranslatorOverlay.Core.Vision;

namespace GameTranslatorOverlay.Core.Tests;

public class LiveQualityTests
{
    [Theory]
    [InlineData("Door is locked", "Door is unlocked")]
    [InlineData("Damage +20%", "Damage -20%")]
    [InlineData("Press [X] to open", "Press [Y] to open")]
    [InlineData("Press [L] to open", "Press [I] to open")]
    [InlineData("You can attack", "You can't attack")]
    [InlineData("Level 20", "Level 21")]
    [InlineData("Level 20", "Level 2O")]
    public void TrackingDoesNotProveTheTextIsStillValid(string previous, string current)
    {
        Assert.False(LiveReadingStabilizer.IsSameText(previous, current));
        Assert.False(LiveReadingStabilizer.IsSameText(current, previous));
    }

    [Theory]
    [InlineData("Open the door", "Open the d00r")]
    [InlineData("Hold to take", "HOLD TO TAKE")]
    public void RecoveryAllowsAnUnchangedSourceOrCommonWordNoise(string previous, string current) =>
        Assert.True(LiveReadingStabilizer.IsSameText(previous, current));

    [Theory]
    [InlineData("Do not attack", "Attack", false)]
    [InlineData("Always open", "Open", true)]
    public void ARepeatedConfirmedShorterCommandCanReplaceItsPredecessor(string old, string next, bool changed)
    {
        var stabilizer = new LiveReadingStabilizer();
        Assert.Equal(LiveReadingDecision.Confirm, stabilizer.Observe("a", old, next, changed));
        Assert.Equal(LiveReadingDecision.Replace, stabilizer.Observe("a", old, next, changed));
    }

    [Fact]
    public void CroppedIdenticalRowsKeepTheirPreviousKeys()
    {
        static TextBlock Row(int y) => new("Inspect", new RectPx(10, y, 85, 16), []);
        var all = LiveBlockKeyer.AssignKeys([Row(20), Row(90)]);
        var previous = all.ToDictionary(b => b.Key, b => new LiveOverlayBlock(b.Block.Box, "Zbadaj", "zbadaj", 16, -1));
        var crop = new RectPx(0, 60, 110, 75);
        var lower = LiveBlockKeyer.AssignKeys([Row(92)], previous: previous, partialRegion: crop);
        Assert.Equal(all[1].Key, Assert.Single(lower).Key);
        var extra = LiveBlockKeyer.AssignKeys([Row(63), Row(94)], previous: previous, partialRegion: crop);
        Assert.DoesNotContain(extra[0].Key, previous.Keys);
        Assert.Equal(all[1].Key, extra[1].Key);
        var reversed = LiveBlockKeyer.AssignKeys([Row(91), Row(21)], previous: previous);
        Assert.Equal(all.Select(b => b.Key), reversed.Select(b => b.Key));
    }

    [Fact]
    public void ZoneCoordinatesFollowWindowSizeAndExclusionsTakePriority()
    {
        var frame = new RectPx(-200, 36, 1000, 500);
        var safe = GameZone.FromBox(GameZoneKind.Protected, new RectPx(-250, 36, 150, 100), frame)!;
        Assert.True(safe.Valid);
        Assert.Equal(new RectPx(5, 6, 200, 200), safe.Project(new RectPx(5, 6, 2000, 1000)));
        var menu = new GameZone(GameZoneKind.Menu, 0, 0, 1, 1);
        Assert.Equal(GameZoneKind.Protected, GameZone.At([safe, menu], new RectPx(-101, 55, 130, 23), frame));
        Assert.Equal(GameZoneKind.Menu, GameZone.At([safe, menu], new RectPx(-99, 55, 130, 23), frame));
        Assert.Null(GameZone.FromBox(GameZoneKind.World, new RectPx(0, 38, 2, 20), frame));
        Assert.False((safe with { X = double.NaN }).Valid);
        Assert.False((safe with { Kind = (GameZoneKind)99 }).Valid);
    }

    [Fact]
    public void SuggestedZonesUseLayoutAndRespectTheFrameOrigin()
    {
        var frame = new RectPx(-1000, 800, 1000, 600);
        var result = GameZone.Suggest([
            new("Save", new RectPx(-950, 960, 90, 20), []),
            new("Load", new RectPx(-949, 990, 90, 20), []),
            new("Quit", new RectPx(-948, 1020, 90, 20), []),
            new("What was that?", new RectPx(-670, 1300, 340, 23), []),
            new("Bridge", new RectPx(-570, 1020, 140, 27), []),
            new("Health", new RectPx(-160, 823, 73, 21), []),
            new("01", new RectPx(-260, 1000, 73, 21), []),
        ], frame);
        Assert.Equal(4, result.Count);
        Assert.All(result, item => Assert.True(item.Valid));
        Assert.Equal(4, result.Select(z => z.Kind).Distinct().Count());
        Assert.DoesNotContain(result, z => z.Kind == GameZoneKind.Protected);
    }

    [Fact]
    public void SecondReadIsBoundedAndProjectsLettersBackToTheSource()
    {
        var damaged = new OcrLine("Last Played: 20.022026", new RectPx(150, 70, 180, 14), []);
        var plan = SelectiveOcr.Plan([damaged], 400, 180, 4096)!.Value;
        Assert.Equal(2, plan.Factor);
        Assert.Null(SelectiveOcr.Plan([damaged], 400, 180, 60));
        Assert.Null(SelectiveOcr.Plan([], 400, 180, 4096));
        var box = damaged.Box.Offset(-plan.Crop.X, -plan.Crop.Y).Scale(plan.Factor);
        var clean = new OcrLine("Last Played: 20.02.2026", box, [new("Last", box)]);
        var better = SelectiveOcr.Choose(damaged, [clean], plan.Crop, plan.Factor);
        Assert.Equal(clean.Text, better.Text);
        Assert.Equal(damaged.Box, better.Box);
        Assert.Equal(damaged.Box, Assert.Single(better.Words).Box);
        Assert.Same(damaged, SelectiveOcr.Choose(damaged, [clean with { Box = box.Offset(0, 100) }], plan.Crop, plan.Factor));
    }

    [Theory]
    [InlineData("Press [X] to open (", "Press [Y] to open")]
    [InlineData("Damage +20% (", "Damage -20%")]
    [InlineData("Last Played: 20.02.2026 (", "Last Played: 21.02.2026")]
    public void CleanerCropCannotSilentlyChangeControlsOrDates(string a, string b)
    {
        var box = new RectPx(0, 0, 220, 22);
        var old = new OcrLine(a, box, []);
        Assert.Same(old, SelectiveOcr.Choose(old, [new(b, box, [])], box, 1));
    }

    [Fact]
    public void ChangingGamesReleasesStaleProfileUnlessExplicitlyPinned()
    {
        var a = new GameProfile { Id = "a", ProcessNames = ["game-a"] };
        var b = new GameProfile { Id = "b", ProcessNames = ["game-b"] };
        Assert.Same(a, ProfileProcessMatcher.ResolveForWindow([a, b], a, "game-b", pinned: true));
        Assert.Same(b, ProfileProcessMatcher.ResolveForWindow([a, b], a, "game-b", pinned: false));
        Assert.Same(b, ProfileProcessMatcher.ResolveForWindow([a, b], b, "game-b", pinned: false));
        Assert.Null(ProfileProcessMatcher.ResolveForWindow([a, b], b, "unknown", pinned: false));
    }

    [Fact]
    public void ReportSeparatesPresentationStagesAndTailLatency()
    {
        var monitor = new LatencyMonitor(100);
        foreach (var stage in new[] { LatencyStage.FirstPartial, LatencyStage.OverlayQueue, LatencyStage.OverlayFrame, LatencyStage.OverlayClear })
        {
            for (var i = 1; i <= 100; i++) monitor.Record(stage, i);
            var result = monitor.Summarize(stage)!;
            Assert.Equal(100, result.Count);
            Assert.InRange(result.P95Ms, 95, 96);
        }
        Assert.Contains("p95", monitor.Report("mock"));
    }
}
