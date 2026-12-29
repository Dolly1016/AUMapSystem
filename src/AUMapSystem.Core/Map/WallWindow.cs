using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace AUMapSystem.Core;

/// <summary>
/// 壁に付ける窓（建物の windows[] と、領域の境界の windows[]）。見た目はアセット（windows）で決まる。当たり判定は変わらない。
/// 1 つだけなら at、同じ窓を並べるなら count（と spacing）か positions で置く
/// </summary>
public sealed record WallWindow
{
    /// <summary>辺の始点の頂点の UID（領域の境界の窓では書かない）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? Edge { get; init; }
    /// <summary>辺（境界）の始点から窓の中心まで（曲線では、曲線に沿った長さ）。並べた窓では、並び全体の中心。書かなければ真ん中</summary>
    public double? At { get; init; }
    /// <summary>並べる数（書かなければ 1）</summary>
    public int? Count { get; init; }
    /// <summary>並べた窓の、中心から中心までの長さ。書かなければ、辺の全体に等間隔</summary>
    public double? Spacing { get; init; }
    /// <summary>1 つずつ決めた、辺の始点から窓の中心まで（at・count・spacing の代わり）</summary>
    public List<double>? Positions { get; init; }
    /// <summary>窓のアセット（"パック/UID"。節は windows）</summary>
    public string? Type { get; init; }
    /// <summary>幅。書かなければアセットの値</summary>
    public double? Width { get; init; }
    /// <summary>高さ。書かなければアセットの値</summary>
    public double? Height { get; init; }
    /// <summary>壁の足元から窓の下端まで。書かなければアセットの値</summary>
    public double? Bottom { get; init; }
    /// <summary>窓の所の壁が影を作るか（書かなければアセットの値）</summary>
    public bool? Shadow { get; init; }
    /// <summary>プロパティの値（アセットの values に重ねる）</summary>
    public Dictionary<string, JsonNode?>? Values { get; init; }

    /// <summary>窓を、壁の全体（壁面と、壁の上面）に広げる（半透明な壁）。位置・数・大きさは使わない</summary>
    public bool? Full { get; init; }
    /// <summary>半透明な壁: 手前の壁の後ろに、部屋の床が続く長さ（書かなければアセットの値。どちらも無ければ、壁の足元まで）</summary>
    public double? Floor { get; init; }
    /// <summary>半透明な壁: 上面と壁面の境目など、ガラスの内側に入る輪郭線を描くか（書かなければアセットの値）</summary>
    public bool? InnerLines { get; init; }

    /// <summary>辺の全体に等間隔に並べる</summary>
    [JsonIgnore] public bool Spread => Positions == null && Spacing == null && Count is > 1;

    /// <summary>長さ length の辺での、それぞれの窓の中心の位置</summary>
    public List<double> Spots(double length)
    {
        if (Full == true) return [length / 2];
        if (Positions != null) return Positions;
        int n = Math.Max(1, Count ?? 1);
        if (Spread) return Enumerable.Range(0, n).Select(i => length * (i + 0.5) / n).ToList();
        double center = At ?? length / 2;
        return Enumerable.Range(0, n).Select(i => center + (i - (n - 1) / 2.0) * (Spacing ?? 0)).ToList();
    }
}

/// <summary>窓のアセット（windows）。見た目は、標準の描き方（Standard のプロパティ）・画像（image）・スクリプト（script）のどれか</summary>
/// <param name="Shadow">窓の所の壁が影を作る</param>
public sealed record WindowStyle(double Width, double Height, double Bottom, bool Shadow)
{
    /// <summary>窓の形の頂点。幅と高さに対する割合（左下が 0, 0・右上が 1, 1）。無ければ四角</summary>
    public IReadOnlyList<RoomPoint>? Shape { get; init; }
    /// <summary>半透明な壁の後ろに、部屋の床が続く長さ。無ければ、壁の足元まで</summary>
    public double? Floor { get; init; }
    /// <summary>半透明な壁の、ガラスの内側に入る輪郭線を描く</summary>
    public bool InnerLines { get; init; } = true;

