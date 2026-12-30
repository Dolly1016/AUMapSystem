using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Drawing;

/// <summary>
/// マップの広さ [左, 下, 右, 上]。屋外の音の範囲と、囲いの無い地面の床の範囲に使う。
/// 地面の範囲（ground.rect）があればその値。無ければ、建物・背景・屋外のオブジェクト・スポーン地点がすべて入る範囲（いちばん狭くて Usual）
/// </summary>
static class MapExtent
{
    /// <summary>置いた物の外側の余白</summary>
    const double Margin = 1;
    static readonly WorldRect Usual = new(-15, -10, 15, 10);

    public static double[] Of(MapProject project, IEnumerable<BuiltObject> rooms, IEnumerable<BuiltObject> meshes, BuiltObject? outdoor)
    {
        if (project.Map.Ground?.Rect is { } own) return own;
        double r = Spawns.Radius(project.Map);
        var placed = rooms.Select(o => (WorldRect?)MapImage.Bounds(o.Output))
            .Concat(meshes.Select(o => MapImage.MeshBounds(o.Output)))
            .Concat((outdoor?.Output["objects"]?.AsArray() ?? []).Select(o => MapImage.Point(o!["at"]!)).Select(p => (WorldRect?)new WorldRect(p.X, p.Y, p.X, p.Y)))
            .Concat(new[] { Spawns.Initial(project.Map), Spawns.Meeting(project.Map) }.Select(p => (WorldRect?)new WorldRect(p.X, p.Y, p.X, p.Y).Grow(r)))
            .OfType<WorldRect>().Select(b => b.Grow(Margin));
        var all = placed.Aggregate(Usual, (a, b) => a.Union(b));
        return new[] { all.X0, all.Y0, all.X1, all.Y1 }.Select(v => Math.Round(v, 3)).ToArray();
    }
}
