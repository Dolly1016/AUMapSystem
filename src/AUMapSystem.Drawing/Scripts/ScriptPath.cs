using SkiaSharp;

namespace AUMapSystem.Drawing;

/// <summary>スクリプトで使う形（線・塗りの輪郭）。座標はマップの単位で、上が +y。どの操作も、元の形は変えずに新しい形を返す（move・line・quad・close・add は、この形に足す）</summary>
public sealed class ScriptPath
{
    internal SKPath P { get; }
    internal ScriptPath(SKPath? p = null) { P = p ?? new SKPath(); }

    internal static ScriptPath Of(NetTopologySuite.Geometries.Geometry g)
    {
        var p = new SKPath { FillType = SKPathFillType.EvenOdd };
        foreach (var q in Geometry.Shapes.Polys(g))
            foreach (var ring in q.Holes.Prepend(q.Shell)) p.AddPoly(ring.Coordinates.SkipLast(1).Select(c => new SKPoint((float)c.X, (float)c.Y)).ToArray(), true);
        return new(p);
    }

    /// <summary>ここから新しい線を始める</summary>
    public ScriptPath move(double x, double y) { P.MoveTo((float)x, (float)y); return this; }
    /// <summary>(x, y) まで直線を引く</summary>
    public ScriptPath line(double x, double y) { P.LineTo((float)x, (float)y); return this; }
    /// <summary>制御点 (cx, cy) で、(x, y) まで曲線を引く</summary>
    public ScriptPath quad(double cx, double cy, double x, double y) { P.QuadTo((float)cx, (float)cy, (float)x, (float)y); return this; }
    /// <summary>始点へつないで閉じる</summary>
    public ScriptPath close() { P.Close(); return this; }
    /// <summary>続きとしてつなぐ（始点へ線が引かれる）</summary>
    public ScriptPath add(ScriptPath o) { P.AddPath(o.P, P.IsEmpty ? SKPathAddMode.Append : SKPathAddMode.Extend); return this; }

    /// <summary>線の長さ</summary>
    public double length { get { using var m = new SKPathMeasure(P); double s = 0; do s += m.Length; while (m.NextContour()); return s; } }

    ScriptPath Op(ScriptPath o, SKPathOp op) => new(P.Op(o.P, op) ?? new SKPath());
    /// <summary>2 つを合わせた形</summary>
    public ScriptPath union(ScriptPath o) => Op(o, SKPathOp.Union);
    /// <summary>2 つの重なる所</summary>
    public ScriptPath intersect(ScriptPath o) => Op(o, SKPathOp.Intersect);
    /// <summary>o を除いた形</summary>
    public ScriptPath subtract(ScriptPath o) => Op(o, SKPathOp.Difference);
    /// <summary>(dx, dy) だけずらした形</summary>
    public ScriptPath offset(double dx, double dy) { var q = new SKPath(P); q.Transform(SKMatrix.CreateTranslation((float)dx, (float)dy)); return new(q); }

    /// <summary>線に太さを付けた形。cap（端）: round・butt・square、join（角）: round・miter・bevel</summary>
    public ScriptPath stroke(double width, string cap = "round", string join = "round")
    {
        using var paint = new SKPaint
        {
            Style = SKPaintStyle.Stroke, StrokeWidth = (float)width, StrokeMiter = 8,
            StrokeCap = cap switch { "butt" => SKStrokeCap.Butt, "square" => SKStrokeCap.Square, _ => SKStrokeCap.Round },
            StrokeJoin = join switch { "miter" => SKStrokeJoin.Miter, "bevel" => SKStrokeJoin.Bevel, _ => SKStrokeJoin.Round },
        };
        var q = new SKPath();
        paint.GetFillPath(P, q, SKMatrix.CreateScale(400, 400));   // 細かい単位でも、曲線を粗くしない
        return new(q.Simplify() ?? q);
    }

