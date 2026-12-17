using System.Diagnostics;
using GameTranslatorOverlay.Core.Ocr;

namespace GameTranslatorOverlay.Core.Vision;

public enum TextAlignHint
{
    Unknown,
    Left,
    Center,
    Right,
}

public sealed record GlyphCoverLine(double InkLeft, double InkRight, double InkTop, double Baseline, string Text, double Density = 0);

public sealed record GlyphIcon(byte[] Pbgra, int PixelWidth, int PixelHeight, double X, double Y, double Width, double Height, int Line);

public sealed record GlyphCover
{
    public required byte[] PatchPbgra { get; init; }
    public bool HasPatch => PatchPbgra.Length > 0;
    public required int PatchPixelWidth { get; init; }
    public required int PatchPixelHeight { get; init; }
    public required double PatchX { get; init; }
    public required double PatchY { get; init; }
    public required double PatchWidth { get; init; }
    public required double PatchHeight { get; init; }
    public bool Soft { get; init; }
    public int TextRgb { get; init; } = -1;
    public int OutlineRgb { get; init; } = -1;
    public double OutlinePx { get; init; }
    public double ShadowDx { get; init; }
    public double ShadowDy { get; init; }
    public IReadOnlyList<GlyphCoverLine> Lines { get; init; } = [];
    public double StrokePx { get; init; }
    public TextAlignHint Align { get; init; }
    public double MaskFraction { get; init; }
    public float[] Signature { get; init; } = [];
    public double BuildMs { get; init; }
    public double IconSkipPx { get; init; }
    public string IconToken { get; init; } = string.Empty;
    public double TailSkipPx { get; init; }
    public string TailToken { get; init; } = string.Empty;
    public RectPx Anchor { get; init; }
    public (double X, double Y, double Width, double Height)? AnchorExact { get; init; }
    public GlyphTrack? Track { get; init; }
    public double ContainerLeftPx { get; init; } = double.PositiveInfinity;
    public double ContainerRightPx { get; init; } = double.PositiveInfinity;
    public IReadOnlyList<GlyphIcon> Icons { get; init; } = [];

    public GlyphCover AnchorTo(RectPx box) =>
        Relocate(Anchor.X - box.X, Anchor.Y - box.Y) with { Anchor = box };

    public double Ascent => Lines.Count == 0 ? 0 : Lines.Max(static l => l.Baseline - l.InkTop);

    public double LinePitch
    {
        get
        {
            if (Lines.Count < 2) return 0;
            var gaps = new List<double>(Lines.Count - 1);
            for (var i = 1; i < Lines.Count; i++) gaps.Add(Lines[i].Baseline - Lines[i - 1].Baseline);
            gaps.Sort();
            return gaps[gaps.Count / 2];
        }
    }

    public GlyphCover Relocate(double dx, double dy)
    {
        if (dx == 0 && dy == 0) return this;
        return this with
        {
            PatchX = PatchX + dx,
            PatchY = PatchY + dy,
            Lines = Lines.Select(l => l with
            {
                InkLeft = l.InkLeft + dx,
                InkRight = l.InkRight + dx,
                InkTop = l.InkTop + dy,
                Baseline = l.Baseline + dy,
            }).ToList(),
            Icons = Icons.Count == 0 ? Icons : Icons.Select(i => i with { X = i.X + dx, Y = i.Y + dy }).ToList(),
        };
    }

    public GlyphCover Rescaled(double scale)
    {
        if (scale == 1 || Track is not { } track) return this;
        var pivotX = track.CenterX;
        var pivotY = track.CenterY;
        var exact = AnchorExact is { } e && Rounded(e) == Anchor ? e : (Anchor.X, Anchor.Y, Anchor.Width, Anchor.Height);
        var scaledExact = (X: pivotX + (exact.X - pivotX) * scale, Y: pivotY + (exact.Y - pivotY) * scale,
            Width: exact.Width * scale, Height: exact.Height * scale);
        var anchor = Rounded(scaledExact);
        var restX = pivotX + (Anchor.X - pivotX) * scale - anchor.X;
        var restY = pivotY + (Anchor.Y - pivotY) * scale - anchor.Y;
        return this with
        {
            PatchX = PatchX * scale + restX,
            PatchY = PatchY * scale + restY,
            PatchWidth = PatchWidth * scale,
            PatchHeight = PatchHeight * scale,
            OutlinePx = OutlinePx * scale,
            ShadowDx = ShadowDx * scale,
            ShadowDy = ShadowDy * scale,
            StrokePx = StrokePx * scale,
            IconSkipPx = IconSkipPx * scale,
            TailSkipPx = TailSkipPx * scale,
            ContainerLeftPx = ContainerLeftPx * scale,
            ContainerRightPx = ContainerRightPx * scale,
            Lines = Lines.Select(l => l with
            {
                InkLeft = l.InkLeft * scale + restX,
                InkRight = l.InkRight * scale + restX,
                InkTop = l.InkTop * scale + restY,
                Baseline = l.Baseline * scale + restY,
            }).ToList(),
            Icons = Icons.Count == 0 ? Icons : Icons.Select(i => i with
            {
                X = i.X * scale + restX,
                Y = i.Y * scale + restY,
                Width = i.Width * scale,
                Height = i.Height * scale,
            }).ToList(),
            Anchor = anchor,
            AnchorExact = scaledExact,
            Track = track.Rescaled(scale),
        };
    }

    private static RectPx Rounded((double X, double Y, double Width, double Height) box) =>
        new((int)Math.Round(box.X), (int)Math.Round(box.Y),
            Math.Max(1, (int)Math.Round(box.Width)), Math.Max(1, (int)Math.Round(box.Height)));

    public static double SignatureDifference(float[]? a, float[]? b)
    {
        if (a is null || b is null || a.Length == 0 || a.Length != b.Length) return double.PositiveInfinity;
        double sum = 0;
        for (var i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
        return sum / a.Length;
    }
}

public sealed record InkProfile(int Left, int Right, int Top, int Baseline, int Bottom, double Density, int Pixels)
{
    public int Ascent => Baseline - Top;

    public static InkProfile? Measure(ReadOnlySpan<bool> mask, int width, RectPx area)
    {
        if (area.IsEmpty || width <= 0) return null;
        var rows = new int[area.Height];
        var columns = new bool[area.Width];
        var pixels = 0;
        for (var y = 0; y < area.Height; y++)
        {
            var offset = (area.Y + y) * width + area.X;
            for (var x = 0; x < area.Width; x++)
            {
                if (!mask[offset + x]) continue;
                rows[y]++;
                columns[x] = true;
                pixels++;
            }
        }
        if (pixels == 0) return null;
        var rowMax = rows.Max();
        var bottom = Array.FindLastIndex(rows, static r => r > 0);
        var baseline = Array.FindLastIndex(rows, r => r >= rowMax * 0.3) + 1;
        var floor = Math.Max(1, rowMax * 0.02);
        var top = Math.Max(0, baseline - 1);
        while (top > 0 && rows[top - 1] >= floor) top--;
        var left = Array.IndexOf(columns, true);
        var right = Array.LastIndexOf(columns, true) + 1;
        var ascent = Math.Max(1, baseline - top);
        var density = (double)pixels / (Math.Max(1, right - left) * ascent);
        return new InkProfile(area.X + left, area.X + right, area.Y + top, area.Y + baseline, area.Y + bottom + 1, density, pixels);
    }
}

public static class GlyphCoverBuilder
{
    public const long MaxRegionPixels = 2_500_000;
    public const double StaticSignatureTolerance = 3.0;

    private const int SignatureColumns = 12;
    private const int SignatureRows = 4;

    public static GlyphCover? Build(
        OcrBitmap frame, RectPx box, IReadOnlyList<RectPx>? lineBoxes = null, IReadOnlyList<string>? lineTexts = null,
        double nativeScale = 1.0, bool soft = false, IReadOnlyList<OcrWord>? firstLineWords = null, GlyphTrackMap? map = null,
        IReadOnlyList<RectPx>? wordBoxes = null, bool patch = true, IReadOnlyList<RectPx>? iconBoxes = null) =>
        BuildCore(frame, box, lineBoxes, lineTexts, nativeScale, soft, firstLineWords, Stopwatch.StartNew(), allowScale: true,
            map ?? new GlyphTrackMap(0, 0, nativeScale), wordBoxes, patch, iconBoxes);

