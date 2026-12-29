using AUMapSystem.Core;
using AUMapSystem.Geometry;

namespace AUMapSystem.Editor;

/// <summary>
/// 追加する建物（幅 × 奥行きの矩形）を置く所。ビューの中央に一番近く、ほかの建物・通路と重ならない所を選ぶ。
/// ビューの中に空きが無ければ、ビューの外で一番近い所にする
/// </summary>
public static class BuildingSpot
{
    /// <summary>ほかの建物の輪郭との間隔（上下の壁が接しない広さ）</summary>
    public const double Gap = 3;
    /// <summary>輪郭の外に描かれる壁の分</summary>
    const double WallReach = 1;
    const double CorridorReach = 1.5, FlattenTolerance = 0.02;

    /// <summary>置く建物の原点（左下。0.5 単位）</summary>
    public static WorldPoint Find(MapProject project, double width, double depth, ViewRect visible) => Find(Taken(project), width, depth, visible);

    internal static WorldPoint Find(IReadOnlyList<ViewRect> taken, double width, double depth, ViewRect visible)
    {
        double x = AddDialog.Half((visible.X0 + visible.X1 - width) / 2), y = AddDialog.Half((visible.Y0 + visible.Y1 - depth) / 2);
        // 一番近い空きは、中央か、ほかの建物から間隔を空けて隣り合う所の組み合わせのどれかになる
        var xs = taken.SelectMany(t => new[] { Down(t.X0 - Gap - width), Up(t.X1 + Gap) }).Append(x).Distinct().ToList();
        var ys = taken.SelectMany(t => new[] { Down(t.Y0 - Gap - depth), Up(t.Y1 + Gap) }).Append(y).Distinct().ToList();
        return xs.SelectMany(_ => ys, (px, py) => new WorldPoint(px, py))
            .Where(p => !taken.Any(t => p.X < t.X1 + Gap && p.X + width > t.X0 - Gap && p.Y < t.Y1 + Gap && p.Y + depth > t.Y0 - Gap))
            .OrderBy(p => Within(visible, WithWalls(p, width, depth)) ? 0 : 1).ThenBy(p => Math.Pow(p.X - x, 2) + Math.Pow(p.Y - y, 2)).First();
    }

    /// <summary>壁も含めた、建物の見える範囲</summary>
    public static ViewRect WithWalls(WorldPoint at, double width, double depth) => new(at.X - WallReach, at.Y - WallReach, at.X + width + WallReach, at.Y + depth + WallReach);
    public static bool Within(ViewRect outer, ViewRect r) => r.X0 >= outer.X0 && r.Y0 >= outer.Y0 && r.X1 <= outer.X1 && r.Y1 <= outer.Y1;

    static double Down(double v) => Math.Floor(v * 2) / 2;
    static double Up(double v) => Math.Ceiling(v * 2) / 2;

    /// <summary>建物と通路のある範囲。通路は、端と経由点を順に結ぶ矩形で見積もる（3 つ目からの端は、本線の終わりまで）</summary>
    static List<ViewRect> Taken(MapProject p)
    {
        var rects = new List<ViewRect>();
        foreach (var lb in p.Buildings.Values)
            if (lb.Building.Outline.AsVertices() is { } o) rects.Add(Bounds(Curves.Flatten(o, FlattenTolerance).Select(q => q.Place(lb.Origin)), 0));
            else
            {
                var ends = lb.Building.Outline.LinkedTo.Select(e => EndAt(p, e)).ToList();
                var main = ends.Take(1).Concat(lb.Building.Outline.Waypoints.Select(v => (WorldPoint?)v)).Concat(ends.Skip(1).Take(1)).OfType<WorldPoint>().ToList();
                if (main.Count == 0) continue;
                var branches = ends.Skip(2).OfType<WorldPoint>().Select(e => (main[^1], e));
                rects.AddRange(main.Zip(main.Skip(1)).Concat(branches).Select(s => Bounds([s.Item1, s.Item2], CorridorReach)));
            }
        return rects;
    }

    static ViewRect Bounds(IEnumerable<WorldPoint> points, double reach)
    {
        var all = points.ToList();
        return new(all.Min(q => q.X) - reach, all.Min(q => q.Y) - reach, all.Max(q => q.X) + reach, all.Max(q => q.Y) + reach);
    }

    /// <summary>通路の端: ドア、決めた点、どちらも無ければ部屋の真ん中</summary>
    static WorldPoint? EndAt(MapProject p, OutlineEnd end)
    {
        if (p.RoomBuilding(end.Building) is not { } lb || lb.Building.Outline.AsVertices() is not { } o) return null;
        if (end.Door != null)
            return lb.Building.Doors?.FirstOrDefault(d => Names.Same(d.Id, end.Door)) is { } door && MapLayout.Anchor(p, lb.Building, door) is { } a ? new WorldPoint(a.X + lb.Origin.X, a.Y + lb.Origin.Y) : null;
        if (end.At is { } near) return near;
        var r = Bounds(o.Vertices.Select(v => v.At.Place(lb.Origin)), 0);
        return new WorldPoint((r.X0 + r.X1) / 2, (r.Y0 + r.Y1) / 2);
    }

}
