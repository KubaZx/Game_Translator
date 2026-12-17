using System.Windows;
using GameTranslatorOverlay.App.Capture;
using GameTranslatorOverlay.App.Interop;
using GameTranslatorOverlay.App.Ui;
using GameTranslatorOverlay.Core.Ocr;
using GameTranslatorOverlay.Core.Profiles;
using GameTranslatorOverlay.Core.Vision;
using GameTranslatorOverlay.Core.Windows;

namespace GameTranslatorOverlay.App;

public partial class MainWindow
{
    private bool _selectingZones;
    private readonly Dictionary<string, List<GameZone>> _privateZones = [];
    private IReadOnlyList<GameZone> _liveZones = [];

    private static string GameKey(TargetWindow window) =>
        LiveTargetResolver.NormalizeProcessName(window.ProcessName).ToLowerInvariant();

    private IReadOnlyList<GameZone> ZonesFor(TargetWindow window)
    {
        var key = GameKey(window);
        var zones = _settings.PrivateMode && _privateZones.TryGetValue(key, out var temporary)
            ? temporary : _settings.GameZones.GetValueOrDefault(key);
        return zones?.Where(z => z is { Valid: true }).Take(GameZone.Limit).ToArray() ?? [];
    }

    private async void OnZonesClick(object sender, RoutedEventArgs e)
    {
        if (_selectingZones || _preparingGame || _liveSession is not null || _selectingRegion ||
            WindowsList.SelectedItem is not TargetWindow window || GameKey(window).Length == 0 || !IsSameTarget(window)) return;
        _selectingZones = true;
        UpdateGameProfileCard();
        try
        {
            SetStatus("Analizuję układ wybranego okna lokalnie…");
            var language = _settings.SourceLanguage;
            var epoch = _manualEpoch;
            var (bitmap, outcome) = await Task.Run(() => ScreenCapture.PrintWindowFrame(window.Handle));
            using var picture = bitmap;
            if (!IsSameTarget(window) || picture is null || outcome != PrintOutcome.Content)
            {
                SetStatus("Brak obrazu okna. Otwórz menu gry w oknie bez ramki i spróbuj ponownie.");
                return;
            }
            var input = await Task.Run(() =>
            {
                var scale = Math.Min(1, Math.Min(_ocr.MaxImageDimension, 1920d) / Math.Max(picture.Width, picture.Height));
                using var resized = scale < 1 ? ScreenCapture.Rescale(picture, scale) : null;
                return ScreenCapture.ToOcrBitmap(resized ?? picture);
            });
            var frame = new RectPx(0, 0, input.Width, input.Height);
            IReadOnlyList<GameZone> suggested = [];
            if (_ocr.IsLanguageAvailable(language))
            {
                var read = await _ocr.RecognizeAsync(input, language);
                suggested = GameZone.Suggest(read.Lines, frame);
            }
            if (!IsLoaded || epoch != _manualEpoch || WindowsList.SelectedItem is not TargetWindow current
                || current.Handle != window.Handle || !IsSameTarget(window)) return;

            var dialog = new GameZonesWindow(ScreenCapture.ToBitmapSource(picture), ZonesFor(window), suggested,
                _settings.PrivateMode) { Owner = this };
            if (dialog.ShowDialog() != true || epoch != _manualEpoch) return;
            var key = GameKey(window);
            var zones = dialog.Zones.ToList();
            if (_settings.PrivateMode)
            {
                _privateZones[key] = zones;
                SetStatus("Obszary działają tylko w tej sesji prywatnej.");
                return;
            }
            if (zones.Count == 0) _settings.GameZones.Remove(key);
            else _settings.GameZones[key] = zones;
            if (PersistSettings())
            {
                _appliedSettingsJson = SettingsSnapshot();
                SetStatus(zones.Count == 0 ? "Przywrócono automatyczny układ." : $"Zapisano obszary gry · {zones.Count}");
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            SetStatus("Nie udało się odczytać układu. Sprawdź obraz okna i ustawienia OCR.");
        }
        finally
        {
            _selectingZones = false;
            if (IsLoaded) UpdateGameProfileCard();
        }
    }
}
