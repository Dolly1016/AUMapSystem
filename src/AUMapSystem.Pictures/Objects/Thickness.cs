using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>板の厚み。輪郭を [横, 縦] へずらす間に通った所が、側面になる</summary>
static class Thickness
{
    public static Face Side(SKPath front, SKPoint depth, SKColor color)
    {
        var points = Curve.Lines(front).First().Points;
        int n = points.Length - 1;
        var swept = new SKPath { FillType = SKPathFillType.Winding };
        swept.AddPoly(points, true);
        swept.AddPoly([.. points.Select(p => p + depth)], true);
        var strips = new List<(SKPoint[] Quad, bool Low)>();
        for (int i = 0; i < n; i++)
        {
            var (a, b) = (points[i], points[i + 1]);
            SKPoint[] quad = [a, b, b + depth, a + depth];
            if (Area(quad) < 0) Array.Reverse(quad);
            swept.AddPoly(quad, true);
            // 下を向いた所は、横を向いた所より暗い
            strips.Add((quad, MathF.Abs(b.X - a.X) > MathF.Abs(b.Y - a.Y) * 1.3f));
        }
        var shape = swept.Simplify() ?? swept;
        return new("side", shape, color, []) { Finish = Surface.Plain, Relief = Tone, Edges = Ridges() };

        void Tone(Brush brush, Face face)
        {
            using var low = new SKPath { FillType = SKPathFillType.Winding };
            foreach (var strip in strips.Where(s => s.Low)) low.AddPoly([.. strip.Quad.Select(face.Moved)], true);
            brush.Fill(low, Tones.Turned(color));
        }

        // 角から伸びる稜線
        List<SKPath> Ridges()
        {
            var ridges = new List<SKPath>();
            const int Reach = 8;
            float last = -100;
            for (int i = 0; i < n; i++)
            {
                float Bend(int k) { var (a, p, b) = (points[((k - Reach) % n + n) % n], points[(k % n + n) % n], points[(k + Reach) % n]); var (u, v) = (p - a, b - p); return MathF.Abs(MathF.Atan2(u.X * v.Y - u.Y * v.X, u.X * v.X + u.Y * v.Y)); }
                float here = Bend(i);
                if (here < 0.6f || i - last < Reach * 2 || Enumerable.Range(i - Reach, 2 * Reach + 1).Any(k => Bend(k) > here)) continue;
                last = i;
                var line = new SKPath();
                line.MoveTo(points[i]);
                line.LineTo(points[i] + depth);
                ridges.Add(line);
            }
            return ridges;
        }
    }

    static float Area(SKPoint[] p) => Enumerable.Range(0, p.Length).Sum(i => p[i].X * p[(i + 1) % p.Length].Y - p[(i + 1) % p.Length].X * p[i].Y);
}
