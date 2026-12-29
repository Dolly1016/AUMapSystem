using System.Text.Json;
using System.Text.Json.Serialization;

namespace AUMapSystem.Core;

/// <summary>
/// 景色 1 つ（.aumap の scenery。先の物ほど手前）: 雲・星・雪のように、同じ画像をたくさん、動かしながら出す。書かない項目は、種類（SceneryKinds）の既定値
/// </summary>
public sealed record ScenerySpec
{
    /// <summary>UID（s-…）</summary>
    public string Id { get; init; } = "";
    /// <summary>表示名</summary>
    public string? Name { get; init; }
    /// <summary>種類。clouds = 雲、stars = 星、snow = 雪</summary>
    [Choices("clouds", "stars", "snow")]
    public string Kind { get; init; } = "";
    /// <summary>描く位置。back = どの背景よりも奥、middle = 背景より手前で建物より奥、front = プレイヤーより手前。書かなければ、雪は front、ほかは back</summary>
    [Choices("back", "middle", "front")]
    public string? Place { get; init; }
    /// <summary>粒の形。clouds は puffy・long・mist、stars は dot・spark、snow は dot・flake。images を書けば使わない</summary>
    [Choices("puffy", "long", "mist", "dot", "spark", "flake")]
    public string? Shape { get; init; }
    /// <summary>粒の画像（オブジェクトのアセット）。粒ごとに、どれか 1 つになる</summary>
    public List<string>? Images { get; init; }
    /// <summary>粒の色（画像に掛ける）。粒ごとに、どれか 1 つになる</summary>
    public List<string>? Colors { get; init; }
    /// <summary>ゲームの 1 画面に見える数（300 以下）</summary>
    public double? Amount { get; init; }
    /// <summary>粒の幅の、最小と最大</summary>
    public double[]? Size { get; init; }
    /// <summary>いちばん速い粒が、1 秒に動く距離</summary>
    public Offset? Speed { get; init; }
    /// <summary>速さのばらつき（0〜1）</summary>
    public double? Variation { get; init; }
    /// <summary>左右に揺れる幅（0〜10）</summary>
    public double? Sway { get; init; }
    /// <summary>またたきの強さ（0〜1）</summary>
    public double? Twinkle { get; init; }
    /// <summary>不透明度（0〜1。既定 1）</summary>
    public double? Opacity { get; init; }
    /// <summary>カメラに付いて動く割合（0 なら、マップと一緒に流れる。1 なら、画面に付いて動く）</summary>
    public Offset? Parallax { get; init; }
    /// <summary>出す範囲（ワールド座標の x0, y0, x1, y1）。書かなければ、マップ全体</summary>
    public double[]? Area { get; init; }
    /// <summary>プレイヤーの手前に出す物を、建物の中でも出す</summary>
    public bool? Indoors { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }

    /// <summary>使えない値（項目の名前と、書いてある値）</summary>
    public IEnumerable<(string Key, object? Value)> Invalid()
    {
        var kind = SceneryKinds.Of(Kind);
        if (kind == null) yield return ("kind", Kind);
        if (!SceneryPlaces.Known(Place)) yield return ("place", Place);
        if (kind != null && Shape != null && !kind.Shapes.Contains(Shape)) yield return ("shape", Shape);
        if (Amount is not (null or > 0 and <= MaxAmount)) yield return ("amount", Amount);
        if (Size != null && !(Size.Length == 2 && Size[0] > 0 && Size[0] <= Size[1] && Size[1] <= MaxSize)) yield return ("size", Size);
        if (Speed is { } v && !(Math.Abs(v.X) <= MaxSpeed && Math.Abs(v.Y) <= MaxSpeed)) yield return ("speed", v);
        if (Variation is not (null or >= 0 and <= 1)) yield return ("variation", Variation);
        if (Sway is not (null or >= 0 and <= 10)) yield return ("sway", Sway);
        if (Twinkle is not (null or >= 0 and <= 1)) yield return ("twinkle", Twinkle);
        if (Opacity is not (null or >= 0 and <= 1)) yield return ("opacity", Opacity);
        if (Parallax is { } p && !Valid(p)) yield return ("parallax", p);
        if (Area != null && !(Area.Length == 4 && Area[0] < Area[2] && Area[1] < Area[3] && (Area[2] - Area[0]) * (Area[3] - Area[1]) <= 40000)) yield return ("area", Area);
        foreach (var c in Colors ?? []) if (!MapColor.TryParse(c, out _)) yield return ("colors", c);
    }

