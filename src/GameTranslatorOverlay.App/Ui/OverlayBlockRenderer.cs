using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameTranslatorOverlay.App.Interop;
using GameTranslatorOverlay.Core.Ocr;
using GameTranslatorOverlay.Core.Vision;
using GameTranslatorOverlay.Infrastructure.Settings;

namespace GameTranslatorOverlay.App.Ui;

public static class OverlayBlockRenderer
{
    public static bool IsCoverPlacement(AppSettings settings) =>
        settings.OverlayPlacement.Equals("cover", StringComparison.OrdinalIgnoreCase);

    public static bool IsBackgroundless(AppSettings settings) =>
        settings.OverlayBackgroundOpacity < 0.05;

    /// <summary>
    /// Rozmiar czcionki: jawny z ustawień albo (przy 0 = auto) dopasowany do wysokości
    /// oryginalnej linii tekstu z OCR — tłumaczenie wygląda wtedy jak tekst gry.
    /// </summary>
    public static double ResolveFontSize(AppSettings settings, int lineHeightPx, double scale)
    {
        // Zakrywanie ZASTĘPUJE napis gry — rozmiar musi wynikać z oryginału, inaczej
        // ręczne „15” zmienia 60-pikselowy tytuł w drobny druk w rogu wielkiej łatki.
        // Ręczny rozmiar obowiązuje w panelu, pod oryginałem i w napisach.
        if (settings.OverlayFontSize >= 9 && !(IsCoverPlacement(settings) && lineHeightPx > 0))
        {
            return settings.OverlayFontSize;
        }
        if (lineHeightPx > 0) return Math.Clamp(lineHeightPx / scale * 0.75, 9, 72);
        return 15;
    }

    /// <summary>Łatka jako rozmyta kopia tła spod tekstu (mini-siatka rozciągnięta z interpolacją).</summary>
    public static Brush CreateTextureBrush(BackgroundTexture texture, double opacity)
    {
        var bitmap = BitmapSource.Create(
            texture.Columns, texture.Rows, 96, 96, PixelFormats.Rgb24, null, texture.Rgb, texture.Columns * 3);
        bitmap.Freeze();
        var brush = new ImageBrush(bitmap)
        {
            Stretch = Stretch.Fill,
            Opacity = opacity,
        };
        brush.Freeze();
        return brush;
    }

    private static double Luminance(int rgb) =>
        0.299 * ((rgb >> 16) & 0xFF) + 0.587 * ((rgb >> 8) & 0xFF) + 0.114 * (rgb & 0xFF);

    /// <summary>Podmiana koloru tekstu/konturu istniejącego dymka bez jego odtwarzania.</summary>
    public static void ApplyTextColors(Border element, AppSettings settings, int colorRgb, int backgroundRgb, int outlineRgb)
    {
        var sampledCover = IsCoverPlacement(settings) && !IsBackgroundless(settings) && backgroundRgb >= 0;
        var foreground = ResolveForeground(colorRgb, sampledCover ? backgroundRgb : -1);
        switch (Inner(element))
        {
            case OutlinedTextBlock outlined:
                outlined.Primary.Foreground = foreground;
                if (outlineRgb >= 0)
                {
                    outlined.SetOutlineColor(Color.FromRgb((byte)(outlineRgb >> 16), (byte)(outlineRgb >> 8), (byte)outlineRgb));
                }
                break;
            case TextBlock text:
                text.Foreground = foreground;
                break;
        }
    }

    private static Brush ResolveForeground(int colorRgb, int backgroundRgb)
    {
        Brush foreground = Brushes.White;
        if (colorRgb >= 0 && backgroundRgb >= 0)
        {
            if (Math.Abs(Luminance(colorRgb) - Luminance(backgroundRgb)) >= 60)
            {
                foreground = new SolidColorBrush(Color.FromRgb(
                    (byte)(colorRgb >> 16), (byte)(colorRgb >> 8), (byte)colorRgb));
            }
            else
            {
                foreground = Luminance(backgroundRgb) >= 128 ? Brushes.Black : Brushes.White;
            }
        }
        else if (colorRgb >= 0 && Luminance(colorRgb) >= 90)
        {
            foreground = new SolidColorBrush(Color.FromRgb(
                (byte)(colorRgb >> 16), (byte)(colorRgb >> 8), (byte)colorRgb));
        }
        return foreground;
    }

