using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>画素の集まりの縁を、滑らかな線にする</summary>
/// <param name="scale">1 画素を、いくつに分けた格子か</param>
/// <param name="round">角を丸める量（画素）</param>
sealed class Tracer(int width, int height, float scale, float round)
{
    /// <summary>これより狭い範囲は、ごみとして捨てる（平方画素）</summary>
    const float Speck = 1.2f;

    /// <summary>範囲の縁。穴も含む。何も残らなければ null</summary>
    public SKPath? Around(Func<int, bool> inside, SKRectI box)
    {
        bool In(int x, int y) => x >= box.Left && x < box.Right && y >= box.Top && y < box.Bottom && x >= 0 && y >= 0 && x < width && y < height && inside(y * width + x);
        // 中を左に見て進む、格子の辺
        var next = new Dictionary<(int, int), List<(int, int)>>();
        void Edge((int, int) a, (int, int) b) { if (next.TryGetValue(a, out var to)) to.Add(b); else next[a] = [b]; }
        for (int y = box.Top; y < box.Bottom; y++)
            for (int x = box.Left; x < box.Right; x++)
            {
                if (!In(x, y)) continue;
                if (!In(x, y - 1)) Edge((x + 1, y), (x, y));
                if (!In(x - 1, y)) Edge((x, y), (x, y + 1));
                if (!In(x, y + 1)) Edge((x, y + 1), (x + 1, y + 1));
                if (!In(x + 1, y)) Edge((x + 1, y + 1), (x + 1, y));
            }
        var loops = new List<(SKPoint[] Points, float Area)>();
        while (next.Count > 0)
        {
            var start = next.Keys.First();
            var loop = new List<SKPoint>();
            for (var at = start; ;)
            {
                loop.Add(new(at.Item1 / scale, at.Item2 / scale));
                var to = next[at];
                var step = to[^1];
                to.RemoveAt(to.Count - 1);
                if (to.Count == 0) next.Remove(at);
                at = step;
                if (at == start) break;
            }
            float area = 0;
            for (int i = 0; i < loop.Count; i++) area += loop[i].X * loop[(i + 1) % loop.Count].Y - loop[(i + 1) % loop.Count].X * loop[i].Y;
            if (MathF.Abs(area) / 2 >= Speck) loops.Add((Smooth([.. loop], true), MathF.Abs(area)));
        }
        if (loops.Count == 0) return null;
        var path = new SKPath { FillType = SKPathFillType.EvenOdd };
        foreach (var (points, _) in loops.OrderByDescending(l => l.Area)) path.AddPoly(points, true);
        return path;
    }

    /// <summary>範囲の中にある、奥行きの段差の線</summary>
    /// <param name="steps">段差のある、となり合う格子の間の辺</param>
    public List<SKPath> Along(List<((int X, int Y) A, (int X, int Y) B)> steps)
    {
        var links = new Dictionary<(int, int), List<(int, int)>>();
        void Link((int, int) a, (int, int) b) { if (links.TryGetValue(a, out var to)) to.Add(b); else links[a] = [b]; }
        foreach (var (a, b) in steps) { Link(a, b); Link(b, a); }
        var lines = new List<SKPath>();
        while (links.Count > 0)
        {
            // 端から始める。端が無ければ、輪
            var at = links.Where(l => l.Value.Count == 1).Select(l => l.Key).DefaultIfEmpty(links.Keys.First()).First();
            var line = new List<SKPoint> { new(at.Item1 / scale, at.Item2 / scale) };
            while (links.TryGetValue(at, out var to))
            {
                var step = to[^1];
                Drop(at, step);
                Drop(step, at);
                line.Add(new(step.Item1 / scale, step.Item2 / scale));
                at = step;
            }
            if (line.Count < 3 * scale) continue;
            var path = new SKPath();
            path.AddPoly(Smooth([.. line], false), false);
            lines.Add(path);
        }
        return lines;

        void Drop((int, int) a, (int, int) b)
        {
            links[a].Remove(b);
            if (links[a].Count == 0) links.Remove(a);
        }
    }

    /// <summary>格子の段を、なだらかにする</summary>
    SKPoint[] Smooth(SKPoint[] points, bool closed)
    {
        int n = points.Length, reach = Math.Max(1, (int)MathF.Round(scale * round * 1.5f));
        SKPoint At(int i) => points[closed ? (i % n + n) % n : Math.Clamp(i, 0, n - 1)];
        // 三角の重みの平均
        SKPoint Mean(int i)
        {
            float x = 0, y = 0, sum = 0;
            for (int k = -reach; k <= reach; k++)
            {
                float weight = reach + 1 - Math.Abs(k);
                var p = At(i + k);
                (x, y, sum) = (x + p.X * weight, y + p.Y * weight, sum + weight);
            }
            return new(x / sum, y / sum);
        }
        return [.. Enumerable.Range(0, n).Where(i => i % 2 == 0 || !closed && i == n - 1).Select(Mean)];
    }
}