    private static GlyphCover? BuildScaled(
        OcrBitmap frame, RectPx box, IReadOnlyList<RectPx> lines, IReadOnlyList<string> lineTexts, double nativeScale, bool soft,
        IReadOnlyList<OcrWord>? firstLineWords, double lineHeight, int workScale, Stopwatch watch, GlyphTrackMap map,
        IReadOnlyList<RectPx>? wordBoxes, bool patch, IReadOnlyList<RectPx>? iconBoxes)
    {
        var frameRect = new RectPx(0, 0, frame.Width, frame.Height);
        var reach = Math.Clamp(Math.Round(lineHeight * 0.16), 3, 24) + Math.Clamp(Math.Round(lineHeight * 0.08), 2, 10);
        var workLine = lineHeight / workScale;
        var workReach = Math.Clamp(Math.Round(workLine * 0.16), 3, 24) + Math.Clamp(Math.Round(workLine * 0.08), 2, 10);
        var pad = (int)Math.Ceiling(Math.Max(reach / workScale, workReach) + 2) * workScale;
        var crop = box.Inflate(pad).Intersect(frameRect);
        var dx = box.X - crop.X;
        var dy = box.Y - crop.Y;
        dx -= dx % workScale;
        dy -= dy % workScale;
        crop = new RectPx(box.X - dx, box.Y - dy, crop.Right - (box.X - dx), crop.Bottom - (box.Y - dy));
        var width = crop.Width / workScale;
        var height = crop.Height / workScale;
        if (width < 4 || height < 4) return null;
        var pixels = new byte[width * height * 4];
        var area = workScale * workScale;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                int b = 0, g = 0, r = 0;
                for (var sy = 0; sy < workScale; sy++)
                {
                    var offset = (crop.Y + y * workScale + sy) * frame.Stride + (crop.X + x * workScale) * 4;
                    for (var sx = 0; sx < workScale; sx++)
                    {
                        b += frame.PixelsBgra32[offset + sx * 4];
                        g += frame.PixelsBgra32[offset + sx * 4 + 1];
                        r += frame.PixelsBgra32[offset + sx * 4 + 2];
                    }
                }
                var o = (y * width + x) * 4;
                pixels[o] = (byte)(b / area);
                pixels[o + 1] = (byte)(g / area);
                pixels[o + 2] = (byte)(r / area);
                pixels[o + 3] = 255;
            }
        }
        var small = new OcrBitmap(pixels, width, height, width * 4);
        RectPx Map(RectPx rect) => new(
            (rect.X - crop.X) / workScale, (rect.Y - crop.Y) / workScale,
            Math.Max(1, rect.Width / workScale), Math.Max(1, rect.Height / workScale));
        var words = firstLineWords?.Select(w => w with { Box = Map(w.Box) }).ToList();
        var smallMap = new GlyphTrackMap(map.OriginX + crop.X * map.Scale, map.OriginY + crop.Y * map.Scale, map.Scale * workScale);
        return BuildCore(small, Map(box), lines.Select(Map).ToList(), lineTexts, nativeScale * workScale, soft, words, watch, allowScale: false, smallMap,
            wordBoxes?.Select(Map).ToList(), patch, iconBoxes?.Select(Map).ToList());
    }

    private static GlyphCover? BuildCore(
        OcrBitmap frame, RectPx box, IReadOnlyList<RectPx>? lineBoxes, IReadOnlyList<string>? lineTexts,
        double nativeScale, bool soft, IReadOnlyList<OcrWord>? firstLineWords, Stopwatch watch, bool allowScale, GlyphTrackMap map,
        IReadOnlyList<RectPx>? wordBoxes = null, bool patch = true, IReadOnlyList<RectPx>? iconBoxes = null)
    {
        if (frame.PixelsBgra32 is null || frame.Width <= 0 || frame.Height <= 0) return null;
        var frameRect = new RectPx(0, 0, frame.Width, frame.Height);
        box = box.Intersect(frameRect);
        if (box.Width < 3 || box.Height < 3) return null;

        var paired = (lineBoxes is { Count: > 0 } ? lineBoxes : [box])
            .Select((l, i) => (Box: l.Intersect(frameRect), Text: lineTexts is not null && i < lineTexts.Count ? lineTexts[i] : string.Empty))
            .Where(static p => !p.Box.IsEmpty)
            .OrderBy(static p => p.Box.Y)
            .ToList();
        if (paired.Count == 0) paired.Add((box, lineTexts is { Count: > 0 } ? lineTexts[0] : string.Empty));
        var lines = paired.Select(static p => p.Box).ToList();
        lineTexts = paired.Select(static p => p.Text).ToList();
        var heights = lines.Select(static l => l.Height).OrderBy(static h => h).ToList();
        double lineHeight = heights[heights.Count / 2];
        var workScale = lineHeight >= 150 ? 3 : lineHeight >= 90 ? 2 : 1;
        if (allowScale && workScale > 1)
            return BuildScaled(frame, box, lines, lineTexts, nativeScale, soft, firstLineWords, lineHeight, workScale, watch, map, wordBoxes, patch, iconBoxes);

        var margin = (int)Math.Clamp(Math.Round(lineHeight * 0.16), 3, 24);
        var ringWidth = (int)Math.Clamp(Math.Round(lineHeight * 0.08), 2, 10);
        var region = box.Inflate(margin).Intersect(frameRect);
        var outer = region.Inflate(ringWidth).Intersect(frameRect);
        if ((long)outer.Width * outer.Height > MaxRegionPixels) return null;

        var iconSkip = 0;
        var iconToken = string.Empty;
        if (firstLineWords is { Count: >= 2 } && IsIconToken(firstLineWords[0].Text))
        {
            var first = firstLineWords[0].Box;
            var second = firstLineWords[1].Box;
            if (second.X - first.Right >= lineHeight * 0.45 && first.Right > box.X && second.X > box.X)
            {
                iconSkip = Math.Clamp(second.X - box.X - Math.Max(1, (int)Math.Round(lineHeight * 0.12)), 0, box.Width);
                iconToken = firstLineWords[0].Text.Trim();
            }
        }
        var tailSkip = 0;
        var tailToken = string.Empty;
        if (lines.Count == 1 && firstLineWords is { Count: >= 2 } && firstLineWords[^1].Text.Trim().Length is >= 1 and <= 2)
        {
            var last = firstLineWords[^1].Box;
            var before = firstLineWords[^2].Box;
            var others = firstLineWords.Take(firstLineWords.Count - 1).Select(static w => w.Box.Height).OrderBy(static h => h).ToList();
            double wordHeight = others[others.Count / 2];
            var gap = last.X - before.Right;
            var iconLike = gap >= wordHeight * 0.55 || (last.Height >= wordHeight * 1.1 && gap >= wordHeight * 0.3);
            if (iconLike && last.X < box.Right && last.X > box.X + iconSkip)
            {
                tailSkip = Math.Clamp(box.Right - last.X + Math.Max(1, (int)Math.Round(lineHeight * 0.12)), 0, box.Width - iconSkip - 1);
                tailToken = firstLineWords[^1].Text.Trim();
            }
        }

        var work = new Workspace(frame, outer);
        var regionLocal = new RectPx(region.X - outer.X, region.Y - outer.Y, region.Width, region.Height);
        var textLocal = new RectPx(box.X - outer.X + iconSkip, box.Y - outer.Y, box.Width - iconSkip - tailSkip, box.Height)
            .Inflate(Math.Max(1, margin / 2)).Intersect(regionLocal);

        var ds = Math.Max(1, (int)Math.Round(lineHeight / 24.0));
        var boxLocal = new RectPx(box.X - outer.X, box.Y - outer.Y, box.Width, box.Height).Intersect(regionLocal);
        var fill = DetectFill(work, regionLocal, textLocal, boxLocal, lineHeight, ds, out var bright, out var container);
        if (fill is null) return null;

        var halo = (int)Math.Clamp(Math.Round(lineHeight * 0.2), 2, 30);
        var nearText = Morphology.Dilate(fill, work.Width, work.Height, halo + ds);
        var smoothing = Math.Max(2, ds * 2);
        var excluded = nearText;
        if (container is not null)
        {
            excluded = new bool[work.Count];
            for (var i = 0; i < work.Count; i++) excluded[i] = nearText[i] || !container[i];
        }
        var background = work.SmoothExcluding(excluded, smoothing);
        if (background is null) return null;

        var contrast = new float[work.Count];
        var sign = bright ? 1f : -1f;
        for (var i = 0; i < work.Count; i++) contrast[i] = sign * (work.L[i] - Luma(background, i));

        var widened = Morphology.Dilate(fill, work.Width, work.Height, ds);
        var textContrast = Percentile(contrast, widened, 0.9);
        if (textContrast < 15) return null;

        var inText = RectMask(textLocal, work.Width, work.Height);
        var inRegion = RectMask(regionLocal, work.Width, work.Height);
        bool[]? iconZone = null;
        if (iconBoxes is { Count: > 0 })
        {
            iconZone = new bool[work.Count];
            var iconPad = Math.Max(1, (int)Math.Round(lineHeight * 0.06));
            foreach (var icon in iconBoxes)
            {
                var local = new RectPx(icon.X - outer.X - iconPad, icon.Y - outer.Y - iconPad, icon.Width + 2 * iconPad, icon.Height + 2 * iconPad)
                    .Intersect(new RectPx(0, 0, work.Width, work.Height));
                for (var y = local.Y; y < local.Bottom; y++)
                    for (var x = local.X; x < local.Right; x++)
                        iconZone[y * work.Width + x] = true;
            }
        }
        var refined = new bool[work.Count];
        var fillCount = 0;
        for (var i = 0; i < work.Count; i++)
        {
            if (!widened[i] || !inText[i] || (iconZone is not null && iconZone[i])) continue;
            if (contrast[i] > textContrast * 0.5f)
            {
                refined[i] = true;
                fillCount++;
            }
        }
        if (fillCount < 12) return null;

        bool[]? inWords = null;
        bool[]? wordZone = null;
        if (wordBoxes is { Count: > 0 })
        {
            inWords = new bool[work.Count];
            var padX = Math.Max(2, (int)Math.Round(lineHeight * 0.18));
            var padY = Math.Max(2, (int)Math.Round(lineHeight * 0.18));
            foreach (var word in wordBoxes)
            {
                var local = new RectPx(word.X - outer.X - padX, word.Y - outer.Y - padY, word.Width + 2 * padX, word.Height + 2 * padY)
                    .Intersect(regionLocal);
                for (var y = local.Y; y < local.Bottom; y++)
                    for (var x = local.X; x < local.Right; x++)
                        inWords[y * work.Width + x] = true;
            }
            var allowed = Morphology.Dilate(inWords, work.Width, work.Height, (int)Math.Ceiling(lineHeight * 0.45));
            wordZone = allowed;
            var connectThreshold = Math.Max(12f, textContrast * 0.15f);
            var reached = new bool[work.Count];
            var queue = new Queue<int>();
            for (var i = 0; i < work.Count; i++)
            {
                if (!refined[i] || !inWords[i]) continue;
                reached[i] = true;
                queue.Enqueue(i);
            }
            while (queue.Count > 0)
            {
                var i = queue.Dequeue();
                var x = i % work.Width;
                foreach (var j in new[] { x > 0 ? i - 1 : -1, x + 1 < work.Width ? i + 1 : -1, i - work.Width, i + work.Width })
                {
                    if (j < 0 || j >= work.Count || reached[j] || !allowed[j] || !inRegion[j] || (iconZone is not null && iconZone[j])) continue;
                    if (!refined[j] && ColorDistance(work, background, j) <= connectThreshold) continue;
                    reached[j] = true;
                    queue.Enqueue(j);
                }
            }
            for (var i = 0; i < work.Count; i++)
            {
                if (!refined[i] || reached[i]) continue;
                refined[i] = false;
                fillCount--;
            }
            if (fillCount < 12) return null;
            inWords = Morphology.Dilate(reached, work.Width, work.Height, 2);
        }

        var textRgb = MeanRgb(work, i => refined[i] && contrast[i] > textContrast * 0.75f)
            ?? MeanRgb(work, i => refined[i]) ?? -1;

        var backgroundNoise = NoiseLevel(work, i => !nearText[i]);
        var haloThreshold = (float)Math.Clamp(Math.Max(8, backgroundNoise * 4), 8, Math.Max(8, textContrast * 0.15));
        var foreground = new bool[work.Count];
        for (var i = 0; i < work.Count; i++)
            foreground[i] = inRegion[i] && (refined[i] || ColorDistance(work, background, i) > haloThreshold);
        var rule = DetectRules(foreground, work.Width, regionLocal, lineHeight, i => contrast[i] > textContrast * 0.5f);
        if (rule is not null)
        {
            for (var i = 0; i < work.Count; i++)
            {
                if (!rule[i] || !refined[i]) continue;
                refined[i] = false;
                fillCount--;
            }
            if (fillCount < 12) return null;
        }
        var haloZone = Morphology.Dilate(refined, work.Width, work.Height, halo);
        var haloMask = new bool[work.Count];
        var outline = new bool[work.Count];
        var outlineCount = 0;
        for (var i = 0; i < work.Count; i++)
        {
            if (!haloZone[i] || refined[i] || !inRegion[i] || (inWords is not null && !inWords[i])) continue;
            if (container is not null && !container[i]) continue;
            if (ColorDistance(work, background, i) <= haloThreshold) continue;
            haloMask[i] = true;
            if (contrast[i] < -haloThreshold * 0.5f)
            {
                outline[i] = true;
                outlineCount++;
            }
        }

        var perimeter = Morphology.Perimeter(refined, work.Width, work.Height);
        var outlineRgb = -1;
        double outlinePx = 0, shadowDx = 0, shadowDy = 0;
        if (perimeter > 0 && outlineCount >= perimeter * 0.3)
        {
            outlineRgb = MeanRgb(work, i => outline[i]) ?? -1;
            var extents = OutlineExtents(refined, outline, work.Width, work.Height, halo);
            var thickness = Math.Min(Math.Min(extents.Up, extents.Down), Math.Min(extents.Left, extents.Right));
            var surrounding = MeanRgb(work, i => haloZone[i] && !haloMask[i] && !refined[i]);
            var separation = outlineRgb >= 0 && surrounding is { } around
                ? Math.Abs(LumaOf(outlineRgb) - LumaOf(around)) : 0;
            var hasOutline = thickness >= 2 || (thickness >= 1 && separation >= 30);
            outlinePx = hasOutline ? thickness : 0;
            shadowDx = extents.Right - extents.Left;
            shadowDy = extents.Down - extents.Up;
            var minimumShadow = Math.Max(1.5, outlinePx * 0.35);
            if (Math.Abs(shadowDx) < minimumShadow) shadowDx = 0;
            if (Math.Abs(shadowDy) < minimumShadow) shadowDy = 0;
            if (!hasOutline && (shadowDx == 0 && shadowDy == 0 || separation < 12)) outlineRgb = -1;
            if (outlineRgb < 0)
            {
                outlinePx = 0;
                shadowDx = 0;
                shadowDy = 0;
            }
        }

        var growZone = haloZone;
        if (container is not null)
        {
            growZone = new bool[work.Count];
            for (var i = 0; i < work.Count; i++) growZone[i] = haloZone[i] && container[i];
        }
        if (outlineRgb >= 0)
            GrowEdge(work, haloMask, outline, (float)LumaOf(outlineRgb), bright ? 1f : -1f, 8f, growZone, refined, inRegion,
                wordZone, contrast, -haloThreshold * 0.25f);

        var mask = new bool[work.Count];
        for (var i = 0; i < work.Count; i++) mask[i] = refined[i] || haloMask[i];
        mask = Morphology.Dilate(mask, work.Width, work.Height, lineHeight >= 36 ? 2 : 1);
        if (rule is not null)
        {
            var ruleZone = Morphology.Dilate(rule, work.Width, work.Height, lineHeight >= 36 ? 3 : 2);
            var glyphCore = Morphology.Dilate(refined, work.Width, work.Height, 1);
            for (var i = 0; i < work.Count; i++)
                if (ruleZone[i] && (rule[i] || !glyphCore[i])) mask[i] = false;
        }
        if (iconBoxes is { Count: > 0 })
        {
            var pad = lineHeight >= 36 ? 3 : 2;
            foreach (var icon in iconBoxes)
            {
                var local = new RectPx(icon.X - outer.X - pad, icon.Y - outer.Y - pad, icon.Width + 2 * pad, icon.Height + 2 * pad)
                    .Intersect(regionLocal);
                for (var y = local.Y; y < local.Bottom; y++)
                    for (var x = local.X; x < local.Right; x++)
                        mask[y * work.Width + x] = true;
            }
        }
        var maskCount = 0;
        var regionCount = regionLocal.Width * regionLocal.Height;
        for (var i = 0; i < work.Count; i++)
        {
            if (!inRegion[i]) mask[i] = false;
            else if (iconSkip > 0 && i % work.Width < textLocal.X) mask[i] = false;
            else if (tailSkip > 0 && i % work.Width >= textLocal.Right) mask[i] = false;
            else if (mask[i]) maskCount++;
        }
        var maskFraction = regionCount == 0 ? 1 : (double)maskCount / regionCount;
        if (maskFraction > 0.85) soft = true;

        var bridgeGap = BridgeGap(lineHeight);
        var feather = Math.Max(2, margin / 2);
        var skipLeft = iconSkip > 0 ? textLocal.X - regionLocal.X : 0;
        var skipRight = tailSkip > 0 ? regionLocal.Right - textLocal.Right : 0;
        byte[] pixels = [];
        if (patch)
        {
            var filled = work.InpaintExcluding(mask);
            if (filled is null) return null;
            BridgeRows(filled, Array.ConvertAll(mask, static m => !m), work.Width, regionLocal, bridgeGap);
            pixels = BuildPatch(filled, mask, work.Width, regionLocal, soft, feather, skipLeft, skipRight);
        }
        var track = BuildTrack(work, refined, outlineRgb >= 0 && outlinePx >= 1 ? outline : null, outlinePx, contrast, inRegion, mask, regionLocal,
            soft, feather, skipLeft, skipRight, outer, map);

        var coverLines = MeasureLines(refined, work.Width, work.Height, lines, outer, margin, lineTexts);
        var stroke = MeasureStroke(refined, work.Width, coverLines.Count > 0 ? coverLines[0] : null);
        if (track is not null)
        {
            var glyphArea = refined.Count(static v => v);
            var glyphPerimeter = Morphology.Perimeter(refined, work.Width, work.Height);
            track = track with { Stroke = glyphPerimeter > 0 ? 2.0 * glyphArea / glyphPerimeter : 0, BridgeGap = bridgeGap };
        }
        var align = AlignmentOf(coverLines);

        var origin = (X: box.X - outer.X, Y: box.Y - outer.Y);
        var s = nativeScale;
        return new GlyphCover
        {
            PatchPbgra = pixels,
            PatchPixelWidth = regionLocal.Width,
            PatchPixelHeight = regionLocal.Height,
            PatchX = (regionLocal.X - origin.X) * s,
            PatchY = (regionLocal.Y - origin.Y) * s,
            PatchWidth = regionLocal.Width * s,
            PatchHeight = regionLocal.Height * s,
            Soft = soft,
            TextRgb = textRgb,
            OutlineRgb = outlineRgb,
            OutlinePx = outlinePx * s,
            ShadowDx = shadowDx * s,
            ShadowDy = shadowDy * s,
            Lines = coverLines.Select(l => new GlyphCoverLine(
                (l.InkLeft - origin.X) * s, (l.InkRight - origin.X) * s,
                (l.InkTop - origin.Y) * s, (l.Baseline - origin.Y) * s, l.Text, l.Density)).ToList(),
            StrokePx = stroke * s,
            Align = align,
            MaskFraction = maskFraction,
            Signature = Signature(frame, region),
            BuildMs = watch.Elapsed.TotalMilliseconds,
            IconSkipPx = iconSkip * s,
            IconToken = iconToken,
            TailSkipPx = tailSkip * s,
            TailToken = tailToken,
            Track = track,
        };
    }

    private static GlyphTrack? BuildTrack(
        Workspace work, bool[] glyph, bool[]? detectedOutline, double outlinePx, float[] contrast, bool[] inRegion, bool[] mask, RectPx regionLocal,
        bool soft, int feather, int skipLeft, int skipRight, RectPx outer, GlyphTrackMap map)
    {
        var width = work.Width;
        var height = work.Height;
        var outline = new bool[glyph.Length];
        if (detectedOutline is not null)
        {
            var near = Morphology.Dilate(glyph, width, height, (int)Math.Ceiling(outlinePx) + 1);
            for (var i = 0; i < outline.Length; i++) outline[i] = detectedOutline[i] && near[i] && !glyph[i];
        }
        var points = new List<int>();
        var strong = new List<int>();
        for (var y = 1; y < height - 1; y++)
        {
            for (var x = 1; x < width - 1; x++)
            {
                var i = y * width + x;
                if (!inRegion[i]) continue;
                var isGlyph = glyph[i];
                var isOutline = outline[i];
                if (!isGlyph && !isOutline) continue;
                var interior = true;
                foreach (var j in (ReadOnlySpan<int>)[i - 1, i + 1, i - width, i + width])
                {
                    if (isGlyph ? !glyph[j] : !(outline[j] || glyph[j]))
                    {
                        interior = false;
                        break;
                    }
                }
                if (interior) strong.Add(i);
                points.Add(i);
            }
        }
        var chosen = strong.Count >= Math.Max(24, points.Count * 0.3) ? strong : points;
        if (chosen.Count < 8) return null;
        var values = new float[chosen.Count];
        double contrastSum = 0;
        var glyphCount = 0;
        for (var k = 0; k < chosen.Count; k++)
        {
            values[k] = work.L[chosen[k]];
            if (glyph[chosen[k]])
            {
                contrastSum += Math.Abs(contrast[chosen[k]]);
                glyphCount++;
            }
        }
        var level = glyphCount > 0 ? (float)(contrastSum / glyphCount) : 30f;
        var glyphPoints = chosen.Where(i => glyph[i]).ToArray();
        var outlinePoints = chosen.Where(i => outline[i] && !glyph[i]).ToArray();
        int[] partners;
        var partnerIsOutline = outlinePoints.Length >= Math.Max(8, glyphPoints.Length * 0.3);
        if (partnerIsOutline)
        {
            partners = outlinePoints;
        }
        else
        {
            var around = Morphology.Dilate(mask, width, height, 2);
            var ring = new List<int>();
            for (var i = 0; i < around.Length; i++)
                if (around[i] && !mask[i] && inRegion[i]) ring.Add(i);
            partners = ring.ToArray();
        }
        float templateContrast = 0;
        if (glyphPoints.Length > 0 && partners.Length > 0)
            templateContrast = (float)(glyphPoints.Average(i => work.L[i]) - partners.Average(i => work.L[i]));
        return new GlyphTrack(
            map.OriginX + outer.X * map.Scale,
            map.OriginY + outer.Y * map.Scale,
            map.Scale,
            width,
            height,
            mask,
            regionLocal,
            soft,
            feather,
            skipLeft,
            skipRight,
            chosen.ToArray(),
            values,
            level,
            glyphPoints,
            partners,
            templateContrast,
            partnerIsOutline);
    }

    public static GlyphCover? Refill(GlyphCover cover, OcrBitmap region, int regionX, int regionY, int workDx = 0, int workDy = 0, bool? soft = null)
    {
        if (cover.Track is not { } track) return null;
        var width = track.Width;
        var height = track.Height;
        var count = width * height;
        var channels = new[] { new float[count], new float[count], new float[count] };
        var known = new bool[count];
        var any = false;
        var span = Math.Max(1, (int)Math.Round(track.Step));
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = y * width + x;
                if (track.Mask[i]) continue;
                var wx = (int)Math.Floor(track.OriginX + (x + workDx) * track.Step) - regionX;
                var wy = (int)Math.Floor(track.OriginY + (y + workDy + track.TiltAt(x)) * track.Step) - regionY;
                if (wx < 0 || wy < 0 || wx + span > region.Width || wy + span > region.Height) continue;
                int r = 0, g = 0, b = 0;
                for (var sy = 0; sy < span; sy++)
                {
                    var row = (wy + sy) * region.Stride + wx * 4;
                    for (var sx = 0; sx < span; sx++)
                    {
                        var p = row + sx * 4;
                        b += region.PixelsBgra32[p];
                        g += region.PixelsBgra32[p + 1];
                        r += region.PixelsBgra32[p + 2];
                    }
                }
                var area = span * span;
                channels[0][i] = (float)r / area;
                channels[1][i] = (float)g / area;
                channels[2][i] = (float)b / area;
                known[i] = true;
                any = true;
            }
        }
        if (!any) return null;
        var original = track.BridgeGap > 0 ? (bool[])known.Clone() : known;
        PushPull.Fill(channels, known, width, height);
        if (track.BridgeGap > 0) BridgeRows(channels, original, width, track.Region, track.BridgeGap);
        var useSoft = soft ?? track.Soft;
        var patch = BuildPatch(channels, track.Mask, width, track.Region, useSoft, track.Feather, track.SkipLeft, track.SkipRight);
        var moved = track.Shifted(workDx, workDy);
        var dx = (int)Math.Floor(moved.OriginX) - (int)Math.Floor(track.OriginX);
        var dy = (int)Math.Floor(moved.OriginY) - (int)Math.Floor(track.OriginY);
        return cover with
        {
            PatchPbgra = patch,
            Soft = useSoft,
            Track = moved,
            Anchor = dx == 0 && dy == 0 ? cover.Anchor : cover.Anchor.Offset(dx, dy),
            AnchorExact = cover.AnchorExact is { } exact ? (exact.X + dx, exact.Y + dy, exact.Width, exact.Height) : null,
        };
    }

    public static GlyphCover? Shift(GlyphCover cover, int workDx, int workDy)
    {
        if (cover.Track is not { } track) return null;
        var moved = track.Shifted(workDx, workDy);
        var dx = (int)Math.Floor(moved.OriginX) - (int)Math.Floor(track.OriginX);
        var dy = (int)Math.Floor(moved.OriginY) - (int)Math.Floor(track.OriginY);
        return cover with
        {
            PatchPbgra = [],
            Track = moved,
            Anchor = dx == 0 && dy == 0 ? cover.Anchor : cover.Anchor.Offset(dx, dy),
            AnchorExact = cover.AnchorExact is { } exact ? (exact.X + dx, exact.Y + dy, exact.Width, exact.Height) : null,
        };
    }

    public static void WarmUp()
    {
        const int width = 320;
        const int height = 200;
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 40;
            pixels[i + 1] = 30;
            pixels[i + 2] = 30;
            pixels[i + 3] = 255;
        }
        for (var y = 40; y < 140; y++)
        {
            for (var x = 40; x < 280; x++)
            {
                if ((x / 12) % 3 != 0 && y > 50 && y < 130) continue;
                var o = (y * width + x) * 4;
                pixels[o] = pixels[o + 1] = pixels[o + 2] = 230;
            }
        }
        var frame = new OcrBitmap(pixels, width, height, width * 4);
        Build(frame, new RectPx(36, 36, 248, 108), [new RectPx(36, 36, 248, 108)], ["warm up"]);
        Build(frame, new RectPx(36, 36, 248, 40), [new RectPx(36, 36, 248, 40)], ["warm"]);
    }

    public static RectPx ToSampleBox(RectPx windowBox, RectPx ocrRegion, double scaleBack) => new(
        (int)((windowBox.X - ocrRegion.X) / scaleBack),
        (int)((windowBox.Y - ocrRegion.Y) / scaleBack),
        Math.Max(1, (int)(windowBox.Width / scaleBack)),
        Math.Max(1, (int)(windowBox.Height / scaleBack)));

    public static GlyphCover? BuildForBlock(
        OcrBitmap frame, GameTranslatorOverlay.Core.Text.TextBlock block, RectPx ocrRegion, double scaleBack, bool soft = false, bool patch = true)
    {
        var rows = Rows(block.Lines);
        var lines = rows.Select(r => ToSampleBox(r.Box, ocrRegion, scaleBack)).ToList();
        var texts = (rows.Count > 0 ? rows.Select(static r => r.Text).ToList() : [block.Text])
            .Select(static t => InlineIcons.Replace(t, string.Empty)).ToList();
        var words = rows.Count > 0
            ? rows[0].Words.Select(w => w with { Box = ToSampleBox(w.Box, ocrRegion, scaleBack) }).ToList()
            : null;
        var wordBoxes = block.Lines
            .SelectMany(static l => l.Words.Where(w => !IsIconLabel(w, l.Words) && !InlineIcons.IsMarker(w.Text))
                .Select(w => new RectPx(w.Box.X, Math.Min(l.Box.Y, w.Box.Y), w.Box.Width,
                    Math.Max(l.Box.Bottom, w.Box.Bottom) - Math.Min(l.Box.Y, w.Box.Y))))
            .Select(w => ToSampleBox(w, ocrRegion, scaleBack))
            .ToList();
        var sampleBox = ToSampleBox(block.Box, ocrRegion, scaleBack);
        var coverBox = CoverWindowBox(block);
        var iconWords = rows
            .SelectMany(static (r, line) => r.Words.Where(static w => InlineIcons.IsMarker(w.Text)).Select(w => (Word: w, Line: line)))
            .ToList();
        var iconBoxes = iconWords.Select(i => ToSampleBox(i.Word.Box, ocrRegion, scaleBack)).ToList();
        var built = Build(frame, ToSampleBox(coverBox, ocrRegion, scaleBack), lines, texts, scaleBack, soft, words,
            new GlyphTrackMap(ocrRegion.X, ocrRegion.Y, scaleBack), wordBoxes.Count > 0 ? wordBoxes : null, patch,
            iconBoxes.Count > 0 ? iconBoxes : null);
        if (built is null) return null;
        built = built.Relocate(coverBox.X - block.Box.X, coverBox.Y - block.Box.Y);
        var (left, right) = ContainerExtent(frame, sampleBox);
        // Po przycięciu etykiety zachowaj połowę przerwy przed cyframi nawet po
        // zmianie skali. Do pikseli daty/licznika nie może dotrzeć ani napis, ani łatka.
        if (block.ValueStartX is { } valueX)
            right = Math.Min(right, Math.Max(0, valueX - block.Box.Right) * 0.5 / scaleBack);
        var icons = new List<GlyphIcon>(iconWords.Count);
        for (var i = 0; i < iconWords.Count; i++)
        {
            if (CropIcon(frame, iconBoxes[i]) is not { } pixels) continue;
            var window = iconWords[i].Word.Box;
            icons.Add(new GlyphIcon(pixels, iconBoxes[i].Width, iconBoxes[i].Height,
                window.X - block.Box.X, window.Y - block.Box.Y, window.Width, window.Height, iconWords[i].Line));
        }
        return built with { ContainerLeftPx = left * scaleBack, ContainerRightPx = right * scaleBack, Icons = icons };
    }

    public static RectPx CoverWindowBox(GameTranslatorOverlay.Core.Text.TextBlock block) =>
        block.Lines.SelectMany(static l => l.Words).Where(static w => InlineIcons.IsMarker(w.Text))
            .Aggregate(block.Box, static (acc, w) => acc.Union(w.Box));

    private static byte[]? CropIcon(OcrBitmap frame, RectPx box)
    {
        var area = box.Intersect(new RectPx(0, 0, frame.Width, frame.Height));
        if (area.Width < 2 || area.Height < 2 || area.Width != box.Width || area.Height != box.Height) return null;
        var pixels = new byte[area.Width * area.Height * 4];
        for (var y = 0; y < area.Height; y++)
        {
            Buffer.BlockCopy(frame.PixelsBgra32, (area.Y + y) * frame.Stride + area.X * 4, pixels, y * area.Width * 4, area.Width * 4);
            for (var x = 0; x < area.Width; x++) pixels[(y * area.Width + x) * 4 + 3] = 255;
        }
        if (RingColor(frame, area) is not { } ring) return pixels;
        const int clear = 14;
        const int solid = 42;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var distance = Math.Max(Math.Abs(pixels[i] - ring.B), Math.Max(Math.Abs(pixels[i + 1] - ring.G), Math.Abs(pixels[i + 2] - ring.R)));
            if (distance >= solid) continue;
            var alpha = distance <= clear ? 0 : (distance - clear) * 255 / (solid - clear);
            pixels[i] = (byte)(pixels[i] * alpha / 255);
            pixels[i + 1] = (byte)(pixels[i + 1] * alpha / 255);
            pixels[i + 2] = (byte)(pixels[i + 2] * alpha / 255);
            pixels[i + 3] = (byte)alpha;
        }
        return pixels;
    }

    private static (int B, int G, int R)? RingColor(OcrBitmap frame, RectPx box)
    {
        var ring = box.Inflate(3).Intersect(new RectPx(0, 0, frame.Width, frame.Height));
        var inner = box.Inflate(1);
        var blue = new List<int>();
        var green = new List<int>();
        var red = new List<int>();
        for (var y = ring.Y; y < ring.Bottom; y++)
        {
            for (var x = ring.X; x < ring.Right; x++)
            {
                if (x >= inner.X && x < inner.Right && y >= inner.Y && y < inner.Bottom) continue;
                var o = y * frame.Stride + x * 4;
                blue.Add(frame.PixelsBgra32[o]);
                green.Add(frame.PixelsBgra32[o + 1]);
                red.Add(frame.PixelsBgra32[o + 2]);
            }
        }
        if (blue.Count < 16) return null;
        blue.Sort();
        green.Sort();
        red.Sort();
        var spread = Math.Max(blue[blue.Count * 9 / 10] - blue[blue.Count / 10],
            Math.Max(green[green.Count * 9 / 10] - green[green.Count / 10], red[red.Count * 9 / 10] - red[red.Count / 10]));
        if (spread > 36) return null;
        return (blue[blue.Count / 2], green[green.Count / 2], red[red.Count / 2]);
    }

    public static (double Left, double Right) ContainerExtent(OcrBitmap frame, RectPx box)
    {
        if (box.Height < 4 || box.Width < 4) return (double.PositiveInfinity, double.PositiveInfinity);
        var rows = new int[5];
        for (var k = 0; k < rows.Length; k++)
            rows[k] = Math.Clamp(box.Y + (int)Math.Round(box.Height * (0.15 + 0.175 * k)), 0, frame.Height - 1);
        var margin = Math.Max(4, (int)Math.Round(box.Height * 0.25));
        var reach = Math.Max(box.Height * 2.0, box.Width * 1.5);
        return (Scan(box.X - margin, -1), Scan(box.Right + margin, 1));

        double Scan(int start, int direction)
        {
            const int step = 2;
            const int probe = 6;
            if (start < 0 || start >= frame.Width) return double.PositiveInfinity;
            var reference = new double[rows.Length * 3];
            var count = 0;
            for (var s = 0; s < probe; s++)
            {
                var x = start + direction * s * step;
                if (x < 0 || x >= frame.Width) return double.PositiveInfinity;
                for (var r = 0; r < rows.Length; r++)
                {
                    var o = rows[r] * frame.Stride + x * 4;
                    reference[r * 3] += frame.PixelsBgra32[o];
                    reference[r * 3 + 1] += frame.PixelsBgra32[o + 1];
                    reference[r * 3 + 2] += frame.PixelsBgra32[o + 2];
                }
                count++;
            }
            for (var i = 0; i < reference.Length; i++) reference[i] /= count;
            double Deviation(int x)
            {
                double sum = 0;
                for (var r = 0; r < rows.Length; r++)
                {
                    var o = rows[r] * frame.Stride + x * 4;
                    sum += Math.Abs(frame.PixelsBgra32[o] - reference[r * 3]) + Math.Abs(frame.PixelsBgra32[o + 1] - reference[r * 3 + 1])
                        + Math.Abs(frame.PixelsBgra32[o + 2] - reference[r * 3 + 2]);
                }
                return sum / (rows.Length * 3);
            }
            double near = 0;
            for (var s = 0; s < probe; s++) near += Deviation(start + direction * s * step);
            if (near / probe > 14) return double.PositiveInfinity;
            var run = 0;
            for (var distance = probe * step; distance <= reach; distance += step)
            {
                var x = start + direction * distance;
                if (x < 0 || x >= frame.Width) return double.PositiveInfinity;
                if (Deviation(x) > 40)
                {
                    if (++run >= 3) return margin + distance - (run - 1) * step;
                }
                else run = 0;
            }
            return double.PositiveInfinity;
        }
    }

    internal static List<(RectPx Box, string Text, List<OcrWord> Words)> Rows(IReadOnlyList<OcrLine> lines)
    {
        var rows = new List<(RectPx Box, List<OcrLine> Lines)>();
        foreach (var line in lines.OrderBy(static l => l.Box.Y).ThenBy(static l => l.Box.X))
        {
            var index = rows.FindIndex(r =>
            {
                var overlap = Math.Min(r.Box.Bottom, line.Box.Bottom) - Math.Max(r.Box.Y, line.Box.Y);
                return overlap >= Math.Max(1, Math.Min(r.Box.Height, line.Box.Height)) * 0.5;
            });
            if (index < 0) rows.Add((line.Box, [line]));
            else
            {
                rows[index].Lines.Add(line);
                rows[index] = (rows[index].Box.Union(line.Box), rows[index].Lines);
            }
        }
        return rows
            .OrderBy(static r => r.Box.Y)
            .Select(static r =>
            {
                var ordered = r.Lines.OrderBy(static l => l.Box.X).ToList();
                return (r.Box, string.Join(' ', ordered.Select(static l => l.Text)), ordered.SelectMany(static l => l.Words).ToList());
            })
            .ToList();
    }

    public static float[] Signature(OcrBitmap frame, RectPx region)
    {
        region = region.Intersect(new RectPx(0, 0, frame.Width, frame.Height));
        var result = new float[SignatureColumns * SignatureRows];
        if (region.IsEmpty) return result;
        var counts = new int[result.Length];
        var step = Math.Max(1, Math.Min(region.Width, region.Height) / 24);
        for (var y = region.Y; y < region.Bottom; y += step)
        {
            var row = Math.Min(SignatureRows - 1, (y - region.Y) * SignatureRows / region.Height);
            var offset = y * frame.Stride;
            for (var x = region.X; x < region.Right; x += step)
            {
                var col = Math.Min(SignatureColumns - 1, (x - region.X) * SignatureColumns / region.Width);
                var p = offset + x * 4;
                var cell = row * SignatureColumns + col;
                result[cell] += 0.114f * frame.PixelsBgra32[p] + 0.587f * frame.PixelsBgra32[p + 1] + 0.299f * frame.PixelsBgra32[p + 2];
                counts[cell]++;
            }
        }
        for (var i = 0; i < result.Length; i++) result[i] = counts[i] > 0 ? result[i] / counts[i] : 0;
        return result;
    }

    public static RectPx SignatureRegion(RectPx box, IReadOnlyList<RectPx>? lineBoxes, RectPx frameRect)
    {
        var heights = (lineBoxes is { Count: > 0 } ? lineBoxes.Select(static l => l.Height) : [box.Height]).OrderBy(static h => h).ToList();
        var margin = (int)Math.Clamp(Math.Round(heights[heights.Count / 2] * 0.16), 3, 24);
        return box.Intersect(frameRect).Inflate(margin).Intersect(frameRect);
    }

    private static readonly HashSet<string> KeyTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "tab", "esc", "lb", "rb", "lt", "rt", "l1", "r1", "l2", "r2", "f1", "f2", "f3", "f4",
    };

    private static readonly HashSet<string> InlineIconWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "tab", "shift", "ctrl", "alt", "esc", "lmb", "rmb",
    };

    internal static bool IsInlineIconWord(string token) => InlineIconWords.Contains(token.Trim());

    internal static bool IsIconLabel(OcrWord word, IReadOnlyList<OcrWord> line)
    {
        if (!IsInlineIconWord(word.Text)) return false;
        var others = line.Where(o => !ReferenceEquals(o, word) && !InlineIcons.IsMarker(o.Text))
            .Select(static o => o.Box.Height).OrderBy(static h => h).ToList();
        return others.Count == 0 || word.Box.Height < others[others.Count / 2] * 0.7;
    }

    internal static bool IsIconToken(string token)
    {
        var t = token.Trim();
        if (t.Length == 1) return char.IsLetterOrDigit(t[0]);
        return KeyTokens.Contains(t);
    }

    private static bool[]? DetectFill(
        Workspace work, RectPx regionLocal, RectPx textLocal, RectPx boxLocal, double lineHeight, int ds, out bool bright, out bool[]? container)
    {
        bright = true;
        container = null;
        var ringOnly = RectMask(regionLocal, work.Width, work.Height);
        var anyRing = Array.IndexOf(ringOnly, false) >= 0;
        if (!anyRing) return null;
        var ringBackground = work.SmoothExcluding(ringOnly, Math.Max(2, ds * 2));
        if (ringBackground is null) return null;
        var noise = NoiseLevel(work, i => !ringOnly[i]);
        var threshold = Math.Max(16f, noise * 4f);

        var deviation = Deviation(work, ringBackground, textLocal, threshold, out var polarity, out _);
        if (ContainerMask(work, regionLocal, boxLocal, threshold * 0.75f) is { } inside)
        {
            var outside = RectMask(boxLocal, work.Width, work.Height);
            for (var i = 0; i < work.Count; i++) outside[i] = outside[i] || !inside[i];
            if (work.SmoothExcluding(outside, Math.Max(2, ds * 2)) is { } containerBackground)
            {
                var containerDeviation = Deviation(work, containerBackground, textLocal, threshold, out var containerPolarity, out var containerBalance);
                if (containerPolarity is { } chosen && chosen != polarity && containerBalance <= 0.1)
                {
                    deviation = containerDeviation;
                    polarity = chosen;
                    container = inside;
                }
            }
        }
        if (polarity is not { } isBright) return null;
        bright = isBright;

        var wd = (work.Width + ds - 1) / ds;
        var hd = (work.Height + ds - 1) / ds;
        var small = new float[wd * hd];
        var counts = new int[wd * hd];
        for (var y = 0; y < work.Height; y++)
        {
            var row = y / ds * wd;
            for (var x = 0; x < work.Width; x++)
            {
                small[row + x / ds] += work.L[y * work.Width + x];
                counts[row + x / ds]++;
            }
        }
        for (var i = 0; i < small.Length; i++) small[i] /= Math.Max(1, counts[i]);

        var k = Math.Max(3, (int)Math.Round(lineHeight * 0.45 / ds)) | 1;
        float[] hat;
        if (bright)
        {
            var opened = Morphology.MaxFilter(Morphology.MinFilter(small, wd, hd, k), wd, hd, k);
            hat = new float[small.Length];
            for (var i = 0; i < small.Length; i++) hat[i] = small[i] - opened[i];
        }
        else
        {
            var closed = Morphology.MinFilter(Morphology.MaxFilter(small, wd, hd, k), wd, hd, k);
            hat = new float[small.Length];
            for (var i = 0; i < small.Length; i++) hat[i] = closed[i] - small[i];
        }

        var sign = bright ? 1f : -1f;
        var histogram = new int[512];
        var total = 0;
        for (var y = textLocal.Y; y < textLocal.Bottom; y++)
        {
            for (var x = textLocal.X; x < textLocal.Right; x++)
            {
                var i = y * work.Width + x;
                if (sign * deviation[i] <= threshold) continue;
                histogram[Math.Clamp((int)(hat[Math.Min(hd - 1, y / ds) * wd + Math.Min(wd - 1, x / ds)] * 2), 0, 511)]++;
                total++;
            }
        }
        if (total < 12) return null;
        var rank = (int)Math.Floor(total * 0.97);
        var seen = 0;
        var top = 255.5f;
        for (var v = 0; v < histogram.Length; v++)
        {
            seen += histogram[v];
            if (seen > rank)
            {
                top = v / 2f;
                break;
            }
        }
        if (top < 18) return null;
        var hatThreshold = Math.Max(12f, top * 0.35f);

        var mask = new bool[work.Count];
        var any = 0;
        for (var y = textLocal.Y; y < textLocal.Bottom; y++)
        {
            for (var x = textLocal.X; x < textLocal.Right; x++)
            {
                var i = y * work.Width + x;
                if (sign * deviation[i] <= threshold) continue;
                if (hat[Math.Min(hd - 1, y / ds) * wd + Math.Min(wd - 1, x / ds)] <= hatThreshold) continue;
                mask[i] = true;
                any++;
            }
        }
        if (container is not null) any -= DropEdgeParts(mask, work.Width, textLocal, boxLocal, any);
        return any >= 12 ? mask : null;
    }

    private static int DropEdgeParts(bool[] mask, int width, RectPx area, RectPx box, int total)
    {
        var seen = new bool[mask.Length];
        var edge = new List<int>();
        var queue = new Queue<int>();
        for (var y = area.Y; y < area.Bottom; y++)
        {
            for (var x = area.X; x < area.Right; x++)
            {
                var start = y * width + x;
                if (!mask[start] || seen[start]) continue;
                var part = new List<int>();
                var touches = false;
                var outside = 0;
                seen[start] = true;
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    var i = queue.Dequeue();
                    part.Add(i);
                    var px = i % width;
                    var py = i / width;
                    touches |= px == area.X || px == area.Right - 1 || py == area.Y || py == area.Bottom - 1;
                    if (px < box.X || px >= box.Right || py < box.Y || py >= box.Bottom) outside++;
                    foreach (var j in (ReadOnlySpan<int>)[px > area.X ? i - 1 : -1, px + 1 < area.Right ? i + 1 : -1,
                        py > area.Y ? i - width : -1, py + 1 < area.Bottom ? i + width : -1])
                    {
                        if (j < 0 || !mask[j] || seen[j]) continue;
                        seen[j] = true;
                        queue.Enqueue(j);
                    }
                }
                if (touches && outside * 2 >= part.Count) edge.AddRange(part);
            }
        }
        if (edge.Count * 2 > total) return 0;
        foreach (var i in edge) mask[i] = false;
        return edge.Count;
    }

    private static float[] Deviation(Workspace work, float[][] background, RectPx textLocal, float threshold, out bool? bright, out double balance)
    {
        var deviation = new float[work.Count];
        var brightSet = new bool[work.Count];
        var darkSet = new bool[work.Count];
        double brightEnergy = 0, darkEnergy = 0;
        for (var y = textLocal.Y; y < textLocal.Bottom; y++)
        {
            for (var x = textLocal.X; x < textLocal.Right; x++)
            {
                var i = y * work.Width + x;
                var d = work.L[i] - Luma(background, i);
                deviation[i] = d;
                if (d > threshold)
                {
                    brightSet[i] = true;
                    brightEnergy += d - threshold;
                }
                else if (d < -threshold)
                {
                    darkSet[i] = true;
                    darkEnergy += -d - threshold;
                }
            }
        }
        bright = null;
        balance = 1;
        if (brightEnergy <= 0 && darkEnergy <= 0) return deviation;
        balance = Math.Min(brightEnergy, darkEnergy) / Math.Max(brightEnergy, darkEnergy);
        if (balance < 0.35)
        {
            bright = brightEnergy >= darkEnergy;
        }
        else
        {
            var brightEnclosed = Enclosure(brightSet, darkSet, work.Width, work.Height);
            var darkEnclosed = Enclosure(darkSet, brightSet, work.Width, work.Height);
            bright = Math.Abs(brightEnclosed - darkEnclosed) > 0.1 ? brightEnclosed > darkEnclosed : brightEnergy >= darkEnergy;
        }
        return deviation;
    }

    private static bool[]? ContainerMask(Workspace work, RectPx regionLocal, RectPx boxLocal, float tolerance)
    {
        var histogram = new int[256];
        var band = 0;
        for (var y = regionLocal.Y; y < regionLocal.Bottom; y++)
        {
            for (var x = regionLocal.X; x < regionLocal.Right; x++)
            {
                if (x >= boxLocal.X && x < boxLocal.Right && y >= boxLocal.Y && y < boxLocal.Bottom) continue;
                histogram[Math.Clamp((int)work.L[y * work.Width + x], 0, 255)]++;
                band++;
            }
        }
        var ring = work.Count - regionLocal.Width * regionLocal.Height;
        if (band < 16 || ring < 16) return null;
        var seen = 0;
        var level = 0;
        while (level < 255 && (seen += histogram[level]) * 2 < band) level++;
        var inside = new bool[work.Count];
        int bandInside = 0, ringOutside = 0;
        for (var y = 0; y < work.Height; y++)
        {
            for (var x = 0; x < work.Width; x++)
            {
                var i = y * work.Width + x;
                var near = Math.Abs(work.L[i] - level) <= tolerance;
                inside[i] = near;
                var inRegion = x >= regionLocal.X && x < regionLocal.Right && y >= regionLocal.Y && y < regionLocal.Bottom;
                if (!inRegion)
                {
                    if (!near) ringOutside++;
                }
                else if (near && !(x >= boxLocal.X && x < boxLocal.Right && y >= boxLocal.Y && y < boxLocal.Bottom)) bandInside++;
            }
        }
        return bandInside >= band * 0.5 && ringOutside >= ring * 0.25 ? inside : null;
    }

    private static int BridgeGap(double lineHeight) => Math.Max(4, (int)Math.Round(lineHeight * 1.2));

    private readonly record struct Rgb(double R, double G, double B)
    {
        public double Distance(Rgb other) => Math.Max(Math.Abs(R - other.R), Math.Max(Math.Abs(G - other.G), Math.Abs(B - other.B)));

        public Rgb Lerp(Rgb other, double t) => new(R + (other.R - R) * t, G + (other.G - G) * t, B + (other.B - B) * t);
    }

    private readonly record struct BridgeRun(int Start, int End, Rgb Left, Rgb Right, bool Needed);

    private static void BridgeRows(float[][] filled, bool[] known, int width, RectPx area, int maxGap)
    {
        var side = Math.Clamp((int)Math.Round(maxGap / 4.8), 4, 16);
        const double similar = 18;
        var candidates = new List<BridgeRun>[area.Height];
        for (var y = area.Y; y < area.Bottom; y++)
        {
            var row = y * width;
            var list = candidates[y - area.Y] = [];
            var x = area.X;
            while (x < area.Right)
            {
                if (known[row + x])
                {
                    x++;
                    continue;
                }
                var start = x;
                while (x < area.Right && !known[row + x]) x++;
                var end = x - 1;
                var length = end - start + 1;
                if (length > maxGap || start - side < area.X || end + side >= area.Right) continue;
                if (Sample(row, start - side, start) is not { } left || Sample(row, end + 1, end + 1 + side) is not { } right) continue;
                if (left.Distance(right) > similar) continue;
                double deviation = 0;
                for (var k = start; k <= end; k++)
                    deviation += At(row + k).Distance(left.Lerp(right, (k - start + 1) / (double)(length + 1)));
                list.Add(new BridgeRun(start, end, left, right, deviation / length > 6));
            }
        }
        for (var r = 0; r < candidates.Length; r++)
        {
            var row = (area.Y + r) * width;
            foreach (var run in candidates[r])
            {
                if (!run.Needed || 1 + Chain(r, run, -1) + Chain(r, run, 1) < 3) continue;
                var length = run.End - run.Start + 1;
                for (var k = run.Start; k <= run.End; k++)
                {
                    var color = run.Left.Lerp(run.Right, (k - run.Start + 1) / (double)(length + 1));
                    filled[0][row + k] = (float)color.R;
                    filled[1][row + k] = (float)color.G;
                    filled[2][row + k] = (float)color.B;
                }
            }
        }

        Rgb At(int i) => new(filled[0][i], filled[1][i], filled[2][i]);

        int Chain(int r, BridgeRun run, int direction)
        {
            var count = 0;
            for (var n = r + direction; n >= 0 && n < candidates.Length && count < 2; n += direction)
            {
                var current = run;
                var index = candidates[n].FindIndex(o => o.End >= current.Start && o.Start <= current.End
                    && o.Left.Distance(current.Left) <= similar && o.Right.Distance(current.Right) <= similar);
                if (index < 0) break;
                count++;
                run = candidates[n][index];
            }
            return count;
        }

        Rgb? Sample(int row, int from, int to)
        {
            double r = 0, g = 0, b = 0;
            float lo = float.MaxValue, hi = float.MinValue;
            for (var k = from; k < to; k++)
            {
                if (!known[row + k]) return null;
                r += filled[0][row + k];
                g += filled[1][row + k];
                b += filled[2][row + k];
                var luma = 0.299f * filled[0][row + k] + 0.587f * filled[1][row + k] + 0.114f * filled[2][row + k];
                lo = Math.Min(lo, luma);
                hi = Math.Max(hi, luma);
            }
            if (hi - lo > 24) return null;
            var n = to - from;
            return new Rgb(r / n, g / n, b / n);
        }
    }

    private static void GrowEdge(Workspace work, bool[] haloMask, bool[] seeds, float edgeLuma, float sign, float tolerance, bool[] haloZone,
        bool[] refined, bool[] inRegion, bool[]? wordZone, float[] contrast, float maxContrast)
    {
        var queue = new Queue<int>();
        for (var i = 0; i < work.Count; i++)
            if (seeds[i]) queue.Enqueue(i);
        while (queue.Count > 0)
        {
            var i = queue.Dequeue();
            var x = i % work.Width;
            foreach (var j in new[] { x > 0 ? i - 1 : -1, x + 1 < work.Width ? i + 1 : -1, i - work.Width, i + work.Width })
            {
                if (j < 0 || j >= work.Count || haloMask[j] || refined[j] || !haloZone[j] || !inRegion[j]) continue;
                if ((wordZone is not null && !wordZone[j]) || contrast[j] > maxContrast) continue;
                if (sign * (work.L[j] - edgeLuma) > tolerance) continue;
                haloMask[j] = true;
                queue.Enqueue(j);
            }
        }
    }

    internal static bool[]? DetectRules(bool[] fill, int width, RectPx area, double lineHeight, Func<int, bool>? ink = null)
    {
        var minRun = Math.Max(area.Width * 0.5, lineHeight * 3);
        var gapTolerance = Math.Max(2, (int)Math.Round(lineHeight * 0.06));
        var maxThickness = Math.Max(3, (int)Math.Round(lineHeight * 0.22));
        var runs = new (int Start, int End)[area.Height];
        for (var y = area.Y; y < area.Bottom; y++)
        {
            var row = y * width;
            int bestStart = 0, bestEnd = -1, start = -1, last = -1;
            for (var x = area.X; x < area.Right; x++)
            {
                if (!fill[row + x]) continue;
                if (start < 0 || x - last > gapTolerance + 1) start = x;
                last = x;
                if (last - start > bestEnd - bestStart)
                {
                    bestStart = start;
                    bestEnd = last;
                }
            }
            runs[y - area.Y] = (bestStart, bestEnd);
        }
        int Length(int r) => runs[r].End - runs[r].Start + 1;
        bool[]? rule = null;
        var reach = Math.Max(2, (int)Math.Round(lineHeight * 0.1));
        for (var i = 0; i < runs.Length;)
        {
            if (Length(i) < minRun)
            {
                i++;
                continue;
            }
            var first = i;
            while (i < runs.Length && Length(i) >= minRun) i++;
            if (i - first > maxThickness || first == 0 || i == runs.Length) continue;
            if (ink is not null)
            {
                int inked = 0, total = 0;
                for (var r = first; r < i; r++)
                {
                    var row = (area.Y + r) * width;
                    for (var x = runs[r].Start; x <= runs[r].End; x++)
                    {
                        if (!fill[row + x]) continue;
                        total++;
                        if (ink(row + x)) inked++;
                    }
                }
                if (inked < total * 0.6) continue;
            }
            var top = first;
            while (top > 0 && first - top < reach && Length(top - 1) >= minRun * 0.5) top--;
            var bottom = i;
            while (bottom < runs.Length && bottom - i < reach && Length(bottom) >= minRun * 0.5) bottom++;
            rule ??= new bool[fill.Length];
            for (var r = top; r < bottom; r++)
            {
                var row = (area.Y + r) * width;
                var inBand = r >= first && r < i;
                for (var x = runs[r].Start; x <= runs[r].End; x++)
                    if (inBand || fill[row + x]) rule[row + x] = true;
            }
        }
        return rule;
    }

    private static double Enclosure(bool[] set, bool[] other, int width, int height)
    {
        var boundary = 0;
        var enclosed = 0;
        for (var y = 1; y < height - 1; y++)
        {
            for (var x = 1; x < width - 1; x++)
            {
                var i = y * width + x;
                if (!set[i]) continue;
                var touchesOther = false;
                var isBoundary = false;
                foreach (var j in (ReadOnlySpan<int>)[i - 1, i + 1, i - width, i + width])
                {
                    if (set[j]) continue;
                    isBoundary = true;
                    touchesOther |= other[j];
                }
                if (!isBoundary) continue;
                boundary++;
                if (touchesOther) enclosed++;
            }
        }
        return boundary == 0 ? 0 : (double)enclosed / boundary;
    }

    private static float NoiseLevel(Workspace work, Func<int, bool> take)
    {
        var histogram = new int[256];
        var total = 0;
        var step = Math.Max(1, (int)Math.Sqrt(work.Count / 40000.0));
        for (var y = 0; y < work.Height; y += step)
        {
            for (var x = 0; x + 1 < work.Width; x += step)
            {
                var i = y * work.Width + x;
                if (!take(i) || !take(i + 1)) continue;
                histogram[Math.Min(255, (int)Math.Abs(work.L[i] - work.L[i + 1]))]++;
                total++;
            }
        }
        if (total == 0) return 0;
        var seen = 0;
        for (var v = 0; v < 256; v++)
        {
            seen += histogram[v];
            if (seen * 2 >= total) return v + 0.5f;
        }
        return 255;
    }

    private static bool[] RectMask(RectPx rect, int width, int height)
    {
        var mask = new bool[width * height];
        var x0 = Math.Clamp(rect.X, 0, width);
        var x1 = Math.Clamp(rect.Right, 0, width);
        for (var y = Math.Clamp(rect.Y, 0, height); y < Math.Clamp(rect.Bottom, 0, height); y++)
        {
            Array.Fill(mask, true, y * width + x0, x1 - x0);
        }
        return mask;
    }

    private static byte[] BuildPatch(float[][] filled, bool[] mask, int width, RectPx region, bool soft, int feather, int skipLeft, int skipRight)
    {
        var patch = new byte[region.Width * region.Height * 4];
        var near = soft ? null : Morphology.Dilate(mask, width, mask.Length / width, 1);
        for (var y = 0; y < region.Height; y++)
        {
            for (var x = 0; x < region.Width; x++)
            {
                var i = (region.Y + y) * width + region.X + x;
                double alpha;
                if (soft)
                {
                    if (x < skipLeft || x >= region.Width - skipRight)
                    {
                        alpha = 0;
                    }
                    else
                    {
                        var edge = Math.Min(Math.Min(x - skipLeft, region.Width - 1 - skipRight - x), Math.Min(y, region.Height - 1 - y));
                        alpha = Math.Clamp((edge + 0.5) / feather, 0, 1);
                    }
                }
                else
                {
                    alpha = mask[i] ? 1 : near![i] ? 0.5 : 0;
                }
                if (alpha <= 0) continue;
                var o = (y * region.Width + x) * 4;
                patch[o] = (byte)Math.Clamp(Math.Round(filled[2][i] * alpha), 0, 255);
                patch[o + 1] = (byte)Math.Clamp(Math.Round(filled[1][i] * alpha), 0, 255);
                patch[o + 2] = (byte)Math.Clamp(Math.Round(filled[0][i] * alpha), 0, 255);
                patch[o + 3] = (byte)Math.Clamp(Math.Round(255 * alpha), 0, 255);
            }
        }
        return patch;
    }

    private sealed record LineMeasure(double InkLeft, double InkRight, double InkTop, double Baseline, string Text, double Density);

    private static List<LineMeasure> MeasureLines(
        bool[] fill, int width, int height, List<RectPx> lines, RectPx outer, int margin, IReadOnlyList<string>? texts)
    {
        var result = new List<LineMeasure>();
        for (var li = 0; li < lines.Count; li++)
        {
            var line = lines[li];
            var top = line.Y - outer.Y - margin;
            var bottom = line.Bottom - outer.Y + margin;
            if (li > 0) top = Math.Max(top, (lines[li - 1].Bottom + line.Y) / 2 - outer.Y);
            if (li + 1 < lines.Count) bottom = Math.Min(bottom, (line.Bottom + lines[li + 1].Y) / 2 - outer.Y);
            top = Math.Clamp(top, 0, height);
            bottom = Math.Clamp(bottom, 0, height);
            var left = Math.Clamp(line.X - outer.X - margin, 0, width);
            var right = Math.Clamp(line.Right - outer.X + margin, 0, width);
            if (bottom - top < 2 || right - left < 2) continue;
            var profile = InkProfile.Measure(fill, width, new RectPx(left, top, right - left, bottom - top));
            if (profile is null) continue;
            var text = texts is not null && li < texts.Count ? texts[li] : string.Empty;
            var (inkTop, baseline) = Deskewed(fill, width, profile, top, bottom - top);
            var density = profile.Pixels / (double)(Math.Max(1, profile.Right - profile.Left) * Math.Max(1, baseline - inkTop));
            result.Add(new LineMeasure(profile.Left, profile.Right, inkTop, baseline, text, density));
        }
        return result;
    }

    private static (int Top, int Baseline) Deskewed(bool[] fill, int width, InkProfile profile, int top, int height)
    {
        const int segments = 4;
        var span = profile.Right - profile.Left;
        if (profile.Ascent <= 0 || span < profile.Ascent * 6) return (profile.Top, profile.Baseline);
        var centers = new List<double>(segments);
        var baselines = new List<double>(segments);
        var ascents = new List<int>(segments);
        for (var k = 0; k < segments; k++)
        {
            var x0 = profile.Left + span * k / segments;
            var x1 = profile.Left + span * (k + 1) / segments;
            if (InkProfile.Measure(fill, width, new RectPx(x0, top, Math.Max(1, x1 - x0), height)) is not { Pixels: > 8 } part) continue;
            centers.Add((x0 + x1) / 2.0);
            baselines.Add(part.Baseline);
            ascents.Add(part.Ascent);
        }
        if (baselines.Count < 3) return (profile.Top, profile.Baseline);
        var meanX = centers.Average();
        var meanY = baselines.Average();
        var covariance = 0.0;
        var variance = 0.0;
        for (var k = 0; k < centers.Count; k++)
        {
            covariance += (centers[k] - meanX) * (baselines[k] - meanY);
            variance += (centers[k] - meanX) * (centers[k] - meanX);
        }
        var slope = variance > 0 ? covariance / variance : 0;
        if (Math.Abs(slope * span) <= profile.Ascent * 0.12) return (profile.Top, profile.Baseline);
        var worst = 0.0;
        var increasing = true;
        var decreasing = true;
        for (var k = 0; k < centers.Count; k++)
        {
            worst = Math.Max(worst, Math.Abs(baselines[k] - (meanY + slope * (centers[k] - meanX))));
            if (k == 0) continue;
            increasing &= baselines[k] >= baselines[k - 1];
            decreasing &= baselines[k] <= baselines[k - 1];
        }
        if (worst > profile.Ascent * 0.08 || !(increasing || decreasing)) return (profile.Top, profile.Baseline);
        var baseline = (int)Math.Round(meanY + slope * ((profile.Left + profile.Right) / 2.0 - meanX));
        return (baseline - ascents.Max(), baseline);
    }

    private static double MeasureStroke(bool[] fill, int width, LineMeasure? line)
    {
        if (line is null) return 0;
        var ascent = line.Baseline - line.InkTop;
        var y0 = (int)Math.Round(line.InkTop + ascent * 0.45);
        var y1 = (int)Math.Round(line.Baseline - ascent * 0.2);
        var x0 = (int)Math.Floor(line.InkLeft);
        var x1 = (int)Math.Ceiling(line.InkRight);
        var runs = new List<int>();
        var height = fill.Length / width;
        return MeasureRuns(fill, width, height, y0, y1, x0, x1, runs);
    }

    private static double MeasureRuns(bool[] fill, int width, int height, int y0, int y1, int x0, int x1, List<int> runs)
    {
        y0 = Math.Clamp(y0, 0, height);
        y1 = Math.Clamp(y1, 0, height);
        x0 = Math.Clamp(x0, 0, width);
        x1 = Math.Clamp(x1, 0, width);
        for (var y = y0; y < y1; y++)
        {
            var run = 0;
            for (var x = x0; x < x1; x++)
            {
                if (fill[y * width + x]) run++;
                else if (run > 0)
                {
                    runs.Add(run);
                    run = 0;
                }
            }
            if (run > 0) runs.Add(run);
        }
        if (runs.Count == 0) return 0;
        runs.Sort();
        return runs[runs.Count / 2];
    }

    private static TextAlignHint AlignmentOf(List<LineMeasure> lines)
    {
        if (lines.Count < 2) return TextAlignHint.Unknown;
        var ascent = lines.Max(static l => l.Baseline - l.InkTop);
        var tolerance = Math.Max(4, ascent * 0.6);
        static double Spread(IEnumerable<double> values)
        {
            var list = values.ToList();
            return list.Max() - list.Min();
        }
        var left = Spread(lines.Select(static l => l.InkLeft));
        var center = Spread(lines.Select(static l => (l.InkLeft + l.InkRight) / 2));
        var right = Spread(lines.Select(static l => l.InkRight));
        if (left <= tolerance && left <= center) return TextAlignHint.Left;
        if (center <= tolerance && center <= right) return TextAlignHint.Center;
        if (right <= tolerance) return TextAlignHint.Right;
        return TextAlignHint.Left;
    }

    private static (double Up, double Down, double Left, double Right) OutlineExtents(
        bool[] fill, bool[] outline, int width, int height, int reach)
    {
        var up = new List<int>();
        var down = new List<int>();
        var left = new List<int>();
        var right = new List<int>();
        for (var x = 0; x < width; x++)
        {
            var first = -1;
            var last = -1;
            for (var y = 0; y < height; y++)
            {
                if (!fill[y * width + x]) continue;
                if (first < 0) first = y;
                last = y;
            }
            if (first < 0) continue;
            up.Add(Extent(outline, (first - 1) * width + x, -width, first, reach));
            down.Add(Extent(outline, (last + 1) * width + x, width, height - last - 1, reach));
        }
        for (var y = 0; y < height; y++)
        {
            var first = -1;
            var last = -1;
            for (var x = 0; x < width; x++)
            {
                if (!fill[y * width + x]) continue;
                if (first < 0) first = x;
                last = x;
            }
            if (first < 0) continue;
            left.Add(Extent(outline, y * width + first - 1, -1, first, reach));
            right.Add(Extent(outline, y * width + last + 1, 1, width - last - 1, reach));
        }
        return (Median(up), Median(down), Median(left), Median(right));
    }

    private static int Extent(bool[] outline, int start, int step, int available, int reach)
    {
        var skipped = 0;
        while (skipped < 3 && skipped < available && !outline[start + skipped * step]) skipped++;
        var run = 0;
        while (skipped + run < available && run < reach && outline[start + (skipped + run) * step]) run++;
        return run == 0 ? 0 : skipped + run;
    }

    private static double Median(List<int> values)
    {
        if (values.Count == 0) return 0;
        values.Sort();
        return values[values.Count / 2];
    }

    private static float Percentile(float[] values, bool[] mask, double q)
    {
        var histogram = new int[1024];
        var total = 0;
        for (var i = 0; i < values.Length; i++)
        {
            if (!mask[i]) continue;
            histogram[Math.Clamp((int)((values[i] + 256) * 2), 0, 1023)]++;
            total++;
        }
        if (total == 0) return 0;
        var rank = (long)Math.Floor(total * q);
        long seen = 0;
        for (var b = 0; b < histogram.Length; b++)
        {
            seen += histogram[b];
            if (seen > rank) return b / 2f - 256;
        }
        return 256;
    }


    private static double LumaOf(int rgb) => 0.299 * ((rgb >> 16) & 0xFF) + 0.587 * ((rgb >> 8) & 0xFF) + 0.114 * (rgb & 0xFF);

    private static float Luma(float[][] rgb, int i) => 0.299f * rgb[0][i] + 0.587f * rgb[1][i] + 0.114f * rgb[2][i];

    private static float ColorDistance(Workspace work, float[][] background, int i) => Math.Max(
        Math.Abs(work.R[i] - background[0][i]),
        Math.Max(Math.Abs(work.G[i] - background[1][i]), Math.Abs(work.B[i] - background[2][i])));

    private static int? MeanRgb(Workspace work, Func<int, bool> take)
    {
        long r = 0, g = 0, b = 0;
        var count = 0;
        for (var i = 0; i < work.Count; i++)
        {
            if (!take(i)) continue;
            r += work.R[i];
            g += work.G[i];
            b += work.B[i];
            count++;
        }
        if (count == 0) return null;
        return (int)(r / count) << 16 | (int)(g / count) << 8 | (int)(b / count);
    }

    private sealed class Workspace
    {
        public readonly int Width;
        public readonly int Height;
        public readonly int Count;
        public readonly byte[] R;
        public readonly byte[] G;
        public readonly byte[] B;
        public readonly float[] L;

        public Workspace(OcrBitmap frame, RectPx area)
        {
            Width = area.Width;
            Height = area.Height;
            Count = Width * Height;
            R = new byte[Count];
            G = new byte[Count];
            B = new byte[Count];
            L = new float[Count];
            for (var y = 0; y < Height; y++)
            {
                var source = (area.Y + y) * frame.Stride + area.X * 4;
                var target = y * Width;
                for (var x = 0; x < Width; x++)
                {
                    var p = source + x * 4;
                    var i = target + x;
                    B[i] = frame.PixelsBgra32[p];
                    G[i] = frame.PixelsBgra32[p + 1];
                    R[i] = frame.PixelsBgra32[p + 2];
                    L[i] = 0.299f * R[i] + 0.587f * G[i] + 0.114f * B[i];
                }
            }
        }

        public float[][]? SmoothExcluding(bool[] excluded, int factor)
        {
            if (factor <= 1) return InpaintExcluding(excluded);
            var w = (Width + factor - 1) / factor;
            var h = (Height + factor - 1) / factor;
            var channels = new[] { new float[w * h], new float[w * h], new float[w * h] };
            var counts = new int[w * h];
            for (var y = 0; y < Height; y++)
            {
                var row = y / factor * w;
                for (var x = 0; x < Width; x++)
                {
                    var i = y * Width + x;
                    if (excluded[i]) continue;
                    var cell = row + x / factor;
                    channels[0][cell] += R[i];
                    channels[1][cell] += G[i];
                    channels[2][cell] += B[i];
                    counts[cell]++;
                }
            }
            var known = new bool[w * h];
            var any = false;
            for (var cell = 0; cell < counts.Length; cell++)
            {
                if (counts[cell] == 0) continue;
                known[cell] = true;
                any = true;
                channels[0][cell] /= counts[cell];
                channels[1][cell] /= counts[cell];
                channels[2][cell] /= counts[cell];
            }
            if (!any) return null;
            PushPull.Fill(channels, known, w, h);

            var result = new[] { new float[Count], new float[Count], new float[Count] };
            for (var y = 0; y < Height; y++)
            {
                var fy = Math.Clamp((y + 0.5f) / factor - 0.5f, 0, h - 1);
                var y0 = (int)fy;
                var y1 = Math.Min(h - 1, y0 + 1);
                var ty = fy - y0;
                for (var x = 0; x < Width; x++)
                {
                    var fx = Math.Clamp((x + 0.5f) / factor - 0.5f, 0, w - 1);
                    var x0 = (int)fx;
                    var x1 = Math.Min(w - 1, x0 + 1);
                    var tx = fx - x0;
                    var i = y * Width + x;
                    for (var c = 0; c < 3; c++)
                    {
                        var p = channels[c];
                        var top = p[y0 * w + x0] + (p[y0 * w + x1] - p[y0 * w + x0]) * tx;
                        var bottom = p[y1 * w + x0] + (p[y1 * w + x1] - p[y1 * w + x0]) * tx;
                        result[c][i] = top + (bottom - top) * ty;
                    }
                }
            }
            return result;
        }

        public float[][]? InpaintExcluding(bool[] excluded)
        {
            var channels = new[] { new float[Count], new float[Count], new float[Count] };
            var known = new bool[Count];
            var any = false;
            for (var i = 0; i < Count; i++)
            {
                if (excluded[i]) continue;
                known[i] = true;
                channels[0][i] = R[i];
                channels[1][i] = G[i];
                channels[2][i] = B[i];
                any = true;
            }
            if (!any) return null;
            PushPull.Fill(channels, known, Width, Height);
            return channels;
        }
    }
}

