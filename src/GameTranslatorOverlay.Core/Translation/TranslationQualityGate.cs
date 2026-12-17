using System.Text;
using System.Text.RegularExpressions;

namespace GameTranslatorOverlay.Core.Translation;

/// <summary>Problemy wykryte w wyniku tłumaczenia przez <see cref="TranslationQualityGate"/>.</summary>
[Flags]
public enum TranslationQualityFlags
{
    None = 0,

    /// <summary>Dostawca zwrócił pusty wynik (same białe znaki).</summary>
    Empty = 1,

    /// <summary>Liczba z oryginału (cena, poziom, godzina, ilość) nie występuje w tłumaczeniu.</summary>
    NumbersChanged = 2,

    /// <summary>Wynik jest identyczny z angielskim oryginałem — dostawca niczego nie przetłumaczył.</summary>
    Untranslated = 4,

    /// <summary>Wynik jest wielokrotnie dłuższy od oryginału (model „rozgadał się” albo dopisał komentarz).</summary>
    Runaway = 8,

    /// <summary>Zniknął lub zmienił się klawisz bądź znacznik miejsca na ikonę.</summary>
    KeysChanged = 16,
}

/// <summary>
/// Tania, czysta kontrola jakości tłumaczenia — bez sieci i bez modelu. Wyłapuje typowe
/// usterki dostawców (zwłaszcza modeli językowych): pusty wynik, zgubione lub zmienione
/// liczby, brak tłumaczenia i „rozgadaną” odpowiedź. Ma unikać fałszywych alarmów:
/// dodatkowe liczby w tłumaczeniu są dozwolone, a separatory tysięcy i przecinek dziesiętny
/// są normalizowane (polska typografia pisze „1 000” i „2,5”).
/// </summary>
public static class TranslationQualityGate
{
    public const string EmptyResultMessage = "Dostawca zwrócił pusty wynik.";

    private const int RunawayFactor = 3;
    private const int RunawaySlack = 30;
    private const int UntranslatedMinWords = 3;