    /// <summary>shape の値。3 つ以上の、0〜1 の点でなければ null</summary>
    public static List<RoomPoint>? ShapeOf(JsonNode? written)
    {
        if (written is not JsonArray { Count: >= 3 } points) return null;
        var o = new List<RoomPoint>();
        foreach (var p in points)
        {
            if (p is not JsonArray { Count: 2 } xy || xy[0] is not JsonValue x || xy[1] is not JsonValue y || !x.TryGetValue<double>(out var a) || !y.TryGetValue<double>(out var b) || a is < 0 or > 1 || b is < 0 or > 1) return null;
            o.Add(new(a, b));
        }
        return o;
    }

    public const string Section = "windows";
    public const double DefaultWidth = 1.2, DefaultHeight = 0.42, DefaultBottom = 0.14;

    /// <summary>アセットの定義の値</summary>
    public static WindowStyle Of(JsonObject? def)
    {
        double Number(string key, double usual) => def?[key].Number() ?? usual;
        bool Flag(string key) => def?[key].Flag() ?? true;
        return new(Number("width", DefaultWidth), Number("height", DefaultHeight), Number("bottom", DefaultBottom), Flag("shadow"))
        {
            Shape = ShapeOf(def?["shape"]), Floor = Number("floor", -1) is >= 0 and var floor ? floor : null, InnerLines = Flag("innerLines"),
        };
    }

    /// <summary>窓 1 つの値（書いていない物はアセットの値）</summary>
    public static WindowStyle Of(MapProject project, WallWindow w)
    {
        var usual = Of(project.AssetType(Section, w.Type)?.Def);
        return new(w.Width ?? usual.Width, w.Height ?? usual.Height, w.Bottom ?? usual.Bottom, w.Shadow ?? usual.Shadow) { Shape = usual.Shape, Floor = w.Floor ?? usual.Floor, InnerLines = w.InnerLines ?? usual.InnerLines };
    }

    /// <summary>半透明な壁の見た目（同じなら、隣の壁へ続き、境目の線を引かない）</summary>
    public static string Look(MapProject project, WallWindow w) => Of(project, w) is var s
        ? ModelJson.Write(new WallWindow { Type = Names.Normalize(w.Type ?? ""), Values = w.Values is { Count: > 0 } ? w.Values : null, Shadow = s.Shadow, Floor = s.Floor, InnerLines = s.InnerLines }) : "";

    /// <summary>標準の描き方のプロパティ（スクリプトも画像も無い窓。値は、スクリプトのプロパティと同じく values に書く）</summary>
    public static ScriptProperties Standard { get; } = new(
    [
        Color("frame", "#6E7F86"), Number("frameOpacity", 1, 0, 1), Number("border", 0.08, 0, 0.5),
        Color("glass", "#6FA3C9"), Number("opacity", 0.6, 0, 1), Flag("glassLine", true),
        Color("glass2", "#2C6F88"), Number("opacity2", 0.6, 0, 1), new("tone", UiText.T("asset.window.tone"), ScriptPropertyType.Curve, null, null, null, []),
        Number("panes", 1, 1, 40), Number("bar", 0.06, 0, 0.5),
        Color("shine", "#D8EAF5"), Number("shines", 0, 0, 20),
    ], []);

    static ScriptProperty Color(string key, string usual) => new(key, UiText.T($"asset.window.{key}"), ScriptPropertyType.Color, usual, null, null, []);
    static ScriptProperty Flag(string key, bool usual) => new(key, UiText.T($"asset.window.{key}"), ScriptPropertyType.Flag, usual, null, null, []);
    static ScriptProperty Number(string key, double usual, double min, double max) => new(key, UiText.T($"asset.window.{key}"), ScriptPropertyType.Number, usual, min, max, []);
}