    public static TextBlock CreateBlockText(
        string text, AppSettings settings, double fontSize, int colorRgb = -1, int backgroundRgb = -1)
    {
        Brush foreground = Brushes.White;
        if (colorRgb >= 0 && backgroundRgb >= 0)
        {
            // Znamy tło łatki: kolor z próbkowania zostaje, o ile realnie kontrastuje —
            // dzięki temu ciemny tekst na jasnym oknie (visual novele) też jest wierny.
            if (Math.Abs(Luminance(colorRgb) - Luminance(backgroundRgb)) >= 60)
            {
                foreground = new SolidColorBrush(Color.FromRgb(
                    (byte)(colorRgb >> 16), (byte)(colorRgb >> 8), (byte)colorRgb));
            }
            else
            {
                foreground = Luminance(backgroundRgb) >= 128 ? Brushes.Black : Brushes.White;
            }
        }
        else if (colorRgb >= 0)
        {
            var r = (byte)(colorRgb >> 16);
            var g = (byte)(colorRgb >> 8);
            var b = (byte)colorRgb;
            // Zbyt ciemny kolor (nieudane próbkowanie) psułby czytelność — zostaje biały.
            if (0.299 * r + 0.587 * g + 0.114 * b >= 90)
            {
                foreground = new SolidColorBrush(Color.FromRgb(r, g, b));
            }
        }

        var textBlock = new TextBlock
        {
            Text = InlineIcons.Replace(text, InlineIcons.SymbolReplacement),
            Foreground = foreground,
            FontSize = fontSize,
            TextWrapping = TextWrapping.Wrap,
        };

        textBlock.FontFamily = OverlayFonts.Resolve(settings);

        // Bez tła tekst dostaje czarną poświatę — inaczej ginąłby na jasnych scenach.
        if (IsBackgroundless(settings))
        {
            textBlock.Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 5,
                ShadowDepth = 0,
                Opacity = 1.0,
            };
        }

