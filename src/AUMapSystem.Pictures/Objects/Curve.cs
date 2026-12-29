using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>点の並びを、線にする。[x, y] は滑らかに通る点、[x, y, 丸み] は角（丸みは半径の画素。0 なら尖る）</summary>
static class Curve
{
    readonly record struct Node(SKPoint At, float? Corner);

    public static SKPath Of(IReadOnlyList<double[]> points, bool closed, Func<SKPoint, SKPoint>? place = null)
    {
        if (points.Count < (closed ? 3 : 2)) throw new DrawException($"点は {(closed ? 3 : 2)} つ以上必要です");
        var nodes = points.Select(p => p is [var x, var y] ? new Node(new((float)x, (float)y), null) : p is [var a, var b, >= 0 and var r] ? new Node(new((float)a, (float)b), (float)r)
            : throw new DrawException("点は [x, y] か、角なら [x, y, 丸み] です")).ToArray();
        using var path = new SKPath();
        int n = nodes.Length, last = closed ? n : n - 1;
        Node N(int i) => nodes[(i % n + n) % n];
        bool Sharp(int i) => N(i).Corner != null || !closed && (i == 0 || i == n - 1);
        bool Straight(int i) => Sharp(i) && Sharp(i + 1);
        // 丸める角は、両どなりがまっすぐな所だけ
        float Cut(int i) => N(i).Corner is > 0 and var r && (closed || i > 0 && i < n - 1) && Straight(i - 1) && Straight(i)
            ? Math.Min(r, Math.Min(SKPoint.Distance(N(i - 1).At, N(i).At), SKPoint.Distance(N(i).At, N(i + 1).At)) / 2) : 0;
        SKPoint Toward(int from, int to, float by) { var (a, b) = (N(from).At, N(to).At); float l = Math.Max(SKPoint.Distance(a, b), 1e-4f); return new(a.X + (b.X - a.X) * by / l, a.Y + (b.Y - a.Y) * by / l); }

        path.MoveTo(Toward(0, 1, Cut(0)));
        for (int i = 0; i < last; i++)
        {
            var (a, b) = (N(i).At, N(i + 1).At);
            if (Straight(i))
            {
                float cut = Cut(i + 1);
                path.LineTo(Toward(i + 1, i, cut));
                if (cut > 0) path.QuadTo(b, Toward(i + 1, i + 2, cut));
                continue;
            }
            float l = SKPoint.Distance(a, b);
            var (from, to) = (Tangent(i, true), Tangent(i + 1, false));
            path.CubicTo(a.X + from.X * l / 3, a.Y + from.Y * l / 3, b.X - to.X * l / 3, b.Y - to.Y * l / 3, b.X, b.Y);
        }
        if (closed) path.Close();
        return place == null ? new SKPath(path) : Mapped(path, place);

        // 前後の点への向きを、近い方を重くして平均した接線（点の間隔が違っても、膨らみすぎない）
        SKPoint Tangent(int i, bool leaving)
        {
            var p = N(i).At;
            if (Sharp(i)) return Along(p, N(leaving ? i + 1 : i - 1).At, leaving);
            float before = Math.Max(SKPoint.Distance(N(i - 1).At, p), 1e-4f), after = Math.Max(SKPoint.Distance(p, N(i + 1).At), 1e-4f);
            var (u, v) = (Along(p, N(i - 1).At, false), Along(p, N(i + 1).At, true));
            return new((u.X * after + v.X * before) / (before + after), (u.Y * after + v.Y * before) / (before + after));
        }
        static SKPoint Along(SKPoint p, SKPoint q, bool forward)
        {
            float l = Math.Max(SKPoint.Distance(p, q), 1e-4f), s = forward ? 1 : -1;
            return new((q.X - p.X) / l * s, (q.Y - p.Y) / l * s);
        }
    }

    /// <summary>細かい点に分けて、面の上の位置から画像の位置へ移す</summary>
    static SKPath Mapped(SKPath path, Func<SKPoint, SKPoint> place)
    {
        var all = new SKPath();
        foreach (var (points, closed) in Lines(path, 48)) all.AddPoly([.. points.Select(place)], closed);
        return all;
    }

    /// <summary>線を、等しい間隔の点に分ける</summary>
    public static IEnumerable<(SKPoint[] Points, bool Closed)> Lines(SKPath path, int? count = null)
    {
        var lines = new List<(SKPoint[], bool)>();
        using var measure = new SKPathMeasure(path, false);
        do
        {
            float length = measure.Length;
            if (length <= 0) continue;
            int n = count ?? Math.Max(2, (int)MathF.Ceiling(length * 2));
            lines.Add((Enumerable.Range(0, n + 1).Select(i => measure.GetPosition(length * i / n)).ToArray(), measure.IsClosed));
        } while (measure.NextContour());
        return lines;
    }

    /// <summary>線を、とぎれとぎれにする。後ろほど短く、間は線の長さの 6 %</summary>
    public static SKPath Pieces(SKPath path, int count)
    {
        if (count == 1) return new SKPath(path);
        var pieces = new SKPath();
        using var measure = new SKPathMeasure(path, false);
        const float Gap = 0.06f;
        float all = count * (count + 1) / 2f, unit = measure.Length * (1 - Gap * (count - 1)) / all, at = 0;
        for (int i = count; i >= 1; i--)
        {
            measure.GetSegment(at, at + unit * i, pieces, true);
            at += unit * i + measure.Length * Gap;
        }
        return pieces;
    }

    /// <summary>端を細くした線の形。taper は、細くする長さの割合（0〜0.5）</summary>
    public static SKPath Stroke(SKPath path, float width, float taper)
    {
        var ink = new SKPath { FillType = SKPathFillType.Winding };
        foreach (var (points, closed) in Lines(path))
        {
            int n = points.Length;
            float R(int i) { float t = i / (n - 1f), near = Math.Min(t, 1 - t); return width / 2 * (closed || taper <= 0 ? 1 : Math.Clamp(0.15f + 0.85f * near / taper, 0, 1)); }
            for (int i = 0; i < n; i++)
            {
                ink.AddCircle(points[i].X, points[i].Y, R(i));
                if (i == 0) continue;
                var (a, b) = (points[i - 1], points[i]);
                float l = SKPoint.Distance(a, b);
                if (l < 1e-5f) continue;
                float dx = -(b.Y - a.Y) / l, dy = (b.X - a.X) / l, ra = R(i - 1), rb = R(i);
                ink.AddPoly([new(a.X - dx * ra, a.Y - dy * ra), new(b.X - dx * rb, b.Y - dy * rb), new(b.X + dx * rb, b.Y + dy * rb), new(a.X + dx * ra, a.Y + dy * ra)], true);
            }
        }
        return ink;
    }
}
