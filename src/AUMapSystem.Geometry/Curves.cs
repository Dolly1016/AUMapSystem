using AUMapSystem.Core;

namespace AUMapSystem.Geometry;

/// <summary>
/// 曲線の折れ線化（）。
/// 返す点の列は、辺の始点を含み終点を含まない（つなげると輪になる）
/// </summary>
public static class Curves
{
    /// <summary>3 点を通る円の中心と半径（一直線なら null）</summary>
    public static (double X, double Y, double R)? Circle3(RoomPoint a, RoomPoint b, RoomPoint c)
    {
        double d = 2 * (a.X * (b.Y - c.Y) + b.X * (c.Y - a.Y) + c.X * (a.Y - b.Y));
        if (Math.Abs(d) < 1e-12) return null;
        double a2 = a.X * a.X + a.Y * a.Y, b2 = b.X * b.X + b.Y * b.Y, c2 = c.X * c.X + c.Y * c.Y;
        double ux = (a2 * (b.Y - c.Y) + b2 * (c.Y - a.Y) + c2 * (a.Y - b.Y)) / d;
        double uy = (a2 * (c.X - b.X) + b2 * (a.X - c.X) + c2 * (b.X - a.X)) / d;
        return (ux, uy, Math.Sqrt((a.X - ux) * (a.X - ux) + (a.Y - uy) * (a.Y - uy)));
    }

    /// <summary>a → b → c を通る円弧（誤差 tol 以内）</summary>
    public static List<RoomPoint> Arc(RoomPoint a, RoomPoint b, RoomPoint c, double tol)
    {
        var cr = Circle3(a, b, c);
        if (cr == null) return new() { a };
        var (ux, uy, r) = cr.Value;
        double t0 = Math.Atan2(a.Y - uy, a.X - ux), t1 = Math.Atan2(b.Y - uy, b.X - ux), t2 = Math.Atan2(c.Y - uy, c.X - ux);
        double Ccw(double t) => Mod(t - t0, 2 * Math.PI);
        double sweep = Ccw(t1) <= Ccw(t2) ? Ccw(t2) : -Mod(t0 - t2, 2 * Math.PI);
        double step = tol < r ? 2 * Math.Acos(Math.Max(-1.0, 1 - tol / r)) : Math.PI / 2;
        int n = Math.Max(2, (int)Math.Ceiling(Math.Abs(sweep) / Math.Max(step, 1e-6)));
        return Enumerable.Range(0, n).Select(i => new RoomPoint(ux + r * Math.Cos(t0 + sweep * i / n), uy + r * Math.Sin(t0 + sweep * i / n))).ToList();
    }

    /// <summary>制御点 ctrl（両端を含む）のベジエ曲線（de Casteljau で分割。誤差 tol 以内）</summary>
    public static List<RoomPoint> Bezier(IReadOnlyList<RoomPoint> ctrl, double tol)
    {
        var outp = new List<RoomPoint>();
        bool FlatEnough(List<RoomPoint> c)
        {
            var (p0, p1) = (c[0], c[^1]);
            double l = Math.Sqrt((p1.X - p0.X) * (p1.X - p0.X) + (p1.Y - p0.Y) * (p1.Y - p0.Y));
            foreach (var q in c.Skip(1).SkipLast(1))
            {
                double dist = l > 1e-12 ? Math.Abs((p1.X - p0.X) * (p0.Y - q.Y) - (p0.X - q.X) * (p1.Y - p0.Y)) / l
                                        : Math.Sqrt((q.X - p0.X) * (q.X - p0.X) + (q.Y - p0.Y) * (q.Y - p0.Y));
                if (dist > tol) return false;
            }
            return true;
        }
        (List<RoomPoint>, List<RoomPoint>) Split(List<RoomPoint> c)
        {
            var left = new List<RoomPoint> { c[0] };
            var right = new List<RoomPoint> { c[^1] };
            var cur = c;
            while (cur.Count > 1)
            {
                cur = cur.Zip(cur.Skip(1), (p, q) => new RoomPoint((p.X + q.X) / 2, (p.Y + q.Y) / 2)).ToList();
                left.Add(cur[0]);
                right.Add(cur[^1]);
            }
            right.Reverse();
            return (left, right);
        }
        void Rec(List<RoomPoint> c, int depth)
        {
            if (depth > 16 || FlatEnough(c)) { outp.Add(c[0]); return; }
            var (l, r) = Split(c);
            Rec(l, depth + 1);
            Rec(r, depth + 1);
        }
        Rec(ctrl.ToList(), 0);
        return outp;
    }

