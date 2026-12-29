using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>
/// 床の、壁に沿う帯（スクリプトの input.band）。下側の壁は、壁の上面に隠れて縁が見えないので、帯を付けない。
/// 下側の壁の端から下へ続く壁では、帯の上端をその角にそろえ、lower だけ下げる。帯の幅より短い所には付けない
/// </summary>
/// <param name="Shape">帯の形</param>
/// <param name="Sides">角ごとに分けた、帯の真ん中の線。角の四角（帯の幅の分）は除く</param>
/// <param name="Corners">角の四角の真ん中</param>
sealed record FloorBand(G Shape, List<ScriptLine> Sides, List<Coordinate> Corners)
{
    /// <summary>これより下を向く壁を、下側の壁とする（外向きの法線の y）</summary>
    const double South = -0.8;
    const double CornerAngle = Math.PI / 7;

    /// <summary>続く壁（床が左に来る向き）</summary>
    sealed record Chain(List<Coordinate> Points, bool Closed);

    /// <param name="open">壁の無い縁</param>
    public static FloorBand Of(G region, G open, double width, double lower)
    {
        var shapes = new List<G>();
        var sides = new List<ScriptLine>();
        var corners = new List<Coordinate>();
        if (width > 0)
            foreach (var chain in Shapes.Polys(region).SelectMany(p => p.Holes.Prepend(p.Shell).Select((r, i) => Ring(r, i == 0))).SelectMany(r => Chains(r, open, lower)))
            {
                if (Shapes.F.CreateLineString([.. chain.Points]).Length < width) continue;   // 通行口の脇などに残る、短い切れ端
                var (p, inner, middle) = (chain.Points, Offset(chain, width), Offset(chain, width / 2));
                for (int i = 0; i + 1 < p.Count; i++)
                    shapes.Add(Shapes.F.CreatePolygon([p[i], p[i + 1], inner[i + 1], inner[i], p[i]]).Buffer(0));
                bool Corner(int i) => (chain.Closed || i > 0 && i + 1 < p.Count) && Math.Abs(Turn(p[i == 0 ? ^2 : i - 1], p[i], p[i + 1 < p.Count ? i + 1 : 1])) > CornerAngle;
                int first = chain.Closed ? Enumerable.Range(0, p.Count - 1).FirstOrDefault(Corner) : 0, n = p.Count - 1;
                var side = new List<int> { first };
                for (int k = 1; k <= n; k++)
                {
                    int i = chain.Closed ? (first + k) % n : k;
                    side.Add(i);
                    if (k < n && !Corner(i)) continue;
                    double from = Corner(side[0]) ? width / 2 : 0, to = Corner(i) ? width / 2 : 0;
                    var line = new ScriptLine(side.Select(j => (middle[j].X, middle[j].Y)));
                    if (line.length > from + to + 1e-3) sides.Add(line.part(from, line.length - to));
                    if (Corner(i)) corners.Add(middle[i]);
                    side = [i];
                }
            }
        return new(shapes.Count == 0 ? Shapes.Empty : Shapes.SolidIntersection(Shapes.Union(shapes), region), sides, corners);
    }

    /// <summary>床が左に来る向きの輪（始めと終わりは同じ点）</summary>
    static List<Coordinate> Ring(LineString ring, bool shell)
    {
        var c = ring.Coordinates.ToList();
        if (NetTopologySuite.Algorithm.Orientation.IsCCW(ring.Coordinates) != shell) c.Reverse();
        return c;
    }

    static List<Chain> Chains(List<Coordinate> ring, G open, double lower)
    {
        int n = ring.Count - 1;
        bool Down(int i) => ring[(i + n) % n] is var a && ring[(i + n) % n + 1] is var b && -(b.X - a.X) / Math.Max(1e-9, a.Distance(b)) < South;
        var chains = new List<Chain>();
        List<Coordinate>? now = null;
        for (int i = 0; i < n; i++)
        {
            var (a, b) = (ring[i], ring[i + 1]);
            if (a.Distance(b) < 1e-9) continue;
            if (Down(i)) { now = null; continue; }
            var rest = Shapes.F.CreateLineString([a, b]).Difference(open);
            foreach (var l in Enumerable.Range(0, rest.NumGeometries).Select(k => rest.GetGeometryN(k)).OfType<LineString>().Where(l => l.Length > 1e-6).OrderBy(l => a.Distance(l.StartPoint.Coordinate)))
            {
                var (s, e) = (l.StartPoint.Coordinate, l.EndPoint.Coordinate);
                if (a.Distance(s) > a.Distance(e)) (s, e) = (e, s);
                // 下側の壁の端から下へ続く所: 帯の上端を下げる
                bool Below(int other, bool begins) => Math.Abs(lower) > 1e-9 && Down(other) && (begins ? Turn(ring[(other + n) % n], a, b) : Turn(a, b, ring[(other + n) % n + 1])) < -CornerAngle;
                Coordinate Moved(Coordinate c, Coordinate to) => c.Distance(to) is var d && lower >= d - 0.01 ? to : new(c.X + (to.X - c.X) * lower / d, c.Y + (to.Y - c.Y) * lower / d);
                var (from, until) = (s, e);
                if (s.Distance(a) < 1e-6 && Below(i - 1, true)) from = Moved(s, e);
                if (e.Distance(b) < 1e-6 && Below(i + 1, false)) until = Moved(e, s);
                if (now == null || now[^1].Distance(s) > 1e-6) chains.Add(new(now = [from], false));
                if (from.Distance(until) > 1e-6 && (until.X - from.X) * (e.X - s.X) + (until.Y - from.Y) * (e.Y - s.Y) > 0) now.Add(until);
            }
        }
        // 輪の始めをまたぐ所をつなぐ
        if (chains.Count > 0 && chains[0].Points[0].Distance(chains[^1].Points[^1]) < 1e-6)
        {
            if (chains.Count == 1) chains[0] = chains[0] with { Closed = true };
            else { chains[0] = new([.. chains[^1].Points, .. chains[0].Points.Skip(1)], false); chains.RemoveAt(chains.Count - 1); }
        }
        return chains.Where(c => c.Points.Count > 1).ToList();
    }

    static double Turn(Coordinate a, Coordinate b, Coordinate c) => Math.IEEERemainder(Math.Atan2(c.Y - b.Y, c.X - b.X) - Math.Atan2(b.Y - a.Y, b.X - a.X), 2 * Math.PI);

    /// <summary>床の側へ d だけ寄せた線。角は、2 辺を延ばして交わる所</summary>
    static List<Coordinate> Offset(Chain chain, double d)
    {
        var p = chain.Points;
        static (double X, double Y) Left(Coordinate a, Coordinate b) => (-(b.Y - a.Y) / a.Distance(b), (b.X - a.X) / a.Distance(b));
        return p.Select((c, i) =>
        {
            int n = p.Count - 1;
            (double X, double Y)? before = i > 0 ? Left(p[i - 1], c) : chain.Closed ? Left(p[n - 1], c) : null, after = i < n ? Left(c, p[i + 1]) : chain.Closed ? Left(c, p[1]) : null;
            var (u, v) = (before ?? after!.Value, after ?? before!.Value);
            double k = d / Math.Max(0.3, 1 + u.X * v.X + u.Y * v.Y);
            return new Coordinate(c.X + (u.X + v.X) * k, c.Y + (u.Y + v.Y) * k);
        }).ToList();
    }
}
