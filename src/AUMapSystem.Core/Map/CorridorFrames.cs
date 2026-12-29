using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>通路の枠: 部屋の口・枝の付け根・まっすぐな道を等しく分けた所に、床を横切る帯と、壁の柱を描く。通るじゃまはしない</summary>
public sealed record CorridorFrames
{
    /// <summary>枠のアセット（"パック/UID"。節は frames）</summary>
    public string Type { get; init; } = "";
    /// <summary>まっすぐな道に等しい間隔で置くときの、おおよその間隔。書かなければ、間には置かない</summary>
    public double? Spacing { get; init; }
    /// <summary>部屋の口に置くか（書かなければ置く）</summary>
    public bool? Ends { get; init; }
    /// <summary>枝の付け根に置くか（書かなければ置く）</summary>
    public bool? Branches { get; init; }
    /// <summary>枠のプロパティの値（アセットの values に重ねる）</summary>
    public Dictionary<string, JsonNode?>? Values { get; init; }
}

/// <summary>生成のときに決まった枠 1 つ: 道を横切る線（ワールド座標。横の線なら左 → 右、縦の線なら下 → 上）と、部屋の口か</summary>
public sealed record FramePlace(WorldPoint From, WorldPoint To, bool End)
{
    /// <summary>左右へ進む道を横切る（線が縦で、奥の壁に柱が付く）</summary>
    public bool Upright => Math.Abs(From.X - To.X) < 1e-9;
}

/// <summary>生成のときに決まった、通路の枠の全部</summary>
public sealed record PlacedFrames(CorridorFrames Frames, List<FramePlace> Places);

/// <summary>枠のアセットの、標準の描き方</summary>
public static class FrameStyle
{
    public const string Section = "frames";

    /// <summary>標準の描き方のプロパティ（スクリプトの無い枠。値は、スクリプトのプロパティと同じく values に書く）</summary>
    public static ScriptProperties Standard { get; } = new(
    [
        Number("width", 0.12, 0, 1), Number("endWidth", 0.17, 0, 1), Color("strip", "#2E4A52"),
        Flag("grooves", true), Color("groove", "#1B2F35"),
        Number("postWidth", 0.11, 0, 1), Color("post", "#7FA9BB"), Number("bandWidth", 0, 0, 1), Color("band", "#B9E0EE"),
        Number("braceLength", 0.15, 0, 1),
    ], []);

    static ScriptProperty Color(string key, string usual) => new(key, UiText.T($"asset.frame.{key}"), ScriptPropertyType.Color, usual, null, null, []);
    static ScriptProperty Flag(string key, bool usual) => new(key, UiText.T($"asset.frame.{key}"), ScriptPropertyType.Flag, usual, null, null, []);
    static ScriptProperty Number(string key, double usual, double min, double max) => new(key, UiText.T($"asset.frame.{key}"), ScriptPropertyType.Number, usual, min, max, []);
}
