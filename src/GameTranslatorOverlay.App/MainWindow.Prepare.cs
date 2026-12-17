using System.Windows;
using GameTranslatorOverlay.App.Ui;
using GameTranslatorOverlay.Infrastructure.Content;
using GameTranslatorOverlay.Infrastructure.Corpus;

namespace GameTranslatorOverlay.App;

public partial class MainWindow
{
    private bool _preparingGame;

    private void OnPrepareGameClick(object sender, RoutedEventArgs e)
    {
        if (_preparingGame) return;
        var recipe = GamePreparation.FindRecipe(_orchestrator.ActiveProfile, _orchestrator.ProfileEntries, ProfileCatalog.BundledDirectory);
        var problem = _settings.PrivateMode ? "Przygotowanie gry wymaga zapisu tekstów na dysku. W trybie prywatnym ta funkcja jest wyłączona."
            : _liveSession is not null ? "Zatrzymaj tryb live i zamknij grę przed przygotowaniem tłumaczeń."
            : recipe is null ? "Wybierz profil gry z obsługą plików lokalnych, np. Escape Academy. W pozostałych grach możesz nadal korzystać z OCR."
            : null;
        if (problem is not null || recipe is null)
        {
            MessageBox.Show(this, problem ?? "Brak profilu gry.", "Przygotuj grę", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _preparingGame = true;
        try
        {
            var window = new PrepareGameWindow(recipe, _paths, _settings, _orchestrator.ActiveProvider, _persistentCache, _usage)
            {
                Owner = this,
            };
            window.ShowDialog();
            if (window.RefreshNeeded)
            {
                _orchestrator.RebuildPipeline();
                UpdateGameProfileCard();
                UpdateCounters();
                SetStatus(_orchestrator.ActiveCorpus.IsLoaded
                    ? $"Przygotowano teksty gry. W korpusie jest {_orchestrator.ActiveCorpus.Texts:N0} tekstów."
                    : "Nie udało się odświeżyć tekstów gry. Sprawdź profil.");
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            SetStatus($"Nie udało się zakończyć przygotowania gry ({ex.GetType().Name}).");
        }
        finally
        {
            _preparingGame = false;
        }
    }
}
