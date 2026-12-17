using GameTranslatorOverlay.Core.Ocr;

namespace GameTranslatorOverlay.Core.Vision;

public readonly record struct OverlayCell(RectPx Box, bool PreservesValue = false);

/// <summary>Granice w pikselach ekranu. Nieprzezroczyste elementy mają pierwszeństwo
/// przed tłumaczeniem. Nie wolno przesuwać łatki wraz z dłuższym tekstem.</summary>
public readonly record struct OverlaySlot(RectPx Bounds, bool AlignRight);

public static class OverlayRows
{
    // Współrzędne monitora mogą być ujemne. Podział wolnego miejsca w połowie
    // szczeliny daje obu tłumaczeniom tę samą granicę, niezależnie od kolejności.
    public static OverlaySlot Resolve(
        OverlayCell cell, IReadOnlyList<OverlayCell> cells, RectPx viewport, IReadOnlyList<RectPx> reserved,
        GlyphCover? cover = null)
    {
        var box = cell.Box;
        if (box.IsEmpty || !viewport.IntersectsWith(box)) return default;
        var left = viewport.X;
        var right = viewport.Right;
        var top = viewport.Y;
        var bottom = viewport.Bottom;
        var gap = Math.Clamp(box.Height / 12, 1, 8);
        var aligned = cell.PreservesValue;
        foreach (var other in cells)
        {
            var next = other.Box;
            if (next == box || next.IsEmpty) continue;
            var height = Math.Min(box.Height, next.Height);
            var overlap = Math.Min(box.Bottom, next.Bottom) - Math.Max(box.Y, next.Y);
            if (overlap < height * 0.3)
            {
                // Dodatkowy wiersz długiego tłumaczenia nie powinien zachodzić na
                // sąsiada. Ograniczaj pion tylko przy zakrywaniu tekstu w miejscu.
                if (cover is not null && overlap <= 0 && box.X < next.Right && next.X < box.Right)
                {
                    if (next.Y >= box.Bottom)
                        bottom = Math.Min(bottom, box.Bottom + (next.Y - box.Bottom) / 2);
                    else
                        top = Math.Max(top, box.Y - (box.Y - next.Bottom) / 2);
                }
                if (Math.Abs(box.Right - next.Right) <= Math.Max(3, height / 5)
                    && Math.Abs(box.X - next.X) > height / 4
                    && Math.Abs(box.Y - next.Y) <= height * 7
                    && Math.Max(box.Height, next.Height) <= height * 1.4
                    && box.Right > viewport.X + viewport.Width * 0.55)
                    aligned = true;
                continue;
            }
            if (next.X >= box.Right)
                right = Math.Min(right, box.Right + Math.Max(0, (next.X - box.Right) / 2 - gap));
            if (next.Right <= box.X)
                left = Math.Max(left, other.PreservesValue ? box.X : box.X - Math.Max(0, (box.X - next.Right) / 2 - gap));
        }

        foreach (var obstacle in reserved)
        {
            if (obstacle.IsEmpty || !viewport.IntersectsWith(obstacle)) continue;
            if (box.IntersectsWith(obstacle)) return default;
            if (obstacle.Bottom <= box.Y) top = Math.Max(top, Math.Min(box.Y, obstacle.Bottom + gap));
            else if (obstacle.Y >= box.Bottom) bottom = Math.Min(bottom, Math.Max(box.Bottom, obstacle.Y - gap));
            else if (obstacle.X >= box.Right) right = Math.Min(right, Math.Max(box.Right, obstacle.X - gap));
            else if (obstacle.Right <= box.X) left = Math.Max(left, Math.Min(box.X, obstacle.Right + gap));
        }

        // Koniec wyraźnie płaskiego tła wyznacza np. krawędź przycisku lub ikonę.
        // Znaczenie ma również pojedyncza krawędź, gdy druga strona jest teksturą.
        if (cover is { Lines.Count: 1 })
        {
            if (double.IsFinite(cover.ContainerRightPx))
                right = Math.Min(right, box.Right + Math.Max(0, (int)cover.ContainerRightPx - gap));
            if (double.IsFinite(cover.ContainerLeftPx))
                left = Math.Max(left, box.X - Math.Max(0, (int)cover.ContainerLeftPx - gap));
        }
        if (cell.PreservesValue) right = Math.Min(right, box.Right + gap);
        if (cover is { TailSkipPx: > 0 }) right = Math.Min(right, box.Right - (int)cover.TailSkipPx + gap);
        if (cover is { IconSkipPx: > 0 }) left = Math.Max(left, box.X + (int)cover.IconSkipPx - gap);
        // Ikony schowane w łatce muszą zostać w pierwotnej kolejności.
        if (cover is { IconSkipPx: > 0 } or { TailSkipPx: > 0 } or { Icons.Count: > 0 }) aligned = false;
        if (right <= left || bottom <= top) return default;
        return new OverlaySlot(new RectPx(left, top, right - left, bottom - top), aligned);
    }
}