    /// <summary>破線。それぞれの線の両端がちょうど破線で始まり、終わるように、on・off の長さを少しだけ合わせる</summary>
    public ScriptPath dashes(double on, double off)
    {
        var q = new SKPath();
        using var m = new SKPathMeasure(P);
        do
        {
            if (m.Length <= 0) continue;
            int n = ScriptFit.Of(m.Length + off, on + off).count;
            double k = m.Length / (n * on + (n - 1) * off);
            for (int i = 0; i < n; i++) m.GetSegment((float)(i * (on + off) * k), (float)((i * (on + off) + on) * k), q, true);
        } while (m.NextContour());
        return new(q);
    }
}

/// <summary>
/// 地面の上の線（柵の足元）。s は始めからの長さ。lift は地面からの高さ（絵では上へ上がる）
/// </summary>
public sealed class ScriptLine
{
    readonly (double X, double Y)[] p;
    readonly double[] at;
    readonly double[] corners;

    internal ScriptLine(IEnumerable<(double X, double Y)> points)
    {
        p = points.ToArray();
        at = new double[p.Length];
        for (int i = 1; i < p.Length; i++) at[i] = at[i - 1] + Dist(p[i - 1], p[i]);
        corners = Enumerable.Range(1, Math.Max(0, p.Length - 2)).Where(i => Math.Abs(Turn(i)) > Math.PI / 7).Select(i => at[i]).ToArray();
    }

