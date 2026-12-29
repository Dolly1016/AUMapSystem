using AUMapSystem.Core;

namespace AUMapSystem.Geometry;

/// <summary>窓を付ける線（輪郭の辺か、領域の境界の折れ線）。窓の位置は、この線の始めからの長さ</summary>
public static class WindowLines
{
    /// <summary>窓の付く辺か境界が無ければ、空の線</summary>
    public static List<RoomPoint> Of(Building b, int? partition, WallWindow w, double tolerance)
    {
        if (partition is { } p) return p < (b.Interior?.Partitions?.Count ?? 0) ? Of(b.Interior!.Partitions![p], tolerance) : [];
        if (b.Outline.AsVertices() is not { } vo || vo.Vertices.FindIndex(v => Names.Same(v.Id, w.Edge ?? "")) is not (>= 0 and var i)) return [];
        return Curves.EdgeLine(vo, i, tolerance);
    }

    public static List<RoomPoint> Of(Partition p, double tolerance) =>
        p.Curve is { Count: > 1 } c ? SmoothCurves.Flatten(c, false, tolerance).Select(q => new RoomPoint(q.X, q.Y)).ToList() : p.Points;
}