        return textBlock;
    }

    /// <summary>Właściwy element tekstowy dymka (z pominięciem hosta łatki, jeśli jest).</summary>
    private static UIElement? Inner(Border element) => element.Child is CoverPatchHost host ? host.Content : element.Child;

    public static double GetFontSize(Border element) => Inner(element) switch
    {
        OutlinedTextBlock outlined => outlined.FontSize,
        TextBlock text => text.FontSize,
        GameTextElement native => native.EmSize,
        _ => 0,
    };

    public static bool IsNative(Border element) => element.Child is GameTextElement;

    public static bool UsesNativeCover(AppSettings settings, GlyphCover? cover) => cover is { HasPatch: true } && IsCoverPlacement(settings);

    public static bool HidesIdenticalText(AppSettings settings) => IsCoverPlacement(settings);

    public static string BoxText(string text, GlyphCover? cover) => cover is null ? text : StripIconToken(text, cover);

    public static string StripIconToken(string text, GlyphCover cover)
    {
        var result = text;
        if (cover.IconToken.Length > 0)
        {
            var trimmed = result.TrimStart();
            if (trimmed.Length > cover.IconToken.Length
                && trimmed.StartsWith(cover.IconToken, StringComparison.OrdinalIgnoreCase)
                && char.IsWhiteSpace(trimmed[cover.IconToken.Length]))
            {
                result = trimmed[cover.IconToken.Length..].TrimStart();
            }
        }
        if (cover.TailToken.Length > 0)
        {
            var trimmed = result.TrimEnd();
            if (trimmed.Length > cover.TailToken.Length
                && trimmed.EndsWith(cover.TailToken, StringComparison.OrdinalIgnoreCase)
                && char.IsWhiteSpace(trimmed[^(cover.TailToken.Length + 1)]))
            {
                result = trimmed[..^cover.TailToken.Length].TrimEnd();
            }
        }
        return result;
    }

    public static Border CreateNativeElement(string text, GlyphCover cover, double scale)
    {
        var native = new GameTextElement();
        var element = new Border
        {
            Background = Brushes.Transparent,
            CornerRadius = new CornerRadius(0),
            Padding = new Thickness(0),
            Child = native,
        };
        ApplyNativeCover(element, cover, scale);
        SetText(element, text);
        return element;
    }

    public static void ApplyNativeCover(Border element, GlyphCover cover, double scale)
    {
        if (element.Child is not GameTextElement native) return;
        var bitmap = BitmapSource.Create(
            cover.PatchPixelWidth, cover.PatchPixelHeight, 96, 96, PixelFormats.Pbgra32, null,
            cover.PatchPbgra, cover.PatchPixelWidth * 4);
        bitmap.Freeze();
        native.SetPatch(bitmap, new Rect(0, 0, cover.PatchWidth / scale, cover.PatchHeight / scale));
        RenderOptions.SetBitmapScalingMode(native,
            Math.Abs(cover.PatchWidth - cover.PatchPixelWidth) < 0.5 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.Linear);

        var fill = new SolidColorBrush(cover.TextRgb >= 0 ? ToColor(cover.TextRgb) : Colors.White);
        fill.Freeze();
        native.Fill = fill;
        native.SetOutline(
            cover.OutlineRgb >= 0 ? ToColor(cover.OutlineRgb) : null,
            cover.OutlinePx / scale,
            new Vector(cover.ShadowDx / scale, cover.ShadowDy / scale));
        native.Tag = cover;
        if (native.RawText.Length > 0)
        {
            native.LogicalText = StripIconToken(native.RawText, cover);
            native.Text = InlineIcons.Replace(native.LogicalText, string.Empty);
        }
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<byte[], BitmapSource> IconImages = new();

    private static BitmapSource IconImage(GlyphIcon icon) => IconImages.GetValue(icon.Pbgra, _ =>
    {
        var bitmap = BitmapSource.Create(icon.PixelWidth, icon.PixelHeight, 96, 96, PixelFormats.Pbgra32, null, icon.Pbgra, icon.PixelWidth * 4);
        bitmap.Freeze();
        return bitmap;
    });

    private static string PrepareIcons(GameTextElement native, GlyphCover cover, Typeface typeface, double em, double scale)
    {
        var logical = native.LogicalText.Length > 0 || native.RawText.Length == 0 ? native.LogicalText : native.Text;
        if (cover.Icons.Count == 0 || InlineIcons.CountMarkers(logical) == 0)
        {
            var plain = InlineIcons.Replace(logical, string.Empty);
            native.SetIcons([], em, cover.Icons.Select(i => (Image: (ImageSource)IconImage(i), Rect: OrphanRect(i, cover, scale))).ToList());
            return plain;
        }
        var reserve = GameTextElement.Format(InlineIcons.Reserve.ToString(), typeface, em, Brushes.Black, 1.0).WidthIncludingTrailingWhitespace;
        if (reserve <= 0.01) reserve = em * 0.25;
        var space = GameTextElement.Format(" ", typeface, em, Brushes.Black, 1.0).WidthIncludingTrailingWhitespace;
        if (space <= 0.01) space = reserve;
        var (display, slots) = InlineIcons.Layout(logical, cover.Icons.Count,
            (index, spaced) => Math.Max(1, (int)Math.Round(((spaced ? space : 0) + cover.Icons[index].Width / scale + em * 0.05) / reserve)));
        var placed = new List<IconSlot>(slots.Count);
        foreach (var slot in slots)
        {
            var icon = cover.Icons[slot.Icon];
            var center = icon.Y + icon.Height / 2;
            var line = cover.Lines.Count == 0 ? null : cover.Lines.MinBy(l => Math.Abs((l.InkTop + l.Baseline) / 2 - center));
            var fromBaseline = line is null ? -0.35 : (center - line.Baseline) / scale / Math.Max(1, em);
            placed.Add(new IconSlot(slot.Start, slot.Length, IconImage(icon), new Size(icon.Width / scale, icon.Height / scale), fromBaseline,
                slot.Spaced ? space / Math.Max(1, em) : 0));
        }
        var orphans = cover.Icons.Skip(slots.Count).Select(i => (Image: (ImageSource)IconImage(i), Rect: OrphanRect(i, cover, scale))).ToList();
        native.SetIcons(placed, em, orphans);
        return display;
    }

    private static Rect OrphanRect(GlyphIcon icon, GlyphCover cover, double scale) =>
        new((icon.X - cover.PatchX) / scale, (icon.Y - cover.PatchY) / scale, icon.Width / scale, icon.Height / scale);

    private static Color ToColor(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private const double StyleAscentTolerance = 0.08;

    private static bool CloseColor(int a, int b)
    {
        if (a < 0 || b < 0) return a == b;
        return Math.Abs(((a >> 16) & 0xFF) - ((b >> 16) & 0xFF))
            + Math.Abs(((a >> 8) & 0xFF) - ((b >> 8) & 0xFF))
            + Math.Abs((a & 0xFF) - (b & 0xFF)) <= 90;
    }

    public static void LayoutNativeElement(
        Border element, RectPx box, MonitorArea monitor, AppSettings settings, string? profileFont, double freeRightPx = 0,
        OverlaySlot? slot = null)
    {
        if (element.Child is not GameTextElement { Tag: GlyphCover cover } native) return;
        var scale = monitor.Scale;
        var family = OverlayFonts.CoverFamilyName(settings, profileFont, cover, monitor.Bounds.Height);
        var text = native.Text;
        var lines = cover.Lines;

        Typeface typeface;
        double em;
        double baseline;
        double anchor;
        var alignment = TextAlignment.Left;
        double available;
        double lineAdvance = 0;
        var screenCentered = false;
        if (lines.Count == 0)
        {
            typeface = OverlayFonts.ChooseWeight(family, string.Empty, 0);
            em = Math.Max(6, box.Height / scale * 0.75);
            text = PrepareIcons(native, cover, typeface, em, scale);
            native.Text = text;
            baseline = (box.Height * 0.8 - cover.PatchY) / scale;
            anchor = (cover.IconSkipPx - cover.PatchX) / scale;
            available = (box.Width - cover.IconSkipPx) / scale;
        }
        else
        {
            var (reference, referenceText) = WeightReference(cover, text)!.Value;
            var ascent = (reference.Baseline - reference.InkTop) / scale;
            var style = $"{family}|{cover.OutlinePx > 0}";
            if (native.StyleReference == style && native.StyleAscent > 0 && CloseColor(native.StyleTextRgb, cover.TextRgb)
                && Math.Abs(ascent - native.StyleAscent) <= Math.Max(1.0, native.StyleAscent * StyleAscentTolerance))
            {
                ascent = native.StyleAscent;
                typeface = native.Typeface;
            }
            else
            {
                typeface = OverlayFonts.ClassWeight(family, ascent, cover.TextRgb, cover.OutlinePx > 0,
                    OverlayFonts.ChooseStyleWeight(family, referenceText, reference.Density, ascent, cover.TextRgb, cover.OutlinePx > 0));
                native.StyleReference = style;
                native.StyleTextRgb = cover.TextRgb;
                native.StyleAscent = ascent;
            }
            var metrics = OverlayFonts.Measure(typeface, referenceText);
            em = metrics.Ascent > 0.05 ? ascent / metrics.Ascent : ascent / 0.7;
            text = PrepareIcons(native, cover, typeface, Math.Clamp(em, 6, Math.Max(6, box.Height / scale * 1.6)), scale);
            native.Text = text;
            em = Math.Clamp(em, 6, Math.Max(6, box.Height / scale * 1.6));
            baseline = (lines[0].Baseline - cover.PatchY) / scale + metrics.BaselineShift * em;
            var left = lines.Min(static l => l.InkLeft);
            var right = lines.Max(static l => l.InkRight);
            available = lines.Count > 1
                ? (right - left) / scale
                : Math.Max(right - left, box.Width - cover.IconSkipPx - cover.TailSkipPx) / scale;
            if (cover.TailSkipPx > 0) freeRightPx = 0;
            alignment = cover.Align switch
            {
                TextAlignHint.Center => TextAlignment.Center,
                TextAlignHint.Right => TextAlignment.Right,
                _ => TextAlignment.Left,
            };
            screenCentered = IsScreenCentered(cover, box, monitor, left, right);
            if (screenCentered) alignment = TextAlignment.Center;
            if (slot is { AlignRight: true } && lines.Count == 1) alignment = TextAlignment.Right;
            anchor = alignment switch
            {
                TextAlignment.Center => (lines.Average(static l => (l.InkLeft + l.InkRight) / 2) - cover.PatchX) / scale,
                TextAlignment.Right => (right - cover.PatchX) / scale,
                _ => (left - cover.PatchX) / scale,
            };
            if (lines.Count > 1 && cover.LinePitch > 0) lineAdvance = cover.LinePitch / scale;
        }

        var bounds = slot?.Bounds ?? monitor.Bounds;
        var originX = (box.X + cover.PatchX - monitor.Bounds.X) / scale;
        var originY = (box.Y + cover.PatchY - monitor.Bounds.Y) / scale;
        if (slot is not null)
            freeRightPx = alignment == TextAlignment.Right ? Math.Max(0, box.X - bounds.X) : Math.Max(0, bounds.Right - box.Right);
        var limit = lines.Count > 1
            ? Math.Max(1, available) * 1.08
            : alignment == TextAlignment.Center
                ? Math.Max(1, available) * (screenCentered ? 1.6 : 1.25)
                : Math.Max(Math.Max(1, available) * 1.25, Math.Min(Math.Max(1, available) * 3.0, available + freeRightPx / scale * 0.9));
        var floor = alignment == TextAlignment.Center && !screenCentered && lines.Count == 1 ? 0.72 : 0.85;
        if (lines.Count == 1 && alignment == TextAlignment.Center
            && double.IsFinite(cover.ContainerLeftPx) && double.IsFinite(cover.ContainerRightPx))
        {
            var room = Math.Max(1, available) + 2 * Math.Min(cover.ContainerLeftPx, cover.ContainerRightPx) * 0.9 / scale;
            if (room < limit)
            {
                limit = room;
                floor = 0.72;
            }
        }
        if (cover.TailSkipPx > 0)
        {
            limit = Math.Max(1, available) * 1.02;
            floor = 0.7;
        }
        // Podział na kolumny wyznacza twardą granicę również dla tekstu znacznie
        // dłuższego od oryginału. Uwzględniamy rzeczywisty obrys oraz cień glifów.
        var margin = native.OutlineThickness + Math.Abs(native.ShadowOffset.X) + 1 / scale;
        var start = (bounds.X - monitor.Bounds.X) / scale + margin;
        var end = (bounds.Right - monitor.Bounds.X) / scale - margin;
        var maxInk = Math.Max(1, end - start);
        if (slot is not null)
        {
            limit = Math.Min(limit, maxInk);
            floor = Math.Min(floor, 0.75);
        }
        var natural = WidestLine(text, typeface, em);
        var fitted = natural > limit ? em * Math.Max(floor, limit / natural) : em;
        double wrap = 0;
        if (lines.Count > 1 && WidestLine(text, typeface, fitted) > limit)
        {
            wrap = Math.Max(Math.Max(1, available) * 1.04, WidestWord(text, typeface, fitted) + 3);
            var smallest = em * 0.7;
            while (fitted > smallest && WrappedLines(text, typeface, fitted, wrap - 2, lineAdvance) > lines.Count)
            {
                fitted = Math.Max(smallest, fitted * 0.94);
                wrap = Math.Max(Math.Max(1, available) * 1.04, WidestWord(text, typeface, fitted) + 3);
            }
        }

        if (slot is not null && wrap > maxInk) wrap = maxInk;
        native.Typeface = typeface;
        native.EmSize = fitted;
        var stretch = 1.0;
        if (slot is not null && lines.Count <= 1 && natural > 0)
        {
            var width = natural * fitted / em;
            if (width > maxInk) stretch = Math.Max(0.8, maxInk / width);
            if (width * stretch > maxInk + 1 && native.IconCount == 0)
            {
                wrap = maxInk;
                stretch = 1;
            }
        }
        native.SetLayout(anchor, baseline, alignment, wrap, lineAdvance, stretch);
        var ink = native.InkBounds;
        if (!ink.IsEmpty)
        {
            var shift = alignment switch
            {
                TextAlignment.Left => anchor - ink.Left,
                TextAlignment.Right => anchor - ink.Right,
                _ => 0,
            };
            if (Math.Abs(shift) > 0.01)
            {
                anchor += shift;
                native.SetLayout(anchor, baseline, alignment, wrap, lineAdvance, stretch);
            }
        }

        ink = native.InkBounds;
        if (!ink.IsEmpty)
        {
            var overflowRight = originX + ink.Right - end;
            var overflowLeft = start - originX - ink.Left;
            var nudge = overflowRight > 0 ? -overflowRight : overflowLeft > 0 ? overflowLeft : 0;
            var overflowBottom = originY + ink.Bottom - (bounds.Bottom - monitor.Bounds.Y) / scale + margin;
            var overflowTop = (bounds.Y - monitor.Bounds.Y) / scale + margin - originY - ink.Top;
            var dy = overflowBottom > 0 ? -overflowBottom : overflowTop > 0 ? overflowTop : 0;
            if (nudge != 0 || dy != 0) native.SetLayout(anchor + nudge, baseline + dy, alignment, wrap, lineAdvance, stretch);
        }

        // Łatka i litery dostają ten sam skos. Przycięcie pozostaje na rodzicu
        // w układzie ekranu, więc przechył nie wchodzi na chronione ikony.
        if (cover.Track is { Tilt: not 0 } tilted)
        {
            var pivot = (tilted.Width * 0.5 - tilted.Region.X) * tilted.Step / scale;
            native.RenderTransform = new MatrixTransform(1, tilted.Tilt, 0, 1, 0, -tilted.Tilt * pivot);
        }
        else if (native.RenderTransform != Transform.Identity) native.RenderTransform = Transform.Identity;

        element.MinWidth = 0;
        element.MinHeight = 0;
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(element, originX);
        Canvas.SetTop(element, originY);
        ClipToSlot(element, monitor, slot, originX, originY);
    }

    // Ograniczenie obejmuje też przezroczyste brzegi i rozmycie łatki. Współrzędne
    // slotu są fizyczne, natomiast geometria WPF ma początek w lewym rogu elementu.
    private static void ClipToSlot(Border element, MonitorArea monitor, OverlaySlot? slot, double x, double y)
    {
        if (slot is not { Bounds: var bounds })
        {
            element.Clip = null;
            return;
        }
        var scale = monitor.Scale;
        var clip = new Rect((bounds.X - monitor.Bounds.X) / scale - x, (bounds.Y - monitor.Bounds.Y) / scale - y,
            bounds.Width / scale, bounds.Height / scale);
        if (element.Clip is RectangleGeometry geometry && geometry.Rect == clip) return;
        var cut = new RectangleGeometry(clip);
        cut.Freeze();
        element.Clip = cut;
    }

    private static (GlyphCoverLine Line, string Text)? WeightReference(GlyphCover cover, string text)
    {
        if (cover.Lines.Count == 0) return null;
        var reference = cover.Lines.OrderByDescending(static l => l.Baseline - l.InkTop).First();
        var referenceText = InlineIcons.Replace(StripIconToken(reference.Text, cover), string.Empty).Trim();
        if (referenceText.Length == 0) referenceText = FirstLine(text);
        return (reference, referenceText);
    }

    public static bool PrepareNativeWeights(
        IReadOnlyList<GameTranslatorOverlay.App.Services.LiveDisplayBlock> blocks, AppSettings settings, string? profileFont, TimeSpan wait)
    {
        if (!IsCoverPlacement(settings) || blocks.Count == 0) return true;
        var hideIdentical = HidesIdenticalText(settings);
        var requests = new List<(string Family, string Text)>();
        MonitorArea? monitor = null;
        foreach (var block in blocks)
        {
            if ((hideIdentical && block.SameAsSource) || !UsesNativeCover(settings, block.Cover)) continue;
            var cover = block.Cover!;
            if (WeightReference(cover, StripIconToken(block.TranslatedText, cover)) is not { Text.Length: > 0 } reference) continue;
            monitor ??= Displays.FromRect(blocks.Aggregate(default(RectPx), static (acc, b) => acc.Union(b.ScreenBox)));
            requests.Add((OverlayFonts.CoverFamilyName(settings, profileFont, cover, monitor.Bounds.Height), reference.Text));
        }
        return requests.Count == 0 || OverlayFonts.PrepareMeasurements(requests, wait);
    }

    public static void VoteNativeWeight(GlyphCover cover, string text, AppSettings settings, string? profileFont, MonitorArea monitor)
    {
        if (!UsesNativeCover(settings, cover) || WeightReference(cover, StripIconToken(text, cover)) is not { } reference) return;
        OverlayFonts.VoteWeight(
            OverlayFonts.CoverFamilyName(settings, profileFont, cover, monitor.Bounds.Height), reference.Text, reference.Line.Density,
            (reference.Line.Baseline - reference.Line.InkTop) / monitor.Scale, cover.TextRgb, cover.OutlinePx > 0);
    }

    private static bool IsScreenCentered(GlyphCover cover, RectPx box, MonitorArea monitor, double left, double right)
    {
        if (cover.Lines.Count != 1 || cover.Align != TextAlignHint.Unknown || cover.IconSkipPx > 0 || cover.TailSkipPx > 0) return false;
        var inkCenter = box.X + (left + right) / 2;
        var screenCenter = monitor.Bounds.X + monitor.Bounds.Width / 2.0;
        return Math.Abs(inkCenter - screenCenter) <= Math.Max(8, monitor.Bounds.Width * 0.01);
    }

    private static string FirstLine(string text)
    {
        var cut = text.IndexOf('\n');
        return (cut >= 0 ? text[..cut] : text).Trim();
    }

    private static double WidestWord(string text, Typeface typeface, double em)
    {
        var widest = 0.0;
        foreach (var word in text.Split([' ', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            var formatted = GameTextElement.Format(word, typeface, em, Brushes.Black, 1.0);
            widest = Math.Max(widest, formatted.WidthIncludingTrailingWhitespace);
        }
        return widest;
    }

    private static int WrappedLines(string text, Typeface typeface, double em, double wrap, double lineAdvance)
    {
        var advance = lineAdvance > 0 ? lineAdvance : em * typeface.FontFamily.LineSpacing;
        var formatted = GameTextElement.Format(text, typeface, em, Brushes.Black, 1.0, wrap, advance);
        return Math.Max(1, (int)Math.Round(formatted.Height / Math.Max(1, advance)));
    }

    private static double WidestLine(string text, Typeface typeface, double em)
    {
        var widest = 0.0;
        foreach (var line in text.Split('\n'))
        {
            if (line.Length == 0) continue;
            var formatted = GameTextElement.Format(line, typeface, em, Brushes.Black, 1.0);
            widest = Math.Max(widest, formatted.Width);
        }
        return widest;
    }

    private static void SetFontSize(Border element, double fontSize)
    {
        switch (Inner(element))
        {
            case OutlinedTextBlock outlined: outlined.FontSize = fontSize; break;
            case TextBlock text: text.FontSize = fontSize; break;
        }
    }

    public static string GetText(Border element) => Inner(element) switch
    {
        OutlinedTextBlock outlined => outlined.Text,
        TextBlock text => text.Text,
        GameTextElement native => native.RawText,
        _ => string.Empty,
    };

    public static void SetText(Border element, string value)
    {
        switch (Inner(element))
        {
            case OutlinedTextBlock outlined: outlined.Text = InlineIcons.Replace(value, InlineIcons.SymbolReplacement); break;
            case TextBlock text: text.Text = InlineIcons.Replace(value, InlineIcons.SymbolReplacement); break;
            case GameTextElement native:
                native.RawText = value;
                native.LogicalText = native.Tag is GlyphCover cover ? StripIconToken(value, cover) : value;
                native.Text = InlineIcons.Replace(native.LogicalText, string.Empty);
                break;
        }
    }

    private static void SetLineHeight(Border element, double lineHeight)
    {
        switch (Inner(element))
        {
            case OutlinedTextBlock outlined:
                outlined.SetLineHeight(lineHeight, LineStackingStrategy.BlockLineHeight);
                break;
            case TextBlock text:
                text.LineHeight = lineHeight;
                text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                break;
        }
    }

    public static void SetPatchFill(Border element, Brush fill)
    {
        if (element.Child is CoverPatchHost host) host.SetFill(fill);
        else element.Background = fill;
    }

    public static Border CreateBlockElement(
        string text, AppSettings settings, double scale, int lineHeightPx, int colorRgb = -1, int backgroundRgb = -1,
        int outlineRgb = -1, BackgroundTexture? texture = null)
    {
        var cover = IsCoverPlacement(settings);
        var sampledCover = cover && !IsBackgroundless(settings) && (backgroundRgb >= 0 || texture is not null);

        Brush background;
        if (IsBackgroundless(settings))
        {
            background = Brushes.Transparent;
        }
        else if (sampledCover && texture is not null)
        {
            // Wtapianie: łatka to rozmyta kopia tła spod tekstu — na grafice podąża za
            // gradientem, na oknie dialogowym jest płaska; oryginał znika pod nią.
            background = CreateTextureBrush(texture, 1.0);
        }
        else if (sampledCover)
        {
            background = new SolidColorBrush(Color.FromArgb(
                (byte)Math.Clamp(Math.Max(settings.OverlayBackgroundOpacity, 0.97) * 255, 0, 255),
                (byte)(backgroundRgb >> 16), (byte)(backgroundRgb >> 8), (byte)backgroundRgb));
        }
        else
        {
            // W trybie zakrywania tło musi realnie schować oryginalny tekst pod spodem.
            var opacity = cover
                ? Math.Max(settings.OverlayBackgroundOpacity, 0.95)
                : settings.OverlayBackgroundOpacity;
            background = new SolidColorBrush(Color.FromArgb(
                (byte)Math.Clamp(opacity * 255, 0, 255), 0x0B, 0x0E, 0x11));
        }

        var textBlock = CreateBlockText(text, settings, ResolveFontSize(settings, lineHeightPx, scale), colorRgb, sampledCover ? backgroundRgb : -1);
        var multiLine = text.Contains('\n');
        if (cover)
        {
            // Jednoliniowy tekst centruje się w polu oryginału; wieloliniowy trzyma górę,
            // bo jego wiersze dostają wysokość linii oryginału (PositionBlockElement).
            textBlock.VerticalAlignment = multiLine ? VerticalAlignment.Top : VerticalAlignment.Center;
        }

        // Kontur w kolorze z gry — to on robi „natywność” czcionki. Zastępuje rozmytą
        // czarną poświatę trybu bez tła, a nad światem 3D pozwala w ogóle zrezygnować z łatki.
        // W zakrywaniu dłuższy polski tekst wystaje poza łatkę nad grafikę — bez konturu
        // z gry dostaje domyślny (czarny pod jasnym tekstem, biały pod ciemnym).
        if (outlineRgb < 0 && sampledCover)
        {
            var textLum = colorRgb >= 0 ? Luminance(colorRgb) : 255;
            outlineRgb = textLum >= 128 ? 0x000000 : 0xFFFFFF;
        }
        FrameworkElement content = textBlock;
        if (outlineRgb >= 0)
        {
            textBlock.Effect = null;
            content = new OutlinedTextBlock(textBlock, Color.FromRgb(
                (byte)(outlineRgb >> 16), (byte)(outlineRgb >> 8), (byte)outlineRgb));
        }

        // Wtapianie: miękka łatka wyłącznie pod boxem oryginału; tekst może wystawać.
        UIElement child = content;
        if (sampledCover)
        {
            child = new CoverPatchHost(content, background);
            background = Brushes.Transparent;
        }

        var element = new OverlayBubble
        {
            Background = background,
            // Wtopiona łatka ma udawać tekst gry: bez dymkowych rogów i grubego paddingu.
            CornerRadius = new CornerRadius(sampledCover ? 0 : 4),
            Padding = IsBackgroundless(settings) || sampledCover ? new Thickness(0) : new Thickness(7, 4, 7, 4),
            Child = child,
        };

        // Mini-siatka tła rozciąga się z interpolacją liniową — gradient, nie kafelki.
        RenderOptions.SetBitmapScalingMode(element, BitmapScalingMode.Linear);
        return element;
    }

    public static void SetQualityMark(Border element, bool visible)
    {
        if (element is OverlayBubble bubble && bubble.QualityMark != visible) bubble.QualityMark = visible;
    }

    public static double SubtitleFontSize(AppSettings settings) =>
        settings.OverlayFontSize >= 9 ? settings.OverlayFontSize + 2 : 18;

    public static Border CreateSubtitleElement(AppSettings settings)
    {
        var subtitleContent = CreateBlockText(string.Empty, settings, SubtitleFontSize(settings));
        subtitleContent.TextAlignment = TextAlignment.Center;
        return new OverlayBubble
        {
            Background = IsBackgroundless(settings)
                ? Brushes.Transparent
                : new SolidColorBrush(Color.FromArgb(
                    (byte)Math.Clamp(settings.OverlayBackgroundOpacity * 255, 0, 255), 0x0B, 0x0E, 0x11)),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 8, 14, 8),
            Child = subtitleContent,
        };
    }

    /// <summary>Szerokość tekstu w DIP dla danej czcionki — bez udziału układu WPF (deterministycznie).</summary>
    private static double MeasureTextWidth(string text, AppSettings settings, double fontSize, double pixelsPerDip)
    {
        var family = OverlayFonts.Resolve(settings);
        var formatted = new FormattedText(
            text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            fontSize, Brushes.Black, pixelsPerDip);
        // Kontur (8 kopii przesuniętych o grubość) poszerza tekst o 2× grubość.
        var outline = 2 * Math.Max(1, Math.Round(fontSize / 14.0));
        return formatted.WidthIncludingTrailingWhitespace + outline;
    }

    public static void PositionBlockElement(
        Border element, RectPx box, MonitorArea monitor, AppSettings settings, double pixelsPerDip,
        IDictionary<string, string>? fitSignatures = null, string? fitKey = null, OverlaySlot? slot = null)
    {
        var scale = monitor.Scale;
        var cover = IsCoverPlacement(settings);
        var monitorHeightDip = monitor.Bounds.Height / scale;

        // Zapas zakrycia: krawędzie antyaliasingu oryginalnych glifów wystają poza
        // box OCR — bez niego spod łatki prześwituje obwódka starego tekstu. Miękka
        // (rozmyta) łatka potrzebuje większego zapasu, bo jej brzeg wygasa.
        var coverInsetPx = element.Child is CoverPatchHost ? 8.0 : 3.0;
        var inset = cover ? coverInsetPx / scale : 0;

        if (cover)
        {
            // Dymek ma pokryć cały prostokąt oryginalnego tekstu; polski tekst bywa
            // dłuższy, więc blok może urosnąć w dół — nie ściskamy go na siłę.
            element.MinWidth = Math.Max(0, box.Width / scale + 2 * inset);
            element.MinHeight = Math.Max(0, box.Height / scale + 2 * inset);
            if (element.Child is CoverPatchHost host)
            {
                host.SetPatchSize(element.MinWidth, element.MinHeight);
            }
        }
        else
        {
            element.MinWidth = 0;
            element.MinHeight = 0;
        }

        element.MaxWidth = Math.Max(140, (monitor.Bounds.Right - box.X) / scale - 12);
        if (slot is { } reserved)
        {
            var origin = Math.Max(reserved.Bounds.X, box.X - inset * scale);
            element.MaxWidth = Math.Max(1, (reserved.Bounds.Right - origin) / scale);
        }

        // Wtapianie: polski bywa ~20% dłuższy — zmniejszamy czcionkę, ale najwyżej do 85%
        // oryginału (dalej tekst wystaje poza łatkę, czytelny dzięki konturowi).
        // Szerokość tekstu liczymy DETERMINISTYCZNIE (FormattedText), nie przez Measure
        // elementu — wynik Measure zależał od stanu układu z poprzedniej aktualizacji
        // i ten sam blok raz wychodził duży, raz mały. Rozmiar przeliczamy tylko, gdy
        // zmieni się tekst, box albo wysokość linii; w innym razie czcionki nie ruszamy.
        if (cover && element.Tag is int coverLineHeight && coverLineHeight > 0)
        {
            var text = GetText(element);
            var signature = $"{text}|{coverLineHeight}|{box.Width}|{box.Height}|{settings.OverlayFontFamily}";
            if (fitKey is null || fitSignatures is null
                || !fitSignatures.TryGetValue(fitKey, out var previousSignature) || previousSignature != signature)
            {
                var lineCount = Math.Max(1, text.Count(static c => c == '\n') + 1);
                var fontSize = ResolveFontSize(settings, coverLineHeight, scale);
                if (lineCount > 1)
                {
                    var pitch = box.Height / scale / lineCount;
                    fontSize = Math.Min(fontSize, Math.Max(9, pitch / 1.25));
                    SetLineHeight(element, pitch);
                }

                var floor = Math.Max(9, fontSize * 0.85);
                var limit = element.MinWidth * 1.08;
                for (var i = 0; i < 8 && fontSize > floor; i++)
                {
                    if (MeasureTextWidth(text, settings, fontSize, pixelsPerDip) <= limit) break;
                    fontSize = Math.Max(floor, fontSize * 0.93);
                }
                SetFontSize(element, fontSize);
                if (fitKey is not null && fitSignatures is not null) fitSignatures[fitKey] = signature;
            }
        }

        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        var left = (box.X - monitor.Bounds.X) / scale - inset;
        double top;

        if (cover)
        {
            // Dokładnie na oryginale; przy dolnej krawędzi dosuwamy w górę, żeby nie uciąć.
            top = (box.Y - monitor.Bounds.Y) / scale - inset;
            if (top + element.DesiredSize.Height > monitorHeightDip)
            {
                top = Math.Max(0, monitorHeightDip - element.DesiredSize.Height);
            }
        }
        else
        {
            // Tłumaczenie pojawia się pod oryginałem; przy dolnej krawędzi — nad nim.
            top = (box.Bottom - monitor.Bounds.Y) / scale + 4;
            if (top + element.DesiredSize.Height > monitorHeightDip)
            {
                top = Math.Max(0, (box.Y - monitor.Bounds.Y) / scale - element.DesiredSize.Height - 4);
            }
        }

        left = Math.Max(0, left);
        if (slot is { Bounds: var bounds })
        {
            left = Math.Max(left, (bounds.X - monitor.Bounds.X) / scale);
            top = Math.Max((bounds.Y - monitor.Bounds.Y) / scale,
                Math.Min(top, (bounds.Bottom - monitor.Bounds.Y) / scale - element.DesiredSize.Height));
        }
        Canvas.SetLeft(element, left);
        Canvas.SetTop(element, top);
        ClipToSlot(element, monitor, slot, left, top);
    }
}
