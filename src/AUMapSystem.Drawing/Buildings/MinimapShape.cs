using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>ミニマップに描く部屋の形: 塗る形（Fill）、壁の線、名前を出す中心</summary>
sealed record MinimapShape(G Fill, List<List<Coordinate>> Lines, Coordinate Center)
{
    /// <summary>F は床、body は上面の中ほどまでの形、openings はドアと通行口、thin は領域の境界の壁</summary>
    public static MinimapShape Of(G F, G body, G openings, IEnumerable<ThinWall> thin, double height, double thickness, double tolerance)
    {
        var (fill, lines, center) = Outer(F, body, openings);
        lines.AddRange(thin.Where(w => w.Minimap).Select(w => Inner(w, height, thickness, fill)));
        return new(fill, lines.Select(l => Shapes.SimplifyPolyline(l, tolerance)).ToList(), center);
    }

    static (G Fill, List<List<Coordinate>> Lines, Coordinate Center) Outer(G F, G body, G O)
    {
        var lines = new List<List<Coordinate>>();
        foreach (var p in Shapes.Polys(body))
            foreach (var ringC in new[] { p.Shell.Coordinates }.Concat(p.Holes.Select(h => h.Coordinates)))
            {
                G g = Shapes.F.CreateLineString(ringC);
                if (!O.IsEmpty) g = g.Difference(O);
                foreach (var part in LinesOf(g))
                    if (part.Length > 1e-3) lines.Add(part.Coordinates.ToList());
            }
        bool merged = true;
        while (merged)
        {
            merged = false;
            for (int i = 0; i < lines.Count; i++)
                for (int j = 0; j < lines.Count; j++)
                    if (i != j && lines[i].Count > 0 && lines[j].Count > 0 && lines[i][^1].Distance(lines[j][0]) < 1e-6)
                    {
                        lines[i] = lines[i].Concat(lines[j].Skip(1)).ToList();
                        lines[j] = new();
                        merged = true;
                    }
            lines = lines.Where(l => l.Count > 0).ToList();
        }
        var c = F.Centroid.Within(F) ? F.Centroid.Coordinate : F.InteriorPoint.Coordinate;
        return (body, lines, c);
    }

    static IEnumerable<LineString> LinesOf(G g)
    {
        if (g is LineString l) { if (!l.IsEmpty) yield return l; }
        else if (g is GeometryCollection gc) foreach (var x in gc.Geometries) foreach (var y in LinesOf(x)) yield return y;
    }

    static List<Coordinate> Inner(ThinWall w, double H, double T, G body)
    {
        var pts = w.Foot.Select(c => new Coordinate(c.X, c.Y + H)).ToList();
        var edge = body.Boundary;
        for (int k = 0; k < 2; k++)
        {
            var kind = w.Ends[k];
            if (kind == WallEnd.Free) continue;
            int ie = k == 0 ? 0 : pts.Count - 1, ip = k == 0 ? 1 : pts.Count - 2;
            var e = pts[ie]; var q = pts[ip];
            double l = e.Distance(q);
            double dx = (e.X - q.X) / l, dy = (e.Y - q.Y) / l;
            G target; double back;
            if (kind == WallEnd.Outer) { target = edge; back = 0; }
            else { target = Shapes.F.CreateLineString(w.AttachLines[k]!.Select(c => new Coordinate(c.X, c.Y + H)).ToArray()); back = 0.5; }
            double reach = H + 2 * T + 1;
            var ray = Shapes.F.CreateLineString(new[] { new Coordinate(e.X - dx * back, e.Y - dy * back), new Coordinate(e.X + dx * reach, e.Y + dy * reach) });
            var hit = ray.Intersection(target);
            double Along(Coordinate c) => (c.X - e.X) * dx + (c.Y - e.Y) * dy;
            var cand = hit.Coordinates.Where(c => Along(c) >= -back - 1e-9 && (kind != WallEnd.Outer || Along(c) >= -1e-9)).ToList();
            if (cand.Count > 0) pts[ie] = cand.MinBy(c => Math.Abs(Along(c)))!;
        }
        return pts;
    }
}
