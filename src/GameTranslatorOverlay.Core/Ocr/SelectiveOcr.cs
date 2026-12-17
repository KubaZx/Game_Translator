using System.Text.RegularExpressions;
using GameTranslatorOverlay.Core.Text;

namespace GameTranslatorOverlay.Core.Ocr;

/// <summary>Budgeted second look at a damaged label. Never choose by length alone.</summary>
public static partial class SelectiveOcr
{
    [GeneratedRegex(@"(?<!\d)\d{1,2}[./-]\d{1,2}[./-]\d{4}(?!\d)")]
    private static partial Regex Date();

    [GeneratedRegex(@"(?:\d{1,2}[./-]\d{5,7}|\d{1,2}[./-]\d{1,2}[./-]\d{2,4}|\b\d{8}\b)")]
    private static partial Regex DateLike();

    [GeneratedRegex(@"(?:[\(\[]\s*[A-Za-z]\s*[\]\)]|[-+]\s*\d+%?|\d+\s*/\s*\d+)")]
    private static partial Regex Control();

    public static double Penalty(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 10;
        var cost = 1 - ReadingQuality.Score(text);
        if (text.Contains('[') != text.Contains(']') || text.Contains('(') != text.Contains(')')) cost += 0.6;
        if (text.Contains(':') && DateLike().IsMatch(text) && !Date().IsMatch(text)) cost += 0.8;
        if (text.Contains('Ø') || text.Contains('€') && text.Any(char.IsAsciiLetter)) cost += 0.1;
        if (text.Contains("0/0", StringComparison.Ordinal) && text.Any(char.IsLetter)) cost += 0.15;
        return cost;
    }

    public static (int Index, RectPx Crop, int Factor)? Plan(IReadOnlyList<OcrLine> lines, int width, int height, int limit)
    {
        var best = -1;
        double priority = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Box.IsEmpty || line.Text.Length is < 3 or > 160 || !line.Text.Any(char.IsLetter)) continue;
            var cost = Penalty(line.Text);
            if (cost <= priority || cost < 0.03) continue;
            priority = cost;
            best = i;
        }
        if (best < 0) return null;
        var box = lines[best].Box;
        var pad = DateLike().IsMatch(lines[best].Text)
            ? Math.Max(4, (int)Math.Round(box.Height * 0.15)) : Math.Max(8, box.Height / 2);
        var left = DateLike().IsMatch(lines[best].Text) ? 4 * box.Height : pad;
        var crop = new RectPx(box.X - left, box.Y - pad, box.Width + left + pad, box.Height + pad * 2)
            .Intersect(new RectPx(0, 0, width, height));
        var factor = box.Height <= 17 ? 2 : 1;
        if (crop.IsEmpty || crop.Width * factor > limit || crop.Height * factor > limit
            || (long)crop.Width * crop.Height * factor * factor > 350_000) return null;
        return (best, crop, factor);
    }

    public static OcrLine Choose(OcrLine old, IReadOnlyList<OcrLine> candidates, RectPx crop, int factor)
    {
        var best = old;
        double score = Penalty(old.Text);
        foreach (var c in candidates)
        {
            RectPx Place(RectPx box) => box.Scale(1d / factor).Offset(crop.X, crop.Y);
            var box = Place(c.Box);
            var overlap = box.Intersect(old.Box);
            if (overlap.IsEmpty || overlap.Width < old.Box.Width * 0.72 || overlap.Height < old.Box.Height * 0.60
                || box.Width > old.Box.Width * 1.65 || box.Height > old.Box.Height * 1.8
                || TextSimilarity.Ratio(old.Text, c.Text) < 0.62) continue;
            var penalty = Penalty(c.Text);
            if (penalty >= score - 0.02) continue;
            if (Date().IsMatch(old.Text) && Date().Match(old.Text).Value != Date().Match(c.Text).Value) continue;
            if (Control().Matches(old.Text).Any(m => !c.Text.Contains(m.Value, StringComparison.Ordinal))) continue;
            score = penalty;
            best = new OcrLine(c.Text, box, c.Words.Select(w => w with {Box = Place(w.Box)}).ToArray());
        }
        return best;
    }
}
