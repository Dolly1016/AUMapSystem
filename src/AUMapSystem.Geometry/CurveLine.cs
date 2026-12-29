using AUMapSystem.Core;

namespace AUMapSystem.Geometry;

/// <summary>点から次の点までの線（まっすぐ・ベジエ曲線・円弧）</summary>
public static class CurveLine
{
    /// <summary>a から b まで（両端を含む）</summary>
    public static List<RoomPoint> Of(RoomPoint a, Curve? curve, RoomPoint b, double tolerance) => curve switch
    {
        { Bezier: { } z } => [.. Curves.Bezier([a, .. z, b], tolerance), b],
        { Arc: { } t } => [.. Curves.Arc(a, t, b, tolerance), b],
        _ => [a, b],
    };

    /// <summary>真ん中に点を足して 2 つに分ける。形は変わらない</summary>
    /// <param name="line">円弧のときに使う、置いた所での線</param>
    /// <param name="local">置いた所の座標 → a・b と同じ座標</param>
    public static (RoomPoint At, Curve? Before, Curve? After) Split(RoomPoint a, Curve? curve, RoomPoint b, Func<List<RoomPoint>> line, Func<RoomPoint, RoomPoint> local)
    {
        static RoomPoint Mid(RoomPoint a, RoomPoint b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        if (curve?.Bezier is { } z)
        {
            // ド・カステリョの方法で、曲線を真ん中で分ける
            List<RoomPoint> left = new(), right = new(), row = [a, .. z, b];
            while (row.Count > 1)
            {
                row = row.Zip(row.Skip(1), Mid).ToList();
                left.Add(row[0]);
                right.Insert(0, row[^1]);
            }
            return (row[0], new Curve { Bezier = left.SkipLast(1).ToList() }, new Curve { Bezier = right.Skip(1).ToList() });
        }
        if (curve?.Arc == null) return (Mid(a, b), null, null);
        var on = line();
        RoomPoint On(double t) => local(Polyline.PointAt(on, Polyline.Length(on) * t) ?? on[0]);
        return (On(0.5), new Curve { Arc = On(0.25) }, new Curve { Arc = On(0.75) });
    }
}

/// <summary>置いた所での、描いた線（DrawnCurve）。割合の座標と、置いた所の座標を行き来して、点・制御点を動かす</summary>
public sealed class PlacedCurve(DrawnCurve curve, Func<RoomPoint, RoomPoint> place, Func<RoomPoint, RoomPoint> local, double tolerance)
{
    public DrawnCurve Curve => curve;
    int Count => curve.Points.Count;
    /// <summary>点と点の間の数</summary>
    public int Parts => Count < 2 ? 0 : curve.Closed == true ? Count : Count - 1;

    public RoomPoint At(int i) => place(curve.Points[i % Count].At);
    /// <summary>点 i から次の点までの、曲線の制御点（円弧では、通る点）</summary>
    public List<RoomPoint> Handles(int i) => curve.Points[i].Curve switch { { Bezier: { } z } => z.Select(place).ToList(), { Arc: { } a } => [place(a)], _ => [] };
    Curve? Placed(int i) => curve.Points[i].Curve is { } k ? k with { Bezier = k.Bezier?.Select(place).ToList(), Arc = k.Arc is { } a ? place(a) : null } : null;
    /// <summary>点 i から次の点まで（両端を含む）</summary>
    public List<RoomPoint> Part(int i) => CurveLine.Of(At(i), Placed(i), At(i + 1), tolerance);
    public RoomPoint Middle(int i) => Part(i) is var line && Polyline.PointAt(line, Polyline.Length(line) / 2) is { } p ? p : At(i);
    /// <summary>線の全体。閉じた線では、最後の点が最初の点と同じ</summary>
    public List<RoomPoint> Line() => Enumerable.Range(0, Parts).SelectMany(i => Part(i).Skip(i == 0 ? 0 : 1)).ToList();

    static RoomPoint Round(RoomPoint p) => new(Math.Round(p.X, 4), Math.Round(p.Y, 4));
    static Curve? Rounded(Curve? k) => k == null ? null : k with { Bezier = k.Bezier?.Select(Round).ToList(), Arc = k.Arc is { } a ? Round(a) : null };
    DrawnCurve With(int i, LinePoint p) => curve with { Points = curve.Points.Select((q, j) => j == i ? p : q).ToList() };

    /// <summary>点 i を動かす。隣の制御点は、その点と同じだけ動く</summary>
    public DrawnCurve Move(int i, RoomPoint to)
    {
        var (was, now) = (curve.Points[i].At, Round(local(to)));
        RoomPoint By(RoomPoint p) => Round(new(p.X + now.X - was.X, p.Y + now.Y - was.Y));
        return curve with
        {
            Points = curve.Points.Select((p, j) =>
            {
                if (j == i) p = p with { At = now, Curve = p.Curve?.Bezier is { Count: 2 } z ? p.Curve with { Bezier = [By(z[0]), z[1]] } : p.Curve };
                if ((j + 1) % Count == i && (j < Count - 1 || curve.Closed == true) && p.Curve?.Bezier is { Count: 2 } y) p = p with { Curve = p.Curve with { Bezier = [y[0], By(y[1])] } };
                return p;
            }).ToList(),
        };
    }

    public DrawnCurve MoveHandle(int i, int handle, RoomPoint to)
    {
        var (p, at) = (curve.Points[i], Round(local(to)));
        return With(i, p with { Curve = p.Curve!.Bezier is { } z ? p.Curve with { Bezier = z.Select((q, j) => j == handle ? at : q).ToList() } : p.Curve with { Arc = at } });
    }

    /// <summary>点 i の次に、真ん中の点を足す</summary>
    public DrawnCurve Split(int i)
    {
        var made = CurveLine.Split(curve.Points[i].At, curve.Points[i].Curve, curve.Points[(i + 1) % Count].At, () => Part(i), local);
        return curve with { Points = [.. curve.Points.Take(i), curve.Points[i] with { Curve = Rounded(made.Before) }, new() { At = Round(made.At), Curve = Rounded(made.After) }, .. curve.Points.Skip(i + 1)] };
    }

    /// <summary>点 i の次の線の形を変える（line・bezier・arc）</summary>
    public DrawnCurve Bend(int i, string kind)
    {
        var (a, b) = (curve.Points[i].At, curve.Points[(i + 1) % Count].At);
        double rise = Math.Round(Math.Max(0.05, Math.Abs(b.X - a.X) * 0.2), 4);
        RoomPoint At(double t) => Round(new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t + (b.X < a.X ? -rise : rise)));
        return With(i, curve.Points[i] with { Curve = kind switch { "bezier" => new() { Bezier = [At(0.3), At(0.7)] }, "arc" => new() { Arc = At(0.5) }, _ => null } });
    }

    /// <summary>点を減らせるか（開いた線は 2 点、閉じた線は 3 点まで）</summary>
    public static bool CanRemove(DrawnCurve c, bool dots) => c.Points.Count > (dots ? 0 : c.Closed == true ? 3 : 2);
    public static DrawnCurve Without(DrawnCurve c, int i) => c with { Points = c.Points.Where((_, j) => j != i).Select((p, j) => c.Closed != true && j == c.Points.Count - 2 ? p with { Curve = null } : p).ToList() };
}
