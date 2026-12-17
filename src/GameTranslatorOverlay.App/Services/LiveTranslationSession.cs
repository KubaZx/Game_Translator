using System.Diagnostics;
using System.IO;
using GameTranslatorOverlay.App.Capture;
using GameTranslatorOverlay.App.Interop;
using GameTranslatorOverlay.Core.Ocr;
using GameTranslatorOverlay.Core.Profiles;
using GameTranslatorOverlay.Core.Text;
using GameTranslatorOverlay.Core.Translation;
using GameTranslatorOverlay.Core.Usage;
using GameTranslatorOverlay.Core.Vision;
using GameTranslatorOverlay.Core.Windows;
using Microsoft.Extensions.Logging;

namespace GameTranslatorOverlay.App.Services;

public sealed record LiveDisplayBlock(
    string Key, RectPx ScreenBox, string TranslatedText, int LineHeight = 0, int ColorRgb = -1,
    int BackgroundRgb = -1, int OutlineRgb = -1, BackgroundTexture? Texture = null)
{
    public GlyphCover? Cover { get; init; }

    public bool PreservesValue { get; init; }
    public bool SameAsSource { get; init; }

    public TranslationQualityFlags QualityIssues { get; init; }
}

/// <summary>
/// Lokalne metryki jednego zakonczonego OCR, bez tekstu i pikseli. CaptureToUpdateMs
/// mierzy wiek klatki do przygotowania aktualizacji, NIE czas od pojawienia sie
/// tekstu w grze ani opoznienie prezentacji nakladki przez WPF.
/// </summary>
public sealed record LiveFrameDiagnostics(
    double CaptureToUpdateMs,
    long CaptureMs, long OcrMs, long TranslateMs,
    int OcrWidth, int OcrHeight, int RawLines, int RecognizedBlocks,
    int ReusedBlocks, int RetainedBlocks, int DisplayedBlocks,
    bool PartialOcr, bool SceneCut, bool WhiffSuspected, bool UsedScreenFallback)
{
    // Task completion is observed separately from synchronous scene checks.
    // It includes OCR setup/continuation scheduling, not only the native engine.
    public double? OcrOperationMs { get; init; }
    public int OcrSceneChecks { get; init; }
    public double GlyphCoverMs { get; init; }
    public double GlyphCoverWaitMs { get; init; }
    public double OcrSceneCheckMs { get; init; }
    public int TranslationSceneChecks { get; init; }
    public double TranslationSceneCheckMs { get; init; }
    public bool GraphicsCapture { get; init; }
    public int FastTracks { get; init; }
    public double FastTrackMs { get; init; }
    public int LostReads { get; init; }
    public int LostRecovered { get; init; }
    public double LostReadMs { get; init; }
    public double LostReadTotalMs { get; init; }
}

public sealed record LiveUpdate(
    string StatusLine,
    IReadOnlyList<LiveDisplayBlock>? Blocks = null,
    string? SubtitleText = null,
    RectPx WindowBounds = default,
    bool ClearOverlay = false,
    bool Stopped = false,
    bool HideOverlay = false,
    LiveFrameDiagnostics? Diagnostics = null)
{
    public bool ClearSubtitle { get; init; }
    public bool PreserveSubtitleLifetime { get; init; }
    public bool SubtitleQualityWarning { get; init; }

    public bool ReadingScreen { get; init; }

    /// <summary>
    /// Komunikat dla gracza w nakładce (błąd dostawcy, Cache-only, start/stop live) —
    /// już przepuszczony przez <see cref="OverlayNoticePolicy"/> sesji; null = brak.
    /// </summary>
    public OverlayNotice? Notice { get; init; }
}

public sealed class LiveSessionOptions
{
    public double Fps { get; init; } = 6;

    /// <summary>
    /// Ułamek zmienionych komórek, od którego klatka liczy się jako „zmieniona”.
    /// Domyślnie 0 — KAŻDA komórka ze zmianą ponad próg jasności budzi przetwarzanie:
    /// w grze ze statycznym obrazem krótka linijka dialogu zmienia ledwie 2–5 komórek
    /// i przy dawnym progu 0.02 (26 komórek) w ogóle nie była zauważana.
    /// Filtrem szumu jest próg jasności per komórka (cellDelta), nie ułamek komórek.
    /// </summary>
    public double ChangeThreshold { get; init; }

    public TimeSpan StabilityDelay { get; init; } = TimeSpan.FromMilliseconds(250);

    public TimeSpan QuickStabilityDelay { get; init; } = TimeSpan.FromMilliseconds(160);

    /// <summary>
    /// Przy ciągłych zmianach (animowane tło) przetwarzaj mimo braku stabilizacji.
    /// W żywej grze 3D szum sceny stale przekracza <see cref="ChangeThreshold"/>,
    /// więc to ten interwał wyznacza faktyczne tempo tłumaczenia (zmierzono na PoE2).
    /// </summary>
    public TimeSpan ForcedProcessInterval { get; init; } = TimeSpan.FromMilliseconds(600);

    /// <summary>
    /// Powyżej tego ułamka MOCNO zmienionych komórek scena jest „w ruchu” (gracz
    /// biegnie, kamera płynie) — tłumaczenie czeka, aż obraz się uspokoi.
    /// Pomiar na żywym PoE2: normalna gra (łącznie z biegiem po izometrycznej mapie)
    /// nie przekracza ~9% — próg łapie tylko prawdziwe cięcia i przejścia scen.
    /// </summary>
    public double MotionThreshold { get; init; } = 0.12;

    /// <summary>
    /// Limit odraczania OCR od wykrycia ruchu albo rozpoczęcia odczytu podczas ruchu.
    /// Krótka spokojna próbka nie zeruje oczekiwania: sekwencja ruch/ruch/spokój
    /// resetowała dawny licznik i potrafiła blokować OCR przez cały test 10 s.
    /// Przetwarzamy przy pierwszej próbce po terminie; capture, OCR i tłumaczenie
    /// mają własny koszt, więc nie jest to limit opóźnienia widocznej nakładki.
    /// </summary>
    public TimeSpan MaxMotionPause { get; init; } = TimeSpan.FromMilliseconds(2500);

    /// <summary>
    /// Ile kolejnych przebiegów OCR może nie widzieć bloku, zanim blok zniknie
    /// z nakładki. Chroni przed czknięciami Windows OCR (pusty wynik na
    /// niezmienionej scenie), które bez łaski migają całą nakładką.
    /// </summary>
    public int BlockMissGrace { get; init; } = 2;

    /// <summary>
    /// Ułamek zmienionych komórek, od którego klatkę traktujemy jak cięcie sceny —
    /// wtedy okres łaski nie obowiązuje i nieobecne bloki znikają od razu.
    /// </summary>
    public double SceneCutThreshold { get; init; } = 0.55;

    /// <summary>
    /// Górna granica ponownych przebiegów po podejrzeniu czknięcia OCR (pusty/uszczuplony
    /// wynik na scenie, która wg detektora się nie zmieniła). W grze ze statycznym obrazem
    /// nic innego nie obudziłoby pętli — bez powtórki przegapiona kwestia przepada na zawsze.
    /// </summary>
    public int MaxWhiffRetries { get; init; } = 2;

    /// <summary>
    /// Bezpiecznik ostateczny dla scen bez ruchu: pełny przebieg OCR co ten interwał,
    /// nawet gdy detektor zmian milczy (łapie zmiany zbyt subtelne dla siatki jasności
    /// oraz czknięcia OCR, które przetrwały powtórki). Zero = wyłączony.
    /// </summary>
    public TimeSpan StaticRescanInterval { get; init; } = TimeSpan.FromSeconds(4);

    /// <summary>
    /// Diagnostyka (tylko narzędzia dev): katalog, do którego trafia PNG klatki,
    /// gdy pełny przebieg OCR zwróci zero bloków mimo wyświetlanej nakładki.
    /// W aplikacji zawsze null — nic nie ląduje na dysku.
    /// </summary>
    public string? DebugFrameDumpDir { get; init; }

    /// <summary>Metryki tylko dla narzedzi dev; aplikacja nie zbiera ani nie zapisuje raportu.</summary>
    public bool EnableDiagnostics { get; init; }

    public double OcrUpscale { get; init; }

    /// <summary>False, gdy profil jawnie wyłączył automatyczne powiększanie małych wycinków.</summary>
    public bool AllowAutoUpscale { get; init; } = true;

    /// <summary>
    /// Wspólny z oknem aplikacji rejestr pokazanych komunikatów nakładki. Sesja dopisuje
    /// do niego własne komunikaty i odrzuca ich odczyty OCR (filtr anty-sprzężeniowy).
    /// </summary>
    public OverlayNoticeEcho? NoticeEcho { get; init; }

    public Func<bool> BuildGlyphCovers { get; init; } = static () => true;

    public Func<bool> RenderGlyphCovers { get; init; } = static () => true;

    public bool DetectInlineIcons { get; init; } = true;

    public Func<bool> HoldTypingPrefixes { get; init; } = static () => true;

    public Func<bool> IdentityEchoSafe { get; init; } = static () => true;

    public TimeSpan TypingPrefixSettleTime { get; init; } = TimeSpan.FromMilliseconds(900);

    public TimeSpan TypingPrefixHoldLimit { get; init; } = TimeSpan.FromSeconds(8);

    public bool TrackCoveredBlocks { get; init; } = true;

    public double TrackMaxShiftPx { get; init; } = 72;

    public double MotionFps { get; init; } = 10;

    public bool UseGraphicsCapture { get; init; } = true;
    public IReadOnlyList<GameZone> Zones { get; init; } = [];
    public bool WindowOnly { get; init; }

    public int? GameProcessId { get; init; }

    public bool TrackSignTilt { get; init; } = Environment.GetEnvironmentVariable("GTO_TRACK_SIGN_TILT") == "1";
    public Func<bool> SubtitleMode { get; init; } = static () => false;

    public bool PreferGraphicsCapture { get; init; }

    public bool RequireGameVisible { get; init; } = true;

    public TimeSpan EarlyKnownReadDelay { get; init; } = TimeSpan.FromMilliseconds(80);

    public double FastTrackFps { get; init; } = 30;

    public TimeSpan TrackedMotionPause { get; init; } = TimeSpan.FromMilliseconds(900);

    public bool ReadLostBlocks { get; init; } = true;

    public IOcrProvider? LostReadOcr { get; init; }

    public bool ConfirmUnknownReadings { get; init; } = true;

    public IReadOnlyList<GameTranslatorOverlay.Core.Profiles.RelativeRegion> IgnoreRegions { get; init; } = [];
}