internal static class PushPull
{
    public static void Fill(float[][] channels, bool[] known, int width, int height)
    {
        var levels = new List<(float[][] Channels, bool[] Known, int Width, int Height)> { (channels, known, width, height) };
        while (true)
        {
            var (c, k, w, h) = levels[^1];
            if (Array.TrueForAll(k, static v => v) || (w == 1 && h == 1)) break;
            var nw = (w + 1) / 2;
            var nh = (h + 1) / 2;
            var nc = new float[c.Length][];
            for (var ch = 0; ch < c.Length; ch++) nc[ch] = new float[nw * nh];
            var nk = new bool[nw * nh];
            for (var y = 0; y < nh; y++)
            {
                for (var x = 0; x < nw; x++)
                {
                    var count = 0;
                    float s0 = 0, s1 = 0, s2 = 0;
                    for (var dy = 0; dy < 2; dy++)
                    {
                        var sy = 2 * y + dy;
                        if (sy >= h) continue;
                        for (var dx = 0; dx < 2; dx++)
                        {
                            var sx = 2 * x + dx;
                            if (sx >= w) continue;
                            var i = sy * w + sx;
                            if (!k[i]) continue;
                            s0 += c[0][i];
                            s1 += c[1][i];
                            s2 += c[2][i];
                            count++;
                        }
                    }
                    if (count == 0) continue;
                    var j = y * nw + x;
                    nc[0][j] = s0 / count;
                    nc[1][j] = s1 / count;
                    nc[2][j] = s2 / count;
                    nk[j] = true;
                }
            }
            levels.Add((nc, nk, nw, nh));
        }

        for (var level = levels.Count - 2; level >= 0; level--)
        {
            var (c, k, w, h) = levels[level];
            var (pc, _, pw, ph) = levels[level + 1];
            for (var y = 0; y < h; y++)
            {
                var fy = Math.Clamp((y + 0.5) / 2 - 0.5, 0, ph - 1);
                var y0 = (int)fy;
                var y1 = Math.Min(ph - 1, y0 + 1);
                var ty = (float)(fy - y0);
                for (var x = 0; x < w; x++)
                {
                    var i = y * w + x;
                    if (k[i]) continue;
                    var fx = Math.Clamp((x + 0.5) / 2 - 0.5, 0, pw - 1);
                    var x0 = (int)fx;
                    var x1 = Math.Min(pw - 1, x0 + 1);
                    var tx = (float)(fx - x0);
                    for (var ch = 0; ch < c.Length; ch++)
                    {
                        var p = pc[ch];
                        var top = p[y0 * pw + x0] + (p[y0 * pw + x1] - p[y0 * pw + x0]) * tx;
                        var bottom = p[y1 * pw + x0] + (p[y1 * pw + x1] - p[y1 * pw + x0]) * tx;
                        c[ch][i] = top + (bottom - top) * ty;
                    }
                }
            }
            if (level > 0) Array.Fill(k, true);
        }
    }
}

