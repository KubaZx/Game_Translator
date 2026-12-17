using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using GameTranslatorOverlay.App.Interop;
using GameTranslatorOverlay.Core.Corpus;
using GameTranslatorOverlay.Core.Glossary;
using GameTranslatorOverlay.Core.Translation;
using GameTranslatorOverlay.Core.Usage;
using GameTranslatorOverlay.Infrastructure.Caching;
using GameTranslatorOverlay.Infrastructure.Content;
using GameTranslatorOverlay.Infrastructure.Corpus;
using GameTranslatorOverlay.Infrastructure.Settings;
using GameTranslatorOverlay.Infrastructure.Storage;
using Microsoft.Win32;

namespace GameTranslatorOverlay.App.Ui;

public partial class PrepareGameWindow : Window
{
    private readonly CatalogProfile _recipe;
    private readonly AppPaths _paths;
    private readonly AppSettings _settings;
    private readonly ITranslationProvider _provider;
    private readonly ICorpusCacheStore _cache;
    private readonly UsageTracker _usage;
    private readonly string _corpus;
    private GamePreparation? _preview;
    private CancellationTokenSource? _work;
    private bool _canStop;

    public bool RefreshNeeded { get; private set; }

    public PrepareGameWindow(CatalogProfile recipe, AppPaths paths, AppSettings settings, ITranslationProvider provider,
        SqliteTranslationCache cache, UsageTracker usage)
    {
        _recipe = recipe;
        _paths = paths;
        _settings = settings;
        _provider = provider;
        _cache = new SqliteCorpusCacheStore(cache);
        _usage = usage;
        _corpus = CorpusCatalog.CreateDefault(paths).PathFor(recipe.Profile.Id)!;
        InitializeComponent();
        Icon = AppLogo.CreateWindowIcon();
        Game.Text = recipe.Profile.Name;
        MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height - 24);
        Scope.SelectionChanged += (_, _) => InvalidatePlan();
        Limit.TextChanged += (_, _) => InvalidatePlan();
        ResetControls();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        NativeMethods.SetWindowDisplayAffinity(new System.Windows.Interop.WindowInteropHelper(this).Handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
    }

    private void ResetControls()
    {
        var enabled = _work is null && !_settings.PrivateMode;
        Extract.IsEnabled = enabled;
        UseSaved.IsEnabled = ScopeControls.IsEnabled = enabled && File.Exists(_corpus);
        Dismiss.Content = _canStop ? "Przerwij" : "Zamknij";
        Dismiss.IsEnabled = _work is null || _canStop;
        Progress.Visibility = _work is null ? Visibility.Collapsed : Visibility.Visible;
        Translate.IsEnabled = enabled && Consent.IsChecked == true && _preview is { } preview && preview.BlockReason() is null;
    }

    private void InvalidatePlan()
    {
        _preview = null;
        Summary.Visibility = Consent.Visibility = Visibility.Collapsed;
        Consent.IsChecked = false;
        Translate.IsEnabled = false;
        Status.Text = string.Empty;
    }

    private void OnConsent(object sender, RoutedEventArgs e) => ResetControls();

    private async void OnExtract(object sender, RoutedEventArgs e)
    {
        if (_work is not null || _settings.PrivateMode) return;
        var dialog = new OpenFolderDialog { Title = $"Folder instalacji gry {_recipe.Profile.Name}", Multiselect = false };
        if (dialog.ShowDialog(this) != true) return;
        await PreviewAsync(dialog.FolderName);
    }

    private async void OnPreview(object sender, RoutedEventArgs e) => await PreviewAsync(null);

