using AUMapSystem.Core;

namespace AUMapSystem.Geometry;

/// <summary>同じ見た目で続いた半透明な壁。描いた線（DrawnCurve）は、この範囲に対する割合で書く</summary>
/// <param name="Windows">窓（領域の境界の番号と、窓の番号）</param>
/// <param name="Min">範囲の左下（建物の座標。壁面と上面の見える所を含む）</param>
/// <param name="Max">範囲の右上</param>
public sealed record GlassRun(IReadOnlyList<(int? Partition, int Index)> Windows, RoomPoint Min, RoomPoint Max)
{
    public double Width => Max.X - Min.X;
    public double Height => Max.Y - Min.Y;
    /// <summary>割合 → 建物の座標</summary>
    public RoomPoint Place(RoomPoint p) => new(Min.X + p.X * Width, Min.Y + p.Y * Height);
    /// <summary>建物の座標 → 割合</summary>
    public RoomPoint Local(RoomPoint p) => new((p.X - Min.X) / Width, (p.Y - Min.Y) / Height);
}

public static class GlassRuns
{
    const double Tolerance = 0.01;

    public static List<GlassRun> Of(MapProject project, Building b)
    {
        if (b.Outline.AsVertices() is not { } vo) return [];
        var (height, thickness) = MapLayout.WallOf(project, b);
        var runs = new List<GlassRun>();
        GlassRun Run(List<(int?, int)> windows, IEnumerable<List<RoomPoint>> lines, Func<RoomPoint, RoomPoint, (bool South, bool North)> faces)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            foreach (var (p, q) in lines.SelectMany(l => l.Zip(l.Skip(1))))
            {
                var (south, north) = faces(p, q);
                (x0, x1) = (Math.Min(x0, Math.Min(p.X, q.X) - thickness), Math.Max(x1, Math.Max(p.X, q.X) + thickness));
                (y0, y1) = (Math.Min(y0, Math.Min(p.Y, q.Y) - (south ? height + thickness : 0)), Math.Max(y1, Math.Max(p.Y, q.Y) + (north ? height + thickness : 0)));
            }
            return new(windows, new(x0, y0), new(x1, Math.Max(y1, y0 + 0.01)));
        }

        // 輪郭の辺: 隣の辺へ続く
        int n = vo.Vertices.Count;
        var edges = new Dictionary<int, (int Index, string Look)>();
        foreach (var (w, k) in (b.Windows ?? new()).Select((w, k) => (w, k)).Where(x => x.w.Full == true))
            if (vo.Vertices.FindIndex(v => Names.Same(v.Id, w.Edge ?? "")) is >= 0 and var i) edges.TryAdd(i, (k, WindowStyle.Look(project, w)));
        bool Joins(int i) => edges.TryGetValue((i + n - 1) % n, out var before) && before.Look == edges[i].Look;
        double sign = Curves.IsCcw(vo.Vertices.Select(v => v.At).ToList()) ? 1 : -1;
        foreach (int first in edges.Keys.Order().Where(i => !Joins(i)).DefaultIfEmpty(edges.Count > 0 ? 0 : -1).Where(i => i >= 0).ToList())
        {
            var run = new List<int> { first };
            for (int i = (first + 1) % n; i != first && edges.ContainsKey(i) && Joins(i); i = (i + 1) % n) run.Add(i);
            // 線の右側（反時計回りの輪郭では外）が下を向けば、手前の壁
            runs.Add(Run(run.Select(i => ((int?)null, edges[i].Index)).ToList(), run.Select(i => Curves.EdgeLine(vo, i, Tolerance) is var l && l.Count > 1 ? l : [vo.Vertices[i].At, vo.Vertices[(i + 1) % n].At]),
                (p, q) => ((p.X - q.X) * sign < -1e-6, (p.X - q.X) * sign > 1e-6)));
        }

        // 領域の境界: 端か途中で触れる
        var parts = new List<(int Partition, int Index, string Look, List<RoomPoint> Line)>();
        foreach (var (p, i) in (b.Interior?.Partitions ?? new()).Select((p, i) => (p, i)))
            if (p.Windows?.FindIndex(w => w.Full == true) is >= 0 and var k && WindowLines.Of(p, Tolerance) is { Count: > 1 } line) parts.Add((i, k, WindowStyle.Look(project, p.Windows[k]), line));
        while (parts.Count > 0)
        {
            var run = new List<(int Partition, int Index, string Look, List<RoomPoint> Line)> { parts[0] };
            parts.RemoveAt(0);
            for (int i = 0; i < run.Count; i++)
            {
                bool Touches(List<RoomPoint> a, List<RoomPoint> c) => new[] { a[0], a[^1] }.Any(e => Polyline.PointAt(c, Polyline.Along(c, e)) is { } at && Polyline.Distance(at, e) <= thickness);
                var near = parts.Where(p => p.Look == run[i].Look && (Touches(p.Line, run[i].Line) || Touches(run[i].Line, p.Line))).ToList();
                run.AddRange(near);
                parts.RemoveAll(near.Contains);
            }
            runs.Add(Run(run.OrderBy(p => p.Partition).Select(p => ((int?)p.Partition, p.Index)).ToList(), run.Select(p => p.Line), (_, _) => (false, true)));
        }
        return runs;
    }

    public static GlassRun? Find(IEnumerable<GlassRun> runs, int? partition, int index) => runs.FirstOrDefault(r => r.Windows.Contains((partition, index)));
}
