using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>マップの中の 1 人から見える範囲（閉じるドアは、閉じている）</summary>
/// <param name="Range">見える範囲の半径（領域の倍率を掛ける前）</param>
public sealed record Viewer(WorldPoint At, bool Impostor, double Range)
{
    /// <summary>ふつうの設定で、クルーの見える範囲</summary>
    public const double DefaultRange = 5;

    public List<(double X, double Y)> Visible(MapBuildResult result)
    {
        var outputs = result.Objects.Select(o => o.Output).ToList();
        var lines = outputs.SelectMany(o => ShadowCasters.All(o, Enumerable.Range(0, ShadowCasters.DoorCount(o)), Casts)).ToList();
        double range = outputs.SelectMany(o => o["lights"]?.AsArray() ?? []).Where(l => Inside(l!["area"]!) && !Ignored(l!.AsObject())).Aggregate(Range, (r, l) => r * l!["view"]!.GetValue<double>());
        return Visibility.Polygon(At.X, At.Y, lines, range, 360);
    }

    bool Casts(JsonObject line) => !Ignored(line) && (line["oneWay"] is not { } seen || !Inside(seen));
    bool Ignored(JsonObject o) => Impostor && o["ignoreImpostors"]?.GetValue<bool>() == true;
    /// <summary>輪の並びの中か（重なる輪は穴）</summary>
    bool Inside(JsonNode rings) => rings.AsArray().Count(r => Visibility.Contains(r!.AsArray().Select(p => (p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList(), At.X, At.Y)) % 2 == 1;
}
