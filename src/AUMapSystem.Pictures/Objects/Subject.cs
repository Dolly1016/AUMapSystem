using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AUMapSystem.Draw;

/// <summary>描く物 1 つに共通な、線・光・手描きらしさ</summary>
public abstract record Subject
{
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
    /// <summary>崩れ方と筆跡の種。変えると、同じ物の描き方だけが変わる</summary>
    public int Seed { get; init; } = 1;

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowOutOfOrderMetadataProperties = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
        WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <param name="what">指定の呼び名</param>
    /// <param name="help">書ける項目を出すコマンド</param>
    private protected static T Read<T>(string json, string what, string help) where T : Subject
    {
        try { return JsonSerializer.Deserialize<T>(json, Json) ?? throw new DrawException($"{what}の指定が空です"); }
        catch (JsonException e) { throw new DrawException($"{what}の指定を読めません（{e.Path ?? "$"}）。書ける種類と項目は aumap-draw {help} で分かります: {e.Message}"); }
    }
}
