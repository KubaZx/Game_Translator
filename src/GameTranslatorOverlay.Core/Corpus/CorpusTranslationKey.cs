using GameTranslatorOverlay.Core.Text;

namespace GameTranslatorOverlay.Core.Corpus;

public static class CorpusTranslationKey
{
    public static string DisplayText(string text) =>
        string.IsNullOrEmpty(text) ? string.Empty : CorpusText.StripRichText(CorpusText.UnescapeLineBreaks(text));

    public static string Normalize(string text) => TextNormalizer.Normalize(DisplayText(text));

    public static string For(CorpusEntry entry) => Normalize(entry.En);

    // A name alone is not enough. Only split text shared by several speakers
    // (including an anonymous line). Keep existing cache keys everywhere else.
    public static IEnumerable<CorpusEntry> SpeakerVariants(IEnumerable<CorpusEntry> entries)
    {
        foreach (var group in entries.GroupBy(static e => CorpusText.MatchKey(e.En), StringComparer.Ordinal))
        {
            var speakers = group.Select(Speaker).Distinct(StringComparer.Ordinal).Take(2);
            if (speakers.Count() < 2) continue;
            foreach (var entry in group)
                if (Speaker(entry).Length > 0) yield return entry;
        }
    }

    public static string Speaker(CorpusEntry entry) =>
        entry.Kind == CorpusEntryKind.Ui || string.IsNullOrWhiteSpace(entry.Speaker)
            ? string.Empty
            : CorpusText.LooseKey(CorpusText.MatchKey(entry.Speaker));

    // Storage only. Never put this discriminator in the prompt, glossary lookup,
    // quality checks, source text or overlay.
    public static string ForSpeaker(CorpusEntry entry) =>
        $"\u001fspeaker:{TextHasher.Sha256Hex(Speaker(entry))}\u001f{For(entry)}";
}