    public const double MaxAmount = 300, MaxSize = 50, MaxSpeed = 50;
    /// <summary>パララックスの割合として使えるか（−1〜1）</summary>
    public static bool Valid(Offset p) => Math.Abs(p.X) <= 1 && Math.Abs(p.Y) <= 1;
}

/// <summary>景色を描く位置</summary>
public static class SceneryPlaces
{
    /// <summary>どの背景よりも奥</summary>
    public const string Back = "back";
    /// <summary>背景より手前、建物より奥</summary>
    public const string Middle = "middle";
    /// <summary>プレイヤーより手前</summary>
    public const string Front = "front";
    public static readonly string[] All = [Back, Middle, Front];
    public static bool Known(string? v) => v == null || All.Contains(v);
}

/// <summary>景色の種類と、書かなかった項目の値。数・速さは、ゲームの値（星 = Skeld、雲 = Airship、雪 = Polus）</summary>
public sealed record SceneryKind(string Id, string Place, string[] Shapes, double Amount, double SizeMin, double SizeMax, Offset Speed, double Variation, double Sway)
{
    public string Label => UiText.T("scenery.kind." + Id);
    /// <summary>小さい粒ほど遅い（遠くに見える）</summary>
    public bool BySize => Id == SceneryKinds.Stars;
    /// <summary>左右に反転した粒も混ぜる</summary>
    public bool Flip => Id == SceneryKinds.Clouds;
}

public static class SceneryKinds
{
    public const string Clouds = "clouds", Stars = "stars", Snow = "snow";
    public static readonly SceneryKind[] All =
    [
        new(Clouds, SceneryPlaces.Back, ["puffy", "long", "mist"], 5, 3.3, 5.7, new Offset(1.77, 0), 0.75, 0),
        new(Stars, SceneryPlaces.Back, ["dot", "spark"], 14, 0.02, 0.1, new Offset(-1, 0), 0.75, 0),
        new(Snow, SceneryPlaces.Front, ["dot", "flake"], 90, 0.05, 0.09, new Offset(-2.7, -4), 0.5, 0),
    ];
    public static SceneryKind? Of(string? id) => All.FirstOrDefault(k => k.Id == id);
}

/// <summary>既定値を入れた、景色 1 つの設定</summary>
public sealed record SceneryInfo(ScenerySpec Spec, SceneryKind Kind)
{
    /// <summary>使えない設定なら null（検査で知らせている）</summary>
    public static SceneryInfo? Of(ScenerySpec s) => SceneryKinds.Of(s.Kind) is { } kind && !s.Invalid().Any() ? new(s, kind) : null;

    /// <summary>奥の景色か、パララックスか、背景色を使うマップ（書いていない地面の床と壁は、描くと奥が隠れるので、描かない）</summary>
    public static bool UsesSky(MapDocument m) =>
        m.BackgroundColor != null || (m.Scenery ?? []).Any(s => Of(s)?.Place == SceneryPlaces.Back) || (m.Backgrounds ?? []).Any(b => b.Parallax != null) || (m.Objects ?? []).Any(o => o.Parallax != null);

    public string Place => Spec.Place ?? Kind.Place;
    public string Shape => Spec.Shape ?? Kind.Shapes[0];
    public IReadOnlyList<string> Colors => Spec.Colors is { Count: > 0 } c ? c : ["#FFFFFF"];
    /// <summary>プレイヤーが建物の中にいる間は消す</summary>
    public bool HideIndoors => Place == SceneryPlaces.Front && Spec.Indoors != true;

    public SceneryField Field(int images)
    {
        var p = Spec.Parallax ?? default;
        var v = Spec.Speed ?? Kind.Speed;
        return new SceneryField
        {
            Seed = Seed(Spec.Id), Amount = Spec.Amount ?? Kind.Amount, SizeMin = Spec.Size?[0] ?? Kind.SizeMin, SizeMax = Spec.Size?[1] ?? Kind.SizeMax,
            SpeedX = v.X, SpeedY = v.Y, Variation = Spec.Variation ?? Kind.Variation, BySize = Kind.BySize, Sway = Spec.Sway ?? Kind.Sway,
            Twinkle = Spec.Twinkle ?? 0, Opacity = Spec.Opacity ?? 1, Flip = Kind.Flip, Images = images, Colors = Colors.Count, ParallaxX = p.X, ParallaxY = p.Y, Area = Spec.Area,
        };
    }

    /// <summary>同じ景色は、どこで見ても同じ並びになる（FNV-1a）</summary>
    static int Seed(string id)
    {
        uint h = 2166136261;
        foreach (var c in id.ToLowerInvariant()) h = unchecked((h ^ c) * 16777619);
        return (int)(h & 0x7FFFFFFF);
    }
}
