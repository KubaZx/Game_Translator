using GameTranslatorOverlay.Core.Ocr;
using GameTranslatorOverlay.Core.Text;
using GameTranslatorOverlay.Core.Vision;

namespace GameTranslatorOverlay.Core.Tests;

public sealed class OverlayRowsTests
{
    private static readonly RectPx Frame = new(0, 0, 1600, 900);

    private static TextBlock Label(string value, int gap = 14, string suffix = "")
    {
        var words = new List<OcrWord>
        {
            new("Last", new RectPx(120, 330, 80, 31)),
            new("Played:", new RectPx(212, 330, 141, 38)),
            new(value, new RectPx(353 + gap, 330, 178, 32)),
        };
        if (suffix.Length > 0) words.Add(new OcrWord(suffix, new RectPx(words[^1].Box.Right + gap, 330, 45, 28)));
        var box = words.Aggregate(default(RectPx), static (r, w) => r.Union(w.Box));
        var text = string.Join(" ", words.Select(static w => w.Text));
        return new TextBlock(text, box, [new OcrLine(text, box, words)]);
    }

    [Theory]
    [InlineData("17.10.2026")]
    [InlineData("20.032026")]
    [InlineData("15:27")]
    [InlineData("1/10")]
    [InlineData("+24%")]
    public void Separate_value_keeps_original_pixels_and_one_cache_key(string value)
    {
        var original = Label(value);
        var label = Assert.Single(TextBlockSplitter.SplitLabels([original], _ => -1, preserveValues: true));
        Assert.Equal("Last Played:", label.Text);
        Assert.Equal(367, label.ValueStartX);
        Assert.Equal(353, label.Box.Right);
        Assert.Equal(2, label.Lines.Single().Words.Count);
        Assert.Equal(label.Box, GlyphCoverBuilder.CoverWindowBox(label));
        var slot = OverlayRows.Resolve(new OverlayCell(label.Box, true), [], Frame, []);
        Assert.True(slot.AlignRight);
        Assert.True(slot.Bounds.Right < label.ValueStartX);
        var next = new OverlayCell(new RectPx(580, 330, 98, 36));
        var neighbor = OverlayRows.Resolve(next, [new OverlayCell(label.Box, true), next], Frame, []);
        Assert.Equal(next.Box.X, neighbor.Bounds.X);
        Assert.Same(original, Assert.Single(TextBlockSplitter.SplitLabels([original], _ => -1)));
    }

    [Fact]
    public void Ambiguous_value_stays_in_context()
    {
        foreach (var b in new[] { Label("320", 1), Label("320", suffix: "keys"), Label("6th"), Label("..."),
            Label("320") with { Text = "Last Played: 320 gold" } })
            Assert.Same(b, Assert.Single(TextBlockSplitter.SplitLabels([b], _ => -1, preserveValues: true)));
    }

    [Fact]
    public void Menu_columns_share_space_and_stop_before_icon()
    {
        var chapter = new OverlayCell(new RectPx(80, 180, 640, 48));
        var date = new OverlayCell(new RectPx(870, 180, 420, 42));
        var date2 = new OverlayCell(new RectPx(903, 282, 388, 46));
        var icon = new RectPx(1315, 145, 92, 92);
        OverlayCell[] cells = [date, date2, chapter];
        var first = OverlayRows.Resolve(chapter, cells, Frame, [icon]);
        var last = OverlayRows.Resolve(date, cells, Frame, [icon]);
        Assert.True(last.AlignRight);
        Assert.False(first.AlignRight);
        Assert.True(first.Bounds.Right <= last.Bounds.X);
        Assert.True(last.Bounds.Right < icon.X);
        Assert.Equal(last, OverlayRows.Resolve(date, cells.Reverse().ToArray(), Frame, [icon]));
    }

    [Fact]
    public void Negative_desktop_coordinates_and_protected_area()
    {
        var frame = new RectPx(-2600, 100, 1600, 900);
        var button = new OverlayCell(new RectPx(-1230, 155, 138, 30));
        RectPx[] protectedRects = [new(-1300, 140, 50, 90), new(-1210, 202, 180, 60)];
        var slot = OverlayRows.Resolve(button, [button], frame, protectedRects);
        Assert.Equal(-1000, slot.Bounds.Right);
        Assert.Equal(slot.Bounds, slot.Bounds.Intersect(frame));
        Assert.Equal(button.Box, slot.Bounds.Intersect(button.Box));
        Assert.DoesNotContain(protectedRects, area => area.IntersectsWith(slot.Bounds));
        Assert.True(OverlayRows.Resolve(button, [button], frame, [button.Box]).Bounds.IsEmpty);
    }

    [Fact]
    public void End_of_panel_is_respected_even_on_one_side()
    {
        var cell = new OverlayCell(new RectPx(200, 200, 300, 30));
        var cover = new GlyphCover
        {
            PatchPbgra = [], PatchPixelWidth = 0, PatchPixelHeight = 0,
            PatchX = 0, PatchY = 0, PatchWidth = 0, PatchHeight = 0,
            Lines = [new GlyphCoverLine(0, 280, 0, 28, "Menu item")],
            ContainerRightPx = 15,
        };
        var slot = OverlayRows.Resolve(cell, [cell], Frame, [], cover);
        Assert.InRange(slot.Bounds.Right, 500, 515);
        Assert.Equal(0, slot.Bounds.X);
        var below = new OverlayCell(new RectPx(210, 250, 220, 30));
        OverlayCell[] rows = [cell, below];
        var top = OverlayRows.Resolve(cell, rows, Frame, [], cover);
        var bottom = OverlayRows.Resolve(below, rows, Frame, [], cover);
        Assert.Equal(240, top.Bounds.Bottom);
        Assert.Equal(top.Bounds.Bottom, bottom.Bounds.Y);
        Assert.Equal(Frame.Bottom, OverlayRows.Resolve(cell, rows, Frame, []).Bounds.Bottom);
    }
}
