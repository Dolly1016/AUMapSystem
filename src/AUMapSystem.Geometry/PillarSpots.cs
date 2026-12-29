using AUMapSystem.Core;

namespace AUMapSystem.Geometry;

/// <summary>壁に付く柱 1 本の位置（建物の座標系）</summary>
/// <param name="Edge">辺の番号</param>
/// <param name="At">辺の始点からの、辺に沿った距離</param>
/// <param name="Point">輪郭の線の上の点</param>
/// <param name="Outward">壁の外への向き（長さ 1）</param>
public sealed record PillarSpot(int Edge, double At, RoomPoint Point, RoomPoint Outward);

public static class PillarSpots
{
    static int Index(VertexOutline outline, string id) => outline.Vertices.FindIndex(v => Names.Same(v.Id, id));

    static VertexOutline Outline(Building b) => b.Outline.NeedVertices();
    static double Tolerance(MapProject project) => 0.25 / (project.Map.Style?.Ppu ?? 100);

    /// <summary>
    /// 辺の上で、柱を置ける範囲（辺の始点からの距離）。まっすぐに縦へ伸びる壁は、奥の壁の高さの分だけ、輪郭の線より奥まで見えているので、そこまで置ける。
    /// 壁の外側の柱は、まっすぐな辺なら、出っ張った角の先へ、隣の壁の厚さの分だけ置ける（角の柱が、壁の端を覆えるように）
    /// </summary>
    public static (double Min, double Max) Range(MapProject project, Building b, int i, bool outside = false)
    {
        var outline = Outline(b);
        var line = Curves.EdgeLine(outline, i, Tolerance(project));
        double length = Polyline.Length(line);
        if (line.Count != 2) return (0, length);
        double before = 0, after = 0;
        if (outside)
        {
            int n = outline.Vertices.Count;
            double side = Curves.IsCcw(outline.Vertices.Select(v => v.At).ToList()) ? 1 : -1;
            // 頂点 k で、輪郭が外へ出っ張っているか
            bool Convex(int k)
            {
                var (p, q, r) = (Curves.EdgeLine(outline, (k + n - 1) % n, Tolerance(project))[^2], outline.Vertices[k].At, Curves.EdgeLine(outline, k, Tolerance(project))[1]);
                return ((q.X - p.X) * (r.Y - q.Y) - (q.Y - p.Y) * (r.X - q.X)) * side > 1e-6;
            }
            double Thick(int k) => MapLayout.WallOf(project, b, outline.Vertices[k].Edge).Thickness;
            if (Convex(i)) before = Thick((i + n - 1) % n);
            if (Convex((i + 1) % n)) after = Thick((i + 1) % n);
        }
        if (Math.Abs(line[1].X - line[0].X) > 1e-6) return (-before, length + after);
        double height = outline.Vertices[i].Edge?.WallHeight ?? MapLayout.WallOf(project, b).Height;
        return line[1].Y > line[0].Y ? (-before, length + height + after) : (-height - before, length + after);
    }

    static PillarSpot Spot(VertexOutline outline, List<RoomPoint> line, int i, double at)
    {
        double length = Polyline.Length(line), on = Math.Clamp(at, 0, length);
        var p = Polyline.PointAt(line, on)!.Value;
        var (a, c) = (Polyline.PointAt(line, Math.Max(0, on - 1e-3))!.Value, Polyline.PointAt(line, Math.Min(length, on + 1e-3))!.Value);
        double dx = c.X - a.X, dy = c.Y - a.Y, l = Math.Max(1e-12, Math.Sqrt(dx * dx + dy * dy)), side = Curves.IsCcw(outline.Vertices.Select(v => v.At).ToList()) ? 1 : -1;
        return new(i, at, new(p.X + dx / l * (at - on), p.Y + dy / l * (at - on)), new(dy / l * side, -dx / l * side));
    }

    /// <summary>壁に付く柱の位置。自動で並べる柱（along）も、立つ辺と位置で返す。置ける範囲の外の物は除く</summary>
    public static List<PillarSpot> Of(MapProject project, Building b, Pillar p)
    {
        var outline = Outline(b);
        int n = outline.Vertices.Count;
        List<RoomPoint> Line(int i) => Curves.EdgeLine(outline, i, Tolerance(project));
        if (p.Edge != null)
        {
            if (Index(outline, p.Edge) is not (>= 0 and var i)) return [];
            var line = Line(i);
            var (min, max) = Range(project, b, i, p.Outside);
            return (p.Positions ?? []).Where(at => at >= min - 1e-6 && at <= max + 1e-6).Select(at => Spot(outline, line, i, at)).ToList();
        }
        if (p.Along is not { } along || Index(outline, along.From) is not (>= 0 and var from) || Index(outline, along.To) is not (>= 0 and var to)) return [];
        int edges = ((to - from) % n + n) % n is var d and > 0 ? d : n;
        var lines = Enumerable.Range(0, edges).Select(k => (Edge: (from + k) % n, Line: Line((from + k) % n))).Select(x => (x.Edge, x.Line, Length: Polyline.Length(x.Line))).ToList();
        double total = lines.Sum(x => x.Length), span = p.Span ?? 1;
        int count = Math.Max(0, p.Count ?? 1);
        return Enumerable.Range(0, count).Select(i => total * (count == 1 ? 0.5 : (1 - span) / 2 + span * i / (count - 1))).Select(at =>
        {
            int k = 0;
            while (k + 1 < lines.Count && at > lines[k].Length + 1e-9) at -= lines[k++].Length;
            return Spot(outline, lines[k].Line, lines[k].Edge, at);
        }).ToList();
    }

    /// <summary>向かいの壁の、同じ x（左右の壁なら同じ y）の位置。向かいに壁が無ければ null</summary>
    public static PillarSpot? Opposite(MapProject project, Building b, PillarSpot spot, bool outside = false)
    {
        var outline = Outline(b);
        bool horizontal = Math.Abs(spot.Outward.Y) >= Math.Abs(spot.Outward.X);
        double inward = -Math.Sign(horizontal ? spot.Outward.Y : spot.Outward.X);
        PillarSpot? best = null;
        double near = double.MaxValue;
        for (int i = 0; i < outline.Vertices.Count; i++)
        {
            var pts = Curves.EdgeLine(outline, i, Tolerance(project));
            if (pts.Count == 2 && Range(project, b, i, outside) is var (min, max) && (min < 0 || max > Polyline.Length(pts) + 1e-9)) pts = [Spot(outline, pts, i, min).Point, Spot(outline, pts, i, max).Point];
            else min = 0;
            double done = min;
            foreach (var (p, q) in pts.Zip(pts.Skip(1)))
            {
                double length = Polyline.Distance(p, q);
                var (u, v, w) = horizontal ? (p.X, q.X, spot.Point.X) : (p.Y, q.Y, spot.Point.Y);
                if (Math.Abs(u - v) > 1e-9 && w >= Math.Min(u, v) - 1e-9 && w <= Math.Max(u, v) + 1e-9)
                {
                    double t = (w - u) / (v - u);
                    var hit = new RoomPoint(p.X + (q.X - p.X) * t, p.Y + (q.Y - p.Y) * t);
                    double away = (horizontal ? hit.Y - spot.Point.Y : hit.X - spot.Point.X) * inward;
                    if (away > 1e-3 && away < near - 1e-9) (best, near) = (Spot(outline, Curves.EdgeLine(outline, i, Tolerance(project)), i, done + length * t), away);
                }
                done += length;
            }
        }
        return best;
    }
}
