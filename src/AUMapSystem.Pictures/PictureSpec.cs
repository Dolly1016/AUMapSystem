using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AUMapSystem.Draw;

/// <summary>描けない指定（知らない部品・記号・色など）</summary>
public sealed class DrawException(string message) : Exception(message);

/// <summary>
/// 部品 1 つ。type のほかは、省略すると部品ごとの既定になる。
/// 位置と大きさは、親の部品の内側（外形線を除く）を 0〜1 とした割合で、左上が 0。線の太さは画素。
/// どちらも書かない部品は、空いている所いっぱいに並べる（Painter.Layout）
/// </summary>
public record PartSpec
{
    /// <summary>部品の種類（Parts.All）。省略すると box</summary>
    public string? Type { get; init; }
    /// <summary>中心</summary>
    public double[]? At { get; init; }
    public double[]? Size { get; init; }
    /// <summary>色の名前か #RRGGBB</summary>
    public string? Color { get; init; }
    /// <summary>ランプやボタンの色（左から）</summary>
    public List<string>? Colors { get; init; }
    /// <summary>記号の名前（symbol・screen）</summary>
    public string? Symbol { get; init; }
    /// <summary>横・縦の数（keypad）、枚数（slats）、行数（lines）</summary>
    public int[]? Count { get; init; }
    /// <summary>box の形: box・rounded・oval・polygon（points）</summary>
    public string? Shape { get; init; }
    /// <summary>点の並び（stroke・fill・box の polygon）</summary>
    public List<double[]>? Points { get; init; }
    /// <summary>SVG のパス（stroke・fill・box の polygon。0〜1 の割合の座標）</summary>
    public string? Path { get; init; }
    /// <summary>点を滑らかな曲線でつなぐ（stroke・fill）</summary>
    public bool? Smooth { get; init; }
    /// <summary>線の太さ（stroke・symbol）</summary>
    public double? Width { get; init; }
    /// <summary>線の端を細くする長さ（線の長さに対する割合。0 なら丸い端のまま）</summary>
    public double? Taper { get; init; }
    /// <summary>外形線の太さ（box・fill）。0 なら引かない</summary>
    public double? Line { get; init; }
    /// <summary>外形線の色</summary>
    public string? LineColor { get; init; }
    /// <summary>手描きの揺らぎ（0: まっすぐ、1: 大きく揺れる）。省略すると親と同じ</summary>
    public double? Hand { get; init; }
    /// <summary>線 1 本ごとのずれ（0: ずれない、1: 大きくずれる）。位置・傾き・太さがずれ、途中で描き継いだような段が付く。省略すると親と同じ</summary>
    public double? Slip { get; init; }
    /// <summary>細部の量（0: 無し、1: 多い）。縁の影と明るい線・傷・へこみ・画面に映る光。省略すると親と同じ</summary>
    public double? Detail { get; init; }
    /// <summary>影・光を付ける側: top・bottom・left・right（shade・shine・band）。ランプを寄せる側: left・right</summary>
    public string? Side { get; init; }
    /// <summary>影・光の幅（0〜1）、つまみや針の位置（gauge・lever）</summary>
    public double? Amount { get; init; }
    /// <summary>親の後ろに描く（足・アンテナ・ケーブル）</summary>
    public bool? Behind { get; init; }
    /// <summary>中の部品（box・screen）。文字列だけなら、部品か記号の名前</summary>
    public List<PartSpec>? Parts { get; init; }
}

/// <summary>画像 1 枚。いちばん外の部品に、画素の大きさと、見る向きを足した物</summary>
public sealed record PictureSpec : PartSpec
{
    /// <summary>正面から見た外形の大きさ（画素。ゲームでは 100 画素が 1 単位）</summary>
    public new required double[] Size { get; init; }
    /// <summary>front: 奥の壁、left: 左の壁、right: 右の壁</summary>
    public string? View { get; init; }
    /// <summary>横の壁で、横の大きさを縮める割合（size は、正面から見た大きさ）</summary>
    public double? Squash { get; init; }
    /// <summary>横の壁で、1 画素進むごとに下がる量</summary>
    public double? Tilt { get; init; }
    /// <summary>手前の側面の厚み（画素）</summary>
    public double? Depth { get; init; }
    /// <summary>揺らぎの種。変えると、揺れ方だけが変わる</summary>
    public int Seed { get; init; } = 1;
    /// <summary>明るい所と暗い所の差（1 ならそのまま）</summary>
    public double? Contrast { get; init; }
    /// <summary>色の鮮やかさ（1 ならそのまま、0 なら灰色）</summary>
    public double? Saturation { get; init; }
    /// <summary>明るさ（1 ならそのまま）</summary>
    public double? Brightness { get; init; }
    /// <summary>色みの寄せ方（-1: 青い方、1: 黄色い方）</summary>
    public double? Warmth { get; init; }
    /// <summary>色むら（0: 無し、1: 強い）</summary>
    public double? Mottle { get; init; }
    /// <summary>この画像だけの記号: 名前 → 線と面の並び</summary>
    public Dictionary<string, List<SymbolMark>>? Symbols { get; init; }

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
        WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Converters = { new PartConverter() },
    };

    public static PictureSpec Read(string json) => JsonSerializer.Deserialize<PictureSpec>(json, Json) ?? throw new DrawException("画像の指定が空です");
    public string Write() => JsonSerializer.Serialize(this, Json);

    /// <summary>短い書き方の部品: 部品の名前・記号の名前・「screen:記号」「lamps:色+色」「keypad:3x4」</summary>
    public static PartSpec Short(string text)
    {
        var (name, value) = text.Split(':', 2) is [var a, var b] ? (a.Trim(), b.Trim()) : (text.Trim(), null);
        if (!Draw.Parts.All.ContainsKey(name)) return new() { Type = "symbol", Symbol = name, Color = value };
        return name switch
        {
            _ when value == null => new() { Type = name },
            "screen" or "symbol" => new() { Type = name, Symbol = value },
            "lamps" or "buttons" => new() { Type = name, Colors = [.. value.Split('+')] },
            "keypad" or "slats" or "lines" => new() { Type = name, Count = value.Split('x').Select(n => int.TryParse(n, out var i) ? i : throw new DrawException($"数ではありません: {text}")).ToArray() },
            _ => new() { Type = name, Color = value },
        };
    }

    sealed class PartConverter : JsonConverter<PartSpec>
    {
        static readonly JsonSerializerOptions Plain = new(Without());
        static JsonSerializerOptions Without() => new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Converters = { new PartListConverter() },
        };
        public override bool CanConvert(Type type) => type == typeof(PartSpec);
        public override PartSpec Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String ? Short(reader.GetString()!) : JsonSerializer.Deserialize<PartSpec>(ref reader, Plain)!;
        public override void Write(Utf8JsonWriter writer, PartSpec value, JsonSerializerOptions options) => JsonSerializer.Serialize(writer, value, Plain);
    }

    /// <summary>中の部品の並び（中でも短い書き方を使えるように）</summary>
    sealed class PartListConverter : JsonConverter<List<PartSpec>>
    {
        public override List<PartSpec> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var list = new List<PartSpec>();
            if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("parts は配列で書いてください");
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray) list.Add(JsonSerializer.Deserialize<PartSpec>(ref reader, Json)!);
            return list;
        }
        public override void Write(Utf8JsonWriter writer, List<PartSpec> value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            foreach (var p in value) JsonSerializer.Serialize(writer, p, Json);
            writer.WriteEndArray();
        }
    }
}
