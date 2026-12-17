using System.Runtime.InteropServices.WindowsRuntime;
using GameTranslatorOverlay.Core.Ocr;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using OcrResult = GameTranslatorOverlay.Core.Ocr.OcrResult;
using OcrLine = GameTranslatorOverlay.Core.Ocr.OcrLine;
using OcrWord = GameTranslatorOverlay.Core.Ocr.OcrWord;

namespace GameTranslatorOverlay.App.Ocr;

/// <summary>
/// Systemowe OCR Windows (Windows.Media.Ocr). Zero pobierania modeli —
/// korzysta z pakietów językowych zainstalowanych w systemie.
/// Uwaga: to API nie zwraca poziomu pewności rozpoznania.
/// </summary>
public sealed class WindowsOcrProvider : IOcrProvider
{
    // Silnik per język tworzony raz: tworzenie go przy każdym przebiegu live (co ~600 ms)
    // kosztowało czas i było podejrzanym o sporadyczne puste wyniki. WinRT OcrEngine nie
    // deklaruje bezpieczeństwa wątkowego, więc wywołania na tym samym silniku serializujemy.
    private readonly Dictionary<string, (OcrEngine Engine, SemaphoreSlim Gate)> _engines = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _enginesLock = new();
    private const long BandRetryBackoffMs = 2000;
    private long _bandRetryAfter;
    private long _labelRetryAfter;

    public string Name => "Windows OCR";

    public int MaxImageDimension { get; } = (int)OcrEngine.MaxImageDimension;

    public IReadOnlyList<string> AvailableLanguages =>
        OcrEngine.AvailableRecognizerLanguages.Select(static l => l.LanguageTag).ToList();

    public bool IsLanguageAvailable(string languageTag) => FindLanguage(languageTag) is not null;

    private static Language? FindLanguage(string languageTag)
    {
        var available = OcrEngine.AvailableRecognizerLanguages;

        var exact = available.FirstOrDefault(l => l.LanguageTag.Equals(languageTag, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;

        // „en” dopasowuje „en-US”, „en-GB” itd. — i odwrotnie.
        var requestedPrimary = languageTag.Split('-')[0];
        return available.FirstOrDefault(l =>
            l.LanguageTag.Split('-')[0].Equals(requestedPrimary, StringComparison.OrdinalIgnoreCase));
    }

    private (OcrEngine Engine, SemaphoreSlim Gate) GetEngine(string languageTag)
    {
        var language = FindLanguage(languageTag) ?? throw new OcrLanguageNotAvailableException(languageTag);
        lock (_enginesLock)
        {
            if (_engines.TryGetValue(language.LanguageTag, out var cached))
            {
                return cached;
            }
            var engine = OcrEngine.TryCreateFromLanguage(language) ?? throw new OcrLanguageNotAvailableException(languageTag);
            var entry = (engine, new SemaphoreSlim(1, 1));
            _engines[language.LanguageTag] = entry;
            return entry;
        }
    }

    public async Task<OcrResult> RecognizeAsync(OcrBitmap bitmap, string languageTag, CancellationToken cancellationToken = default)
    {
        var (engine, gate) = GetEngine(languageTag);
        var language = engine.RecognizerLanguage;

        if (bitmap.Width > MaxImageDimension || bitmap.Height > MaxImageDimension)
        {
            throw new ArgumentException(
                $"Obraz {bitmap.Width}×{bitmap.Height} px przekracza limit silnika OCR ({MaxImageDimension} px). " +
                "Zmniejsz obraz przed rozpoznaniem.", nameof(bitmap));
        }

        cancellationToken.ThrowIfCancellationRequested();

        var lines = await RecognizeLinesAsync(engine, gate, bitmap, cancellationToken).ConfigureAwait(false);
        if (OcrBands.ShouldRetry(bitmap.Width, bitmap.Height, lines.Count) && Environment.TickCount64 >= Interlocked.Read(ref _bandRetryAfter))
        {
            Interlocked.Exchange(ref _bandRetryAfter, Environment.TickCount64 + BandRetryBackoffMs);
            foreach (var count in OcrBands.RetryCounts)
            {
                var parts = new List<(OcrBand, IReadOnlyList<OcrLine>)>();
                foreach (var band in OcrBands.Plan(bitmap.Width, bitmap.Height, count))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    parts.Add((band, await RecognizeLinesAsync(engine, gate, OcrBands.Crop(bitmap, band.Rect), cancellationToken).ConfigureAwait(false)));
                }
                var merged = OcrBands.Merge(parts);
                if (merged.Count > 0)
                {
                    lines = merged;
                    Interlocked.Exchange(ref _bandRetryAfter, 0);
                    break;
                }
            }
        }

        // Only one bounded crop per pass, and throttle it on animated backgrounds.
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref _labelRetryAfter);
        if (now >= last && lines.Count > 0 && (bitmap.Width >= 420 || bitmap.Height >= 120)
            && SelectiveOcr.Plan(lines, bitmap.Width, bitmap.Height, MaxImageDimension) is { } retry
            && Interlocked.CompareExchange(ref _labelRetryAfter, now + 450, last) == last)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var crop = OcrBands.Crop(bitmap, retry.Crop);
            if (retry.Factor > 1) crop = Capture.ScreenCapture.Rescale(crop, retry.Factor);
            var alternatives = await RecognizeLinesAsync(engine, gate, crop, cancellationToken).ConfigureAwait(false);
            var original = lines[retry.Index];
            var better = SelectiveOcr.Choose(original, alternatives, retry.Crop, retry.Factor);
            if (!ReferenceEquals(original, better))
            {
                var refined = lines.ToArray();
                refined[retry.Index] = better;
                lines = refined;
            }
        }
        return new OcrResult(lines, language.LanguageTag);
    }

    private static async Task<IReadOnlyList<OcrLine>> RecognizeLinesAsync(
        OcrEngine engine, SemaphoreSlim gate, OcrBitmap bitmap, CancellationToken cancellationToken)
    {
        using var softwareBitmap = SoftwareBitmap.CreateCopyFromBuffer(
            bitmap.PixelsBgra32.AsBuffer(), BitmapPixelFormat.Bgra8, bitmap.Width, bitmap.Height);

        Windows.Media.Ocr.OcrResult recognized;
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            recognized = await engine.RecognizeAsync(softwareBitmap).AsTask(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }

        var lines = new List<OcrLine>(recognized.Lines.Count);
        var angle = recognized.TextAngle;
        foreach (var line in recognized.Lines)
        {
            var words = line.Words
                .Select(w => new OcrWord(w.Text, OcrGeometry.Unrotate(
                    w.BoundingRect.X, w.BoundingRect.Y, w.BoundingRect.Width, w.BoundingRect.Height,
                    angle, bitmap.Width, bitmap.Height)))
                .ToList();
            if (words.Count == 0) continue;

            var box = words.Aggregate(default(RectPx), static (acc, w) => acc.Union(w.Box));
            lines.Add(new OcrLine(line.Text, box, words));
        }
        return lines;
    }

}
