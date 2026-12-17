using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using GameTranslatorOverlay.App.Interop;
using GameTranslatorOverlay.Core.Ocr;
using GameTranslatorOverlay.Core.Profiles;

namespace GameTranslatorOverlay.App.Ui;

public partial class GameZonesWindow : Window
{
    private static readonly (string Name, Color Color, string Hint)[] Styles =
    [
        ("Chroń obszar", Colors.Orange, "Zostaw ikony i przyciski odsłonięte. Wiersze przecinające ten obszar zostaną pominięte."),
        ("Stały interfejs", Colors.Aquamarine, "Przytrzymaj pozycję licznika lub paska przy ruchu kamery."),
        ("Dialog", Colors.DeepSkyBlue, "Przy zmianie kwestii sprawdź cały dymek. Nie przesuwaj go razem z tłem."),
        ("Napis w świecie", Colors.Plum, "Śledź napis, gdy postać zbliża się do tabliczki lub obraca kamerę."),
        ("Menu", Colors.LightGreen, "Traktuj wiersze jako osobne pozycje i zachowaj ich położenie.")
    ];
    private readonly Stack<GameZone[]> _undo = [];
    private readonly List<GameZone> _zones;
    private readonly IReadOnlyList<GameZone> _suggestions;
    private readonly RectPx _frame;
    private Point? _start;
    public IReadOnlyList<GameZone> Zones => _zones;

    public GameZonesWindow(BitmapSource preview, IReadOnlyList<GameZone> zones, IReadOnlyList<GameZone> suggestions, bool temporary)
    {
        InitializeComponent();
        _frame = new RectPx(0, 0, preview.PixelWidth, preview.PixelHeight);
        _suggestions = suggestions;
        _zones = zones.ToList();
        Scene.Width = _frame.Width;
        Scene.Height = _frame.Height;
        Preview.Source = preview;
        Kinds.ItemsSource = Styles.Select(s => s.Name);
        Kinds.SelectedIndex = 0;
        Suggest.IsEnabled = suggestions.Count > 0;
        Storage.Text = temporary ? "Tryb prywatny · układ zostanie tylko w pamięci."
            : "Zapiszemy położenie obszarów dla tej gry. Obraz pozostaje tylko w pamięci.";
        if (temporary) Save.Content = "Zastosuj na sesję";
        if (zones.Count == 0 && suggestions.Count > 0) OnSuggest(this, new RoutedEventArgs());
        else Refresh();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        NativeMethods.SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
    }

    private void OnKindChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Kinds.SelectedIndex >= 0) Hint.Text = Styles[Kinds.SelectedIndex].Hint;
    }

    private void OnSelection(object sender, SelectionChangedEventArgs e) => Redraw();

    private void Refresh()
    {
        Entries.ItemsSource = _zones.Select((z, i) => $"{i + 1}. {Styles[(int)z.Kind].Name}").ToArray();
        Status.Text = $"Obszary · {_zones.Count}/{GameZone.Limit}";
        Redraw();
    }

    private void Redraw(GameZone? draft = null)
    {
        Layer.Children.Clear();
        var scale = Math.Max(1, _frame.Width / 800.0);
        for (var i = 0; i <= _zones.Count; i++)
        {
            var zone = i == _zones.Count ? draft : _zones[i];
            if (zone is null) break;
            var box = zone.Project(_frame);
            var style = Styles[(int)zone.Kind];
            var brush = new SolidColorBrush(style.Color);
            var rect = new Rectangle { Width = box.Width, Height = box.Height,
                Stroke = i == Entries.SelectedIndex ? Brushes.White : brush,
                StrokeThickness = (i == Entries.SelectedIndex ? 3 : 1.5) * scale,
                Fill = new SolidColorBrush(style.Color) { Opacity = 0.13 } };
            Canvas.SetLeft(rect, box.X);
            Canvas.SetTop(rect, box.Y);
            Layer.Children.Add(rect);
            var label = new TextBlock { Text = $" {i + 1} ", Background = brush, Foreground = Brushes.Black,
                FontSize = 12 * scale, FontWeight = FontWeights.Bold };
            Canvas.SetLeft(label, box.X);
            Canvas.SetTop(label, Math.Max(0, box.Y - 17 * scale));
            Layer.Children.Add(label);
        }
    }

    private void OnBegin(object sender, MouseButtonEventArgs e)
    {
        if (_zones.Count >= GameZone.Limit) return;
        _start = e.GetPosition(Layer);
        Layer.CaptureMouse();
    }

    private GameZone? Draft(Point end)
    {
        if (_start is not { } start || Kinds.SelectedIndex < 0) return null;
        var r = new Rect(start, end);
        return GameZone.FromBox((GameZoneKind)Kinds.SelectedIndex,
            new RectPx((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height), _frame);
    }

    private void OnDrag(object sender, MouseEventArgs e)
    {
        if (_start.HasValue) Redraw(Draft(e.GetPosition(Layer)));
    }

    private void OnEnd(object sender, MouseButtonEventArgs e)
    {
        if (Draft(e.GetPosition(Layer)) is { } zone && _zones.Count < GameZone.Limit)
        {
            _undo.Push([.. _zones]);
            _zones.Add(zone);
        }
        _start = null;
        Layer.ReleaseMouseCapture();
        Refresh();
    }

    private void OnRemoveAt(object sender, MouseButtonEventArgs e)
    {
        var p = e.GetPosition(Layer);
        var index = _zones.FindLastIndex(z => z.Project(_frame).IntersectsWith(new RectPx((int)p.X, (int)p.Y, 1, 1)));
        Remove(index);
    }

    private void Remove(int index)
    {
        if (index < 0 || index >= _zones.Count) return;
        _undo.Push([.. _zones]);
        _zones.RemoveAt(index);
        Refresh();
    }

    private void OnRemove(object sender, RoutedEventArgs e) => Remove(Entries.SelectedIndex);
    private void OnSave(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnUndo(object sender, RoutedEventArgs e)
    {
        if (!_undo.TryPop(out var previous)) return;
        _zones.Clear();
        _zones.AddRange(previous);
        Refresh();
    }

    private void OnClear(object sender, RoutedEventArgs e)
    {
        _undo.Push([.. _zones]);
        _zones.Clear();
        Refresh();
    }

    private void OnSuggest(object sender, RoutedEventArgs e)
    {
        if (_zones.SequenceEqual(_suggestions)) return;
        _undo.Push([.. _zones]);
        _zones.Clear();
        _zones.AddRange(_suggestions);
        Refresh();
        Status.Text = $"Propozycja · {_zones.Count} obszarów. Sprawdź ją przed zapisaniem.";
    }
}