    static double Dist((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    double Turn(int i) => Math.IEEERemainder(Math.Atan2(p[i + 1].Y - p[i].Y, p[i + 1].X - p[i].X) - Math.Atan2(p[i].Y - p[i - 1].Y, p[i].X - p[i - 1].X), 2 * Math.PI);

    /// <summary>線の長さ</summary>
    public double length => at[^1];
    internal IReadOnlyList<double> Corners => corners;

    internal (double X, double Y, double Dx, double Dy) At(double s)
    {
        s = Math.Clamp(s, 0, length);
        int i = Math.Clamp(Array.FindIndex(at, 1, a => a >= s - 1e-9), 1, p.Length - 1);
        double len = Math.Max(1e-9, at[i] - at[i - 1]), t = (s - at[i - 1]) / len;
        return (p[i - 1].X + (p[i].X - p[i - 1].X) * t, p[i - 1].Y + (p[i].Y - p[i - 1].Y) * t, (p[i].X - p[i - 1].X) / len, (p[i].Y - p[i - 1].Y) / len);
    }

    /// <summary>始めから長さ s の所の点</summary>
    public ScriptPoint point(double s)
    {
        var (x, y, dx, dy) = At(s);
        var next = At(Math.Min(s + 1e-4, length));
        bool start = s < 1e-6, end = s > length - 1e-6;
        // 線がここから手前（下）へほぼ真っすぐ下りるなら、支柱は手すりの後ろに隠れる
        return new(s, x, y, dx, dy) { end = start || end, start = start, hidden = !start && dy > 0.97 || !end && next.Dy < -0.97, front = start && dy > 0.8 || end && dy < -0.8 };
    }

    internal List<(double X, double Y)> Points(double from, double to, double radius)
    {
        var a = At(from); var b = At(to);
        var q = new List<(double X, double Y, bool Corner)> { (a.X, a.Y, false) };
        for (int i = 1; i + 1 < p.Length; i++) if (at[i] > from + 1e-6 && at[i] < to - 1e-6) q.Add((p[i].X, p[i].Y, corners.Contains(at[i])));
        q.Add((b.X, b.Y, false));
        var o = new List<(double, double)>();
        for (int i = 0; i < q.Count; i++)
        {
            if (radius <= 0 || !q[i].Corner) { o.Add((q[i].X, q[i].Y)); continue; }
            (double X, double Y) c = (q[i].X, q[i].Y), h = (q[i - 1].X, q[i - 1].Y), j = (q[i + 1].X, q[i + 1].Y);
            double r0 = Math.Min(radius, Dist(h, c) / 2), r1 = Math.Min(radius, Dist(c, j) / 2);
            var u = (X: c.X + (h.X - c.X) * r0 / Dist(h, c), Y: c.Y + (h.Y - c.Y) * r0 / Dist(h, c));
            var v = (X: c.X + (j.X - c.X) * r1 / Dist(c, j), Y: c.Y + (j.Y - c.Y) * r1 / Dist(c, j));
            for (int k = 0; k <= 8; k++) { double t = k / 8.0, w = 1 - t; o.Add((w * w * u.X + 2 * w * t * c.X + t * t * v.X, w * w * u.Y + 2 * w * t * c.Y + t * t * v.Y)); }
        }
        return o;
    }

    /// <summary>高さ lift の所を from から to まで通る線。radius は、角を丸める大きさ</summary>
    public ScriptPath path(double lift = 0, double? from = null, double? to = null, double radius = 0)
    {
        var q = new SKPath();
        foreach (var (x, y) in Points(from ?? 0, to ?? length, radius)) if (q.IsEmpty) q.MoveTo((float)x, (float)(y + lift)); else q.LineTo((float)x, (float)(y + lift));
        return new(q);
    }

    /// <summary>線の点と、始めからの長さ</summary>
    internal IEnumerable<(double X, double Y, double S)> Vertices() => p.Select((q, i) => (q.X, q.Y, at[i]));

    /// <summary>from から to までの部分</summary>
    public ScriptLine part(double from, double to) => new(Points(from, to, 0));

    /// <summary>from から to まで、高さ low から high までの、立てた板の形</summary>
    public ScriptPath panel(double from, double to, double low, double high)
    {
        var pts = Points(from, to, 0);
        var q = new SKPath();
        foreach (var (x, y) in pts) if (q.IsEmpty) q.MoveTo((float)x, (float)(y + low)); else q.LineTo((float)x, (float)(y + low));
        foreach (var (x, y) in Enumerable.Reverse(pts)) q.LineTo((float)x, (float)(y + high));
        q.Close();
        return new(q);
    }

    /// <summary>支柱を立てる所: 両端と角には必ず置き、その間は、spacing に一番近い間隔で等しく分ける。向きが縦の所の途中（手すりに隠れる所）は除く</summary>
    public ScriptPoint[] spots(double spacing)
    {
        double[] marks = [0, .. corners, length];
        var o = new List<ScriptPoint>();
        for (int i = 0; i + 1 < marks.Length; i++)
        {
            double len = marks[i + 1] - marks[i];
            int n = ScriptFit.Of(len, spacing).count;
            for (int k = 0; k <= n; k++)
            {
                if (k == 0 && i > 0) continue;
                var q = point(marks[i] + len * k / n) with { corner = k == n && i + 2 < marks.Length };
                if (q.end || q.corner || Math.Abs(q.dx) > 0.25) o.Add(q);
            }
        }
        return [.. o];
    }
}

/// <summary>線の上の点。dx・dy は線の向き（長さ 1）</summary>
/// <param name="s">線の始めからの長さ</param>
/// <param name="x">位置の x</param>
/// <param name="y">位置の y</param>
/// <param name="dx">線の向きの x</param>
/// <param name="dy">線の向きの y</param>
public sealed record ScriptPoint(double s, double x, double y, double dx, double dy)
{
    /// <summary>線の端（start は始めの端）</summary>
    public bool end { get; init; }
    /// <summary>線の始めの端か</summary>
    public bool start { get; init; }
    /// <summary>線の角か</summary>
    public bool corner { get; init; }
    /// <summary>手前へ下りる手すりの後ろに隠れる所</summary>
    public bool hidden { get; init; }
    /// <summary>奥から手前へ来た線の、手前の端</summary>
    public bool front { get; init; }
}