internal static class Morphology
{
    public static float[] MinFilter(float[] source, int width, int height, int size) => Filter(source, width, height, size, max: false);

    public static float[] MaxFilter(float[] source, int width, int height, int size) => Filter(source, width, height, size, max: true);

    private static float[] Filter(float[] source, int width, int height, int size, bool max)
    {
        var radius = size / 2;
        var horizontal = new float[source.Length];
        var deque = new int[Math.Max(width, height)];
        for (var y = 0; y < height; y++)
        {
            Slide(source, horizontal, y * width, 1, width, radius, max, deque);
        }
        var result = new float[source.Length];
        for (var x = 0; x < width; x++)
        {
            Slide(horizontal, result, x, width, height, radius, max, deque);
        }
        return result;
    }

    private static void Slide(float[] source, float[] target, int offset, int step, int length, int radius, bool max, int[] deque)
    {
        var head = 0;
        var tail = 0;
        for (var i = 0; i < length + radius; i++)
        {
            if (i < length)
            {
                var value = source[offset + i * step];
                while (tail > head)
                {
                    var last = source[offset + deque[tail - 1] * step];
                    if (max ? last <= value : last >= value) tail--;
                    else break;
                }
                deque[tail++] = i;
            }
            var center = i - radius;
            if (center < 0) continue;
            while (deque[head] < center - radius) head++;
            target[offset + center * step] = source[offset + deque[head] * step];
        }
    }

