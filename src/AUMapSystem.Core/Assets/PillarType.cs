using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>柱の足元の形: 円（半径）・四角（幅と奥行き）・多角形（x が壁に沿う向き、y が張り出す向き）のどれか 1 つ</summary>
public abstract record PillarFoot
{
    public sealed record Circle(double Radius) : PillarFoot;
    public sealed record Rect(double Width, double Depth) : PillarFoot;
    public sealed record Polygon(IReadOnlyList<(double X, double Y)> Points) : PillarFoot;

    /// <summary>アセットの shape。読めなければ null</summary>
    public static PillarFoot? Of(JsonNode? shape)
    {
        if (shape is not JsonObject o) return null;
        if (o["circle"].Number() is > 0 and var radius) return new Circle(radius);
        if (o["rect"].Numbers() is [> 0 and var width, > 0 and var depth]) return new Rect(width, depth);
        return o["polygon"].Points() is { Count: >= 3 } points ? new Polygon(points) : null;
    }
}

/// <summary>柱のアセットの値（置いた柱の上書きを入れた後）</summary>
/// <param name="Height">独立した柱の高さ（書いていなければ壁の高さ）</param>
/// <param name="Own">置いた柱に書いた高さ。壁に付く柱でも使う</param>
/// <param name="Layered">部屋の画像に入れず、別のレイヤーに描く（スクリプト・線の色を決めた柱）</param>
public sealed record PillarType(PillarFoot Foot, bool Collider, string? Pattern, double? Height, double? Own, bool Layered)
{
    public const string Section = "pillars";
    static readonly PillarFoot Usual = new PillarFoot.Circle(0.3);

    public static PillarType Of(JsonObject def, JsonObject? over)
    {
        var foot = over?["size"].Numbers() is [var width, var depth] ? new PillarFoot.Rect(width, depth)
            : over?["radius"].Number() is { } radius ? new PillarFoot.Circle(radius) : PillarFoot.Of(def["shape"]) ?? Usual;
        return new(foot, over?["collider"].Flag() ?? def["collider"].Flag() ?? true, def["pattern"].Text(), def["height"].Number(), over?["height"].Number(),
            ScriptProperties.FileOf(def) != null || def["lineColor"] != null);
    }
}