    /// <summary>
    /// 円の何割かの曲線: 弦 a → b、円の fraction の円弧。(膨らみの頂点, 反対側の点)。
    /// 膨らむ向きは輪郭の外向きの法線（bulge out）かその逆（in）。ccw は輪郭が反時計回りか
    /// </summary>
    public static (RoomPoint Apex, RoomPoint Opposite) CirclePoints(RoomPoint a, RoomPoint b, CircleCurve c, bool ccw)
    {
        double l = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
        double nx = ccw ? (b.Y - a.Y) / l : -(b.Y - a.Y) / l;
        double ny = ccw ? -(b.X - a.X) / l : (b.X - a.X) / l;
        if (c.Bulge == "in") { nx = -nx; ny = -ny; }
        double th = 2 * Math.PI * c.Fraction;
        double r = l / (2 * Math.Sin(th / 2));
        double mx = (a.X + b.X) / 2, my = (a.Y + b.Y) / 2;
        double sag = r * (1 - Math.Cos(th / 2));
        return (new(mx + nx * sag, my + ny * sag), new(mx + nx * (sag - 2 * r), my + ny * (sag - 2 * r)));
    }

    public static bool IsCcw(IReadOnlyList<RoomPoint> pts)
    {
        double s = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            var (p, q) = (pts[i], pts[(i + 1) % pts.Count]);
            s += p.X * q.Y - q.X * p.Y;
        }
        return s > 0;
    }

    /// <summary>頂点の輪郭を、曲線を折れ線にした輪（閉じない点の列）にする</summary>
    public static List<RoomPoint> Flatten(VertexOutline outline, double tol)
    {
        var vs = outline.Vertices;
        bool ccw = IsCcw(vs.Select(v => v.At).ToList());
        var ring = new List<RoomPoint>();
        for (int i = 0; i < vs.Count; i++)
        {
            var a = vs[i].At;
            var b = vs[(i + 1) % vs.Count].At;
            var c = vs[i].Edge?.Curve;
            if (c?.Bezier is { } ctrl) ring.AddRange(Bezier(new[] { a }.Concat(ctrl).Append(b).ToList(), tol));
            else if (c?.Arc is { } through) ring.AddRange(Arc(a, through, b, tol));
            else if (c?.Circle is { } cc) ring.AddRange(Arc(a, CirclePoints(a, b, cc, ccw).Apex, b, tol));
            else ring.Add(a);
        }
        return ring;
    }

    /// <summary>辺 i（頂点 i から次の頂点まで）を折れ線にした点（両端を含む）</summary>
    public static List<RoomPoint> EdgeLine(VertexOutline outline, int i, double tol)
    {
        var vs = outline.Vertices;
        var a = vs[i].At; var b = vs[(i + 1) % vs.Count].At;
        var c = vs[i].Edge?.Curve;
        List<RoomPoint> pts = c?.Bezier is { } control ? Bezier([a, .. control, b], tol).ToList()
            : c?.Arc is { } through ? Arc(a, through, b, tol).ToList()
            : c?.Circle is { } circle ? Arc(a, CirclePoints(a, b, circle, IsCcw(vs.Select(v => v.At).ToList())).Apex, b, tol).ToList()
            : [a];
        if (pts.Count == 0 || Polyline.Distance(pts[^1], b) > 1e-9) pts.Add(b);
        return pts;
    }

    static double Mod(double x, double m) => ((x % m) + m) % m;
}