    private async Task PreviewAsync(string? folder)
    {
        if (_work is not null || _settings.PrivateMode) return;
        InvalidatePlan();
        int? max = null;
        if (!string.IsNullOrWhiteSpace(Limit.Text))
        {
            if (!int.TryParse(Limit.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n <= 0)
            {
                Status.Text = "Wpisz dodatnią liczbę tekstów albo zostaw pole puste.";
                return;
            }
            max = n;
        }
        CorpusEntryKind? kind = Scope.SelectedIndex switch
        {
            1 => CorpusEntryKind.Ui, 2 => CorpusEntryKind.Dialog, 3 => CorpusEntryKind.Subtitle, _ => null,
        };

        await WithBusyUiAsync(false, async token =>
        {
            if (folder is not null)
            {
                Status.Text = "CorpusTool sprawdza grę i przygotowuje lokalną listę…";
                if (!await ExtractAsync(folder)) return;
            }
            Status.Text = "Sprawdzam pamięć tłumaczeń i słownik…";
            var preview = await Task.Run(async () =>
            {
                var entries = CorpusJsonl.ReadFile(_corpus);
                var glossary = new GlossaryService();
                var catalog = GlossaryCatalog.CreateDefault(_paths);
                foreach (var id in new[] { "global", _recipe.Profile.Glossary })
                {
                    if (id is null) continue;
                    var (doc, _) = catalog.TryLoad(id, _settings.SourceLanguage, _settings.TargetLanguage);
                    if (doc is not null) glossary.LoadDocument(doc);
                }
                glossary.LoadDocument(new UserGlossaryStore(_paths).Load(_settings.SourceLanguage, _settings.TargetLanguage));
                return await GamePreparation.PreviewAsync(_recipe.Profile, entries, _settings, _provider, glossary, _cache,
                    _usage, kind, max, token).ConfigureAwait(false);
            }, token);
            RefreshNeeded = true;
            _preview = preview;
            Summary.Visibility = Visibility.Visible;
            Numbers.Text = $"{preview.Plan.ToTranslate:N0} tekstów   ·   {preview.Plan.Characters:N0} znaków   ·   {preview.Plan.Batches.Count:N0} partii";
            Price.Text = $"{preview.Destination}\n{DescribeEstimate(preview)}";
            if (preview.BlockReason() is { } blocked)
            {
                Status.Text = blocked;
                return;
            }
            Disclosure.Text = $"Zgadzam się przekazać wybrane teksty, kontekst gry i pasujące terminy ze słownika do {preview.Destination} oraz zapisać tłumaczenia na tym komputerze. Dostawca może naliczyć opłatę.";
            Consent.Visibility = Visibility.Visible;
            Status.Text = "Wycenę wykonano lokalnie. Sprawdź cennik i limit swojego dostawcy.";
        });
    }

    private static string DescribeEstimate(GamePreparation preview)
    {
        if (!preview.Supported) return "Koszt zależy od wybranego dostawcy.";
        var estimate = preview.Estimate;
        var tokens = estimate.InputTokens is { } amount
            ? $"Około {amount:N0} tokenów wejścia i {estimate.OutputTokens:N0} wyjścia. " : string.Empty;
        var price = estimate.LowUsd is not { } low ? "Brak stawki dla tego modelu."
            : estimate.HighUsd > low ? $"Około {low:0.####}–{estimate.HighUsd:0.####} USD według danych z 05.10.2026."
            : low == 0 ? "0 USD w szacunku." : $"Około {low:0.####} USD.";
        return $"{tokens}{price} Na wynik wpływają plan konta i ponowienia.";
    }

    // The main process only receives the generated corpus. No API credentials
    // are passed to the reader. Use ArgumentList so spaces are never re-parsed.
    private async Task<bool> ExtractAsync(string folder)
    {
        var file = Path.Combine(AppContext.BaseDirectory, "CorpusTool", "GameTranslatorOverlay.CorpusTool.exe");
        if (!File.Exists(file))
        {
            Status.Text = "Brakuje folderu CorpusTool. Rozpakuj pełną paczkę aplikacji lub użyj zapisanej listy.";
            return false;
        }
        if (new Uri(folder).IsUnc || new DriveInfo(Path.GetPathRoot(folder)!).DriveType == DriveType.Network)
        {
            Status.Text = "Wybierz folder na dysku lokalnym.";
            return false;
        }
        var start = new ProcessStartInfo(file)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true,
            StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = Path.GetDirectoryName(file)!,
            ArgumentList = { "extract", "--profile-file", _recipe.FilePath, "--game-dir", folder, "--data-dir", _paths.RootDirectory },
        };
        foreach (var key in start.Environment.Keys.Where(k => k.StartsWith("GTO_", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(key);
        using var process = Process.Start(start) ?? throw new InvalidOperationException();
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        await Task.WhenAll(output, error);
        if (process.ExitCode == 0)
        {
            RefreshNeeded = true;
            return true;
        }
        var detail = (await error).Trim();
        Status.Text = process.ExitCode == 3 && detail.Length > 0
            ? detail[..Math.Min(260, detail.Length)] : "Nie udało się odczytać tekstów. Sprawdź folder i wersję gry.";
        return false;
    }

    private async void OnTranslate(object sender, RoutedEventArgs e)
    {
        if (_work is not null || _preview is not { } preview || Consent.IsChecked != true || preview.BlockReason() is not null) return;
        await WithBusyUiAsync(true, async token =>
        {
            RefreshNeeded = true;
            Progress.Maximum = preview.Plan.Batches.Count;
            Progress.Value = 0;
            Status.Text = "Rozpoczynam tłumaczenie…";
            var progress = new Progress<CorpusBatchProgress>(p =>
            {
                if (_work?.Token != token || token.IsCancellationRequested) return;
                Progress.Value = p.Done;
                Status.Text = $"Przetworzono {p.Done:N0} z {p.Total:N0} partii.";
            });
            var report = await preview.TranslateAsync(Consent.IsChecked == true, progress, token);
            var outcome = report.Cancelled ? "Przerwano."
                : report.FatalError?.Contains(TranslationException.SessionLimitMessage, StringComparison.Ordinal) == true ? "Osiągnięto limit znaków sesji."
                : report.FatalError is not null || report.BatchesFailed > 0 ? "Nie ukończono wszystkich partii. Sprawdź klucz i limit."
                : report.Stored < preview.Plan.ToTranslate ? "Pominięto część tekstów po weryfikacji." : "Zakończono.";
            Status.Text = $"{outcome} Zapisano {report.Stored:N0} z {preview.Plan.ToTranslate:N0} tekstów. Przelicz plan, aby zobaczyć pozostałe.";
        });
    }

    private async Task WithBusyUiAsync(bool cancellable, Func<CancellationToken, Task> action)
    {
        using var work = new CancellationTokenSource();
        _work = work;
        _canStop = cancellable;
        Consent.IsEnabled = false;
        Progress.IsIndeterminate = !cancellable;
        ResetControls();
        try { await action(work.Token); }
        catch (OperationCanceledException) { Status.Text = "Przerwano. Zapisane partie pozostają w pamięci tłumaczeń."; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Status.Text = $"Nie udało się przygotować tekstów ({ex.GetType().Name}). Sprawdź pliki i ustawienia dostawcy.";
        }
        finally
        {
            _work = null;
            _canStop = false;
            Consent.IsChecked = false;
            Consent.IsEnabled = true;
            if (cancellable) Consent.Visibility = Visibility.Collapsed;
            ResetControls();
        }
    }

    private void OnDismiss(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_work is not null)
        {
            e.Cancel = true;
            if (_canStop)
            {
                _work.Cancel();
                Status.Text = "Zatrzymuję tłumaczenie…";
            }
        }
        base.OnClosing(e);
    }
}
