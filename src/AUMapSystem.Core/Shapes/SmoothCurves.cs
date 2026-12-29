namespace AUMapSystem.Core;

/// <summary>
/// 曲線（CurvePoint の並び）を折れ線にする。曲線は点を滑らかに通る:
///   点 p1 → p2 の間は 3 次ベジエ。制御点は p1 + d1 × |p2 − p1| / 3 と p2 − d2 × |p2 − p1| / 3。
///   d1 は p1 の前の点から次の点への向き（長さ 1）。角（corner）の点では 0（その点で折れる）。
///   向きの長さを隣の辺の長さで決めるので、点の間隔が不揃いでも輪にならない。
/// 折れ線は、ベジエの制御点が弦から tolerance より離れている間、半分に分けて作る（曲がりの強い所ほど点が多い）
/// </summary>
public static class SmoothCurves
{
    /// <summary>折れ線の点（closed なら最後の点は最初の点に戻らない）</summary>
    public static List<WorldPoint> Flatten(IReadOnlyList<CurvePoint> pts, bool closed, double tolerance)
    {
        var outp = new List<WorldPoint>();
        int n = pts.Count;
        if (n == 0) return outp;
        if (n == 1) { outp.Add(pts[0].At); return outp; }
        tolerance = Math.Max(tolerance, 1e-5);
        int segs = closed ? n : n - 1;
        for (int i = 0; i < segs; i++)
        {
            var (p1, c1, c2, p2) = Segment(pts, closed, i);
            outp.Add(p1);
            Subdivide(p1, c1, c2, p2, tolerance, 0, outp);
        }
        if (!closed) outp.Add(pts[n - 1].At);
        return outp;
    }

    /// <summary>点 i から次の点への辺のベジエ（始点、制御点 2 つ、終点）</summary>
    public static (WorldPoint P1, WorldPoint C1, WorldPoint C2, WorldPoint P2) Segment(IReadOnlyList<CurvePoint> pts, bool closed, int i)
    {
        int n = pts.Count;
        CurvePoint At(int k) => closed ? pts[((k % n) + n) % n] : pts[Math.Clamp(k, 0, n - 1)];
        var a = At(i); var b = At(i + 1);
        double len = Dist(a.At, b.At);
        var d1 = a.Corner == true ? default : Dir(At(i - 1).At, b.At);
        var d2 = b.Corner == true ? default : Dir(a.At, At(i + 2).At);
        return (a.At, new(a.At.X + d1.X * len / 3, a.At.Y + d1.Y * len / 3), new(b.At.X - d2.X * len / 3, b.At.Y - d2.Y * len / 3), b.At);
    }

    static WorldPoint Dir(WorldPoint from, WorldPoint to)
    {
        double dx = to.X - from.X, dy = to.Y - from.Y, l = Math.Sqrt(dx * dx + dy * dy);
        return l < 1e-12 ? default : new(dx / l, dy / l);
    }

    static double Dist(WorldPoint a, WorldPoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>点 p の、a → b の線からの距離</summary>
    static double FromLine(WorldPoint p, WorldPoint a, WorldPoint b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, l = Math.Sqrt(dx * dx + dy * dy);
        return l < 1e-12 ? Dist(p, a) : Math.Abs(dx * (p.Y - a.Y) - dy * (p.X - a.X)) / l;
    }

    /// <summary>p0 を除き、p3 も除いた点を足す（p3 は次の辺の始点か、最後に足す）</summary>
    static void Subdivide(WorldPoint p0, WorldPoint p1, WorldPoint p2, WorldPoint p3, double tol, int depth, List<WorldPoint> outp)
    {
        if (depth >= 16 || Math.Max(FromLine(p1, p0, p3), FromLine(p2, p0, p3)) <= tol) return;
        WorldPoint M(WorldPoint a, WorldPoint b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        var a1 = M(p0, p1); var b1 = M(p1, p2); var c1 = M(p2, p3);
        var a2 = M(a1, b1); var b2 = M(b1, c1);
        var m = M(a2, b2);
        Subdivide(p0, a1, a2, m, tol, depth + 1, outp);
        outp.Add(m);
        Subdivide(m, b2, c1, p3, tol, depth + 1, outp);
    }

    /// <summary>点の並び（多角形の頂点）から、角の無い曲線の点にする</summary>
    public static List<CurvePoint> FromPoints(IEnumerable<WorldPoint> pts) => pts.Select(p => new CurvePoint { At = p }).ToList();
}