    // Liczba z separatorami: kropka/przecinek między cyframi albo spacja (także twarda)
    // tylko przed dokładnie trzema cyframi — „5 10 razy” to dwie liczby, „1 000” jedna.
    private static readonly Regex NumberToken = new(
        @"\d+(?:(?:[.,]|[   ](?=\d{3}(?!\d)))\d+)*",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex DigitRun = new(@"\d+", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex Button = new(@"\[(?:[A-Za-z0-9]|F\d{1,2}|L[123BTRS]|R[123BTS]|LMB|RMB|MMB|Tab|Alt|Esc|Shift|Ctrl|Space|Enter|Escape|Backspace|Delete|Home|PageUp|PageDown|Left|Right|Up|Down|Mouse[1-9])\]",
        RegexOptions.CultureInvariant | RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Word = new(@"\p{L}+(?:['’]\p{L}+)?", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // Angielskie słowa funkcyjne: identyczny wynik z nimi to na pewno nieprzetłumaczone
    // zdanie, a nie nazwa własna czy okrzyk, który po polsku brzmi tak samo („OK”, „Tokyo”).
    private static readonly HashSet<string> EnglishFunctionWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "a", "an", "and", "or", "but", "to", "of", "in", "on", "at", "for", "with", "from", "by",
        "is", "are", "was", "were", "be", "been", "have", "has", "had", "do", "does", "did", "will", "would",
        "can", "could", "should", "must", "you", "your", "we", "our", "they", "their", "it", "its", "this",
        "that", "these", "those", "not", "no", "what", "where", "when", "who", "why", "how", "i", "me", "my",
        "he", "she", "his", "her", "him", "them", "there", "here", "if", "then", "than", "so", "all",
    };

    /// <summary>Sprawdza wynik tłumaczenia względem tekstu wysłanego do dostawcy.</summary>
    public static TranslationQualityFlags Check(string sourceSent, string? translated)
    {
        if (string.IsNullOrWhiteSpace(translated)) return TranslationQualityFlags.Empty;
        sourceSent ??= string.Empty;

        var flags = CheckProtectedTokens(sourceSent, translated);
        if (LooksUntranslated(sourceSent, translated)) flags |= TranslationQualityFlags.Untranslated;
        if (translated.Trim().Length > RunawayFactor * sourceSent.Trim().Length + RunawaySlack)
            flags |= TranslationQualityFlags.Runaway;
        return flags;
    }

    /// <summary>Krótki polski opis problemów dla gracza (bez treści tekstu).</summary>
    public static string? Describe(TranslationQualityFlags flags)
    {
        if (flags == TranslationQualityFlags.None) return null;
        if (flags.HasFlag(TranslationQualityFlags.Empty)) return EmptyResultMessage;

        var parts = new List<string>(3);
        if (flags.HasFlag(TranslationQualityFlags.NumbersChanged)) parts.Add("liczby różnią się od oryginału");
        if (flags.HasFlag(TranslationQualityFlags.KeysChanged)) parts.Add("zmienił się klawisz lub znacznik ikony");
        if (flags.HasFlag(TranslationQualityFlags.Untranslated)) parts.Add("tekst wygląda na nieprzetłumaczony");
        if (flags.HasFlag(TranslationQualityFlags.Runaway)) parts.Add("tłumaczenie jest podejrzanie długie");
        return "Możliwy błąd tłumaczenia: " + string.Join(", ", parts) + ".";
    }

    public static string? ShortReason(TranslationQualityFlags flags)
    {
        if (flags == TranslationQualityFlags.None) return null;
        if (flags.HasFlag(TranslationQualityFlags.Empty)) return "pusty wynik";

        var parts = new List<string>(3);
        if (flags.HasFlag(TranslationQualityFlags.NumbersChanged)) parts.Add("zmienione liczby");
        if (flags.HasFlag(TranslationQualityFlags.KeysChanged)) parts.Add("zmienione klawisze");
        if (flags.HasFlag(TranslationQualityFlags.Untranslated)) parts.Add("bez tłumaczenia");
        if (flags.HasFlag(TranslationQualityFlags.Runaway)) parts.Add("za długie");
        return string.Join(", ", parts);
    }

    public static string? Hint(TranslationQualityFlags flags)
    {
        if (flags == TranslationQualityFlags.None) return null;
        if (flags.HasFlag(TranslationQualityFlags.Empty)) return EmptyResultMessage;

        var lines = new List<string>(3);
        if (flags.HasFlag(TranslationQualityFlags.NumbersChanged))
            lines.Add("Brakuje liczby z oryginału albo zmieniła się jej wartość, znak lub jednostka procentowa.");
        if (flags.HasFlag(TranslationQualityFlags.KeysChanged))
            lines.Add("Sprawdź oznaczenia klawiszy i ikon. W razie pomyłki zachowujemy oryginał.");
        if (flags.HasFlag(TranslationQualityFlags.Untranslated))
            lines.Add("Wynik jest taki sam jak angielski oryginał — dostawca niczego nie przetłumaczył.");
        if (flags.HasFlag(TranslationQualityFlags.Runaway))
            lines.Add("Tłumaczenie jest wielokrotnie dłuższe od oryginału — model mógł dopisać komentarz.");
        return string.Join("\n", lines);
    }

    public static string? Hint(TranslationQualityFlags flags, bool partOfBlock) =>
        Hint(flags) is { } hint && partOfBlock && !flags.HasFlag(TranslationQualityFlags.Empty)
            ? "Dotyczy co najmniej jednego z fragmentów bloku.\n" + hint
            : Hint(flags);

    /// <summary>Liczba zgłoszonych problemów — mniej znaczy lepiej; pusty wynik jest zawsze najgorszy.</summary>
    public static int Severity(TranslationQualityFlags flags) =>
        flags.HasFlag(TranslationQualityFlags.Empty) ? int.MaxValue : System.Numerics.BitOperations.PopCount((uint)flags);

    internal static TranslationQualityFlags CheckProtectedTokens(string source, string translated)
    {
        var flags = TranslationQualityFlags.None;
        if ((source.Contains('[') || translated.Contains('['))
            && !Button.Matches(source).Select(static m => m.Value)
                .SequenceEqual(Button.Matches(translated).Select(static m => m.Value), StringComparer.Ordinal))
            flags |= TranslationQualityFlags.KeysChanged;
        if (NumberToken.IsMatch(source) && !NumbersPreserved(source, translated))
            flags |= TranslationQualityFlags.NumbersChanged;
        return flags;
    }

    // Pojedyncza godzina może legalnie zmienić format, np. 10:30 PM → 22:30.
    // Klawisz, znak, procent i brakujące powtórzenie są jednak istotne dla gry.
    public static bool RequiresOriginal(string source, string translated, TranslationQualityFlags flags)
    {
        if (flags.HasFlag(TranslationQualityFlags.KeysChanged)) return true;
        if (!flags.HasFlag(TranslationQualityFlags.NumbersChanged)) return false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in NumberToken.Matches(source))
        {
            if (Affixes(source, match) != default || !seen.Add(match.Value)) return true;
        }
        return NumberToken.Matches(translated).Any(m => Affixes(translated, m) != default);
    }

    private static (char Sign, bool Percent) Affixes(string text, Match match)
    {
        var left = text.AsSpan(0, match.Index).TrimEnd();
        var right = text.AsSpan(match.Index + match.Length).TrimStart();
        var sign = '\0';
        if (!left.IsEmpty && left[^1] is '+' or '-' or '−' or '–')
        {
            var before = left[..^1].TrimEnd();
            // Kreska między wartościami oznacza zakres, także przy „5% – 10%”.
            // W szeregu modyfikatorów „+20% -10%” drugi znak należy do liczby.
            var attached = left[^1] == '-' && left.Length == match.Index
                && left.Length >= 2 && char.IsWhiteSpace(left[^2]);
            if (left[^1] is '+' or '−' || attached || before.IsEmpty || !(char.IsDigit(before[^1]) || before[^1] == '%'))
                sign = left[^1] == '+' ? '+' : '-';
        }
        return (sign, !right.IsEmpty && right[0] == '%');
    }

    private static bool NumbersPreserved(string source, string translated)
    {
        // Każde wystąpienie po prawej można zużyć najwyżej raz. Uwzględniamy oba
        // odczyty zapisu „1,000”, ale to nadal jedna liczba, a nie dwie.
        var available = new List<(string[] Values, (char, bool) Affixes)>();
        foreach (Match m in NumberToken.Matches(translated))
            available.Add((Interpretations(m.Value).ToArray(), Affixes(translated, m)));
        foreach (Match m in NumberToken.Matches(source))
        {
            var affixes = Affixes(source, m);
            var found = -1;
            foreach (var value in Interpretations(m.Value))
            {
                found = available.FindIndex(item => item.Affixes == affixes && item.Values.Contains(value));
                if (found >= 0) break;
            }
            if (found < 0)
            {
                // Równoważna zmiana separatorów, np. „10:30” → „10.30”.
                // Nie wolno tu powtórnie zużyć dopasowanego już ciągu cyfr.
                return DigitRun.Matches(source).Select(m => (m.Value, Affixes(source, m)))
                    .SequenceEqual(DigitRun.Matches(translated).Select(m => (m.Value, Affixes(translated, m))));
            }
            available.RemoveAt(found);
        }
        return true;
    }

    /// <summary>
    /// Możliwe wartości zapisu liczby w postaci kanonicznej (bez separatorów tysięcy,
    /// kropka dziesiętna). „1,000” to po angielsku tysiąc, ale „1.000” po polsku też —
    /// niejednoznaczny zapis daje obie interpretacje.
    /// </summary>
    private static IEnumerable<string> Interpretations(string token)
    {
        var compact = token.Replace(" ", string.Empty).Replace(" ", string.Empty).Replace(" ", string.Empty);
        var groups = compact.Split(['.', ','], StringSplitOptions.None);
        if (groups.Length == 1)
        {
            yield return compact;
            yield break;
        }

        var separators = compact.Where(static c => c is '.' or ',').ToArray();
        var thousandsShape = groups[0].Length is >= 1 and <= 3 && groups.Skip(1).All(static g => g.Length == 3);

        // Jeden rodzaj separatora w kształcie tysięcy: „1,000”, „1.000.000”.
        if (thousandsShape && separators.Distinct().Count() == 1)
            yield return string.Concat(groups);

        // Ostatni separator jako dziesiętny, wcześniejsze jako tysiące: „2.5”, „2,5”, „1,234.5”.
        var integerPart = string.Concat(groups[..^1]);
        yield return integerPart + "." + groups[^1];
    }

    private static bool LooksUntranslated(string source, string translated)
    {
        if (!string.Equals(CollapseWhitespace(source), CollapseWhitespace(translated), StringComparison.OrdinalIgnoreCase))
            return false;

        var words = Word.Matches(source).Select(static m => m.Value).ToList();
        return words.Count >= UntranslatedMinWords && words.Any(EnglishFunctionWords.Contains);
    }

    private static string CollapseWhitespace(string text)
    {
        var builder = new StringBuilder(text.Length);
        var pendingSpace = false;
        foreach (var c in text.Trim())
        {
            if (char.IsWhiteSpace(c))
            {
                pendingSpace = true;
                continue;
            }
            if (pendingSpace) builder.Append(' ');
            pendingSpace = false;
            builder.Append(c);
        }
        return builder.ToString();
    }

    /// <summary>Nazwy flag w znaczniku cache (stabilne — zapisywane na dysku).</summary>
    internal static string ToMarker(TranslationQualityFlags flags)
    {
        var names = new List<string>(4);
        if (flags.HasFlag(TranslationQualityFlags.Empty)) names.Add("empty");
        if (flags.HasFlag(TranslationQualityFlags.NumbersChanged)) names.Add("numbers");
        if (flags.HasFlag(TranslationQualityFlags.KeysChanged)) names.Add("keys");
        if (flags.HasFlag(TranslationQualityFlags.Untranslated)) names.Add("untranslated");
        if (flags.HasFlag(TranslationQualityFlags.Runaway)) names.Add("runaway");
        return string.Join(',', names);
    }

    internal static TranslationQualityFlags FromMarker(string marker)
    {
        var flags = TranslationQualityFlags.None;
        foreach (var name in marker.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            flags |= name.ToLowerInvariant() switch
            {
                "empty" => TranslationQualityFlags.Empty,
                "numbers" => TranslationQualityFlags.NumbersChanged,
                "keys" => TranslationQualityFlags.KeysChanged,
                "untranslated" => TranslationQualityFlags.Untranslated,
                "runaway" => TranslationQualityFlags.Runaway,
                // Nieznana nazwa (nowsza wersja aplikacji) — sam znacznik „qa=” i tak
                // oznacza wpis do ponownego tłumaczenia (TranslationCacheContext).
                _ => TranslationQualityFlags.None,
            };
        }
        return flags;
    }
}

/// <summary>
/// Dostawca, któremu opłaca się dać drugą szansę na ten sam tekst: model językowy
/// odpowiada niedeterministycznie, więc ponowne zapytanie często naprawia zgubioną liczbę
/// czy nieprzetłumaczone zdanie. Klasyczni tłumacze (DeepL, Azure, Google) zwróciliby to
/// samo — ponowienie byłoby tylko zapłaconym duplikatem, więc go nie implementują.
/// </summary>
public interface IRetryableTranslationProvider : ITranslationProvider;