/// <summary>
/// Tryb live: cykliczne przechwytywanie wybranego okna, tanie wykrywanie zmian
/// (siatka jasności), OCR dopiero po ustabilizowaniu obrazu, tłumaczenie przez
/// aktualny pipeline. OCR i stan sceny obsluguje jedna petla. Do dwoch tlumaczen
/// moze trwac jednoczesnie, gdy zmieni sie widok; probki obrazu pilnuja aktualnosci.
/// Nieaktualny wynik nie wraca
/// na nakladke, nawet jesli odpowiedz dostawcy dociera po zmianie widoku.
/// Pozycje bloków trzymane są względem okna gry — przesunięcie okna bez zmiany
/// treści aktualizuje nakładkę bez ponownego OCR. Zero ingerencji w okno gry.
/// </summary>
public sealed class LiveTranslationSession(
    TranslationOrchestrator orchestrator,
    IOcrProvider ocrProvider,
    IntPtr gameWindowHandle,
    LiveSessionOptions options,
    Action<LiveUpdate> onUpdate,
    ILogger logger) : IDisposable
{
    private readonly CancellationTokenSource _cts = new();

    private bool IsOriginalWindow() => NativeMethods.IsWindow(gameWindowHandle)
        && (options.GameProcessId is not { } expected
            || NativeMethods.GetWindowThreadProcessId(gameWindowHandle, out var actual) != 0 && actual == expected);
    private readonly Lock _lifetimeGate = new();
    private bool _disposed;
    private readonly BoundedTranslationWork<IReadOnlyList<TranslationOutcome>> _translationWork = new(2);
    private sealed class SceneSupersededException : Exception;
    private readonly Dictionary<string, LiveOverlayBlock> _displayed = [];
    private sealed record BlockFingerprint(RectPx SourceBox, RectPx FrameRect, TextRegionFingerprint Image);
    private readonly Dictionary<string, BlockFingerprint> _blockFingerprints = [];
    private readonly NoiseAwareChangeDetector _changeDetector = new();
    private byte[]? _gridBuffer;
    private LuminanceGrid? _previousGrid;
    private RectPx? _pendingDirtyRegion;
    private double _peakChangedFraction;
    private TimeSpan _lastProcessedAt;
    private readonly FullScanSchedule _fullScans = new(options.StaticRescanInterval);
    private int _whiffRetries;
    private bool _whiffRetryRequested;

    private readonly LiveReadingStabilizer _readings = new();
    private readonly LiveSubtitleContent _subtitleContent = new();
    private bool _readingRetryRequested;
    private sealed record HeldPrefix(int Letters, TimeSpan LettersSince, TimeSpan FirstSeen);
    private const double CatchUpReach = 2.5;
    private double CatchUpRadius => options.TrackMaxShiftPx * CatchUpReach;
    private bool RendersPatches => options.RenderGlyphCovers();
    private const double CatchUpScaleLow = 0.84;
    private const double CatchUpScaleHigh = 1.2;
    private const double ScaledSearchWorkReach = 72;
    private sealed record TrackState(
        GlyphCover Cover, float[] Signature, int Absences = 0, int VelocityX = 0, int VelocityY = 0, bool Moving = false, double LineHeight = 0);
    private readonly Dictionary<string, RectPx> _captureBoxes = new(StringComparer.Ordinal);
    private bool _lastCaptureFallback;
    private GraphicsCaptureSource? _graphicsCapture;
    private bool _graphicsCaptureUnavailable;
    private bool _graphicsCaptureAnnounced;
    private long _continuingMotionTimestamp;
    private bool _graphicsPreferred;
    private bool _captureInitialized;
    private readonly CaptureRoute _route = new();
    private readonly GraphicsFrameTrust _graphicsTrust = new();
    private readonly EarlyReadGate _earlyRead = new(options.EarlyKnownReadDelay);
    private EarlyCarry? _earlyCarry;
    private bool _windowUnavailable;
    private bool _busyPause;
    private long _processingPipeline;
    private long _captureStarted;
    private bool _partialMeasured;
    private readonly GamePauseGate _pauseGate = new();
    private readonly LiveFailureBackoff _backoff = new();
    private readonly LiveErrorTally _errors = new();
    private readonly long _startedTimestamp = Stopwatch.GetTimestamp();
    private CaptureSourceKind _lastSource;
    private LiveStopReason _stopReason = LiveStopReason.UserStop;
    private string? _stopDetail;
    private bool _captureThrew;
    private long _fastTrackFrame;
    private long _capturedGraphicsFrame = -1;
    private TimeSpan _lastFastTrackAt;
    private bool _lastFrameMoving;
    private readonly Dictionary<string, TrackState> _tracks = new(StringComparer.Ordinal);
    private sealed record LostReadResult(LostTextFound? Found, double OcrMs, double TotalMs);
    private sealed record LostRead(Task<LostReadResult> Read, CancellationTokenSource Cancel, GlyphCover Cover, long Generation);
    private const int LostReadsPerSecond = 4;
    private const int LostReadsPerBlock = 2;
    private static readonly TimeSpan LostReadWait = TimeSpan.FromMilliseconds(300);
    private readonly LostTextReads<LostRead> _lostReads = new(LostReadsPerSecond, LostReadsPerBlock, LostReadWait);
    private readonly List<Task> _releasedLostReads = [];
    private readonly Dictionary<string, TimeSpan> _movedAt = new(StringComparer.Ordinal);
    private static readonly TimeSpan RecentMotion = TimeSpan.FromMilliseconds(600);
    private int _diagnosticLostReads;
    private int _diagnosticLostRecovered;
    private double _diagnosticLostReadMs;
    private double _diagnosticLostReadTotalMs;
    private TimeSpan? _lastTrackedMotion;
    private TimeSpan? _lastAnimatedRefill;
    private readonly HashSet<string> _presentByTracking = new(StringComparer.Ordinal);
    private readonly HashSet<string> _confirmedAtCapture = new(StringComparer.Ordinal);
    private bool _frameCapturedInMotion;

    private bool _motionDuringProcessing;
    private readonly Dictionary<string, TimeSpan> _firstReadings = new(StringComparer.Ordinal);
    private static readonly TimeSpan FirstReadingLifetime = TimeSpan.FromSeconds(5);

    private bool TracksBlocks => options.TrackCoveredBlocks && options.BuildGlyphCovers();

    private TimeSpan MotionPause => TracksBlocks && !_lastCaptureFallback ? options.TrackedMotionPause : options.MaxMotionPause;
    private readonly Dictionary<string, HeldPrefix> _heldPrefixes = new(StringComparer.Ordinal);

    private const double JitterSimilarityThreshold = 0.5;
    private const double JitterOverlapFraction = 0.5;
    private const double TextureChangeThreshold = 12.0;

    /// <summary>
    /// Duchy: bloki zdjęte z nakładki (OCR gubił je kilka przebiegów z rzędu nad grafiką).
    /// Nowy odczyt w ich miejscu wskrzesza ducha zamiast tworzyć blok od zera z pierwszym
    /// lepszym śmieciowym odczytem i innym rozmiarem — koniec skaczących dymków.
    /// </summary>
    private readonly Dictionary<string, (LiveOverlayBlock Block, TimeSpan DroppedAt, bool InSubtitle, bool PixelEvidence)> _ghosts = new(StringComparer.Ordinal);
    private static readonly TimeSpan GhostLifetime = TimeSpan.FromSeconds(10);
    private TimeSpan _cycleTime;
    private RectPx _lastEmittedBounds;
    private bool _warnedAboutScreenFallback;
    private readonly LiveSceneValidity _sceneValidity = new(options.SceneCutThreshold, options.MotionThreshold);
    private readonly HashSet<string> _invalidatedTranslations = new(StringComparer.OrdinalIgnoreCase);
    private bool _refreshAfterBusyChanges;
    private readonly MotionProcessDeadline _motionDeadline = new(options.MaxMotionPause);
    private Task? _loop;
    private int _diagnosticSceneChecks;
    private int _diagnosticFastTracks;
    private double _diagnosticFastTrackMs;
    private double _diagnosticSceneCheckMs;
    private sealed record PendingTextArea(string Key, RectPx Box, int TextRgb, int BackgroundRgb);

    private sealed record EarlyRead(
        OcrResult Ocr, double OcrMs, IReadOnlyDictionary<string, TranslationOutcome?> Probe, bool LocalOnly, long PipelineVersion);

    private sealed record EarlyCarry(
        OcrBitmap Frame, OcrBitmap? Native, double ScaleBack, RectPx Region, bool Partial, RectPx FrameRect,
        EarlyRead Read, TimeSpan At, long CaptureStarted, long CaptureMs, bool ScreenFallback);

    private static readonly TimeSpan EarlyCarryGrace = TimeSpan.FromMilliseconds(250);
    private readonly List<PendingTextArea> _pendingTextAreas = [];
    private bool _pendingTextGone;
    private byte[]? _presenceRowBuffer;
    private readonly HashSet<string> _pixelsUnchangedAtCapture = new(StringComparer.Ordinal);
    private readonly HashSet<string> _presentAtCapture = new(StringComparer.Ordinal);
    private readonly HashSet<string> _absenceSuspects = new(StringComparer.Ordinal);
    private RectPx? _processingRegion;

    // Chwila ostatniej zmiany obrazu zauważonej od startu bieżącego przetworzenia (także
    // przez kontrole sceny w trakcie OCR/tłumaczenia). Odświeżenie po zajętym przebiegu
    // liczy okno stabilności od niej, a nie od końca oczekiwania — ForceDirty kazałby
    // napisowi, który pojawił się w trakcie długiego tłumaczenia, czekać drugi raz.
    private TimeSpan? _lastObservedChangeAt;

    // Pomiar „zmiana → napis”: początek zmiany objętej bieżącym przetworzeniem.
    private readonly ChangeToTextTracker _changeToText = new();
    private TimeSpan? _processingChangeOrigin;

    // Klatka porzucona przed pokazaniem (nowa scena, zniknięty tekst): jej zmiana wciąż
    // czeka na napis, więc pomiar „zmiana → napis” biegnie od pierwotnej zmiany.
    private bool _frameDiscarded;

    // Lokalne sprawdzenia porzucone przez zmianę sceny. Nie należą do BoundedTranslationWork,
    // więc pętla czeka na nie osobno — Completion (na które czekają narzędzia dev przed
    // usunięciem danych) nie może się skończyć przy otwartym zapytaniu do bazy.
    private readonly List<Task> _abandonedLocalLookups = [];

    // Komunikaty dla gracza w nakładce: polityka (powtórki, waga, zbiorcze Cache-only)
    // należy do pętli sesji i dostaje jej zegar — bez zegara systemowego.
    private readonly OverlayNoticePolicy _notices = new();

    private readonly LiveCorrectionInbox _corrections = new();
    private long _correctionRevision;

    public bool IsRunning => _loop is { IsCompleted: false };

    /// <summary>Pozwala narzedziom dev zaczekac na zakonczenie przed usunieciem ich danych.</summary>
    public Task Completion => _loop ?? Task.CompletedTask;

    public void Start()
    {
        lock (_lifetimeGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_loop is not null) return;
            orchestrator.CorrectionSaved += _corrections.Post;
            _loop = Task.Run(() => LoopAsync(_cts.Token));
        }
    }

    public void Stop()
    {
        lock (_lifetimeGate)
        {
            if (!_disposed) _cts.Cancel();
        }
    }

    public void Dispose()
    {
        lock (_lifetimeGate)
        {
            if (_disposed) return;
            _disposed = true;
            _cts.Cancel();
            _ = DisposeAfterCompletionAsync(_loop ?? Task.CompletedTask);
        }
    }

    private async Task DisposeAfterCompletionAsync(Task completion)
    {
        try { await completion.ConfigureAwait(false); }
        catch (Exception) { /* Completion is observed; the loop reports its own errors. */ }
        _cts.Dispose();
    }

    /// <summary>
    /// Przepuszcza komunikat przez politykę sesji. Przyjęty trafia od razu do filtra
    /// anty-sprzężeniowego — następny OCR nie może wysłać go do dostawcy jako tekstu gry.
    /// </summary>
    private OverlayNotice? AcceptNotice(OverlayNotice? candidate, TimeSpan now)
    {
        if (candidate is null || !_notices.Offer(candidate, now)) return null;
        RememberNotice(candidate);
        return candidate;
    }

    private void RememberNotice(OverlayNotice? notice)
    {
        if (notice is not null) options.NoticeEcho?.Remember(notice.Text);
    }

    private void EmitStopped(string statusLine, Stopwatch clock, LiveStopReason reason, string? detail = null)
    {
        _stopReason = reason;
        _stopDetail = detail;
        onUpdate(new LiveUpdate(statusLine, ClearOverlay: true, Stopped: true)
        {
            Notice = AcceptNotice(OverlayNotices.LiveStoppedBecause(reason, detail), clock.Elapsed),
        });
    }

    private TimeSpan SessionElapsed => Stopwatch.GetElapsedTime(_startedTimestamp);

    private void ReportSwallowed(LiveErrorCategory category, Exception exception)
    {
        if (_errors.Record(category, exception.GetType()))
            logger.LogWarning("Live: pominięty wyjątek w kategorii {Category} ({Type}) — kolejne tej kategorii tylko w podsumowaniu sesji",
                category, exception.GetType().Name);
    }

    private GameVisibilityState ReadGameVisibility()
    {
        if (!options.RequireGameVisible) return GameVisibilityState.Visible;
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero) return GameVisibilityState.Visible;
        var root = NativeMethods.GetAncestor(foreground, NativeMethods.GA_ROOT);
        if (root != IntPtr.Zero) foreground = root;
        if (foreground == gameWindowHandle) return GameVisibilityState.Visible;
        NativeMethods.GetWindowThreadProcessId(foreground, out var foregroundProcess);
        NativeMethods.GetWindowThreadProcessId(gameWindowHandle, out var gameProcess);
        var game = new WindowPlacement((int)gameProcess, ScreenCapture.GetWindowBounds(gameWindowHandle));
        var front = new WindowPlacement((int)foregroundProcess, ScreenCapture.GetWindowBounds(foreground));
        return GameVisibility.Evaluate(game, front);
    }

    private void EmitScreenFallbackWarning(string statusLine, Stopwatch clock, CancellationToken cancellationToken)
    {
        var window = ScreenCapture.GetWindowBounds(gameWindowHandle);
        var fullscreen = !window.IsEmpty && OverlayNotices.CoversWholeMonitor(window, Displays.FromRect(window).Bounds);
        if (!fullscreen)
        {
            Emit(new LiveUpdate(statusLine, WindowBounds: window)
            {
                Notice = AcceptNotice(OverlayNotices.ReadingScreen(), clock.Elapsed),
            }, cancellationToken);
            return;
        }
        logger.LogWarning("Gra zajmuje cały monitor i nie wspiera PrintWindow — zalecany tryb okna bez ramki");
        Emit(new LiveUpdate("⚠ Przełącz grę na okno bez ramki — pełny ekran utrudnia nakładkę. " + statusLine, WindowBounds: window)
        {
            Notice = AcceptNotice(OverlayNotices.ExclusiveFullscreen(), clock.Elapsed),
        }, cancellationToken);
    }

    private void Emit(LiveUpdate update, CancellationToken cancellationToken)
    {
        // Po zatrzymaniu sesji żadna aktualizacja nie może już malować po nakładce.
        if (cancellationToken.IsCancellationRequested && !update.Stopped) return;
        onUpdate(update with { ReadingScreen = _route.ReadsScreen(SessionElapsed) });
    }

    private IReadOnlyList<LiveDisplayBlock> BuildDisplayList(RectPx bounds) =>
        _displayed
            .Select(kv => new LiveDisplayBlock(
                kv.Key,
                kv.Value.WindowRelativeBox.Offset(bounds.X, bounds.Y),
                kv.Value.TranslatedText,
                kv.Value.LineHeight,
                kv.Value.ColorRgb,
                kv.Value.BackgroundRgb,
                kv.Value.OutlineRgb,
                kv.Value.Texture)
            {
                Cover = kv.Value.Cover,
                PreservesValue = kv.Value.PreservesValue,
                SameAsSource = IsIdentity(kv.Value),
                QualityIssues = kv.Value.QualityIssues,
            })
            .ToList();

    private bool AwaitsSecondReading(KeyedTextBlock candidate)
    {
        if (!options.ConfirmUnknownReadings || !orchestrator.HasCorpus) return false;
        if (orchestrator.CorpusIdentity(candidate.NormalizedText) is not null || orchestrator.IsExactCorpusText(candidate.NormalizedText))
            return false;
        foreach (var expired in _firstReadings.Where(r => _cycleTime - r.Value > FirstReadingLifetime).Select(r => r.Key).ToList())
            _firstReadings.Remove(expired);
        if (_firstReadings.Remove(candidate.NormalizedText)) return false;
        _firstReadings[candidate.NormalizedText] = _cycleTime;
        _readingRetryRequested = true;
        _pendingDirtyRegion = _pendingDirtyRegion?.Union(candidate.Block.Box) ?? candidate.Block.Box;
        return true;
    }

    private bool HoldsTypingPrefix(KeyedTextBlock candidate)
    {
        if (!options.HoldTypingPrefixes() || !orchestrator.IsCorpusPrefix(candidate.NormalizedText))
        {
            _heldPrefixes.Remove(candidate.Key);
            return false;
        }
        var letters = candidate.NormalizedText.Count(char.IsLetterOrDigit);
        if (_heldPrefixes.TryGetValue(candidate.Key, out var held))
        {
            var settled = letters <= held.Letters && _cycleTime - held.LettersSince >= options.TypingPrefixSettleTime;
            if (settled || _cycleTime - held.FirstSeen >= options.TypingPrefixHoldLimit)
            {
                _heldPrefixes.Remove(candidate.Key);
                return false;
            }
            if (letters > held.Letters) _heldPrefixes[candidate.Key] = held with { Letters = letters, LettersSince = _cycleTime };
        }
        else
        {
            _heldPrefixes[candidate.Key] = new HeldPrefix(letters, _cycleTime, _cycleTime);
        }
        _readingRetryRequested = true;
        _pendingDirtyRegion = _pendingDirtyRegion?.Union(candidate.Block.Box) ?? candidate.Block.Box;
        return true;
    }

    private static bool IsIdentity(LiveOverlayBlock block) =>
        block.SourceText.Length > 0
        && string.Equals(block.NormalizedTranslation, block.SourceText, StringComparison.OrdinalIgnoreCase);

    private IReadOnlyList<GlyphCover?> BuildCovers(
        OcrBitmap frame, IReadOnlyList<KeyedTextBlock> keyed, RectPx ocrRegion, double scaleBack,
        IReadOnlyList<(RectPx Box, GlyphCover? Cover)?> previous, bool allowSoft = true, bool patch = true)
    {
        var frameRect = new RectPx(0, 0, frame.Width, frame.Height);
        var covers = new GlyphCover?[keyed.Count];
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) };
        Parallel.For(0, keyed.Count, parallel, i =>
        {
            try
            {
                var block = keyed[i].Block;
                var sampleBox = GlyphCoverBuilder.ToSampleBox(GlyphCoverBuilder.CoverWindowBox(block), ocrRegion, scaleBack);
                var sampleLines = block.Lines.Select(l => GlyphCoverBuilder.ToSampleBox(l.Box, ocrRegion, scaleBack)).ToList();
                var region = GlyphCoverBuilder.SignatureRegion(sampleBox, sampleLines, frameRect);
                var signature = GlyphCoverBuilder.Signature(frame, region);
                var soft = false;
                if (previous[i] is { Cover: { } old } prior)
                {
                    var sameSize = Math.Abs(old.PatchWidth - region.Width * scaleBack) <= 3 * scaleBack
                        && Math.Abs(old.PatchHeight - region.Height * scaleBack) <= 3 * scaleBack;
                    var sameAnchor = Math.Abs(prior.Box.X - block.Box.X) <= 2 && Math.Abs(prior.Box.Y - block.Box.Y) <= 2
                        && Math.Abs(prior.Box.Right - block.Box.Right) <= 2 && Math.Abs(prior.Box.Bottom - block.Box.Bottom) <= 2;
                    var difference = GlyphCover.SignatureDifference(old.Signature, signature);
                    var settled = sameSize && sameAnchor && difference < GlyphCoverBuilder.StaticSignatureTolerance;
                    if (settled && !old.Soft && (old.HasPatch || !patch))
                    {
                        covers[i] = old;
                        return;
                    }
                    soft = allowSoft && !settled && sameSize && sameAnchor && difference < 40;
                }
                covers[i] = GlyphCoverBuilder.BuildForBlock(frame, block, ocrRegion, scaleBack, soft, patch) is { } built
                    ? built with { Signature = signature, Anchor = block.Box }
                    : null;
            }
            catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or InvalidOperationException or OverflowException)
            {
                ReportSwallowed(LiveErrorCategory.GlyphCover, ex);
                covers[i] = null;
            }
        });
        return covers;
    }

    private async Task LoopAsync(CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var stabilizer = new ChangeStabilizer(options.StabilityDelay, options.ForcedProcessInterval, options.QuickStabilityDelay);
        var interval = TimeSpan.FromSeconds(1.0 / Math.Clamp(options.Fps, 0.5, 30.0));
        var wasMinimized = false;

        try
        {
            if (!ocrProvider.IsLanguageAvailable(orchestrator.SourceLanguage))
            {
                EmitStopped(
                    $"Brak pakietu OCR dla języka „{orchestrator.SourceLanguage}” — tryb live zatrzymany.", clock,
                    LiveStopReason.MissingOcrPack, orchestrator.SourceLanguage);
                return;
            }

            LogSessionStarted();
            Emit(new LiveUpdate("Live: start — czekam na pierwszą klatkę.")
            {
                Notice = AcceptNotice(OverlayNotices.LiveStarted(), clock.Elapsed),
            }, cancellationToken);

            while (!cancellationToken.IsCancellationRequested)
            {
                var cycleStart = clock.Elapsed;

                if (!IsOriginalWindow())
                {
                    EmitStopped("Okno gry zostało zamknięte — tryb live zatrzymany.", clock, LiveStopReason.WindowClosed);
                    return;
                }

                if (NativeMethods.IsIconic(gameWindowHandle))
                {
                    if (!wasMinimized)
                    {
                        wasMinimized = true;
                        ResetSceneState(stabilizer);
                        Emit(new LiveUpdate("Gra zminimalizowana — nakładka ukryta, czekam na powrót.",
                            ClearOverlay: true), cancellationToken);
                    }
                    await Task.Delay(interval, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (wasMinimized)
                {
                    wasMinimized = false;
                    stabilizer.ForceDirty(clock.Elapsed);
                }

                if (_busyPause)
                {
                    ResetSceneState(stabilizer);
                    _busyPause = false;
                }
                switch (_pauseGate.Observe(ReadGameVisibility()))
                {
                    case GamePauseTransition.Paused:
                        ResetSceneState(stabilizer);
                        Emit(new LiveUpdate("Live wstrzymany — gra w tle", ClearOverlay: true, HideOverlay: true), cancellationToken);
                        break;
                    case GamePauseTransition.Resumed:
                        stabilizer.ForceDirty(clock.Elapsed);
                        Emit(new LiveUpdate("Live: gra wróciła na pierwszy plan — wznawiam.", Blocks: [],
                            WindowBounds: ScreenCapture.GetWindowBounds(gameWindowHandle)), cancellationToken);
                        break;
                }
                if (_pauseGate.IsPaused)
                {
                    await Task.Delay(interval < PausedPollInterval ? interval : PausedPollInterval, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                try
                {
                    await ApplyCorrectionsAsync(clock, cancellationToken).ConfigureAwait(false);
                    var (changedFraction, strongFraction, significantFraction, processed) = await RunCycleAsync(
                        stabilizer, clock, cancellationToken).ConfigureAwait(false);

                    _backoff.RecordSuccess();
                    _captureThrew = false;
                    if (!processed)
                    {
                        Emit(new LiveUpdate(
                            $"Live: obserwuję (zmiana {changedFraction:P0}, istotne {significantFraction:P0}, mocne {strongFraction:P0}, bloki {_displayed.Count})."),
                            cancellationToken);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException)
                {
                    // Przebudowa pipeline'u (zmiana ustawień w trakcie tłumaczenia) anulowała
                    // epokę — to NIE jest stop sesji. Pomijamy klatkę; następny cykl pójdzie
                    // już przez nowy pipeline. Bez tego rozróżnienia każda zmiana comboboxa
                    // podczas live po cichu zabijała całą pętlę.
                    WithdrawProvisional(_displayed.Where(static p => p.Value.Provisional).Select(static p => p.Key).ToList(),
                        "Live: ustawienia zmienione w trakcie klatki — wznawiam z nowym pipeline'em.", cancellationToken);
                    _fullScans.RequestAfterPipelineChange(clock.Elapsed, orchestrator.PipelineVersion);
                    Emit(new LiveUpdate("Live: ustawienia zmienione w trakcie klatki — wznawiam z nowym pipeline'em."),
                        cancellationToken);
                }
                catch (Exception ex)
                {
                    // Pojedyncza czkawka (SQLITE_BUSY, przejściowy błąd WinRT/GDI) nie może
                    // ubić wielogodzinnej sesji — pomijamy klatkę i jedziemy dalej.
                    var captureFailure = _captureThrew;
                    _captureThrew = false;
                    var step = _backoff.RecordFailure(clock.Elapsed);
                    logger.LogWarning(ex, "Błąd cyklu live (kolejny z rzędu: {Count}, trwa {Seconds:0.0} s z {Limit:0} s)",
                        _backoff.Failures, _backoff.FailingFor(clock.Elapsed).TotalSeconds, LiveFailureBackoff.StopAfter.TotalSeconds);
                    WithdrawProvisional(_displayed.Where(static p => p.Value.Provisional).Select(static p => p.Key).ToList(),
                        "Live: pominięto klatkę z powodu błędu (szczegóły w logu).", cancellationToken);
                    if (step.Stop)
                    {
                        EmitStopped("Tryb live zatrzymany po serii błędów — szczegóły w logu diagnostycznym.", clock,
                            captureFailure ? LiveStopReason.CaptureError : LiveStopReason.ErrorSeries);
                        return;
                    }
                    Emit(new LiveUpdate("Live: pominięto klatkę z powodu błędu (szczegóły w logu)."), cancellationToken);
                    await Task.Delay(step.Delay, cancellationToken).ConfigureAwait(false);
                }

                var now = clock.Elapsed;
                // Preserve low FPS settings; at faster rates, avoid adding a full
                // capture tick after the unchanged stability deadline is reached.
                var recentRefresh = (_lastTrackedMotion is { } trackedMotion && now - trackedMotion < TimeSpan.FromSeconds(1))
                    || (_lastAnimatedRefill is { } animated && now - animated < TimeSpan.FromSeconds(1));
                var pace = recentRefresh && (_tracks.Count > 0 || _lostReads.Count > 0)
                    ? TimeSpan.FromSeconds(1.0 / Math.Clamp(Math.Max(options.Fps, Math.Min(options.MotionFps, options.Fps * 2)), 0.5, 30.0))
                    : interval;
                var remaining = stabilizer.GetPollingDelay(now, pace - (now - cycleStart), pace);
                if (pace < options.StabilityDelay) remaining = _earlyRead.GetPollingDelay(now, remaining);
                if (remaining > TimeSpan.Zero)
                {
                    await DelayWithFastTrackAsync(remaining, LostReadSettled() is { } settled
                        ? Task.WhenAny(_corrections.Arrived, settled)
                        : _corrections.Arrived, clock, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Zatrzymanie przez użytkownika — bez komunikatu o błędzie.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Błąd pętli trybu live");
            EmitStopped("Tryb live zatrzymany przez błąd — szczegóły w logu diagnostycznym.", clock, LiveStopReason.UnexpectedError);
        }
        finally
        {
            LogSessionStopped();
            // Completion includes obsolete provider work. Keep its token alive until
            // all tasks finish, including when the window closes or the loop fails.
            _cts.Cancel();
            orchestrator.CorrectionSaved -= _corrections.Post;
            await _translationWork.DrainAsync().ConfigureAwait(false);
            await DrainAbandonedLocalLookupsAsync().ConfigureAwait(false);
            CancelLostReads();
            await Task.WhenAll(_releasedLostReads).ConfigureAwait(false);
            _graphicsCapture?.Dispose();
            _graphicsCapture = null;
        }
    }

    private static readonly TimeSpan PausedPollInterval = TimeSpan.FromMilliseconds(250);

    private void ResetSceneState(ChangeStabilizer stabilizer)
    {
        _earlyRead.Clear();
        _earlyCarry = null;
        _pendingDirtyRegion = null;
        _previousGrid = null;
        _changeDetector.Reset();
        _motionDeadline.Reset();
        _sceneValidity.Reset();
        _ghosts.Clear();
        _readings.Clear();
        _heldPrefixes.Clear();
        _tracks.Clear();
        CancelLostReads();
        _movedAt.Clear();
        _subtitleContent.Clear();
        _readingRetryRequested = false;
        _invalidatedTranslations.Clear();
        stabilizer.Reset();
        _changeToText.Reset();
        _lastObservedChangeAt = null;
        _displayed.Clear();
        _blockFingerprints.Clear();
        _absenceSuspects.Clear();
    }

    private void LogSessionStarted()
    {
        var bounds = ScreenCapture.GetWindowBounds(gameWindowHandle);
        logger.LogInformation("Live: start — źródło przechwytywania {Source}, okno gry {Width}x{Height} px",
            options.PreferGraphicsCapture && options.UseGraphicsCapture ? CaptureSourceKind.GraphicsCapture : CaptureSourceKind.PrintWindow,
            bounds.Width, bounds.Height);
    }

    private void LogSessionStopped()
    {
        var bounds = ScreenCapture.GetWindowBounds(gameWindowHandle);
        logger.LogInformation("Live: stop — powód {Reason}, ostatnie źródło przechwytywania {Source}, okno gry {Width}x{Height} px",
            _stopReason, _lastSource, bounds.Width, bounds.Height);
        if (_errors.Total > 0)
            logger.LogWarning("Live: wyjątki pominięte w tej sesji ({Total}): {Summary}", _errors.Total, _errors.Describe());
    }

    private static readonly TimeSpan GraphicsCaptureStaleAfter = TimeSpan.FromSeconds(1.5);

    private static readonly TimeSpan GraphicsCaptureIdle = TimeSpan.FromSeconds(2);

    private GraphicsCaptureSource? GraphicsCapture()
    {
        if (!options.UseGraphicsCapture || _graphicsCaptureUnavailable) return null;
        if (_graphicsCapture is { } existing)
        {
            if (!existing.IsClosed) return existing;
            existing.Dispose();
            _graphicsCapture = null;
            _graphicsCaptureUnavailable = true;
            return null;
        }
        var started = GraphicsCaptureSource.TryStart(gameWindowHandle, out var failure);
        if (started is { BorderDisabled: false })
        {
            started.Dispose();
            started = null;
            failure = "system nie pozwala ukryć ramki przechwytywania";
        }
        if (started is null)
        {
            _graphicsCaptureUnavailable = true;
            logger.LogInformation("Windows Graphics Capture niedostępne ({Reason}) — zostaje PrintWindow", failure);
            return null;
        }
        if (!_graphicsCaptureAnnounced)
        {
            _graphicsCaptureAnnounced = true;
            logger.LogInformation("Live: w ruchu kamery przechwytywanie okna przez Windows Graphics Capture");
        }
        _graphicsCapture = started;
        return started;
    }

    private void ReleaseIdleGraphicsCapture()
    {
        if (_graphicsCapture is not { } source || _lastFrameMoving || _graphicsPreferred || _route.NoPrintWindow
            || Stopwatch.GetElapsedTime(_continuingMotionTimestamp) < GraphicsCaptureIdle) return;
        source.Dispose();
        _graphicsCapture = null;
        _capturedGraphicsFrame = -1;
        _fastTrackFrame = 0;
    }

    private (System.Drawing.Bitmap? Bitmap, bool UsedScreenFallback) CaptureGameFrame()
    {
        try
        {
            if (!IsOriginalWindow()) return (null, false);
            var result = CaptureGameFrameCore();
            if (IsOriginalWindow()) return result;
            result.Bitmap?.Dispose();
            return (null, false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _captureThrew = true;
            throw;
        }
    }

    private (System.Drawing.Bitmap? Bitmap, bool UsedScreenFallback) CaptureGameFrameCore()
    {
        if (!_captureInitialized)
        {
            _captureInitialized = true;
            _graphicsPreferred = options.PreferGraphicsCapture && options.UseGraphicsCapture;
        }
        var now = SessionElapsed;
        ReleaseIdleGraphicsCapture();
        if (!_route.NoPrintWindow && (_lastFrameMoving || _graphicsPreferred)
            && TryGraphicsFrame(requireNewFrame: !_graphicsPreferred) is { } graphics)
        {
            var trusted = _graphicsTrust.Observe(
                GraphicsFrameIsUniform(graphics.Frame), printWindowWorks: true, gameVisible: true, static () => true);
            if (trusted == GraphicsFrameVerdict.Use) return (AcceptGraphicsFrame(graphics), false);
            graphics.Frame.Dispose();
        }
        var awaitingWindow = options.WindowOnly && (_windowUnavailable || !_graphicsTrust.Proven);
        if (!_route.ShouldTryPrintWindow(now, awaitingWindow)) return FallbackFrame(null, now);

        var visible = ReadGameVisibility() == GameVisibilityState.Visible;
        var (printed, outcome) = ScreenCapture.PrintWindowFrame(gameWindowHandle);
        System.Drawing.Bitmap? comparison = null;
        var verdict = _route.Observe(outcome, visible, now, () =>
        {
            // No desktop reads in strict mode, including diagnostic comparisons.
            if (options.WindowOnly) return false;
            comparison = ScreenCapture.CaptureWindowScreen(gameWindowHandle);
            return comparison is null || ScreenCapture.LooksBlank(comparison);
        });
        if (verdict.EnteredNoPrintWindow)
            logger.LogInformation("Okno gry nie wspiera PrintWindow (potwierdzone na {Frames} kolejnych klatkach) — źródłem zastępczym jest Windows Graphics Capture albo zrzut ekranu",
                CaptureRoute.ConfirmationFrames);
        if (verdict.LeftNoPrintWindow)
        {
            _warnedAboutScreenFallback = false;
            logger.LogInformation("PrintWindow znów działa — tryb live wraca do zwykłego przechwytywania okna");
        }
        switch (verdict.Choice)
        {
            case CaptureFrameChoice.Printed:
                comparison?.Dispose();
                _lastSource = CaptureSourceKind.PrintWindow;
                return (printed, false);
            case CaptureFrameChoice.Skip:
                comparison?.Dispose();
                printed?.Dispose();
                return (null, false);
            default:
                printed?.Dispose();
                return FallbackFrame(comparison, now);
        }
    }

    private (System.Drawing.Bitmap Frame, long Count)? TryGraphicsFrame(bool requireNewFrame)
    {
        if (GraphicsCapture() is not { } source || source.SinceLastFrame >= GraphicsCaptureStaleAfter
            || (requireNewFrame && source.FrameCount == _capturedGraphicsFrame)
            || !IsOriginalWindow() || NativeMethods.IsIconic(gameWindowHandle))
        {
            return null;
        }
        var bounds = ScreenCapture.GetWindowBounds(gameWindowHandle);
        var frames = source.FrameCount;
        System.Drawing.Bitmap? frame = null;
        try
        {
            frame = source.CaptureFull(bounds.Width, bounds.Height);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Windows Graphics Capture: błąd odczytu klatki — wracam do PrintWindow");
            source.Dispose();
            _graphicsCapture = null;
            _graphicsCaptureUnavailable = true;
        }
        if (frame is null) return null;
        return (frame, frames);
    }

    private bool GraphicsFrameIsUniform(System.Drawing.Bitmap frame) =>
        !_graphicsTrust.Proven && ScreenCapture.LooksBlank(frame);

    private System.Drawing.Bitmap AcceptGraphicsFrame((System.Drawing.Bitmap Frame, long Count) graphics)
    {
        _fastTrackFrame = graphics.Count;
        _capturedGraphicsFrame = graphics.Count;
        _lastSource = CaptureSourceKind.GraphicsCapture;
        return graphics.Frame;
    }

    private (System.Drawing.Bitmap? Bitmap, bool UsedScreenFallback) FallbackFrame(System.Drawing.Bitmap? comparison, TimeSpan now)
    {
        var visible = ReadGameVisibility() == GameVisibilityState.Visible;
        if (TryGraphicsFrame(requireNewFrame: false) is { } graphics)
        {
            var trusted = _graphicsTrust.Observe(GraphicsFrameIsUniform(graphics.Frame), printWindowWorks: false, visible, () =>
            {
                if (options.WindowOnly) return true;
                comparison ??= ScreenCapture.CaptureWindowScreen(gameWindowHandle);
                return comparison is null || ScreenCapture.LooksBlank(comparison);
            });
            if (trusted != GraphicsFrameVerdict.Abandon)
            {
                comparison?.Dispose();
                return (AcceptGraphicsFrame(graphics), false);
            }
            graphics.Frame.Dispose();
            _graphicsCapture?.Dispose();
            _graphicsCapture = null;
            _graphicsCaptureUnavailable = true;
            logger.LogInformation("Windows Graphics Capture oddaje pusty obraz, choć na ekranie widać grę — do końca tej sesji live czyta zrzut ekranu");
        }
        if (!visible || options.WindowOnly)
        {
            comparison?.Dispose();
            return (null, false);
        }
        var screen = comparison ?? ScreenCapture.CaptureWindowScreen(gameWindowHandle);
        if (screen is null) return (null, false);
        _route.NoteScreenFrame(now);
        _lastSource = CaptureSourceKind.ScreenCapture;
        return (screen, true);
    }

    private bool ShouldWarnScreenFallback(bool usedScreenFallback) =>
        usedScreenFallback && !_warnedAboutScreenFallback;

    private bool FastTrackReady =>
        _lastFrameMoving && _graphicsCapture is { IsClosed: false } && TracksBlocks
        && _displayed.Values.Any(static b => b.Cover?.Track is not null);

    private bool FastTrack(Stopwatch clock, CancellationToken cancellationToken)
    {
        if (!FastTrackReady || _graphicsCapture is not { } source) return false;
        var frames = source.FrameCount;
        if (frames == _fastTrackFrame) return false;
        var bounds = ScreenCapture.GetWindowBounds(gameWindowHandle);
        if (bounds.IsEmpty || source.ContentSize != (bounds.Width, bounds.Height)) return false;
        _fastTrackFrame = frames;
        var frameRect = new RectPx(0, 0, bounds.Width, bounds.Height);
        try
        {
            var started = Stopwatch.GetTimestamp();
            TrackDisplayedBlocks(area => source.CopyRegion(area, bounds.Width, bounds.Height), null, frameRect,
                usedScreenFallback: false, isMoving: true, clock.Elapsed, cancellationToken, refreshOnly: true);
            if (options.EnableDiagnostics) _diagnosticFastTrackMs += Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            if (options.EnableDiagnostics) _diagnosticFastTracks++;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ReportSwallowed(LiveErrorCategory.FastTracking, ex);
            logger.LogDebug(ex, "Szybkie śledzenie napisów pominięte");
        }
        return true;
    }

    private TimeSpan FastTrackStep => TimeSpan.FromSeconds(1.0 / Math.Clamp(options.FastTrackFps, 5.0, 60.0));

    private async Task DelayWithFastTrackAsync(TimeSpan delay, Task? stopWhen, Stopwatch clock, CancellationToken cancellationToken)
    {
        var until = clock.Elapsed + delay;
        while (true)
        {
            var left = until - clock.Elapsed;
            if (left <= TimeSpan.Zero || stopWhen?.IsCompleted == true) return;
            if (!FastTrackReady || _graphicsCapture is not { } source)
            {
                await WaitAnyAsync(stopWhen, null, left, cancellationToken).ConfigureAwait(false);
                return;
            }
            var ready = _lastFastTrackAt + FastTrackStep - clock.Elapsed;
            if (ready > TimeSpan.Zero)
                await WaitAnyAsync(stopWhen, null, ready < left ? ready : left, cancellationToken).ConfigureAwait(false);
            else if (source.FrameCount == _fastTrackFrame)
                await WaitAnyAsync(stopWhen, source.NextFrame, left, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (stopWhen?.IsCompleted == true) return;
            if (clock.Elapsed - _lastFastTrackAt < FastTrackStep || source.FrameCount == _fastTrackFrame) continue;
            FastTrack(clock, cancellationToken);
            _lastFastTrackAt = clock.Elapsed;
        }
    }

    private static Task WaitAnyAsync(Task? first, Task? second, TimeSpan delay, CancellationToken cancellationToken)
    {
        var timer = Task.Delay(delay, cancellationToken);
        return (first, second) switch
        {
            (null, null) => timer,
            ({ } a, null) => Task.WhenAny(a, timer),
            (null, { } b) => Task.WhenAny(b, timer),
            ({ } a, { } b) => Task.WhenAny(a, b, timer),
        };
    }

    /// <summary>Jeden cykl: capture → detekcja zmian → (opcjonalnie) OCR + tłumaczenie.</summary>
    private async Task<(double ChangedFraction, double StrongFraction, double SignificantFraction, bool Processed)> RunCycleAsync(
        ChangeStabilizer stabilizer,
        Stopwatch clock,
        CancellationToken cancellationToken)
    {
        RectPx bounds;
        OcrBitmap? frameForOcr = null;
        OcrBitmap? nativeForOcr = null;
        var ocrScaleBack = 1.0;
        var ocrRegion = default(RectPx);
        var capturedFrameRect = default(RectPx);
        var partialOcr = false;
        double changedFraction;
        double strongFraction;
        double significantFraction;
        long captureMs;
        var early = false;
        RectPx? earlyDirty = null;
        EarlyRead? carriedRead = null;

        _processingPipeline = orchestrator.PipelineVersion;
        _partialMeasured = false;
        var captureStartedTimestamp = _captureStarted = Stopwatch.GetTimestamp();
        var sampledAt = clock.Elapsed;
        var captureWatch = Stopwatch.StartNew();
        var (bitmap, usedScreenFallback) = CaptureGameFrame();
        using (bitmap)
        {
            captureMs = captureWatch.ElapsedMilliseconds;
            if (bitmap is null)
            {
                if (options.WindowOnly && !_windowUnavailable)
                {
                    _windowUnavailable = true;
                    ResetSceneState(stabilizer);
                    Emit(new LiveUpdate("Live wstrzymany — czekam na obraz z okna gry. Zrzut ekranu wyłączony.",
                        ClearOverlay: true, HideOverlay: true), cancellationToken);
                }
                return (0, 0, 0, false);
            }
            if (_windowUnavailable)
            {
                _windowUnavailable = false;
                stabilizer.ForceDirty(clock.Elapsed);
            }
            orchestrator.Latency.Record(LatencyStage.Capture, captureWatch.Elapsed.TotalMilliseconds);

            if (ShouldWarnScreenFallback(usedScreenFallback))
            {
                _warnedAboutScreenFallback = true;
                logger.LogWarning("Okno gry nie wspiera PrintWindow — tryb live używa zrzutu ekranu (możliwe obce okna w kadrze)");
                EmitScreenFallbackWarning(
                    "⚠ To okno wymaga przechwytywania ekranu: fragmenty innych okien nachodzących na grę mogą być tłumaczone. " +
                    "Zamknij poufne okna znad gry albo zatrzymaj tryb live.", clock, cancellationToken);
            }

            bounds = ScreenCapture.GetWindowBounds(gameWindowHandle);
            var frameRect = new RectPx(0, 0, bitmap.Width, bitmap.Height);
            capturedFrameRect = frameRect;
            var analysis = ObserveCapturedFrame(bitmap, frameRect, usedScreenFallback, sampledAt, cancellationToken);
            changedFraction = analysis.ChangedFraction;
            strongFraction = analysis.StrongChangedFraction;
            significantFraction = analysis.SignificantFraction;

            // Zmieniona klatka = zmiana ISTOTNA (stałe migotanie tła nie liczy się) —
            // dzięki temu region do OCR obejmuje tylko nowy tekst, a nie cały ekran.
            var frameChanged = analysis.SignificantFraction > options.ChangeThreshold;
            var isMoving = analysis.StrongChangedFraction >= options.MotionThreshold;
            var motionNow = clock.Elapsed;
            var forceProcess = _motionDeadline.Observe(isMoving, motionNow, MotionPause);

            // Scena w ruchu (bieg, przesuw kamery): każdy wynik OCR wylądowałby w miejscu,
            // z którego tekst już odpłynął. Ruch poznajemy po MOCNYCH zmianach pikseli —
            // falująca mgła/pogoda zmienia komórki subtelnie i ruchem nie jest.
            if (isMoving) _earlyRead.Clear();
            else _earlyRead.Observe(frameChanged, motionNow);
            if (isMoving || frameChanged) _earlyCarry = null;
            if (isMoving)
            {
                _pendingDirtyRegion = frameRect;

                if (!forceProcess)
                {
                    stabilizer.ForceDirty(motionNow);
                    return (changedFraction, strongFraction, significantFraction, _sceneValidity.MotionSamples >= 2);
                }

                // Deadline zostanie odnowiony dopiero, gdy klatka rzeczywiscie
                // trafi do OCR; blad przygotowania obrazu nie kupuje nowej pauzy.
            }
            _frameCapturedInMotion = isMoving;

            if (frameChanged && analysis.SignificantRegion is { } changedNow)
            {
                // Zmiany kumulują się między klatkami (animacja pojawiania tooltipa) —
                // do OCR pójdzie unia wszystkiego, co się zmieniło od ostatniego przetworzenia.
                _pendingDirtyRegion = _pendingDirtyRegion?.Union(changedNow) ?? changedNow;
            }

            // Bezpiecznik scen statycznych: bez niego zmiana zbyt subtelna dla siatki
            // (albo czknięcie OCR bez kolejnych zmian obrazu) nigdy nie doczekałaby się
            // ponownego przebiegu — w grze bez szumu tła pętla potrafi milczeć minutami.
            var heartbeatDue = _fullScans.IsDue(clock.Elapsed, orchestrator.PipelineVersion, orchestrator.PipelineReady);

            var shouldProcess = stabilizer.Update(frameChanged, clock.Elapsed) || forceProcess || heartbeatDue;
            if (forceProcess)
            {
                stabilizer.Reset();
            }
            if (shouldProcess)
            {
                _earlyRead.Clear();
            }
            else if (!frameChanged && !isMoving && stabilizer.IsDirty && orchestrator.PipelineReady && _earlyRead.IsDue(clock.Elapsed))
            {
                _earlyRead.Clear();
                early = true;
                shouldProcess = true;
                earlyDirty = _pendingDirtyRegion;
            }
            if (shouldProcess)
            {
                var carry = !early && !forceProcess && !heartbeatDue && _earlyCarry is { } kept
                    && kept.ScreenFallback == usedScreenFallback && kept.Read.PipelineVersion == _processingPipeline
                    && kept.FrameRect == frameRect && clock.Elapsed - kept.At <= options.StabilityDelay + EarlyCarryGrace
                    ? kept
                    : null;
                _earlyCarry = null;
                ocrRegion = frameRect;
                var dirty = _pendingDirtyRegion;
                _pendingDirtyRegion = null;

                if (carry is not null)
                {
                    ocrRegion = carry.Region;
                    partialOcr = carry.Partial;
                }
                else if (dirty is { } dirtyRegion && !heartbeatDue)
                {
                    // Region rozszerzamy o zapas i o wyświetlane bloki, które na niego
                    // nachodzą — do PUNKTU STAŁEGO: unia z blokiem może dosunąć region do
                    // kolejnego bloku (łańcuch), a blok objęty tylko częściowo zostałby
                    // ucięty w OCR i zdublowany na nakładce.
                    foreach (var zone in options.Zones)
                    {
                        if (zone.Kind != GameZoneKind.Dialogue) continue;
                        var field = zone.Project(frameRect);
                        if (dirtyRegion.IntersectsWith(field)) dirtyRegion = dirtyRegion.Union(field);
                    }
                    var expanded = LiveBlockSurvival.PartialOcrSeed(
                        dirtyRegion, LiveBlockSurvival.UnconfirmedRegion(_displayed.Values), frameRect, 24);
                    bool grew;
                    do
                    {
                        grew = false;
                        foreach (var displayed in _displayed.Values)
                        {
                            if (displayed.WindowRelativeBox.IntersectsWith(expanded))
                            {
                                var union = expanded.Union(displayed.WindowRelativeBox);
                                if (union != expanded)
                                {
                                    expanded = union;
                                    grew = true;
                                }
                            }
                        }
                    } while (grew);
                    expanded = expanded.Intersect(frameRect);

                    // Częściowy OCR opłaca się tylko dla wyraźnie mniejszego wycinka.
                    if (!expanded.IsEmpty
                        && (long)expanded.Width * expanded.Height * 2 <= (long)bitmap.Width * bitmap.Height)
                    {
                        ocrRegion = expanded;
                        partialOcr = true;
                    }
                }

                _pixelsUnchangedAtCapture.Clear();
                _presentAtCapture.Clear();
                if (!usedScreenFallback)
                {
                    foreach (var (key, reference) in _blockFingerprints)
                    {
                        if (reference.FrameRect == frameRect && reference.SourceBox.IntersectsWith(ocrRegion)
                            && reference.Image.Matches(ScreenCapture.ComputeTextFingerprint(
                                bitmap, reference.SourceBox, ref _presenceRowBuffer)))
                            _pixelsUnchangedAtCapture.Add(key);
                    }
                    foreach (var (key, block) in _displayed)
                    {
                        if (block.Probe is not { CanConfirmPresence: true } probe || _pixelsUnchangedAtCapture.Contains(key)
                            || !block.WindowRelativeBox.IntersectsWith(ocrRegion)) continue;
                        var count = ScreenCapture.CountKnownTextPixels(
                            bitmap, block.WindowRelativeBox, probe.TextRgb, probe.BackgroundRgb, ref _presenceRowBuffer);
                        if (count >= 0 && probe.IsPresent(count)) _presentAtCapture.Add(key);
                    }
                }

                if (carry is not null)
                {
                    captureStartedTimestamp = _captureStarted = carry.CaptureStarted;
                    captureMs = carry.CaptureMs;
                    frameForOcr = carry.Frame;
                    nativeForOcr = carry.Native;
                    ocrScaleBack = carry.ScaleBack;
                    carriedRead = carry.Read;
                }
                else
                {
                    using var crop = partialOcr
                        ? bitmap.Clone(
                            new System.Drawing.Rectangle(ocrRegion.X, ocrRegion.Y, ocrRegion.Width, ocrRegion.Height),
                            System.Drawing.Imaging.PixelFormat.Format32bppArgb)
                        : null;
                    var source = crop ?? bitmap;

                    // Powiększanie z profilu służy małym wycinkom — skalowanie całej klatki
                    // 1080p do 4K kosztowałoby sekundę+ na każde przetworzenie.
                    var preferredUpscale = source.Width >= 1000 || source.Height >= 700 ? 0.0 : options.OcrUpscale;
                    var downscale = OcrScaling.ComputeDownscale(source.Width, source.Height, ocrProvider.MaxImageDimension);
                    var factor = downscale < 1.0
                        ? downscale
                        : OcrScaling.ComputeUpscale(
                            source.Width, source.Height, ocrProvider.MaxImageDimension, preferredUpscale, options.AllowAutoUpscale);

                    if (Math.Abs(factor - 1.0) > 0.001)
                    {
                        using var scaled = ScreenCapture.Rescale(source, factor);
                        frameForOcr = ScreenCapture.ToOcrBitmap(scaled);
                        ocrScaleBack = 1.0 / factor;
                        if (!usedScreenFallback && source.Width * (long)source.Height <= 1_000_000)
                            nativeForOcr = ScreenCapture.ToOcrBitmap(source);
                    }
                    else
                    {
                        frameForOcr = ScreenCapture.ToOcrBitmap(source);
                        if (!usedScreenFallback) nativeForOcr = frameForOcr;
                    }
                }
            }
        }

        var earlyRead = carriedRead;
        if (early)
        {
            try
            {
                earlyRead = frameForOcr is null
                    ? null
                    : await ProbeKnownTextAsync(frameForOcr, ocrScaleBack, ocrRegion, partialOcr, capturedFrameRect, clock, cancellationToken)
                        .ConfigureAwait(false);
            }
            finally
            {
                if (earlyRead is not { LocalOnly: true } && earlyDirty is { } unread)
                    _pendingDirtyRegion = _pendingDirtyRegion?.Union(unread) ?? unread;
            }
            if (earlyRead is not { LocalOnly: true })
            {
                if (earlyRead is not null && frameForOcr is not null)
                    _earlyCarry = new EarlyCarry(frameForOcr, nativeForOcr, ocrScaleBack, ocrRegion, partialOcr, capturedFrameRect,
                        earlyRead, clock.Elapsed, captureStartedTimestamp, captureMs, usedScreenFallback);
                return (changedFraction, strongFraction, significantFraction, false);
            }
            stabilizer.Reset();
        }

        if (frameForOcr is not null)
        {
            var peakChanged = _peakChangedFraction;
            _peakChangedFraction = 0;
            _lastProcessedAt = clock.Elapsed;
            _fullScans.OnScanStarted(_lastProcessedAt, !partialOcr);
            _motionDeadline.OnProcessingStarted(_lastProcessedAt);
            _cycleTime = clock.Elapsed;
            _processingRegion = ocrRegion;
            _motionDuringProcessing = false;
            _captureBoxes.Clear();
            foreach (var (capturedKey, capturedBlock) in _displayed) _captureBoxes[capturedKey] = capturedBlock.WindowRelativeBox;
            _confirmedAtCapture.Clear();
            _confirmedAtCapture.UnionWith(_presentByTracking);
            _confirmedAtCapture.UnionWith(_pixelsUnchangedAtCapture);
            _confirmedAtCapture.UnionWith(_presentAtCapture);
            foreach (var (trackedKey, state) in _tracks)
                if (state.Absences == 0 && state.Signature.Length > 0) _confirmedAtCapture.Add(trackedKey);
            // Ta klatka obejmuje wszystkie zmiany zauważone do teraz; liczą się już
            // tylko te, które przyjdą w trakcie jej OCR i tłumaczenia.
            _lastObservedChangeAt = null;
            _processingChangeOrigin = _changeToText.BeginProcessing();
            _frameDiscarded = false;
            var frameCompleted = false;
            try
            {
                await ProcessFrameAsync(frameForOcr, ocrScaleBack, ocrRegion, partialOcr, capturedFrameRect, captureMs, peakChanged,
                        captureStartedTimestamp, usedScreenFallback, clock, cancellationToken, nativeForOcr, earlyRead)
                    .ConfigureAwait(false);
                frameCompleted = !_frameDiscarded;
            }
            finally
            {
                _processingRegion = null;
                _pendingTextAreas.Clear();
                _pendingTextGone = false;
                var changeOrigin = _processingChangeOrigin;
                _processingChangeOrigin = null;
                // Busy samples also advance the detector when OCR/provider fails
                // or settings cancel its epoch. Do not lose their pending change.
                if (_whiffRetryRequested || _refreshAfterBusyChanges || _readingRetryRequested)
                {
                    var retryNow = clock.Elapsed;
                    var rereadRequested = _whiffRetryRequested || _readingRetryRequested;
                    if (rereadRequested)
                    {
                        // Celowe drugie czytanie: pełne okno stabilności PO tym przebiegu
                        // (patrz ChangeStabilizerPollingTests) — tego nie skracamy.
                        stabilizer.ForceDirty(retryNow);
                    }
                    else
                    {
                        // Samo odświeżenie po zmianach widzianych w trakcie pracy: okno
                        // stabilności liczy się od zauważonej zmiany, nie od końca czekania.
                        stabilizer.MarkDirty(_lastObservedChangeAt ?? retryNow, retryNow);
                    }
                    _readingRetryRequested = false;
                    _whiffRetryRequested = false;
                    _refreshAfterBusyChanges = false;
                    // Ponowny odczyt tej samej zmiany (powtórka, porzucona klatka): pomiar
                    // „zmiana → napis” biegnie dalej od pierwotnej zmiany. Klatka ukończona bez
                    // napisu swoją zmianę obsłużyła — nowa linia liczy się od własnej próbki.
                    _changeToText.FinishProcessing(changeOrigin, frameCompleted, rereadRequested);
                }
            }
            return (changedFraction, strongFraction, significantFraction, true);
        }

        // Okno przesunęło się bez zmiany treści — przeliczamy pozycje bloków bez OCR.
        if (_displayed.Count > 0 && bounds != _lastEmittedBounds)
        {
            _lastEmittedBounds = bounds;
            Emit(new LiveUpdate(
                $"Live: okno gry przesunięte — aktualizuję pozycje ({_displayed.Count} bloków).",
                BuildDisplayList(bounds),
                SubtitleText: null,
                WindowBounds: bounds), cancellationToken);
            return (changedFraction, strongFraction, significantFraction, true);
        }

        return (changedFraction, strongFraction, significantFraction, false);
    }


    /// <summary>
    /// Shared by normal capture and checks made while OCR/translation is pending.
    /// All calls run on the same session loop: no concurrent access to scene state.
    /// </summary>
    private NoiseAwareAnalysis ObserveCapturedFrame(
        System.Drawing.Bitmap bitmap, RectPx frameRect, bool usedScreenFallback, TimeSpan sampledAt,
        CancellationToken cancellationToken)
    {
        var grid = ScreenCapture.ComputeLuminanceGrid(bitmap, ref _gridBuffer);
        var hasPrevious = _previousGrid is not null;
        var analysis = _previousGrid is { } previous
            ? _changeDetector.Analyze(previous, grid, bitmap.Width, bitmap.Height)
            : new NoiseAwareAnalysis(1.0, 0.0, 1.0, frameRect);
        _previousGrid = grid;

        _lastCaptureFallback = usedScreenFallback;
        var tolerateMotion = TracksBlocks && !usedScreenFallback;
        var sceneCut = _sceneValidity.Observe(analysis, hasPrevious, tolerateMotion);
        var continuingMotion = tolerateMotion && _sceneValidity.MotionSamples >= 2;
        _lastFrameMoving = continuingMotion;
        if (continuingMotion) _continuingMotionTimestamp = Stopwatch.GetTimestamp();
        if (!continuingMotion) _peakChangedFraction = Math.Max(_peakChangedFraction, analysis.ChangedFraction);
        if (tolerateMotion && analysis.StrongChangedFraction >= options.MotionThreshold && _processingRegion is not null)
            _motionDuringProcessing = true;
        TrackDisplayedBlocks(area => ScreenCapture.CopyRegion(bitmap, area), bitmap, frameRect, usedScreenFallback,
            sceneCut || analysis.StrongChangedFraction >= options.MotionThreshold, sampledAt, cancellationToken, sceneCut: sceneCut);
        var significant = analysis.SignificantFraction > options.ChangeThreshold;
        if (sceneCut || significant)
        {
            // Czas próbki, nie jej przetworzenia: od niej gracz widzi nowy obraz.
            _lastObservedChangeAt = sampledAt;
            _changeToText.ObserveChange(sampledAt);
        }
        if (sceneCut)
        {
            // The generation still changes, so pending old OCR/provider work is
            // discarded. Only already displayed regions with exact native RGB
            // evidence may stay. Screen fallback can contain our own overlay.
            InvalidateScene(cancellationToken, usedScreenFallback ? null : bitmap);
            _pendingDirtyRegion = frameRect;
        }
        if (significant && analysis.SignificantRegion is { } changed)
            _pendingDirtyRegion = _pendingDirtyRegion?.Union(changed) ?? changed;
        if (!sceneCut && !usedScreenFallback && significant && analysis.SignificantRegion is { } changedArea)
            RemoveVanishedBlocks(bitmap, frameRect, changedArea, sampledAt, cancellationToken);
        return analysis;
    }

    private void RemoveVanishedBlocks(
        System.Drawing.Bitmap bitmap, RectPx frameRect, RectPx changedArea, TimeSpan sampledAt,
        CancellationToken cancellationToken)
    {
        if (_displayed.Count == 0) return;
        var covered = new List<string>();
        var newSuspects = new List<string>();
        foreach (var (key, block) in _displayed)
        {
            var box = block.WindowRelativeBox;
            if (!box.IntersectsWith(changedArea) || _presentByTracking.Contains(key) || _lostReads.IsPending(key)) continue;
            if (_blockFingerprints.TryGetValue(key, out var reference) && reference.FrameRect == frameRect
                && reference.Image.Matches(ScreenCapture.ComputeTextFingerprint(
                    bitmap, reference.SourceBox, ref _presenceRowBuffer)))
            {
                _absenceSuspects.Remove(key);
                continue;
            }
            if (ScreenCapture.IsTextAreaClearlyEmpty(bitmap, box, block.ColorRgb, block.BackgroundRgb, ref _presenceRowBuffer))
                covered.Add(key);
            else if (ScreenCapture.IsKnownTextAbsent(bitmap, box, block.ProbeTextRgb, block.ProbeBackgroundRgb, ref _presenceRowBuffer))
            {
                if (_absenceSuspects.Add(key)) newSuspects.Add(key);
                _pendingDirtyRegion = _pendingDirtyRegion?.Union(box) ?? box;
            }
            else
                _absenceSuspects.Remove(key);
        }
        var affected = covered.Concat(newSuspects).ToList();
        if (affected.Count == 0) return;
        if (_processingRegion is { } processing
            && affected.Any(key => _displayed[key].WindowRelativeBox.IntersectsWith(processing)))
        {
            _pendingTextGone = true;
            _refreshAfterBusyChanges = true;
        }
        if (covered.Count > 0) RemoveLocalBlocks(covered, cancellationToken, sampledAt, status: "Live: napis przykryty — usuwam.");
    }

    private void TrackDisplayedBlocks(
        Func<RectPx, OcrBitmap?> regionOf, System.Drawing.Bitmap? bitmap, RectPx frameRect, bool usedScreenFallback, bool isMoving,
        TimeSpan sampledAt, CancellationToken cancellationToken, bool refreshOnly = false, bool sceneCut = false)
    {
        _presentByTracking.Clear();
        if (!TracksBlocks || usedScreenFallback || _displayed.Count == 0)
        {
            var waiting = _lostReads.Keys.Where(_displayed.ContainsKey).ToList();
            _tracks.Clear();
            CancelLostReads();
            if (waiting.Count > 0) RemoveLocalBlocks(waiting, cancellationToken, status: "Live: napis zniknął albo odjechał — usuwam.");
            return;
        }
        foreach (var stale in _tracks.Keys.Where(k => !_displayed.ContainsKey(k)).ToList()) _tracks.Remove(stale);
        foreach (var stale in _movedAt.Keys.Where(k => !_displayed.ContainsKey(k)).ToList()) _movedAt.Remove(stale);
        var lost = new List<string>();
        var unread = new List<string>();
        var lostPlans = new Dictionary<string, (GlyphFollowPlan Plan, bool LettersGone)>(StringComparer.Ordinal);
        var resumed = ResumeLostBlocks(regionOf, frameRect, sampledAt, sceneCut, unread);
        var jobs = new List<TrackJob>();
        foreach (var (key, block) in _displayed)
        {
            if (IsIdentity(block) || _lostReads.IsPending(key) || _presentByTracking.Contains(key) || unread.Contains(key)) continue;
            // HUD, menu and dialogue stay in screen space during camera motion.
            if (GameZone.At(options.Zones, block.WindowRelativeBox, frameRect) is
                GameZoneKind.Interface or GameZoneKind.Menu or GameZoneKind.Dialogue)
            {
                _tracks.Remove(key);
                continue;
            }
            if (block.Cover is not { Track: { } track } cover)
            {
                if (isMoving && bitmap is not null && !(_blockFingerprints.TryGetValue(key, out var reference) && reference.FrameRect == frameRect
                        && reference.Image.Matches(ScreenCapture.ComputeTextFingerprint(bitmap, reference.SourceBox, ref _presenceRowBuffer))))
                    lost.Add(key);
                continue;
            }
            _tracks.TryGetValue(key, out var state);
            var fresh = state is null || !ReferenceEquals(state.Cover, cover);
            var plan = GlyphFollow.Plan(track, options.TrackMaxShiftPx, isMoving, fresh,
                fresh ? 0 : state!.VelocityX, fresh ? 0 : state!.VelocityY, !fresh && state!.Moving);
            var area = GlyphFollow.SearchArea(track, plan).Intersect(frameRect);
            if (area.IsEmpty || regionOf(area) is not { } region) continue;
            var signatureArea = GlyphFollow.SignatureArea(block.WindowRelativeBox, block.LineHeight, frameRect);
            var signature = GlyphCoverBuilder.Signature(region, signatureArea.Offset(-area.X, -area.Y).Intersect(new RectPx(0, 0, region.Width, region.Height)));
            var lineHeight = !fresh && state!.LineHeight > 0 && (int)Math.Round(state.LineHeight) == block.LineHeight ? state.LineHeight : block.LineHeight;
            jobs.Add(new TrackJob(key, block, cover, track, area, region, signature, state, fresh, plan, lineHeight));
        }

        var outcomes = new TrackOutcome[jobs.Count];
        var renderPatches = RendersPatches;
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) };
        Parallel.For(0, jobs.Count, parallel, i =>
        {
            var job = jobs[i];
            try
            {
                if (!job.Fresh && !isMoving && job.State!.Absences == 0 && job.State.Signature.Length > 0
                    && GlyphCover.SignatureDifference(job.State.Signature, job.Signature) < 1.5)
                {
                    outcomes[i] = new TrackOutcome(null, null, Unchanged: true);
                    return;
                }
                var field = new GlyphField(job.Region, job.Area.X, job.Area.Y);
                var match = GlyphFollow.Locate(job.Track, field, job.Plan, refreshOnly,
                    refineTilt: options.TrackSignTilt && renderPatches && job.Cover.Lines.Count == 1
                        && job.Cover.Icons.Count == 0 && !job.Block.PreservesValue);
                outcomes[i] = new TrackOutcome(match, GlyphFollow.Follow(job.Cover, match, job.Region, job.Area, renderPatches), Unchanged: false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                ReportSwallowed(LiveErrorCategory.BlockTracking, ex);
                outcomes[i] = new TrackOutcome(null, null, Unchanged: false);
            }
        });

        var changed = resumed;
        for (var i = 0; i < jobs.Count; i++)
        {
            var job = jobs[i];
            var outcome = outcomes[i];
            if (outcome.Unchanged)
            {
                _presentByTracking.Add(job.Key);
                continue;
            }
            if (outcome.Match is not { IsConfident: true } m || outcome.Refilled is not { } refreshed)
            {
                var absent = outcome.Match is not { } miss || miss.LettersGone;
                var absences = absent ? (job.Fresh ? 0 : job.State!.Absences) + 1 : 0;
                _tracks[job.Key] = job.Fresh
                    ? new TrackState(job.Cover, [], absences)
                    : job.State! with { Absences = absences, VelocityX = 0, VelocityY = 0 };
                if ((isMoving && !refreshOnly) || absences >= 2)
                {
                    lost.Add(job.Key);
                    lostPlans[job.Key] = (job.Plan, absent);
                }
                continue;
            }
            var box = GlyphFollow.FollowBox(job.Block.WindowRelativeBox, job.Cover, refreshed);
            var relocated = box != job.Block.WindowRelativeBox;
            if (!renderPatches && !relocated)
            {
                _tracks[job.Key] = new TrackState(job.Cover, job.Signature, 0, Moving: !isMoving && job.State is { Moving: true }, LineHeight: job.LineHeight);
                _presentByTracking.Add(job.Key);
                continue;
            }
            if (relocated && _displayed.Any(other => other.Key != job.Key && Overlaps(other.Value.WindowRelativeBox, box)))
            {
                if (isMoving && !refreshOnly)
                {
                    lost.Add(job.Key);
                    lostPlans[job.Key] = (job.Plan, false);
                }
                continue;
            }
            var lineHeight = job.LineHeight * m.Scale;
            var lineHeightPx = m.Scale == 1 ? job.Block.LineHeight : Math.Max(1, (int)Math.Round(lineHeight));
            var movedSignature = !relocated
                ? job.Signature
                : GlyphCoverBuilder.Signature(job.Region, GlyphFollow.SignatureArea(box, lineHeightPx, frameRect)
                    .Offset(-job.Area.X, -job.Area.Y).Intersect(new RectPx(0, 0, job.Region.Width, job.Region.Height)));
            refreshed = refreshed with { Signature = movedSignature };
            _displayed[job.Key] = job.Block with { WindowRelativeBox = box, LineHeight = lineHeightPx, Cover = refreshed, Misses = 0 };
            if (relocated) _blockFingerprints.Remove(job.Key);
            if (isMoving && !m.IsStatic) _movedAt[job.Key] = sampledAt;
            _tracks[job.Key] = new TrackState(refreshed, movedSignature, 0, isMoving ? m.WorkDx : 0, isMoving ? m.WorkDy : 0,
                Moving: isMoving ? !m.IsStatic : job.State is { Moving: true }, LineHeight: lineHeight);
            _presentByTracking.Add(job.Key);
            changed = true;
        }
        if (isMoving && (changed || lost.Count > 0)) _lastTrackedMotion = sampledAt;
        if (!isMoving && changed) _lastAnimatedRefill = sampledAt;
        var removed = new List<string>(unread);
        foreach (var key in lost)
        {
            _tracks.Remove(key);
            if (!lostPlans.TryGetValue(key, out var loss)
                || !BeginLostRead(key, loss.Plan, loss.LettersGone, regionOf, frameRect, isMoving, sceneCut, sampledAt, cancellationToken))
                removed.Add(key);
        }
        if (removed.Count > 0)
        {
            var pendingKeys = _pendingTextAreas.Select(static a => a.Key).ToHashSet(StringComparer.Ordinal);
            if (_processingRegion is { } processing
                && removed.Any(key => _displayed[key].WindowRelativeBox.IntersectsWith(processing)
                    && (!((isMoving || unread.Contains(key)) && TracksBlocks) || pendingKeys.Contains(key))))
            {
                _pendingTextGone = true;
                _refreshAfterBusyChanges = true;
            }
            RemoveLocalBlocks(removed, cancellationToken, status: "Live: napis zniknął albo odjechał — usuwam.");
            return;
        }
        if (!changed) return;
        var bounds = ScreenCapture.GetWindowBounds(gameWindowHandle);
        _lastEmittedBounds = bounds;
        Emit(new LiveUpdate("Live: odświeżam napisy w ruchu.", BuildDisplayList(bounds), WindowBounds: bounds), cancellationToken);
    }

    private bool ResumeLostBlocks(Func<RectPx, OcrBitmap?> regionOf, RectPx frameRect, TimeSpan sampledAt, bool sceneCut, List<string> unread)
    {
        if (_lostReads.Count == 0) return false;
        var changed = false;
        var renderPatches = RendersPatches;
        foreach (var key in _lostReads.Keys.ToList())
        {
            if (!_lostReads.TryGet(key, out var read, out _)) continue;
            var current = _sceneValidity.IsCurrent(read.Generation);
            var sameCover = _displayed.TryGetValue(key, out var waiting) && ReferenceEquals(waiting.Cover, read.Cover);
            if (!sceneCut && current && sameCover && !read.Read.IsCompleted && !_lostReads.IsExpired(key, sampledAt)) continue;
            _lostReads.Remove(key, out _);
            ReleaseLostRead(read);
            if (!_displayed.TryGetValue(key, out var block) || !ReferenceEquals(block.Cover, read.Cover)) continue;
            var result = !sceneCut && current && read.Read.IsCompletedSuccessfully ? read.Read.Result : null;
            var found = result?.Found;
            var resumed = found is null
                ? null
                : LostTextRecovery.Resume(read.Cover, block.WindowRelativeBox, found, regionOf, frameRect, options.TrackMaxShiftPx, renderPatches);
            if (found is null || resumed is null
                || _displayed.Any(other => other.Key != key && !_lostReads.IsPending(other.Key)
                    && Overlaps(other.Value.WindowRelativeBox, resumed.Box)))
            {
                unread.Add(key);
                continue;
            }
            var baseLine = resumed.Rebuilt
                && Math.Abs(found.LineHeight - block.LineHeight) > Math.Max(2, Math.Min(found.LineHeight, block.LineHeight) * 0.35)
                ? found.LineHeight
                : block.LineHeight;
            var lineHeight = baseLine * resumed.Match.Scale;
            var lineHeightPx = resumed.Match.Scale == 1 ? baseLine : Math.Max(1, (int)Math.Round(lineHeight));
            var signature = GlyphCoverBuilder.Signature(resumed.Region, GlyphFollow.SignatureArea(resumed.Box, lineHeightPx, frameRect)
                .Offset(-resumed.Area.X, -resumed.Area.Y).Intersect(new RectPx(0, 0, resumed.Region.Width, resumed.Region.Height)));
            var cover = resumed.Cover with { Signature = signature };
            _displayed[key] = block with { WindowRelativeBox = resumed.Box, LineHeight = lineHeightPx, Cover = cover, Misses = 0 };
            _blockFingerprints.Remove(key);
            _absenceSuspects.Remove(key);
            _tracks[key] = new TrackState(cover, signature, 0, resumed.VelocityX, resumed.VelocityY,
                Moving: resumed.VelocityX != 0 || resumed.VelocityY != 0, LineHeight: lineHeight);
            _presentByTracking.Add(key);
            if (resumed.VelocityX != 0 || resumed.VelocityY != 0) _movedAt[key] = sampledAt;
            if (options.EnableDiagnostics) _diagnosticLostRecovered++;
            changed = true;
        }
        return changed;
    }

    private bool BeginLostRead(
        string key, GlyphFollowPlan plan, bool lettersGone, Func<RectPx, OcrBitmap?> regionOf, RectPx frameRect, bool isMoving,
        bool sceneCut, TimeSpan sampledAt, CancellationToken cancellationToken)
    {
        if (!options.ReadLostBlocks || !_displayed.TryGetValue(key, out var block) || block.Cover is not { Track: { } track } cover) return false;
        var travelling = plan.Travelling || (_movedAt.TryGetValue(key, out var movedAt) && sampledAt - movedAt <= RecentMotion);
        if (!LostTextRecovery.ShouldRead(isMoving, sceneCut, hasTrack: true, screenFallback: false, travelling, lettersGone)
            || !_lostReads.CanBegin(key, sampledAt)) return false;
        var shiftX = plan.VelocityX * track.Step;
        var shiftY = plan.VelocityY * track.Step;
        var area = LostTextRecovery.ReadArea(block.WindowRelativeBox, shiftX, shiftY, options.TrackMaxShiftPx * GlyphFollow.WideReach, frameRect);
        if (area.IsEmpty || regionOf(area) is not { } crop) return false;
        var predicted = block.WindowRelativeBox.Offset((int)Math.Round(shiftX), (int)Math.Round(shiftY));
        var previous = block.WindowRelativeBox;
        var source = block.SourceText;
        var language = orchestrator.SourceLanguage;
        var patch = RendersPatches;
        var generation = _sceneValidity.Generation;
        return _lostReads.TryBegin(key, sampledAt, () =>
        {
            var cancel = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            var read = Task.Run(() => ReadLostAsync(crop, area, frameRect, predicted, previous, source, language, patch, cancel.Token),
                CancellationToken.None);
            if (options.EnableDiagnostics) _diagnosticLostReads++;
            return new LostRead(read, cancel, cover, generation);
        });
    }

    private async Task<LostReadResult> ReadLostAsync(
        OcrBitmap crop, RectPx area, RectPx frameRect, RectPx predicted, RectPx previous, string source, string language, bool patch,
        CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            var ocr = options.LostReadOcr ?? ocrProvider;
            var preferred = crop.Width >= 1000 || crop.Height >= 700 ? 0.0 : options.OcrUpscale;
            var factor = OcrScaling.ComputeUpscale(crop.Width, crop.Height, ocr.MaxImageDimension, preferred, options.AllowAutoUpscale);
            var bandLimit = Math.Sqrt((OcrBands.MinimumRetryPixels - 1) / ((double)crop.Width * crop.Height));
            var sizeLimit = (double)ocr.MaxImageDimension / Math.Max(crop.Width, crop.Height);
            factor = Math.Min(factor, Math.Min(bandLimit, sizeLimit));
            var image = Math.Abs(factor - 1.0) > 0.001 ? ScreenCapture.Rescale(crop, factor) : crop;
            var scaleBack = 1.0 / factor;
            var result = await ocr.RecognizeAsync(image, language, cancellationToken).ConfigureAwait(false);
            var ocrMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            cancellationToken.ThrowIfCancellationRequested();
            var blocks = LostTextRecovery.Blocks(image, result.Lines, area, scaleBack, frameRect, options.IgnoreRegions, options.DetectInlineIcons);
            var same = LostTextRecovery.FindSame(source, previous, blocks, predicted, area, frameRect);
            var found = same is null ? null : LostTextRecovery.Rebuild(image, same, area, scaleBack, patch);
            return new LostReadResult(found, ocrMs, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                ReportSwallowed(LiveErrorCategory.LostTextRead, ex);
                logger.LogDebug(ex, "Lokalny odczyt zgubionego napisu pominięty");
            }
            var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            return new LostReadResult(null, elapsed, elapsed);
        }
    }

    private Task? LostReadSettled()
    {
        if (_lostReads.Count == 0) return null;
        var running = new List<Task>();
        foreach (var key in _lostReads.Keys)
        {
            if (_lostReads.TryGet(key, out var read, out _) && !read.Read.IsCompleted) running.Add(read.Read);
        }
        return running.Count == 0 ? null : Task.WhenAny(running);
    }

    private void ReleaseLostRead(LostRead read)
    {
        if (options.EnableDiagnostics && read.Read.IsCompletedSuccessfully)
        {
            _diagnosticLostReadMs += read.Read.Result.OcrMs;
            _diagnosticLostReadTotalMs += read.Read.Result.TotalMs;
        }
        if (!read.Read.IsCompleted) read.Cancel.Cancel();
        _releasedLostReads.RemoveAll(static t => t.IsCompleted);
        if (!read.Read.IsCompleted) _releasedLostReads.Add(read.Read);
        _ = read.Read.ContinueWith(static (_, state) => ((CancellationTokenSource)state!).Dispose(), read.Cancel,
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private void CancelLostRead(string key)
    {
        if (_lostReads.Remove(key, out var read)) ReleaseLostRead(read);
    }

    private void CancelLostReads()
    {
        foreach (var read in _lostReads.Clear()) ReleaseLostRead(read);
    }

    private sealed record TrackJob(
        string Key, LiveOverlayBlock Block, GlyphCover Cover, GlyphTrack Track, RectPx Area, OcrBitmap Region, float[] Signature,
        TrackState? State, bool Fresh, GlyphFollowPlan Plan, double LineHeight);

    private readonly record struct TrackOutcome(GlyphMatch? Match, GlyphCover? Refilled, bool Unchanged);

    private static int FollowLineHeight(int lineHeight, GlyphCover from, GlyphCover to) =>
        from.Track is { } before && to.Track is { } after && before.Step != after.Step
            ? Math.Max(1, (int)Math.Round(lineHeight * after.Step / before.Step))
            : lineHeight;

    private IReadOnlyList<TextBlock> KeepConfirmedSplit(IReadOnlyList<TextBlock> blocks) =>
        TextBlockSplitter.SplitAlong(blocks, _captureBoxes
            .Where(p => _confirmedAtCapture.Contains(p.Key) && _displayed.ContainsKey(p.Key))
            .Select(static p => p.Value).ToList());

    private static bool Overlaps(RectPx a, RectPx b)
    {
        var overlap = a.Intersect(b);
        if (overlap.IsEmpty) return false;
        var smaller = Math.Min((long)a.Width * a.Height, (long)b.Width * b.Height);
        return smaller > 0 && (long)overlap.Width * overlap.Height * 10 >= smaller * 3;
    }

    private void InvalidateScene(CancellationToken cancellationToken, System.Drawing.Bitmap? current = null)
    {
        var followed = current is null
            ? new Dictionary<string, TrackState>(StringComparer.Ordinal)
            : _tracks.Where(p => _presentByTracking.Contains(p.Key) && p.Value.Absences == 0)
                .ToDictionary(static p => p.Key, static p => p.Value, StringComparer.Ordinal);
        _ghosts.Clear();
        _tracks.Clear();
        CancelLostReads();
        _movedAt.Clear();
        _absenceSuspects.Clear();
        _readings.Clear();
        _heldPrefixes.Clear();
        _readingRetryRequested = false;
        _whiffRetries = 0;
        _whiffRetryRequested = false;

        if (current is not null && _displayed.Count > 0)
        {
            var frameRect = new RectPx(0, 0, current.Width, current.Height);
            var removedKeys = _displayed.Keys.Where(key => !_presentByTracking.Contains(key) && (
                !_blockFingerprints.TryGetValue(key, out var reference)
                || reference.FrameRect != frameRect
                || !reference.Image.Matches(ScreenCapture.ComputeTextFingerprint(
                    current, reference.SourceBox, ref _presenceRowBuffer)))).ToArray();
            if (removedKeys.Length < _displayed.Count)
            {
                RemoveLocalBlocks(removedKeys, cancellationToken, status: "Live: zmiana widoku — usuwam niepotwierdzone napisy.");
                var moved = followed.ToDictionary(static p => p.Key, static p => p.Value.Moving, StringComparer.Ordinal);
                foreach (var key in SceneCutTracking.Retained(moved, _displayed.Keys)) _tracks[key] = followed[key];
                var bounds = ScreenCapture.GetWindowBounds(gameWindowHandle);
                if (bounds != _lastEmittedBounds)
                {
                    _lastEmittedBounds = bounds;
                    Emit(new LiveUpdate("Live: aktualizuję pozycje zachowanych napisów.",
                        BuildDisplayList(bounds), WindowBounds: bounds), cancellationToken);
                }
                return;
            }
        }

        // A fallback bitmap can contain our overlay from before this clear.
        // Preserve the anti-feedback filter through the next fresh read.
        _invalidatedTranslations.UnionWith(_displayed.Values.Select(static b => b.NormalizedTranslation));
        _displayed.Clear();
        _blockFingerprints.Clear();
        _subtitleContent.Clear();
        // Subtitle presentation can outlive an empty block list. Always clear both
        // layers; MainWindow preserves the user's explicit hidden-state choice.
        Emit(new LiveUpdate("Live: zmiana widoku — usuwam nieaktualne napisy.",
            ClearOverlay: true), cancellationToken);
    }

    private sealed record InterimWork(Func<Task> Arrived, Func<Task> PublishAsync);

    private long _frameWarningGeneration;

    private sealed class StreamedOutcomes(int count)
    {
        private readonly Lock _gate = new();
        private readonly TranslationOutcome?[] _outcomes = new TranslationOutcome?[count];
        private readonly bool[] _withdrawn = new bool[count];
        private readonly List<int> _newlyWithdrawn = [];
        private TaskCompletionSource _arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _fresh;

        public void Report(int index, TranslationOutcome outcome)
        {
            if (index == PartialResults.Reset)
            {
                lock (_gate)
                {
                    for (var i = 0; i < _outcomes.Length; i++) WithdrawLocked(i);
                }
                return;
            }
            if (PartialResults.IsWithdrawal(index, out var withdrawn))
            {
                if (withdrawn >= _outcomes.Length) return;
                lock (_gate) WithdrawLocked(withdrawn);
                return;
            }
            if (index < 0 || index >= _outcomes.Length || outcome.TranslatedText is null) return;
            lock (_gate)
            {
                if (_withdrawn[index]) return;
                _outcomes[index] = outcome;
                _fresh = true;
                _arrived.TrySetResult();
            }
        }

        private void WithdrawLocked(int index)
        {
            if (_withdrawn[index]) return;
            _withdrawn[index] = true;
            _outcomes[index] = null;
            _newlyWithdrawn.Add(index);
            _fresh = true;
            _arrived.TrySetResult();
        }

        public Task Arrived()
        {
            lock (_gate) return _arrived.Task;
        }

        public (TranslationOutcome?[]? Snapshot, IReadOnlyList<int> Withdrawn) Take()
        {
            lock (_gate)
            {
                int[] withdrawn = [.. _newlyWithdrawn];
                _newlyWithdrawn.Clear();
                if (!_fresh) return (null, withdrawn);
                _fresh = false;
                _arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                return ((TranslationOutcome?[])_outcomes.Clone(), withdrawn);
            }
        }
    }

    private async Task<T> AwaitWithSceneChecksAsync<T>(
        Task<T> operation, Stopwatch clock, CancellationToken cancellationToken,
        long? abandonGeneration = null, long? ocrStartedTimestamp = null, InterimWork? interim = null)
    {
        void EnsureCurrent()
        {
            if (abandonGeneration is { } generation && (orchestrator.PipelineVersion != _processingPipeline || !_sceneValidity.IsCurrent(generation) || _pendingTextGone))
                throw new SceneSupersededException();
        }

        EnsureCurrent();
        var interval = TimeSpan.FromSeconds(1.0 / Math.Clamp(options.Fps, 0.5, 30.0));
        // A short OCR often finishes just after the first capture tick. Give it
        // half a tick more before a periodic check, then still check AFTER completion
        // whenever it took at least one normal interval. This avoids capture both
        // before and after that short operation without publishing an unchecked result.
        var nextCheckDelay = ocrStartedTimestamp is { } started
            ? OcrSceneCheckTiming.FirstCheckDelay(interval) - Stopwatch.GetElapsedTime(started)
            : interval;
        if (nextCheckDelay < TimeSpan.Zero) nextCheckDelay = TimeSpan.Zero;
        bool NeedsCompletionCheck(bool periodicCheck) => ocrStartedTimestamp is { } ocrStarted
            ? OcrSceneCheckTiming.RequiresCompletionCheck(Stopwatch.GetElapsedTime(ocrStarted), interval, periodicCheck)
            : periodicCheck;
        // Cache hits and fast OCR retain the path with no additional capture.
        if (operation.IsCompleted && !NeedsCompletionCheck(false))
            return await operation.ConfigureAwait(false);
        using var polling = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var checkedScene = false;
        try
        {
            while (!operation.IsCompleted)
            {
                var checkAt = clock.Elapsed + nextCheckDelay;
                nextCheckDelay = interval;
                while (true)
                {
                    var wake = interim is null ? (Task)operation : Task.WhenAny(operation, interim.Arrived());
                    await DelayWithFastTrackAsync(checkAt - clock.Elapsed, wake, clock, polling.Token).ConfigureAwait(false);
                    if (operation.IsCompleted || interim is null || !interim.Arrived().IsCompleted) break;
                    EnsureCurrent();
                    await interim.PublishAsync().ConfigureAwait(false);
                }
                if (operation.IsCompleted) break;
                try { CheckSceneWhileBusy(clock, cancellationToken); }
                catch (Exception) when (!cancellationToken.IsCancellationRequested)
                {
                    InvalidateUnavailableScene(cancellationToken);
                    throw;
                }
                checkedScene = true;
                EnsureCurrent();
                // Apply the player's edits on the session thread while a remote
                // translation is pending. Never race the dictionaries from the UI.
                if (abandonGeneration is not null && _corrections.Arrived.IsCompleted)
                {
                    await ApplyCorrectionsAsync(clock, cancellationToken).ConfigureAwait(false);
                    EnsureCurrent();
                }
            }
            var result = await operation.ConfigureAwait(false);
            // Close the gap between the last periodic check and a slow response.
            if (NeedsCompletionCheck(checkedScene))
            {
                try { CheckSceneWhileBusy(clock, cancellationToken); }
                catch (Exception) when (!cancellationToken.IsCancellationRequested)
                {
                    InvalidateUnavailableScene(cancellationToken);
                    throw;
                }
            }
            EnsureCurrent();
            return result;
        }
        catch (SceneSupersededException)
        {
            // The bounded owner observes/drains translation tasks. Only this frame's
            // wait ends: the paid request can still fill cache and serve a later view.
            throw;
        }
        catch
        {
            // Do not leave a faulting provider/OCR task unobserved if capture fails.
            // Cancellation is propagated through the same token passed to operation.
            try { await operation.ConfigureAwait(false); }
            catch (Exception) { /* The original failure is rethrown below. */ }
            throw;
        }
        finally
        {
            polling.Cancel();
        }
    }

    /// <summary>
    /// Lokalne sprawdzenie klatki (bez dostawcy) z tymi samymi kontrolami sceny co
    /// tłumaczenie: przy wolnej bazie nieaktualna klatka też jest porzucana.
    /// </summary>
    private async Task<IReadOnlyList<TranslationOutcome?>> TranslateLocalWithSceneChecksAsync(
        IReadOnlyList<string> texts, long generation, Stopwatch clock, CancellationToken cancellationToken)
    {
        var lookup = orchestrator.TranslateLocalAsync(texts, cancellationToken);
        try
        {
            return await AwaitWithSceneChecksAsync(lookup, clock, cancellationToken, generation).ConfigureAwait(false);
        }
        catch (SceneSupersededException)
        {
            // W odróżnieniu od tłumaczeń nie ma tu właściciela (BoundedTranslationWork),
            // który by je obserwował — porzucone sprawdzenie nie może zostawić
            // nieobserwowanego wyjątku (np. anulowanej epoki pipeline'u).
            _ = lookup.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            _abandonedLocalLookups.RemoveAll(static t => t.IsCompleted);
            _abandonedLocalLookups.Add(lookup);
            throw;
        }
    }

    private async Task DrainAbandonedLocalLookupsAsync()
    {
        foreach (var lookup in _abandonedLocalLookups)
        {
            try
            {
                await lookup.ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Wynik porzuconego sprawdzenia nikogo nie interesuje — liczy się tylko,
                // że skończyło pracę na bazie przed Completion.
            }
        }
        _abandonedLocalLookups.Clear();
    }

    private void InvalidateUnavailableScene(CancellationToken cancellationToken)
    {
        _sceneValidity.Reset();
        InvalidateScene(cancellationToken);
        _previousGrid = null;
        _changeDetector.Reset();
        _motionDeadline.Reset();
        _refreshAfterBusyChanges = true;
    }


    private void CheckSceneWhileBusy(Stopwatch clock, CancellationToken cancellationToken)
    {
        var started = options.EnableDiagnostics ? Stopwatch.GetTimestamp() : 0;
        try { CheckSceneWhileBusyCore(clock, cancellationToken); }
        finally
        {
            if (options.EnableDiagnostics)
            {
                _diagnosticSceneChecks++;
                _diagnosticSceneCheckMs += Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            }
        }
    }

    private static async Task<T> ObserveOperationTimeAsync<T>(Task<T> operation, long started, Action<double> completed)
    {
        try { return await operation.ConfigureAwait(false); }
        finally { completed(Stopwatch.GetElapsedTime(started).TotalMilliseconds); }
    }

    private void CheckSceneWhileBusyCore(Stopwatch clock, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsOriginalWindow() || NativeMethods.IsIconic(gameWindowHandle))
        {
            InvalidateUnavailableScene(cancellationToken);
            return;
        }
        if (_pauseGate.IsPaused || _pauseGate.Observe(ReadGameVisibility()) == GamePauseTransition.Paused)
        {
            if (!_busyPause)
            {
                _busyPause = true;
                InvalidateUnavailableScene(cancellationToken);
                Emit(new LiveUpdate("Live wstrzymany — gra w tle", ClearOverlay: true, HideOverlay: true), cancellationToken);
            }
            return;
        }
        var sampledAt = clock.Elapsed;
        var (bitmap, usedScreenFallback) = CaptureGameFrame();
        using (bitmap)
        {
            if (bitmap is null)
            {
                InvalidateUnavailableScene(cancellationToken);
                return;
            }
            if (ShouldWarnScreenFallback(usedScreenFallback))
            {
                _warnedAboutScreenFallback = true;
                logger.LogWarning("Kontrola sceny wymaga przechwytywania ekranu");
                EmitScreenFallbackWarning(
                    "⚠ To okno wymaga przechwytywania ekranu: inne okna nad grą mogą znaleźć się w kadrze.", clock, cancellationToken);
            }
            var frameRect = new RectPx(0, 0, bitmap.Width, bitmap.Height);
            var analysis = ObserveCapturedFrame(bitmap, frameRect, usedScreenFallback, sampledAt, cancellationToken);
            // These samples advance _previousGrid. Tell the normal stabilizer about
            // changes seen only while busy, or a small new dialog could wait for the
            // four-second rescan even though we already observed its appearance.
            if (analysis.SignificantFraction > options.ChangeThreshold)
                _refreshAfterBusyChanges = true;
            _motionDeadline.Observe(analysis.StrongChangedFraction >= options.MotionThreshold, clock.Elapsed, MotionPause);
            if (_pendingTextAreas.Count > 0)
            {
                var covered = _pendingTextAreas.Where(area => !_presentByTracking.Contains(area.Key) && ScreenCapture.IsTextAreaClearlyEmpty(
                        bitmap, area.Box, area.TextRgb, area.BackgroundRgb, ref _presenceRowBuffer)
                    || (!usedScreenFallback && ScreenCapture.IsKnownTextAbsent(
                        bitmap, area.Box, area.TextRgb, area.BackgroundRgb, ref _presenceRowBuffer))).ToList();
                if (covered.Count > 0)
                {
                    _pendingTextGone = true;
                    _refreshAfterBusyChanges = true;
                    // Zniknięcie tekstu to zmiana obrazu z chwili tej próbki.
                    _lastObservedChangeAt = sampledAt;
                    // The whole unpublished frame is discarded. Retry all its candidate
                    // areas, including unchanged menu text that has not appeared yet.
                    foreach (var area in _pendingTextAreas)
                        _pendingDirtyRegion = _pendingDirtyRegion?.Union(area.Box) ?? area.Box;
                    RemoveLocalBlocks(covered.Select(static area => area.Key), cancellationToken, status: "Live: tekst zniknął w trakcie tłumaczenia — usuwam.");
                }
            }
        }
    }

    private void RemoveLocalBlocks(IEnumerable<string> keys, CancellationToken cancellationToken,
        TimeSpan? ghostSince = null, IReadOnlySet<string>? ghostKeys = null, string status = "Live: usuwam zastąpiony napis.")
    {
        var keyList = keys.ToArray();
        var inSubtitle = keyList.Where(_subtitleContent.Contains).ToHashSet(StringComparer.Ordinal);
        var updatedSubtitle = _subtitleContent.Remove(keyList);
        var removed = false;
        foreach (var key in keyList)
        {
            _ghosts.Remove(key);
            _tracks.Remove(key);
            CancelLostRead(key);
            _movedAt.Remove(key);
            _absenceSuspects.Remove(key);
            if (_displayed.Remove(key, out var old))
            {
                _invalidatedTranslations.Add(old.NormalizedTranslation);
                removed = true;
                if (ghostSince is { } since && old.SourceText.Length > 0 && !old.Provisional
                    && (ghostKeys is null || ghostKeys.Contains(key)))
                    _ghosts[key] = (old with { Misses = 0 }, since, inSubtitle.Contains(key), true);
            }
            _blockFingerprints.Remove(key);
            _readings.Reset(key);
        }
        if (!removed && updatedSubtitle is null) return;
        var bounds = ScreenCapture.GetWindowBounds(gameWindowHandle);
        _lastEmittedBounds = bounds;
        Emit(new LiveUpdate(status, BuildDisplayList(bounds),
                SubtitleText: updatedSubtitle, WindowBounds: bounds)
            {
                ClearSubtitle = updatedSubtitle is { Length: 0 },
                PreserveSubtitleLifetime = updatedSubtitle is not null,
                SubtitleQualityWarning = _subtitleContent.HasFlagged,
            }, cancellationToken);
    }

    private static RectPx ToSampleBox(RectPx windowBox, RectPx region, double scaleBack)
    {
        // Include all edge pixels. An inward-rounded crop could miss a thin glyph
        // and incorrectly identify its box as a uniform covering panel.
        var x = (int)Math.Floor((windowBox.X - region.X) / scaleBack);
        var y = (int)Math.Floor((windowBox.Y - region.Y) / scaleBack);
        var right = (int)Math.Ceiling((windowBox.Right - region.X) / scaleBack);
        var bottom = (int)Math.Ceiling((windowBox.Bottom - region.Y) / scaleBack);
        return new RectPx(x, y, right - x, bottom - y);
    }

    private static double Luminance(int rgb) =>
        0.299 * ((rgb >> 16) & 0xFF) + 0.587 * ((rgb >> 8) & 0xFF) + 0.114 * (rgb & 0xFF);

    /// <summary>
    /// Blok z puli zajmujący to samo miejsce co nowy odczyt (nachodzenie co najmniej
    /// w połowie mniejszego z boxów). Blok już przejęty w tym przebiegu nie liczy się.
    /// </summary>
    private static (string Key, LiveOverlayBlock Block)? FindOverlapping(
        KeyedTextBlock candidate,
        IReadOnlyDictionary<string, LiveOverlayBlock> pool,
        IReadOnlyDictionary<string, LiveOverlayBlock> alreadyReused)
    {
        var box = candidate.Block.Box;
        long area = (long)box.Width * box.Height;
        if (area <= 0) return null;

        (string Key, LiveOverlayBlock Block)? best = null;
        long bestOverlap = 0;
        foreach (var (key, displayed) in pool)
        {
            if (alreadyReused.ContainsKey(key) || displayed.SourceText.Length == 0) continue;
            var overlap = box.Intersect(displayed.WindowRelativeBox);
            if (overlap.IsEmpty) continue;
            long displayedArea = (long)displayed.WindowRelativeBox.Width * displayed.WindowRelativeBox.Height;
            var overlapArea = (long)overlap.Width * overlap.Height;
            if (overlapArea < Math.Min(area, displayedArea) * JitterOverlapFraction) continue;
            if (overlapArea > bestOverlap)
            {
                bestOverlap = overlapArea;
                best = (key, displayed);
            }
        }
        return best;
    }

    private IReadOnlyList<OcrLine> WindowLines(
        OcrResult ocrResult, OcrBitmap frame, double scaleBack, RectPx ocrRegion, bool partialOcr, RectPx capturedFrameRect)
    {
        var lines = ocrResult.Lines;
        if (Math.Abs(scaleBack - 1.0) > 0.001)
        {
            lines = lines
                .Select(line => new OcrLine(
                    line.Text,
                    line.Box.Scale(scaleBack),
                    line.Words.Select(w => new OcrWord(w.Text, w.Box.Scale(scaleBack))).ToList()))
                .ToList();
        }

        // Współrzędne OCR są względem wycinka — przenosimy je na układ okna gry.
        if (partialOcr && (ocrRegion.X != 0 || ocrRegion.Y != 0))
        {
            lines = lines
                .Select(line => new OcrLine(
                    line.Text,
                    line.Box.Offset(ocrRegion.X, ocrRegion.Y),
                    line.Words.Select(w => new OcrWord(w.Text, w.Box.Offset(ocrRegion.X, ocrRegion.Y))).ToList()))
                .ToList();
        }

        if (options.IgnoreRegions.Count > 0 && capturedFrameRect.Width > 0 && capturedFrameRect.Height > 0)
        {
            lines = lines.Where(line =>
            {
                var relativeX = (line.Box.X + line.Box.Width / 2.0) / capturedFrameRect.Width;
                var relativeY = (line.Box.Y + line.Box.Height / 2.0) / capturedFrameRect.Height;
                return !options.IgnoreRegions.Any(region => region.Contains(relativeX, relativeY));
            }).ToList();
        }

        if (options.Zones.Count > 0)
        {
            lines = lines.Where(line => GameZone.At(options.Zones, line.Box, capturedFrameRect) != GameZoneKind.Protected).ToArray();
        }

        // Komunikat nakładki odfiltrowujemy już na poziomie linii: zgrupowany z tekstem gry
        // („⚠ Brak klucza DeepL” nad „Chapter 3”) przestałby przypominać komunikat i poszedłby
        // do dostawcy. Sprawdzenie na blokach niżej zostaje jako druga ochrona.
        if (options.NoticeEcho is { } lineEcho) lines = lineEcho.RemoveEchoLines(lines);
        if (options.DetectInlineIcons) lines = InlineIcons.Annotate(frame, lines, ocrRegion, scaleBack);
        return lines;
    }

    private IReadOnlyList<TextBlock> GroupByZone(IReadOnlyList<OcrLine> lines, RectPx frameRect)
    {
        if (options.Zones.Count == 0) return TextBlockGrouper.Group(lines);
        // Keep dialogue and game-world text out of neighbouring UI columns.
        var groups = lines.GroupBy(line => GameZone.At(options.Zones, line.Box, frameRect));
        return groups.SelectMany(group => group.Key == GameZoneKind.Menu
            ? group.Select(line => new TextBlock(line.Text, line.Box, [line]))
            : TextBlockGrouper.Group(group.ToArray())).OrderBy(b => b.Box.Y).ThenBy(b => b.Box.X).ToArray();
    }

    private async Task<EarlyRead?> ProbeKnownTextAsync(
        OcrBitmap frame, double scaleBack, RectPx ocrRegion, bool partialOcr, RectPx capturedFrameRect,
        Stopwatch clock, CancellationToken cancellationToken)
    {
        var generation = _sceneValidity.Generation;
        var watch = Stopwatch.StartNew();
        var operation = ocrProvider.RecognizeAsync(frame, orchestrator.SourceLanguage, cancellationToken);
        var ocr = await AwaitWithSceneChecksAsync(operation, clock, cancellationToken).ConfigureAwait(false);
        if (!_sceneValidity.IsCurrent(generation) || orchestrator.PipelineVersion != _processingPipeline) return null;
        var ocrMs = watch.Elapsed.TotalMilliseconds;
        orchestrator.Latency.Record(LatencyStage.Ocr, ocrMs);

        var lines = WindowLines(ocr, frame, scaleBack, ocrRegion, partialOcr, capturedFrameRect);
        var texts = TextBlockSplitter.SplitLabels(GroupByZone(lines, capturedFrameRect),
                box => BlockColorSampler.SampleColors(frame.PixelsBgra32, frame.Width, frame.Height, frame.Stride,
                    GlyphCoverBuilder.ToSampleBox(box, ocrRegion, scaleBack)).TextRgb, preserveValues: options.RenderGlyphCovers())
            .Select(static block => block.Text)
            .Where(orchestrator.ShouldTranslateLive)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var probe = new Dictionary<string, TranslationOutcome?>(texts.Count, StringComparer.Ordinal);
        if (texts.Count == 0) return new EarlyRead(ocr, ocrMs, probe, false, _processingPipeline);

        try
        {
            var local = await TranslateLocalWithSceneChecksAsync(texts, generation, clock, cancellationToken).ConfigureAwait(false);
            for (var i = 0; i < texts.Count; i++) probe[texts[i]] = local[i];
            return new EarlyRead(ocr, ocrMs, probe, local.All(static x => x is not null), _processingPipeline);
        }
        catch (SceneSupersededException)
        {
            return null;
        }
    }

    private async Task ProcessFrameAsync(
        OcrBitmap frame, double scaleBack, RectPx ocrRegion, bool partialOcr, RectPx capturedFrameRect,
        long captureMs, double peakChangedFraction, long captureStartedTimestamp,
        bool usedScreenFallback, Stopwatch clock, CancellationToken cancellationToken, OcrBitmap? nativeFrame = null,
        EarlyRead? early = null)
    {
        var generation = _sceneValidity.Generation;
        var correctionRevision = _correctionRevision;
        _frameWarningGeneration = orchestrator.QualityWarnings.Generation;
        var ocrWatch = Stopwatch.StartNew();
        var ocrChecksBefore = _diagnosticSceneChecks;
        var ocrCheckMsBefore = _diagnosticSceneCheckMs;
        double? ocrOperationMs = null;
        var ocrStarted = Stopwatch.GetTimestamp();
        OcrResult ocrResult;
        long ocrMs;
        if (early is null)
        {
            var ocrTask = ocrProvider.RecognizeAsync(frame, orchestrator.SourceLanguage, cancellationToken);
            if (options.EnableDiagnostics)
                ocrTask = ObserveOperationTimeAsync(ocrTask, ocrStarted, elapsed => ocrOperationMs = elapsed);
            ocrResult = await AwaitWithSceneChecksAsync(ocrTask, clock, cancellationToken, ocrStartedTimestamp: ocrStarted).ConfigureAwait(false);
            ocrMs = ocrWatch.ElapsedMilliseconds;
            orchestrator.Latency.Record(LatencyStage.Ocr, ocrWatch.Elapsed.TotalMilliseconds);
        }
        else
        {
            ocrResult = early.Ocr;
            ocrMs = (long)early.OcrMs;
            ocrOperationMs = early.OcrMs;
        }
        var ocrSceneChecks = _diagnosticSceneChecks - ocrChecksBefore;
        var ocrSceneCheckMs = _diagnosticSceneCheckMs - ocrCheckMsBefore;
        if (orchestrator.PipelineVersion != _processingPipeline || !_sceneValidity.IsCurrent(generation) || _pendingTextGone)
        {
            _refreshAfterBusyChanges = true;
            _frameDiscarded = true;
            return;
        }
        var rawLineCount = ocrResult.Lines.Count;

        var lines = WindowLines(ocrResult, frame, scaleBack, ocrRegion, partialOcr, capturedFrameRect);

        var blocks = TextBlockSplitter.SplitLabels(KeepConfirmedSplit(GroupByZone(lines, capturedFrameRect)),
                box => BlockColorSampler.SampleColors(frame.PixelsBgra32, frame.Width, frame.Height, frame.Stride,
                    GlyphCoverBuilder.ToSampleBox(box, ocrRegion, scaleBack)).TextRgb, preserveValues: options.RenderGlyphCovers())
            .Where(block => orchestrator.ShouldTranslateLive(block.Text))
            .ToList();
        var keyed = LiveBlockKeyer.AssignKeys(blocks, orchestrator.CorpusIdentity, _displayed, partialOcr ? ocrRegion : null);

        // Diagnostyka whiffów OCR (tylko narzędzia dev): pełny przebieg nie widzi NIC,
        // choć nakładka ma bloki — zapisujemy klatkę, żeby odróżnić zepsuty capture
        // od czknięcia silnika OCR.
        if (options.DebugFrameDumpDir is { Length: > 0 } dumpDir
            && !partialOcr && keyed.Count == 0 && _displayed.Count >= 3)
        {
            try
            {
                Directory.CreateDirectory(dumpDir);
                var dumpPath = Path.Combine(dumpDir, $"whiff-{DateTime.Now:HHmmss-fff}.png");
                ScreenCapture.SavePng(frame, dumpPath);
                Emit(new LiveUpdate(
                    $"Live: diagnostyka — pusty wynik OCR ({rawLineCount} linii surowych), zrzut: {dumpPath}"),
                    cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                or System.Runtime.InteropServices.ExternalException or ArgumentException)
            {
                // GDI+ zgłasza błędy zapisu (pełny dysk, enkoder) jako ExternalException —
                // diagnostyka nie może ubić diagnozowanej sesji licznikiem awarii.
                logger.LogWarning(ex, "Nie udało się zapisać diagnostycznego zrzutu klatki");
            }
        }

        // Ochrona przed pętlą sprzężenia (gdy wykluczenie nakładki z przechwytywania
        // zawiedzie): blok, którego tekst jest naszym własnym wyświetlanym tłumaczeniem
        // albo komunikatem nakładki („⚠ Brak klucza DeepL”), nie wraca do tłumaczenia —
        // komunikat wysłany do dostawcy kosztowałby znaki i wrócił jako „napis z gry”.
        var identityEchoSafe = options.IdentityEchoSafe();
        var displayedTranslations = _displayed.Values
            .Where(d => !identityEchoSafe || !IsIdentity(d))
            .Select(static d => d.NormalizedTranslation)
            .Concat(_invalidatedTranslations)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Consume only entries available to this fresh OCR. Local removals later
        // in this frame must survive to protect the next capture from overlay feedback.
        _invalidatedTranslations.Clear();
        var noticeEcho = options.NoticeEcho;
        keyed = keyed
            .Where(k => !displayedTranslations.Contains(k.NormalizedText)
                && noticeEcho?.IsEcho(k.NormalizedText) != true)
            .ToList();

        // Stabilizacja odczytów: nad ruchomą/zajętą grafiką OCR czyta ten sam napis za
        // każdym razem trochę inaczej („Last Played: 06.08.2026” / „Lasi Played: 06.0840261”).
        // Każdy wariant to nowy klucz, nowe zapytanie do API i nowy dymek — miganie.
        // Blok podobny do już wyświetlanego w tym samym miejscu przejmuje jego tłumaczenie;
        // nowy odczyt zastępuje stary dopiero, gdy powtórzy się (prawdziwa zmiana treści
        // jest stabilna, drżenie OCR — nie).
        var reused = new Dictionary<string, LiveOverlayBlock>(StringComparer.Ordinal);
        // Nowy odczyt zastępujący stary dziedziczy jego styl (rozmiar, box, kolory) —
        // podmiana ma zmieniać tekst, nigdy wygląd dymka.
        var inheritFrom = new Dictionary<string, LiveOverlayBlock>(StringComparer.Ordinal);
        var accepted = new List<KeyedTextBlock>(keyed.Count);
        var observedReadingKeys = new HashSet<string>(StringComparer.Ordinal);
        var replacedKeys = new HashSet<string>(StringComparer.Ordinal);
        var confirmedBoxes = new Dictionary<string, RectPx>(StringComparer.Ordinal);
        var restoredSubtitleKeys = new List<string>();
        foreach (var stale in _heldPrefixes.Where(h => _cycleTime - h.Value.FirstSeen > options.TypingPrefixHoldLimit * 2).Select(h => h.Key).ToList())
            _heldPrefixes.Remove(stale);
        foreach (var candidate in keyed)
        {
            if (_displayed.ContainsKey(candidate.Key))
            {
                _heldPrefixes.Remove(candidate.Key);
                observedReadingKeys.Add(candidate.Key);
                _readings.Reset(candidate.Key);
                accepted.Add(candidate);
                continue;
            }

            var match = FindOverlapping(candidate, _displayed, reused);
            if (match is null)
            {
                if (HoldsTypingPrefix(candidate)) continue;
                if (AwaitsSecondReading(candidate)) continue;
                // Miejsce po duchu: podobny albo brudniejszy odczyt wskrzesza ducha
                // (jego tłumaczenie i styl), czysta nowa treść dziedziczy tylko styl.
                var ghost = FindOverlapping(candidate, _ghosts.ToDictionary(g => g.Key, g => g.Value.Block), reused);
                if (ghost is { } g)
                {
                    var ghostSimilarity = TextSimilarity.Ratio(candidate.NormalizedText, g.Block.SourceText);
                    if (ghostSimilarity >= JitterSimilarityThreshold && LiveReadingStabilizer.IsSameText(g.Block.SourceText, candidate.NormalizedText))
                    {
                        if (_ghosts.Remove(g.Key, out var revived) && revived.InSubtitle) restoredSubtitleKeys.Add(g.Key);
                        reused[g.Key] = g.Block with { Misses = 0 };
                        confirmedBoxes[g.Key] = candidate.Block.Box;
                        continue;
                    }
                    if (LiveReadingStabilizer.IsImplausibleReading(g.Block.SourceText, candidate.NormalizedText)
                        || (!_ghosts[g.Key].PixelEvidence
                            && LiveReadingStabilizer.IsUnrelatedDirtierReading(g.Block.SourceText, candidate.NormalizedText)))
                        continue;
                    _ghosts.Remove(g.Key);
                    inheritFrom[candidate.Key] = g.Block;
                }
                accepted.Add(candidate);
                continue;
            }

            var (oldKey, old) = match.Value;
            var fullFieldChanged = !usedScreenFallback && !_pixelsUnchangedAtCapture.Contains(oldKey)
                && old.WindowRelativeBox.Intersect(ocrRegion) == old.WindowRelativeBox
                && !_presentAtCapture.Contains(oldKey) && !_presentByTracking.Contains(oldKey);
            var decision = _readings.Observe(oldKey, old.SourceText, candidate.NormalizedText, fullFieldChanged);
            if (decision == LiveReadingDecision.Keep
                && LiveReadingStabilizer.IsUnrelatedDirtierReading(old.SourceText, candidate.NormalizedText)
                && !_pixelsUnchangedAtCapture.Contains(oldKey))
            {
                if (_presentAtCapture.Contains(oldKey))
                {
                    observedReadingKeys.Add(oldKey);
                    reused[oldKey] = old;
                }
                continue;
            }
            observedReadingKeys.Add(oldKey);
            if (decision == LiveReadingDecision.Replace)
            {
                if (!LiveReadingStabilizer.IsSameText(old.SourceText, candidate.NormalizedText)) replacedKeys.Add(oldKey);
                if (HoldsTypingPrefix(candidate)) continue;
                inheritFrom[candidate.Key] = old;
                accepted.Add(candidate);
                continue;
            }
            if (decision == LiveReadingDecision.Confirm)
            {
                // One prompt OCR confirmation of a plausible change. Do not wait
                // for the four-second static scan, and do not send this candidate yet.
                _readingRetryRequested = true;
                var confirmationRegion = candidate.Block.Box.Union(old.WindowRelativeBox);
                _pendingDirtyRegion = _pendingDirtyRegion?.Union(confirmationRegion) ?? confirmationRegion;
            }
            reused[oldKey] = old with { Misses = 0 };
            if (decision == LiveReadingDecision.Keep) confirmedBoxes[oldKey] = candidate.Block.Box;
        }
        _absenceSuspects.ExceptWith(observedReadingKeys);
        _absenceSuspects.ExceptWith(reused.Keys);
        // A missing observation breaks the streak only inside the scanned area;
        // a partial OCR elsewhere is not evidence about an untouched block.
        foreach (var (key, displayed) in _displayed)
        {
            if ((!partialOcr || displayed.WindowRelativeBox.IntersectsWith(ocrRegion))
                && !observedReadingKeys.Contains(key))
                _readings.Reset(key);
        }
        keyed = accepted;

        // A confirmed replacement, or missing OCR over a now-uniform former text
        // box, is evidence that the old label has ended. Remove it before waiting
        // for translation, without clearing unrelated menu entries. Texture or an
        // incomplete crop remains uncertain and keeps the normal OCR miss grace.
        var acceptedKeys = keyed.Select(static k => k.Key).ToHashSet(StringComparer.Ordinal);
        var vanishedKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (key, old) in _displayed)
        {
            if (observedReadingKeys.Contains(key) || acceptedKeys.Contains(key) || reused.ContainsKey(key)) continue;
            if (_presentByTracking.Contains(key)
                || (_captureBoxes.TryGetValue(key, out var capturedBox) && capturedBox != old.WindowRelativeBox)) continue;
            if (old.WindowRelativeBox.Intersect(ocrRegion) != old.WindowRelativeBox) continue;
            var oldSample = ToSampleBox(old.WindowRelativeBox, ocrRegion, scaleBack);
            if (TextPresenceProbe.IsClearlyEmpty(frame, oldSample, old.ColorRgb, old.BackgroundRgb))
                replacedKeys.Add(key);
            else if (!usedScreenFallback
                && KnownTextAbsenceProbe.IsKnownTextAbsent(frame, oldSample, old.ProbeTextRgb, old.ProbeBackgroundRgb))
                vanishedKeys.Add(key);
        }
        replacedKeys.ExceptWith(acceptedKeys);
        foreach (var key in replacedKeys) reused.Remove(key);
        replacedKeys.UnionWith(vanishedKeys);
        RemoveLocalBlocks(replacedKeys, cancellationToken, _cycleTime, vanishedKeys);

        // These are the same samples used for rendering below. Preparing them now
        // also lets pending work verify that its source text has not been covered.
        var sampledStyles = keyed.Select(k =>
        {
            var box = k.Block.Box;
            // Keep the existing rendering sample geometry; absence evidence below
            // uses the separately outward-rounded full box to protect edge glyphs.
            var sampleBox = new RectPx(
                (int)((box.X - ocrRegion.X) / scaleBack),
                (int)((box.Y - ocrRegion.Y) / scaleBack),
                Math.Max(1, (int)(box.Width / scaleBack)),
                Math.Max(1, (int)(box.Height / scaleBack)));
            return BlockColorSampler.SampleColors(frame.PixelsBgra32, frame.Width, frame.Height, frame.Stride, sampleBox);
        }).ToList();
        for (var i = 0; i < keyed.Count; i++)
        {
            var colors = sampledStyles[i];
            _pendingTextAreas.Add(new PendingTextArea(keyed[i].Key, keyed[i].Block.Box,
                colors.TextRgb, colors.BackgroundRgb));
        }

        Task<IReadOnlyList<GlyphCover?>>? coverTask = null;
        var earlyKeys = new HashSet<string>(StringComparer.Ordinal);
        var coverWatch = Stopwatch.StartNew();
        double coverBuildMs = 0;
        if (keyed.Count > 0 && options.BuildGlyphCovers())
        {
            var previousCovers = keyed
                .Select(k => _displayed.TryGetValue(k.Key, out var p) ? ((RectPx, GlyphCover?)?)(p.WindowRelativeBox, p.Cover) : null)
                .ToList();
            var coverKeyed = keyed.ToList();
            var patch = RendersPatches;
            coverTask = Task.Run(() =>
            {
                var result = BuildCovers(frame, coverKeyed, ocrRegion, scaleBack, previousCovers, allowSoft: !TracksBlocks, patch);
                coverBuildMs = coverWatch.Elapsed.TotalMilliseconds;
                return result;
            }, CancellationToken.None);
        }

        var translateWatch = Stopwatch.StartNew();
        var translationChecksBefore = _diagnosticSceneChecks;
        var translationCheckMsBefore = _diagnosticSceneCheckMs;
        IReadOnlyList<TranslationOutcome> outcomes;
        try
        {
            if (keyed.Count == 0)
            {
                // Retained readings need no translation slot. Finish this frame so
                // a confirmation OCR cannot be held up by obsolete provider work.
                outcomes = [];
            }
            else
            {
                // A scene check during OCR may already have seen a local change.
                // Verify its accepted areas before sending that now-obsolete text.
                if (_refreshAfterBusyChanges && _pendingTextAreas.Count > 0)
                {
                    CheckSceneWhileBusy(clock, cancellationToken);
                    if (_pendingTextGone || !_sceneValidity.IsCurrent(generation))
                        throw new SceneSupersededException();
                }
                var texts = keyed.Select(static k => k.Block.Text).ToList();
                var local = early is { } carried && texts.TrueForAll(carried.Probe.ContainsKey)
                    ? texts.Select(text => carried.Probe[text]).ToList()
                    : await TranslateLocalWithSceneChecksAsync(texts, generation, clock, cancellationToken)
                        .ConfigureAwait(false);
                if (early is { LocalOnly: true } && local.Any(static o => o is null)) throw new SceneSupersededException();
                if (local.All(static o => o is not null))
                {
                    // Cała klatka jest znana (korekty, słownik, cache): bez miejsca w kolejce
                    // tłumaczeń, więc wolne zapytanie do dostawcy ze starszej klatki nie
                    // wstrzymuje napisów, które mamy już lokalnie.
                    outcomes = local.Select(static o => o!).ToList();
                }
                else
                {
                    // Wynik próby trafia do tłumaczenia: znane teksty nie są szukane w bazie
                    // drugi raz (podwójny licznik użyć i zbędne zapytanie na gorącej ścieżce).
                    Task<IReadOnlyList<TranslationOutcome>>? translation;
                    var streamed = coverTask is not null && !usedScreenFallback && orchestrator.StreamsPartialResults ? new StreamedOutcomes(texts.Count) : null;
                    IReadOnlyList<GlyphCover?>? earlyCovers = null;
                    var earlyCoversAwaited = false;
                    async Task<IReadOnlyList<GlyphCover?>?> EarlyCoversAsync()
                    {
                        if (earlyCoversAwaited || coverTask is null) return earlyCovers;
                        earlyCoversAwaited = true;
                        try
                        {
                            earlyCovers = await coverTask.ConfigureAwait(false);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            ReportSwallowed(LiveErrorCategory.GlyphCover, ex);
                            logger.LogDebug(ex, "Łatka napisu nie powstała");
                        }
                        return earlyCovers;
                    }
                    while (!_translationWork.TryStart(
                               () => orchestrator.TranslateTextsAsync(texts, local, streamed is null ? null : streamed.Report, cancellationToken),
                               out translation))
                    {
                        // Free local results must not queue behind two unrelated provider calls.
                        if (earlyKeys.Count == 0 && !usedScreenFallback && local.Any(static o => o?.IsTranslated == true)
                            && await EarlyCoversAsync().ConfigureAwait(false) is { } ready)
                            PublishKnownBlocks(keyed, local, ready, sampledStyles, inheritFrom, earlyKeys, frame, ocrRegion, scaleBack,
                                generation, cancellationToken, proof: nativeFrame, proofFrameRect: capturedFrameRect);
                        await AwaitWithSceneChecksAsync(_translationWork.WaitForCapacityAsync(),
                            clock, cancellationToken, generation).ConfigureAwait(false);
                    }
                    if (coverTask is not null && local.Any(static o => o is not null) && !translation!.IsCompleted)
                    {
                        if (await EarlyCoversAsync().ConfigureAwait(false) is { } knownCovers && !translation.IsCompleted)
                            PublishKnownBlocks(keyed, local, knownCovers, sampledStyles, inheritFrom, earlyKeys, frame, ocrRegion, scaleBack,
                                generation, cancellationToken, proof: nativeFrame, proofFrameRect: capturedFrameRect);
                    }
                    var interim = streamed is null
                        ? null
                        : new InterimWork(streamed.Arrived, async () =>
                        {
                            var (partial, withdrawn) = streamed.Take();
                            if (withdrawn.Count > 0 && !translation!.IsCompleted)
                                WithdrawProvisional(withdrawn.Select(i => keyed[i].Key).Where(earlyKeys.Contains),
                                    "Live: model pomylił liczbę linii — czekam na pewne tłumaczenia.", cancellationToken);
                            if (partial is null || translation!.IsCompleted) return;
                            if (await EarlyCoversAsync().ConfigureAwait(false) is { } streamedCovers && !translation.IsCompleted)
                                PublishKnownBlocks(keyed, partial, streamedCovers, sampledStyles, inheritFrom, earlyKeys, frame, ocrRegion, scaleBack,
                                    generation, cancellationToken, provisional: true, proof: nativeFrame, proofFrameRect: capturedFrameRect);
                        });
                    outcomes = await AwaitWithSceneChecksAsync(translation!,
                        clock, cancellationToken, generation, interim: interim).ConfigureAwait(false);
                }
                // A late provider reply must not overwrite a manual edit shown above.
                if (correctionRevision != _correctionRevision || _corrections.Arrived.IsCompleted)
                {
                    var refreshed = await TranslateLocalWithSceneChecksAsync(texts, generation, clock, cancellationToken)
                        .ConfigureAwait(false);
                    outcomes = outcomes.Select((o, i) => refreshed[i] is { IsManual: true } manual ? manual : o).ToList();
                }
            }
        }
        catch (SceneSupersededException)
        {
            WithdrawProvisional(earlyKeys, "Live: zmiana widoku — usuwam niepotwierdzone napisy.", cancellationToken);
            _refreshAfterBusyChanges = true;
            _frameDiscarded = true;
            return;
        }
        var translateMs = translateWatch.ElapsedMilliseconds;
        IReadOnlyList<GlyphCover?>? covers = null;
        double coverWaitMs = 0;
        if (coverTask is not null)
        {
            var waitWatch = Stopwatch.StartNew();
            try
            {
                covers = await coverTask.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ReportSwallowed(LiveErrorCategory.GlyphCover, ex);
                logger.LogDebug(ex, "Łatka napisu nie powstała");
            }
            coverWaitMs = waitWatch.Elapsed.TotalMilliseconds;
        }

        if (cancellationToken.IsCancellationRequested) return;
        if (orchestrator.PipelineVersion != _processingPipeline || !_sceneValidity.IsCurrent(generation) || _pendingTextGone)
        {
            // The provider may fill its cache, but no block/style/survivor from the
            // obsolete frame is allowed back onto the overlay.
            WithdrawProvisional(earlyKeys, "Live: zmiana widoku — usuwam niepotwierdzone napisy.", cancellationToken);
            _refreshAfterBusyChanges = true;
            _frameDiscarded = true;
            return;
        }

        DropProvisional(Enumerable.Range(0, keyed.Count)
            .Where(i => outcomes[i].TranslatedText is null)
            .Select(i => keyed[i].Key));

        var freshKeys = new List<string>();
        var claimedBoxes = new List<RectPx>();
        var next = new Dictionary<string, LiveOverlayBlock>();
        var nextFingerprints = new Dictionary<string, BlockFingerprint>(_blockFingerprints);

        // Przy częściowym OCR bloki spoza przetworzonego regionu zostają bez zmian.
        if (partialOcr)
        {
            foreach (var (key, displayed) in _displayed)
            {
                if (!displayed.WindowRelativeBox.IntersectsWith(ocrRegion))
                {
                    next[key] = displayed;
                }
            }
        }

        using var confirmation = new MotionConfirmation(this);
        using var still = new StillConfirmation(this, nativeFrame, frame, scaleBack, ocrRegion, capturedFrameRect);
        var rejected = new List<string>();
        var checkStale = !usedScreenFallback && !_frameCapturedInMotion && !_motionDuringProcessing
            && (_refreshAfterBusyChanges || translateMs >= 150) && options.BuildGlyphCovers();

        for (var i = 0; i < keyed.Count; i++)
        {
            var outcome = outcomes[i];
            if (outcome.TranslatedText is not { } translated) continue;

            if (checkStale && (outcome.Origin == TranslationOrigin.Provider || earlyKeys.Contains(keyed[i].Key))
                && !still.Unchanged(keyed[i].Block.Box)
                && confirmation.Confirm(covers?[i]) is not (true, null))
            {
                rejected.Add(keyed[i].Key);
                _refreshAfterBusyChanges = true;
                _pendingDirtyRegion = _pendingDirtyRegion?.Union(keyed[i].Block.Box) ?? keyed[i].Block.Box;
                continue;
            }

            GlyphCover? caughtUp = null;
            if (covers is not null && (_frameCapturedInMotion || _motionDuringProcessing) && !_displayed.ContainsKey(keyed[i].Key))
            {
                var (present, moved) = confirmation.Confirm(i < covers.Count ? covers[i] : null);
                if (!present)
                {
                    _pendingDirtyRegion = _pendingDirtyRegion?.Union(keyed[i].Block.Box) ?? keyed[i].Block.Box;
                    continue;
                }
                caughtUp = moved;
            }

            // Kolor tekstu próbkujemy z oryginalnych pikseli (np. kolor rzadkości przedmiotu).
            var box = keyed[i].Block.Box;
            var sampled = sampledStyles[i];
            var (colorRgb, backgroundRgb, outlineRgb) = sampled;
            var texture = sampled.Texture;
            var cover = covers is not null && i < covers.Count ? covers[i] : null;
            var lineHeight = TextBlockMetrics.MedianLineHeight(keyed[i].Block);
            if (caughtUp is not null && cover is not null)
            {
                box = GlyphFollow.FollowBox(box, cover, caughtUp);
                lineHeight = FollowLineHeight(lineHeight, cover, caughtUp);
                cover = caughtUp;
                if (next.Values.Any(other => Overlaps(other.WindowRelativeBox, box)))
                {
                    _pendingDirtyRegion = _pendingDirtyRegion?.Union(box) ?? box;
                    continue;
                }
            }
            var pendingBackgroundRgb = -1;

            var key = keyed[i].Key;
            while (next.ContainsKey(key))
            {
                key += "'";
            }

            if (_displayed.TryGetValue(key, out var previous) || inheritFrom.TryGetValue(keyed[i].Key, out previous))
            {
                // Histereza stylu: kolejne przebiegi OCR pływają o piksele (wycinek ×2
                // vs pełna klatka, animacje pod tekstem) — nie przebudowujemy wyglądu
                // bloku, dopóki zmiana nie jest znacząca. Koniec z „oddychającą” czcionką.
                // Tolerancje szerokie: box OCR faluje (raz z obwódką, raz bez), a każda
                // zmiana rozmiaru odtwarza dymek od nowa — widoczne jako skok czcionki.
                // Tolerancje liczone od MNIEJSZEJ wartości (symetrycznie): najechany element
                // menu rośnie 68→97 px i musi po zjechaniu wrócić do 68 — przy tolerancji od
                // większej wartości 68 „mieściło się” w 97 i napis zostawał powiększony.
                var minLine = Math.Min(previous.LineHeight, lineHeight);
                if (Math.Abs(previous.LineHeight - lineHeight) <= Math.Max(2, minLine * 0.35))
                {
                    lineHeight = previous.LineHeight;
                }
                // Pozycja toleruje tylko drobny szum OCR (2 fizyczne piksele).
                // Szeroki próg zależny od rozmiaru tekstu przyklejał napis,
                // a następnie przeskakiwał; rozmiar stabilizujemy osobno.
                box = LiveBlockGeometry.Stabilize(previous.WindowRelativeBox, box);
                // Kolory trzymają się poprzednich, CHYBA ŻE tło pod napisem realnie się zmieniło
                // (najechany rząd: ciemny → żółty) i nowe oświetlenie UTRZYMAŁO SIĘ przez dwa
                // kolejne przebiegi — przewijana grafika faluje jasnością wokół progu i bez
                // tego warunku kolor tekstu skakał co 600 ms.
                var backgroundShifted = previous.BackgroundRgb >= 0 && backgroundRgb >= 0
                    && Math.Abs(Luminance(previous.BackgroundRgb) - Luminance(backgroundRgb)) >= 60;
                var shiftConfirmed = backgroundShifted && previous.PendingBackgroundRgb >= 0
                    && Math.Abs(Luminance(previous.PendingBackgroundRgb) - Luminance(backgroundRgb)) < 30;
                pendingBackgroundRgb = backgroundShifted && !shiftConfirmed ? backgroundRgb : -1;
                if (!shiftConfirmed)
                {
                    if (previous.ColorRgb >= 0) colorRgb = previous.ColorRgb;
                    if (previous.BackgroundRgb >= 0) backgroundRgb = previous.BackgroundRgb;
                    if (previous.OutlineRgb >= 0) outlineRgb = previous.OutlineRgb;
                }

                // Tekstura tła: podmieniana tylko przy realnej zmianie (przewijana grafika),
                // nie przy szumie próbkowania — inaczej rozmyta łatka „oddychała” co przebieg.
                if (previous.Texture is not null && texture is not null
                    && BackgroundTexture.MeanDifference(previous.Texture, texture) < TextureChangeThreshold)
                {
                    texture = previous.Texture;
                }

                if (cover is null && covers is not null && previous.Cover is not null && _displayed.ContainsKey(key))
                {
                    cover = previous.Cover;
                }
            }
            if (_displayed.TryGetValue(key, out var live) && _captureBoxes.TryGetValue(key, out var capturedAt)
                && capturedAt != live.WindowRelativeBox)
            {
                box = live.WindowRelativeBox;
                cover = live.Cover;
            }
            if (cover is not null && cover.Anchor != box)
            {
                cover = cover.AnchorTo(box);
            }

            next[key] = new LiveOverlayBlock(
                box,
                translated,
                TextNormalizer.Normalize(translated),
                lineHeight,
                colorRgb,
                backgroundRgb,
                outlineRgb,
                Texture: texture,
                SourceText: keyed[i].NormalizedText,
                PendingBackgroundRgb: pendingBackgroundRgb,
                Probe: ProbeReference(frame, keyed[i].Block.Box, ocrRegion, scaleBack, sampled),
                Cover: cover,
                QualityIssues: outcome.QualityIssues)
            {
                PreservesValue = keyed[i].Block.ValueStartX is not null,
                CacheKey = outcome.CacheKey,
            };
            orchestrator.QualityWarnings.Record(outcome, _frameWarningGeneration);
            if (caughtUp is not null && cover is not null) _tracks[key] = new TrackState(cover, [], Moving: true);
            // Reference the source box, not the presentation box stabilized above.
            // A rescaled OCR image cannot prove equality with future native pixels.
            // A small complete margin also notices adjacent glyphs added to a label.
            var sourceBox = keyed[i].Block.Box.Inflate(3);
            var fingerprint = !usedScreenFallback && scaleBack == 1.0 && caughtUp is null
                && TextPresenceProbe.CanCheckKnownText(sampled.TextRgb, sampled.BackgroundRgb)
                ? TextRegionFingerprint.FromBitmap(frame, sourceBox.Offset(-ocrRegion.X, -ocrRegion.Y)) : null;
            if (fingerprint is not null)
                nextFingerprints[key] = new BlockFingerprint(sourceBox, capturedFrameRect, fingerprint);
            else
                nextFingerprints.Remove(key);
            claimedBoxes.Add(box);
            if (!_displayed.ContainsKey(key) || earlyKeys.Contains(key))
            {
                freshKeys.Add(key);
            }
        }
        if (rejected.Count > 0) RemoveLocalBlocks(rejected, cancellationToken);
        foreach (var (key, block) in next)
        {
            if (_displayed.TryGetValue(key, out var earlier) && earlier.Provisional
                && earlier.NormalizedTranslation != block.NormalizedTranslation)
                _invalidatedTranslations.Add(earlier.NormalizedTranslation);
        }
        var unsettled = new List<string>();
        for (var i = 0; i < keyed.Count; i++)
        {
            var key = keyed[i].Key;
            if (next.ContainsKey(key) || !_displayed.TryGetValue(key, out var shown) || !shown.Provisional) continue;
            if (outcomes[i].TranslatedText is { } final && TextNormalizer.Normalize(final) == shown.NormalizedTranslation)
                _displayed[key] = shown with { Provisional = false };
            else
                unsettled.Add(key);
        }
        DropProvisional(unsettled);
        // Okres łaski: bloki, których ten przebieg nie widział, nie znikają od razu —
        // Windows OCR miewa puste przebiegi na niezmienionej scenie, a bez łaski każde
        // takie czknięcie zdejmowało i przywracało całą nakładkę (miganie).
        // Bloki przejęte przez drżące odczyty zostają jak rozpoznane (bez nieobecności).
        foreach (var (key, snapshot) in reused)
        {
            if (_captureBoxes.ContainsKey(key) && !_displayed.ContainsKey(key)) continue;
            var block = _displayed.TryGetValue(key, out var current) && current.WindowRelativeBox != snapshot.WindowRelativeBox
                ? current with { Misses = 0 }
                : snapshot;
            next.TryAdd(key, confirmedBoxes.TryGetValue(key, out var seen) && block.WindowRelativeBox == snapshot.WindowRelativeBox
                ? block with { Probe = ProbeReference(frame, seen, ocrRegion, scaleBack, null) }
                : block);
        }

        var sceneCut = peakChangedFraction >= options.SceneCutThreshold;
        foreach (var (key, old) in _displayed)
        {
            if (!next.ContainsKey(key) && _presentByTracking.Contains(key)
                && !claimedBoxes.Any(b => b.IntersectsWith(old.WindowRelativeBox)))
                next[key] = old with { Misses = 0 };
        }
        if (!usedScreenFallback && scaleBack == 1.0)
        {
            // A forced OCR during world motion may miss a still-identical HUD.
            // Exact current pixels also protect it through repeated empty reads
            // when motion is below the scene-cut threshold. Never extend the miss
            // grace without this proof or across an overlapping replacement box.
            foreach (var (key, old) in _displayed)
            {
                if (next.ContainsKey(key) || claimedBoxes.Any(b => b.IntersectsWith(old.WindowRelativeBox))) continue;
                if (!_blockFingerprints.TryGetValue(key, out var reference)
                    || reference.FrameRect != capturedFrameRect) continue;
                if (reference.Image.Matches(TextRegionFingerprint.FromBitmap(
                    frame, reference.SourceBox.Offset(-ocrRegion.X, -ocrRegion.Y))))
                    next[key] = old with { Misses = 0 };
            }
        }
        var survivors = LiveBlockSurvival.Survivors(
            _displayed,
            next.Keys.ToHashSet(StringComparer.Ordinal),
            claimedBoxes,
            sceneCut,
            options.BlockMissGrace);
        foreach (var (key, block) in survivors)
        {
            next[key] = block;
        }

        // Bloki, które właśnie wygasły, zostają duchami (o ile to nie cięcie sceny).
        if (!sceneCut)
        {
            foreach (var (key, block) in _displayed)
            {
                if (!next.ContainsKey(key) && block.SourceText.Length > 0 && !block.Provisional)
                {
                    _ghosts[key] = (block with { Misses = 0 }, _cycleTime, false, false);
                }
            }
        }
        else
        {
            _ghosts.Clear();
        }
        foreach (var expired in _ghosts.Where(g => _cycleTime - g.Value.DroppedAt > GhostLifetime || next.ContainsKey(g.Key)).Select(g => g.Key).ToList())
        {
            _ghosts.Remove(expired);
        }

        // Podejrzenie czknięcia OCR: pełny przebieg nic nie widzi mimo bloków na ekranie
        // albo łaska musiała podtrzymywać zgubione bloki. Na scenie statycznej żadna
        // kolejna zmiana obrazu nie nadejdzie — pętla sama prosi o powtórkę.
        var whiffSuspected = survivors.Count > 0
            || (!partialOcr && keyed.Count == 0 && rawLineCount == 0 && !sceneCut);
        if (whiffSuspected && _whiffRetries < options.MaxWhiffRetries)
        {
            _whiffRetries++;
            _whiffRetryRequested = true;
        }
        else if (!whiffSuspected)
        {
            _whiffRetries = 0;
        }

        var returnedSubtitle = restoredSubtitleKeys
            .Where(key => next.ContainsKey(key) && !freshKeys.Contains(key))
            .Select(key => new KeyValuePair<string, string>(key, next[key].TranslatedText))
            .ToList();
        var preserveSubtitle = false;
        string? subtitle = null;
        var flaggedSubtitle = freshKeys.Concat(returnedSubtitle.Select(static pair => pair.Key))
            .Where(key => next[key].QualityIssues != TranslationQualityFlags.None)
            .ToList();
        if (freshKeys.Count > 0)
        {
            subtitle = _subtitleContent.Replace(freshKeys
                .Select(key => new KeyValuePair<string, string>(key, next[key].TranslatedText))
                .Concat(returnedSubtitle), flaggedSubtitle);
        }
        else if (returnedSubtitle.Count > 0)
        {
            preserveSubtitle = !_subtitleContent.IsEmpty;
            subtitle = _subtitleContent.Restore(returnedSubtitle, flaggedSubtitle);
        }

        _displayed.Clear();
        foreach (var (key, block) in next)
        {
            _displayed[key] = block;
        }
        _blockFingerprints.Clear();
        foreach (var (key, reference) in nextFingerprints)
            if (next.ContainsKey(key)) _blockFingerprints[key] = reference;
        _absenceSuspects.IntersectWith(next.Keys);
        _readings.Prune(next.Keys.ToHashSet(StringComparer.Ordinal));

        // Pozycje liczymy względem ŚWIEŻYCH granic okna — mogło się przesunąć
        // w czasie oczekiwania na OCR i tłumaczenie.
        var bounds = ScreenCapture.GetWindowBounds(gameWindowHandle);
        _lastEmittedBounds = bounds;

        var firstError = outcomes.FirstOrDefault(static o => o.ErrorMessage is not null)?.ErrorMessage;
        var scope = partialOcr ? " • wycinek" : string.Empty;
        var retained = survivors.Count > 0 ? $" • podtrzymane {survivors.Count}" : string.Empty;
        var status = firstError
            ?? $"Live: {next.Count} bloków ({freshKeys.Count} nowych{retained}) • klatka {captureMs} ms • OCR {ocrMs} ms/{rawLineCount} linii • tłum. {translateMs} ms{scope}";

        // Od przechwycenia tej klatki do gotowych napisów — osobno dla tekstu znanego
        // (cache, słownik) i nowego (zapytanie do dostawcy). Bez czasu rysowania przez WPF.
        if (outcomes.Any(static o => o.IsTranslated))
        {
            orchestrator.Latency.Record(
                outcomes.Any(static o => o.Origin == TranslationOrigin.Provider) ? LatencyStage.NewText : LatencyStage.KnownText,
                Stopwatch.GetElapsedTime(captureStartedTimestamp).TotalMilliseconds);
        }

        var displayList = BuildDisplayList(bounds);
        var diagnostics = options.EnableDiagnostics
            ? new LiveFrameDiagnostics(
                Stopwatch.GetElapsedTime(captureStartedTimestamp).TotalMilliseconds,
                captureMs, ocrMs, translateMs,
                frame.Width, frame.Height, rawLineCount, blocks.Count,
                reused.Count, survivors.Count, next.Count,
                partialOcr, sceneCut, whiffSuspected, usedScreenFallback)
            {
                OcrOperationMs = ocrOperationMs,
                OcrSceneChecks = ocrSceneChecks,
                GlyphCoverMs = coverBuildMs,
                GlyphCoverWaitMs = coverWaitMs,
                OcrSceneCheckMs = ocrSceneCheckMs,
                TranslationSceneChecks = _diagnosticSceneChecks - translationChecksBefore,
                TranslationSceneCheckMs = _diagnosticSceneCheckMs - translationCheckMsBefore,
                GraphicsCapture = _graphicsCapture is not null,
                FastTracks = _diagnosticFastTracks,
                FastTrackMs = _diagnosticFastTrackMs,
                LostReads = _diagnosticLostReads,
                LostRecovered = _diagnosticLostRecovered,
                LostReadMs = _diagnosticLostReadMs,
                LostReadTotalMs = _diagnosticLostReadTotalMs,
            }
            : null;
        // Zmiana → napis: tylko gdy pokazujemy przetłumaczone bloki. Odczyt czekający
        // na potwierdzenie nie jest jeszcze napisem dla tej zmiany — mierzymy po powtórce.
        if (outcomes.Any(static o => o.IsTranslated) && !_readingRetryRequested
            && ChangeToTextTracker.Measure(_processingChangeOrigin, clock.Elapsed) is { } changeToTextMs)
        {
            orchestrator.Latency.Record(LatencyStage.ChangeToText, changeToTextMs);
            _processingChangeOrigin = null;
        }
        // Gracz nie widzi okna aplikacji — błąd dostawcy, pudła Cache-only i niedziałający
        // cache trafiają do nakładki jako krótki komunikat (polityka pilnuje powtórek).
        var notice = _notices.OfferFrame(outcomes, orchestrator.ActiveProvider.Name, orchestrator.IsCacheDegraded, clock.Elapsed);
        RememberNotice(notice);
        Emit(new LiveUpdate(status, displayList, subtitle, bounds, Diagnostics: diagnostics)
            {
                Notice = notice,
                PreserveSubtitleLifetime = preserveSubtitle,
                SubtitleQualityWarning = _subtitleContent.HasFlagged,
            },
            cancellationToken);
    }

    private void PublishKnownBlocks(
        IReadOnlyList<KeyedTextBlock> keyed, IReadOnlyList<TranslationOutcome?> local, IReadOnlyList<GlyphCover?> covers,
        IReadOnlyList<BlockColors> sampledStyles, IReadOnlyDictionary<string, LiveOverlayBlock> inheritFrom, ISet<string> published,
        OcrBitmap frame, RectPx ocrRegion, double scaleBack, long generation, CancellationToken cancellationToken,
        bool provisional = false, OcrBitmap? proof = null, RectPx proofFrameRect = default)
    {
        if (cancellationToken.IsCancellationRequested || orchestrator.PipelineVersion != _processingPipeline || !_sceneValidity.IsCurrent(generation) || _pendingTextGone) return;
        using var confirmation = new MotionConfirmation(this);
        using var still = new StillConfirmation(this, proof, frame, scaleBack, ocrRegion, proofFrameRect);
        var added = 0;
        for (var i = 0; i < keyed.Count && i < local.Count && i < covers.Count; i++)
        {
            if (local[i]?.TranslatedText is not { } translated || covers[i] is not { } cover) continue;
            var key = keyed[i].Key;
            if (inheritFrom.ContainsKey(key) || _displayed.ContainsKey(key)) continue;
            var box = keyed[i].Block.Box;
            var lineHeight = TextBlockMetrics.MedianLineHeight(keyed[i].Block);
            if (_displayed.Values.Any(other => Overlaps(other.WindowRelativeBox, box))) continue;
            if ((provisional || _refreshAfterBusyChanges)
                && !(_frameCapturedInMotion || _motionDuringProcessing) && !still.Unchanged(box)
                && confirmation.Confirm(cover) is not (true, null)) continue;
            var caughtUp = false;
            if (_frameCapturedInMotion || _motionDuringProcessing)
            {
                var (present, moved) = confirmation.Confirm(cover);
                if (!present) continue;
                if (moved is not null)
                {
                    box = GlyphFollow.FollowBox(box, cover, moved);
                    lineHeight = FollowLineHeight(lineHeight, cover, moved);
                    cover = moved;
                    caughtUp = true;
                    if (_displayed.Values.Any(other => Overlaps(other.WindowRelativeBox, box))) continue;
                }
            }
            if (cover.Anchor != box) cover = cover.AnchorTo(box);
            if (caughtUp) _tracks[key] = new TrackState(cover, [], Moving: true);
            var sampled = sampledStyles[i];
            _displayed[key] = new LiveOverlayBlock(
                box,
                translated,
                TextNormalizer.Normalize(translated),
                lineHeight,
                sampled.TextRgb,
                sampled.BackgroundRgb,
                sampled.OutlineRgb,
                Texture: sampled.Texture,
                SourceText: keyed[i].NormalizedText,
                Probe: ProbeReference(frame, keyed[i].Block.Box, ocrRegion, scaleBack, sampled),
                Cover: cover,
                QualityIssues: local[i]!.QualityIssues)
            {
                Provisional = provisional,
                PreservesValue = keyed[i].Block.ValueStartX is not null,
                CacheKey = local[i]!.CacheKey,
            };
            if (!provisional) orchestrator.QualityWarnings.Record(local[i], _frameWarningGeneration);
            _captureBoxes[key] = keyed[i].Block.Box;
            published.Add(key);
            added++;
        }
        if (added == 0) return;
        if (!_partialMeasured && (!options.SubtitleMode() || !provisional))
        {
            _partialMeasured = true;
            orchestrator.Latency.Record(LatencyStage.FirstPartial, Stopwatch.GetElapsedTime(_captureStarted).TotalMilliseconds);
        }
        var bounds = ScreenCapture.GetWindowBounds(gameWindowHandle);
        _lastEmittedBounds = bounds;
        var subtitle = options.SubtitleMode() && !provisional
            ? _subtitleContent.Replace(keyed.Where(k => published.Contains(k.Key) && _displayed.ContainsKey(k.Key))
                .Select(k => KeyValuePair.Create(k.Key, _displayed[k.Key].TranslatedText)),
                published.Where(k => _displayed.TryGetValue(k, out var shown) && shown.QualityIssues != TranslationQualityFlags.None))
            : null;
        Emit(new LiveUpdate(provisional
                ? $"Live: {added} pierwszych tłumaczeń z odpowiedzi modelu, reszta jeszcze spływa."
                : $"Live: {added} znanych napisów od razu, reszta czeka na tłumaczenie.",
            BuildDisplayList(bounds), SubtitleText: subtitle, WindowBounds: bounds)
            { SubtitleQualityWarning = _subtitleContent.HasFlagged }, cancellationToken);
    }

    private async Task ApplyCorrectionsAsync(Stopwatch clock, CancellationToken cancellationToken)
    {
        var taken = _corrections.TakeAll();
        if (taken.Count == 0) return;
        var corrections = taken
            .Where(c => c.AppliesTo(orchestrator.ActiveContentId, orchestrator.SourceLanguage, orchestrator.TargetLanguage))
            .ToList();
        if (corrections.Count == 0) return;
        _earlyCarry = null;
        _correctionRevision++;
        var shown = LiveCorrections.Affected(_displayed, corrections);
        var hidden = LiveCorrections.Affected(_ghosts.Select(static g => KeyValuePair.Create(g.Key, g.Value.Block)), corrections);
        if (shown.Count == 0 && hidden.Count == 0) return;
        var texts = shown.Select(key => _displayed[key].SourceText)
            .Concat(hidden.Select(key => _ghosts[key].Block.SourceText))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        IReadOnlyList<TranslationOutcome?> outcomes;
        try
        {
            outcomes = await orchestrator.TranslateLocalAsync(texts, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _fullScans.RequestAfterPipelineChange(clock.Elapsed, orchestrator.PipelineVersion);
            return;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ReportSwallowed(LiveErrorCategory.Correction, ex);
            logger.LogDebug("Poprawka nie trafiła od razu do wyświetlanych napisów ({Type}) — pojawi się przy kolejnym odczycie",
                ex.GetType().Name);
            return;
        }
        var byText = new Dictionary<string, TranslationOutcome?>(StringComparer.Ordinal);
        for (var i = 0; i < texts.Count && i < outcomes.Count; i++) byText[texts[i]] = outcomes[i];

        foreach (var key in hidden)
        {
            if (_ghosts.TryGetValue(key, out var ghost)
                && LiveCorrections.Corrected(ghost.Block, byText.GetValueOrDefault(ghost.Block.SourceText)) is { } revived)
                _ghosts[key] = (revived, ghost.DroppedAt, ghost.InSubtitle, ghost.PixelEvidence);
        }
        var corrected = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in shown)
        {
            if (!_displayed.TryGetValue(key, out var block)
                || LiveCorrections.Corrected(block, byText.GetValueOrDefault(block.SourceText)) is not { } fixedBlock) continue;
            _invalidatedTranslations.Add(block.NormalizedTranslation);
            _displayed[key] = fixedBlock;
            corrected[key] = fixedBlock.TranslatedText;
        }
        if (corrected.Count == 0) return;
        var subtitle = _subtitleContent.Correct(corrected,
            corrected.Keys.Where(key => _displayed[key].QualityIssues != TranslationQualityFlags.None));
        var bounds = ScreenCapture.GetWindowBounds(gameWindowHandle);
        _lastEmittedBounds = bounds;
        Emit(new LiveUpdate($"Live: poprawka pokazana od razu (bloki: {corrected.Count}).", BuildDisplayList(bounds),
                SubtitleText: subtitle, WindowBounds: bounds)
            {
                PreserveSubtitleLifetime = subtitle is not null,
                SubtitleQualityWarning = _subtitleContent.HasFlagged,
            }, cancellationToken);
    }

    private void WithdrawProvisional(IEnumerable<string> keys, string status, CancellationToken cancellationToken)
    {
        var before = _displayed.Count;
        DropProvisional(keys);
        if (_displayed.Count == before) return;
        var bounds = ScreenCapture.GetWindowBounds(gameWindowHandle);
        _lastEmittedBounds = bounds;
        Emit(new LiveUpdate(status, BuildDisplayList(bounds), WindowBounds: bounds), cancellationToken);
    }

    private void DropProvisional(IEnumerable<string> keys)
    {
        foreach (var key in keys)
        {
            if (!_displayed.TryGetValue(key, out var shown) || !shown.Provisional) continue;
            _displayed.Remove(key);
            _invalidatedTranslations.Add(shown.NormalizedTranslation);
            _ghosts.Remove(key);
            _tracks.Remove(key);
            CancelLostRead(key);
            _movedAt.Remove(key);
            _absenceSuspects.Remove(key);
            _blockFingerprints.Remove(key);
            _readings.Reset(key);
        }
    }

    private sealed class StillConfirmation(LiveTranslationSession session, OcrBitmap? proof, OcrBitmap ocrFrame,
        double scaleBack, RectPx ocrRegion, RectPx frameRect) : IDisposable
    {
        private System.Drawing.Bitmap? _frame;
        private bool _tried;

        public bool Unchanged(RectPx box)
        {
            if (frameRect.IsEmpty) return false;
            var sourceBox = box.Inflate(3).Intersect(ocrRegion);
            var sample = sourceBox.Offset(-ocrRegion.X, -ocrRegion.Y);
            if (proof is null) sample = sample.Scale(1d / scaleBack).Intersect(new RectPx(0, 0, ocrFrame.Width, ocrFrame.Height));
            if (sample.IsEmpty || TextRegionFingerprint.FromBitmap(proof ?? ocrFrame, sample) is not { } reference) return false;
            if (!_tried)
            {
                _tried = true;
                var (fresh, fallback) = session.CaptureGameFrame();
                if (fresh is null || fallback || fresh.Width != frameRect.Width || fresh.Height != frameRect.Height)
                    fresh?.Dispose();
                else if (proof is not null) _frame = fresh;
                else
                {
                    // Large scaled OCR frames have no second native copy. Compare in
                    // OCR space, paying for a single rescale only on a late result.
                    using (fresh)
                    {
                        using var crop = ocrRegion == frameRect ? null : fresh.Clone(
                            new System.Drawing.Rectangle(ocrRegion.X, ocrRegion.Y, ocrRegion.Width, ocrRegion.Height),
                            System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                        _frame = ScreenCapture.Rescale(crop ?? fresh, 1d / scaleBack);
                    }
                }
            }
            return _frame is not null
                && reference.Matches(ScreenCapture.ComputeTextFingerprint(_frame, proof is null ? sample : sourceBox, ref session._presenceRowBuffer));
        }

        public void Dispose() => _frame?.Dispose();
    }

    private sealed class MotionConfirmation(LiveTranslationSession session) : IDisposable
    {
        private System.Drawing.Bitmap? _frame;
        private bool _tried;

        public (bool Present, GlyphCover? Moved) Confirm(GlyphCover? candidate)
        {
            if (session._lastCaptureFallback) return (true, null);
            if (candidate?.Track is not { } track) return (false, null);
            if (!_tried)
            {
                _tried = true;
                var (fresh, freshFallback) = session.CaptureGameFrame();
                if (freshFallback) fresh?.Dispose();
                else _frame = fresh;
            }
            if (_frame is null) return (false, null);
            var confirmRect = new RectPx(0, 0, _frame.Width, _frame.Height);
            var reach = session.CatchUpRadius;
            var scaledReach = Math.Min(reach, ScaledSearchWorkReach * track.Step);
            var area = track.SearchArea(reach, CatchUpScaleHigh).Intersect(confirmRect);
            if (ScreenCapture.CopyRegion(_frame, area) is not { } region) return (false, null);
            var field = new GlyphField(region, area.X, area.Y);
            var wide = GlyphTracker.WideStep(track, reach);
            var found = GlyphTracker.Locate(track, field, reach, 0, 0, wide);
            var ladder = track.Step >= 2
                ? GlyphTracker.ScaleLadder(track, CatchUpScaleLow, CatchUpScaleHigh)
                : GlyphTracker.ScaleLadder(track, GlyphFollow.ScaleLow, GlyphFollow.ScaleHigh);
            if (found is not { IsConfident: true } && GlyphTracker.WideStep(track, scaledReach) is var scaledStep and > 0)
                found = GlyphTracker.LocateScaled(track, field, scaledReach, ladder, 0, 0, scaledStep, found);
            else if (found is { IsStatic: false } shifted)
                found = GlyphTracker.RefineScale(track, field, shifted);
            if (found is not { IsConfident: true } f) return (false, null);
            if (f.IsStatic) return (true, null);
            var moved = GlyphFollow.Follow(candidate, f, region, area, session.RendersPatches);
            return moved is null ? (false, null) : (true, moved);
        }

        public void Dispose() => _frame?.Dispose();
    }

    private static KnownTextReference ProbeReference(
        OcrBitmap frame, RectPx windowBox, RectPx ocrRegion, double scaleBack, BlockColors? colors)
    {
        var sampleBox = ToSampleBox(windowBox, ocrRegion, scaleBack).Intersect(new RectPx(0, 0, frame.Width, frame.Height));
        var sampled = colors ?? BlockColorSampler.SampleColors(frame.PixelsBgra32, frame.Width, frame.Height, frame.Stride, sampleBox);
        return KnownTextReference.FromSample(frame, sampleBox, sampled.TextRgb, sampled.BackgroundRgb, scaleBack);
    }
}
