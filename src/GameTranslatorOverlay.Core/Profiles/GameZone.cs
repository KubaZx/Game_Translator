using System.Text.Json.Serialization;
using GameTranslatorOverlay.Core.Ocr;

namespace GameTranslatorOverlay.Core.Profiles;

[JsonConverter(typeof(JsonStringEnumConverter<GameZoneKind>))]
public enum GameZoneKind { Protected, Interface, Dialogue, World, Menu }

/// <summary>Normalized coordinates of the game client. No screenshots or strings are stored.</summary>
public sealed record GameZone(GameZoneKind Kind, double X, double Y, double Width, double Height)
{
    public const int Limit = 32;
    [JsonIgnore]
    public bool Valid => Enum.IsDefined(Kind) && X >= 0 && Y >= 0 && Width > 0 && Height > 0
        && X + Width <= 1.00001 && Y + Height <= 1.00001;

    public RectPx Project(RectPx bounds) => !Valid || bounds.IsEmpty ? default : new RectPx(
        bounds.X + (int)Math.Floor(X * bounds.Width), bounds.Y + (int)Math.Floor(Y * bounds.Height),
        (int)Math.Ceiling(Width * bounds.Width), (int)Math.Ceiling(Height * bounds.Height)).Intersect(bounds);

    public static GameZone? FromBox(GameZoneKind kind, RectPx box, RectPx frame)
    {
        var clipped = box.Intersect(frame);
        if (frame.IsEmpty || clipped.Width < 4 || clipped.Height < 4) return null;
        return new GameZone(kind, (clipped.X - frame.X) / (double)frame.Width, (clipped.Y - frame.Y) / (double)frame.Height,
            clipped.Width / (double)frame.Width, clipped.Height / (double)frame.Height);
    }

    public static GameZoneKind? At(IReadOnlyList<GameZone> zones, RectPx box, RectPx frame)
    {
        GameZoneKind? kind = null;
        foreach (var zone in zones)
        {
            var area = zone.Project(frame);
            if (area.IsEmpty) continue;
            if (zone.Kind == GameZoneKind.Protected && area.IntersectsWith(box)) return zone.Kind;
            var x = box.X + box.Width / 2;
            var y = box.Y + box.Height / 2;
            if (x >= area.X && x < area.Right && y >= area.Y && y < area.Bottom) kind = zone.Kind;
        }
        return kind;
    }

    public static IReadOnlyList<GameZone> Suggest(IReadOnlyList<OcrLine> lines, RectPx frame)
    {
        if (frame.IsEmpty) return [];
        var candidates = lines.Where(l => !l.Box.IsEmpty && l.Text.Count(char.IsLetter) >= 2).Take(100).ToArray();
        var result = new List<GameZone>();
        foreach (var line in candidates.OrderByDescending(l => l.Box.Width))
        {
            var b = line.Box;
            if (At(result, b, frame) is not null) continue;
            var column = candidates.Where(l => Math.Abs(b.X - l.Box.X) < frame.Width * 0.02 &&
                Math.Abs(b.Y - l.Box.Y) <= frame.Height * 0.36 && Math.Abs(b.Height - l.Box.Height) <= b.Height / 3).ToArray();
            var center = (b.X - frame.X + b.Width / 2d) / frame.Width;
            var kind = b.Y - frame.Y > frame.Height * 0.66 && center is > 0.28 and < 0.72 && b.Width > frame.Width * 0.19
                ? GameZoneKind.Dialogue : column.Length >= 3 ? GameZoneKind.Menu :
                b.Y - frame.Y < frame.Height * 0.16 || center is < 0.18 or > 0.82 ? GameZoneKind.Interface : GameZoneKind.World;
            if (kind == GameZoneKind.Menu)
                foreach (var item in column) b = b.Union(item.Box);
            if (kind == GameZoneKind.Dialogue)
                b = new RectPx(frame.X + frame.Width / 8, b.Y - b.Height * 2, frame.Width * 3 / 4, b.Height * 5);
            if (FromBox(kind, b.Inflate(Math.Max(6, line.Box.Height / 2)), frame) is { } zone) result.Add(zone);
            if (result.Count == 10) break;
        }
        return result;
    }
}