    public static bool[] Dilate(bool[] mask, int width, int height, int radius)
    {
        if (radius <= 0) return (bool[])mask.Clone();
        var distance = new int[mask.Length];
        var horizontal = new bool[mask.Length];
        for (var y = 0; y < height; y++)
        {
            var row = y * width;
            var last = int.MinValue / 2;
            for (var x = 0; x < width; x++)
            {
                if (mask[row + x]) last = x;
                distance[row + x] = x - last;
            }
            last = int.MaxValue / 2;
            for (var x = width - 1; x >= 0; x--)
            {
                if (mask[row + x]) last = x;
                horizontal[row + x] = Math.Min(distance[row + x], last - x) <= radius;
            }
        }
        var result = new bool[mask.Length];
        for (var x = 0; x < width; x++)
        {
            var last = int.MinValue / 2;
            for (var y = 0; y < height; y++)
            {
                if (horizontal[y * width + x]) last = y;
                distance[y * width + x] = y - last;
            }
            last = int.MaxValue / 2;
            for (var y = height - 1; y >= 0; y--)
            {
                if (horizontal[y * width + x]) last = y;
                result[y * width + x] = Math.Min(distance[y * width + x], last - y) <= radius;
            }
        }
        return result;
    }

    public static int Perimeter(bool[] mask, int width, int height)
    {
        var count = 0;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = y * width + x;
                if (!mask[i]) continue;
                if (x == 0 || !mask[i - 1] || x == width - 1 || !mask[i + 1]
                    || y == 0 || !mask[i - width] || y == height - 1 || !mask[i + width])
                    count++;
            }
        }
        return count;
    }
}
