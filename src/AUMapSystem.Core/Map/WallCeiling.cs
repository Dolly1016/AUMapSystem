using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>
/// 曲線の天井（建物の ceilings[]）: 続いた北の壁の上の端を、頂点と曲線で自由に描いた線（天井の線）にする。
/// 何も選ばなければ、足元から天井の線までが 1 枚の壁。pattern か window を選ぶと、いまの壁はそのままで、その上に別の面が載る
/// </summary>
public sealed record WallCeiling
{
    /// <summary>かかる辺: 頂点 from から to までの、続いた辺</summary>
    public VertexSpan Along { get; init; } = new();
    /// <summary>天井の線の点（見る人の左から右）。x = 左端 0・右端 1 の位置。y = 壁の両端の足元を結ぶ線からの高さ</summary>
    public List<LinePoint> Line { get; init; } = new();
    /// <summary>いまの壁の上に載せる面の、壁のパターン</summary>
    public string? Pattern { get; init; }
    /// <summary>いまの壁の上に載せる面の、窓のアセット（全体がガラスになる）</summary>
    public string? Window { get; init; }
    /// <summary>載せた面の手前に、いまの壁の上面が見える幅（既定は 0）</summary>
    public double? Ledge { get; init; }
    /// <summary>window のプロパティの値（アセットの values に重ねる）</summary>
    public Dictionary<string, JsonNode?>? Values { get; init; }
    /// <summary>天井の線の外に、壁の上面を付ける（既定）。付けなければ、そこには影もできない</summary>
    public bool? Cap { get; init; }

    /// <summary>足元から天井の線まで、1 枚の壁か</summary>
    public bool Whole => Pattern == null && Window == null;
}
