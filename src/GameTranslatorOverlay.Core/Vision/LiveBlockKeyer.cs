using GameTranslatorOverlay.Core.Text;
using GameTranslatorOverlay.Core.Ocr;

namespace GameTranslatorOverlay.Core.Vision;

public sealed record KeyedTextBlock(string Key, TextBlock Block, string NormalizedText);

/// <summary>
/// Nadaje blokom tekstu stabilne klucze (skrót treści + numer wystąpienia).
/// Klucz nie zależy od pozycji — tekst, który tylko się przesunął, zachowuje klucz,
/// więc nakładka aktualizuje jego położenie zamiast migotać (usuwać i dodawać).
/// </summary>
public static class LiveBlockKeyer
{
    public static IReadOnlyList<KeyedTextBlock> AssignKeys(IReadOnlyList<TextBlock> blocks, Func<string, string?>? identity = null,
        IReadOnlyDictionary<string, LiveOverlayBlock>? previous = null, RectPx? partialRegion = null)
    {
        var ordered = blocks
            .OrderBy(static b => b.Box.Y)
            .ThenBy(static b => b.Box.X);

        var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
        var result = new List<KeyedTextBlock>(blocks.Count);

        foreach (var block in ordered)
        {
            var normalized = TextNormalizer.Normalize(block.Text);
            var hash = TextHasher.Sha256Hex(identity?.Invoke(normalized) ?? normalized);
            var index = occurrences.TryGetValue(hash, out var seen) ? seen : 0;
            occurrences[hash] = index + 1;
            result.Add(new KeyedTextBlock($"{hash[..16]}#{index}", block, normalized));
        }

        if (previous is null || previous.Count == 0) return result;

        // Reserve prior occurrences outside this crop. Match intersecting tracks first,
        // so a new duplicate above an existing row cannot steal that row's control.
        var oldGroups = previous.GroupBy(p => p.Key.Split('#')[0])
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);
        foreach (var duplicates in Enumerable.Range(0, result.Count).GroupBy(i => result[i].Key.Split('#')[0]))
        {
            if (!oldGroups.TryGetValue(duplicates.Key, out var old)) continue;
            var available = old.Where(p => partialRegion is null ||
                p.Value.WindowRelativeBox.IntersectsWith(partialRegion.Value)).ToArray();
            if (duplicates.Count() == 1 && old.Length == 1 && available.Length == 1)
            {
                var i = duplicates.First();
                result[i] = result[i] with { Key = old[0].Key };
                continue;
            }
            var used = new HashSet<string>(StringComparer.Ordinal);
            var assigned = new HashSet<int>();
            var pairs = from i in duplicates
                        let b = result[i].Block.Box
                        from p in available
                        let a = p.Value.WindowRelativeBox
                        let overlap = a.Intersect(b)
                        where !overlap.IsEmpty
                        orderby (long)overlap.Width * overlap.Height descending,
                            Math.Abs(a.Y - b.Y) + Math.Abs(a.X - b.X), i
                        select (i, p.Key);
            foreach (var (i, key) in pairs)
            {
                if (assigned.Contains(i) || !used.Add(key)) continue;
                result[i] = result[i] with { Key = key };
                assigned.Add(i);
            }
            var index = 0;
            foreach (var i in duplicates.Where(i => !assigned.Contains(i)))
            {
                var next = available.FirstOrDefault(p => !used.Contains(p.Key)).Key;
                if (next is null)
                {
                    do { next = $"{duplicates.Key}#{index++}"; } while (previous.ContainsKey(next) || used.Contains(next));
                }
                used.Add(next);
                result[i] = result[i] with { Key = next };
            }
        }
        return result;
    }
}
