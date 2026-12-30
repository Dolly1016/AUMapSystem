using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AUMapSystem.Draw;

/// <summary>
/// 小物 1 つの画像。形（箱・筒など）と特徴（色・光・模様）を書けば、影の形・影の色・外形線は、ゲームの画像の決まりで付く。
/// 位置は、できあがる画像の画素で、左上が 0
/// </summary>
public sealed record ObjectSpec
{
    /// <summary>画像の横と縦（画素。ゲームでは 100 画素が 1 単位）</summary>
    public required double[] Size { get; init; }
    /// <summary>プレイヤーが使える物（コンソール・タスク・装置）か。使える物は、いちばん外側の線が黒く太い</summary>
    public bool Use { get; init; }
    /// <summary>いちばん外側の線の太さ（画素）。省略すると、使える物は 4、ほかは 2.8。ゲームの画像と同じく、太さは変わらない</summary>
    public double? Outline { get; init; }
    /// <summary>外側の線の色。省略すると、使える物は黒、ほかは面の色を暗くした色</summary>
    public string? Ink { get; init; }
    /// <summary>内側の線（形と形、面と面の境目）の太さ（画素）</summary>
    public double Line { get; init; } = 2.3;
    /// <summary>光の来る側: top・left・right・bottom、または [横, 縦] の向き</summary>
    public Side Light { get; init; } = Side.Top;
    /// <summary>手描きらしさ（0: きれいな図形、1: 大きく崩れる）。角の丸みや曲線が不ぞろいになる。縦と横の線は、いつもまっすぐ</summary>
    public double Hand { get; init; } = 0.4;
    /// <summary>左右の崩れ（0〜1）。free の形すべてに、同じだけ効く。省略すると、形の材質ごとに決まる。軟らかい部分と硬い部分がつながった物では、これを書くと、つなぎ目がずれない</summary>
    public double? Asymmetry { get; init; }
    /// <summary>斜めから見る量（-1〜1。0 なら正面）。縦の線はまっすぐのまま、底や継ぎ目の線が傾く。正の数なら、右が上がる</summary>
    public double Turn { get; init; }
    /// <summary>崩れ方と筆跡の種。変えると、同じ物の描き方だけが変わる</summary>
    public int Seed { get; init; } = 1;
    /// <summary>形。後ろにある物から順に書く</summary>
    public required List<Form> Forms { get; init; }

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowOutOfOrderMetadataProperties = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
        WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static ObjectSpec Read(string json)
    {
        try { return JsonSerializer.Deserialize<ObjectSpec>(json, Json) ?? throw new DrawException("小物の指定が空です"); }
        catch (JsonException e) { throw new DrawException($"小物の指定を読めません（{e.Path ?? "$"}）。書ける種類と項目は aumap-draw forms で分かります: {e.Message}"); }
    }
}

/// <summary>向き。JSON では、名前（top など）か [横, 縦]</summary>
[JsonConverter(typeof(Converter))]
public readonly record struct Side(double X, double Y)
{
    public static readonly Side Top = new(0, -1);
    static readonly Dictionary<string, Side> Names = new() { ["top"] = Top, ["bottom"] = new(0, 1), ["left"] = new(-1, 0), ["right"] = new(1, 0) };

    public Side Opposite => new(-X, -Y);
    /// <summary>長さを 1 にした向き</summary>
    public Side Unit => Math.Sqrt(X * X + Y * Y) is > 1e-6 and var l ? new(X / l, Y / l) : throw new DrawException("向きの長さが 0 です");

    sealed class Converter : JsonConverter<Side>
    {
        public override Side Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String) return Names.TryGetValue(reader.GetString()!, out var side) ? side : throw new DrawException($"向きは {string.Join("・", Names.Keys)} か [横, 縦] です");
            return JsonSerializer.Deserialize<double[]>(ref reader, options) is [var x, var y] ? new(x, y) : throw new DrawException("向きは [横, 縦] です");
        }

        public override void Write(Utf8JsonWriter writer, Side value, JsonSerializerOptions options)
        {
            if (Names.FirstOrDefault(n => n.Value == value).Key is { } name) writer.WriteStringValue(name);
            else JsonSerializer.Serialize(writer, new[] { value.X, value.Y }, options);
        }
    }
}

/// <summary>影。形を光の側へずらして重ねたときに、余る所に付く。area を書けば、その範囲に付く</summary>
public sealed record Shade
{
    /// <summary>影の付く側。省略すると、光の反対側</summary>
    public Side? From { get; init; }
    /// <summary>影の深さ（画素）。省略すると、形の大きさの 2 割</summary>
    public double? Depth { get; init; }
    /// <summary>影の範囲を、点で決める（形からはみ出す分は描かれない）</summary>
    public List<double[]>? Area { get; init; }
    /// <summary>影の色。省略すると、面の色から決まる</summary>
    public string? Color { get; init; }
}
