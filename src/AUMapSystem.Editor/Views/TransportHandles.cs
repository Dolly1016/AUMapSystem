using System.Text.Json.Nodes;
using AUMapSystem.Core;
using Avalonia;
using Avalonia.Media;

namespace AUMapSystem.Editor;

/// <summary>移動装置のつまんだ所: 端のどちらか、または全体</summary>
public enum TransportPart { From, To, Whole }

/// <summary>主な画面のビューで、はしご・ジップライン・移動足場を選び、端か全体をドラッグで動かす</summary>
public sealed class TransportHandles(Func<double, double, Point> toScreen)
{
    const double LineReach = 6;

    Point Screen(WorldPoint p) => toScreen(p.X, p.Y);

    /// <summary>画面の点が、部品の上か、ジップラインのワイヤの近くか</summary>
    public bool Hit(PlacedTransport t, Point screen, WorldPoint w)
    {
        foreach (var piece in TransportShapes.Pieces(t))
            if (piece.To is { } to ? Distance(Screen(piece.At), Screen(to), screen) <= LineReach : piece.Bounds is { } b && w.X >= b.X0 && w.X <= b.X1 && w.Y >= b.Y0 && w.Y <= b.Y1) return true;
        return false;
    }

    static double Distance(Point a, Point b, Point p)
    {
        var (dx, dy) = (b.X - a.X, b.Y - a.Y);
        double f = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / Math.Max(dx * dx + dy * dy, 1e-9), 0, 1);
        return Point.Distance(p, new Point(a.X + dx * f, a.Y + dy * f));
    }

    /// <summary>選んだ物の、画面の点にある端のつまみ</summary>
    public TransportPart? Press(PlacedTransport t, Point screen) =>
        Point.Distance(Screen(t.From), screen) <= EditHandles.HitRadius ? TransportPart.From : Point.Distance(Screen(t.To), screen) <= EditHandles.HitRadius ? TransportPart.To : null;

    /// <summary>by だけ動かした姿。はしごは、片方の端を動かすと、もう片方の x も付いてくる</summary>
    public static PlacedTransport Moved(PlacedTransport t, TransportPart part, double dx, double dy, bool free)
    {
        WorldPoint Snap(WorldPoint p) => PointSnap.OnGrid(p.X + dx, p.Y + dy, free) is var q ? new(q.X, q.Y) : default;
        if (part == TransportPart.Whole)
        {
            // 2 つの端の間隔を変えないように、同じだけ動かす
            var from = Snap(t.From);
            return t with { From = from, To = new(Math.Round(t.To.X + from.X - t.From.X, 4), Math.Round(t.To.Y + from.Y - t.From.Y, 4)) };
        }
        bool ladder = t.Kind.Id == TransportKinds.Ladder;
        var moved = Snap(part == TransportPart.From ? t.From : t.To);
        return part == TransportPart.From ? t with { From = moved, To = ladder ? t.To with { X = moved.X } : t.To } : t with { To = moved, From = ladder ? t.From with { X = moved.X } : t.From };
    }

    /// <summary>動かした端を書く操作。端は、その位置にある建物の座標で書く（建物が無ければ屋外）</summary>
    public static JsonObject Op(MapProject project, PlacedTransport t, TransportPart part, Func<WorldPoint, string?> buildingAt)
    {
        var set = new JsonObject();
        if (part != TransportPart.To) set["from"] = End(project, t.From, buildingAt);
        if (part != TransportPart.From) set["to"] = End(project, t.To, buildingAt);
        return Ops.Op("transport.set", ("transport", t.Spec.Id), ("set", set));
    }

    public static JsonObject End(MapProject project, WorldPoint p, Func<WorldPoint, string?> buildingAt)
    {
        var building = buildingAt(p);
        var origin = building == null ? default : project.Buildings[building].Origin;
        return Ops.Of(("building", building), ("at", new JsonArray(Math.Round(p.X - origin.X, 4), Math.Round(p.Y - origin.Y, 4))));
    }

    /// <summary>追加したときの 2 つの端（c はビューの中央）</summary>
    public static (WorldPoint From, WorldPoint To) Default(string kind, WorldPoint c)
    {
        var (dx, dy) = kind switch { TransportKinds.Ladder => (0.0, 2.0), TransportKinds.Zipline => (4.0, 2.5), _ => (3.0, 0.0) };
        return (new(c.X - dx, c.Y - dy), new(c.X + dx, c.Y + dy));
    }

    /// <summary>選んだ物: 部品の枠と、端のつまみ。移動足場は、反対の端で止まる所も</summary>
    public void Draw(DrawingContext ctx, PlacedTransport t, bool moving)
    {
        var pen = new Pen(moving ? AppTheme.Handle : AppTheme.Accent, 2);
        var dash = new Pen(pen.Brush, 1.5, DashStyle.Dash);
        void Box((double X0, double Y0, double X1, double Y1) b, IPen p) => ctx.DrawRectangle(null, p, new Rect(toScreen(b.X0, b.Y1), toScreen(b.X1, b.Y0)));
        if (t.Length > 0)
        {
            var pieces = TransportShapes.Pieces(t);
            foreach (var piece in pieces)
                if (piece.To is { } to) ctx.DrawLine(pen, Screen(piece.At), Screen(to));
                else if (piece.Sprite != TransportSprite.Fan && piece.Sprite != TransportSprite.Flag) Box(piece.Bounds!.Value, pen);
            if (t.Kind.Id == TransportKinds.Platform)
            {
                Box((pieces.First(p => p.Sprite == TransportSprite.Platform) with { At = TransportShapes.StopAt(t, t.To, t.From) }).Bounds!.Value, dash);
                ctx.DrawLine(dash, Screen(t.From), Screen(t.To));
            }
        }
        foreach (var end in new[] { t.From, t.To }) EditHandles.Vertex(ctx, Screen(end), true);
    }
}
