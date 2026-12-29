using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jint;
using Jint.Runtime;

namespace AUMapSystem.Core;

public enum ScriptPropertyType { Number, Color, Choice, Flag, Image, Pattern, Curve, Points }

/// <summary>スクリプトのプロパティ 1 つ</summary>
/// <param name="Default">初めの値（無ければ、値を決めるまで渡さない）</param>
/// <param name="Options">選択肢（値と名前）</param>
public sealed record ScriptProperty(string Key, string Label, ScriptPropertyType Type, JsonNode? Default, double? Min, double? Max, IReadOnlyList<(string Value, string Label)> Options)
{
    public bool Accepts(JsonNode? v) => (Type, v?.GetValueKind()) switch
    {
        (ScriptPropertyType.Number, JsonValueKind.Number) => double.Parse(v!.ToJsonString(), CultureInfo.InvariantCulture) is var d && d >= (Min ?? double.MinValue) && d <= (Max ?? double.MaxValue),
        (ScriptPropertyType.Color, JsonValueKind.String) => MapColor.TryParse((string?)v, out _),
        (ScriptPropertyType.Choice, JsonValueKind.String) => Options.Any(o => o.Value == (string?)v),
        (ScriptPropertyType.Flag, JsonValueKind.True or JsonValueKind.False) => true,
        (ScriptPropertyType.Image or ScriptPropertyType.Pattern, JsonValueKind.String) => (string)v! is { Length: > 0 },
        (ScriptPropertyType.Curve, _) => DrawnCurve.Read(v) != null,
        (ScriptPropertyType.Points, _) => DrawnCurve.Read(v, dots: true) != null,
        _ => false,
    };
}

/// <summary>
/// 描くスクリプトが、ファイルの中の properties に宣言したプロパティ。エディタの欄と、値の検査と、初めの値に使う。
/// <code>
/// const properties = {
///   taper: { label: "底のすぼまり", default: 0.05, min: 0, max: 0.3 },            // 数
///   color: { label: "色", default: "#863647" },                                   // 色（初めの値が無ければ type: "color" と書く）
///   end:   { label: "端", default: "round", options: { round: "丸", flat: "平ら" } },   // 選択肢
///   lit:   { label: "明かり", default: true },                                    // オン・オフ
///   picture: { label: "画像", type: "image" },                                   // 画像（g.image・g.texture・g.slice に渡す）
///   wall:  { label: "素材", type: "pattern" },                                   // 壁のパターン（g.pattern に渡す）
///   tone:  { label: "塗り分けの線", type: "curve" },                              // 使う所に描く線（input.values.tone の path・region。無ければ null）
///   lamps: { label: "明かりの位置", type: "points" },                             // 使う所に打つ点（{x, y} の配列）
/// };
/// </code>
/// 値は、プロパティの初めの値 → アセットの values → 使う所の values の順に重なる
/// </summary>
/// <param name="Items">宣言した順のプロパティ。宣言の無いスクリプトは null（値を検査しない）</param>
/// <param name="Wrong">宣言が正しくないプロパティのキー</param>
public sealed record ScriptProperties(IReadOnlyList<ScriptProperty>? Items, IReadOnlyList<string> Wrong)
{
    static readonly ScriptProperties None = new(null, []);
    /// <summary>読んだスクリプト（中身ごと）</summary>
    static readonly ConcurrentDictionary<string, ScriptProperties> read = new();

    /// <summary>節 section のアセットのプロパティ。スクリプトも画像も無い窓・通路の枠は、標準の描き方のプロパティ</summary>
    public static ScriptProperties Of(AssetPack pack, string section, JsonObject? def) =>
        section == FrameStyle.Section && FileOf(def) == null ? def?["image"] == null && def?["postImage"] == null ? FrameStyle.Standard : new([], []) :
        section == WindowStyle.Section && FileOf(def) == null ? def?["image"] == null ? WindowStyle.Standard : new([], []) : Of(pack, def);

    /// <summary>アセットの定義 def のスクリプトのプロパティ。スクリプトが無いか、実行できなければ（描くときに診断になる）、宣言なし</summary>
    public static ScriptProperties Of(AssetPack pack, JsonObject? def)
    {
        if (FileOf(def) is not { } file || pack.Read(file) is not { } bytes) return None;
        if (read.Count > 500) read.Clear();
        return read.GetOrAdd(Encoding.UTF8.GetString(bytes), source =>
        {
            try { return Read(ScriptEngine.Run(source, file)); }
            catch (Exception e) when (ScriptEngine.IsScriptError(e)) { return None; }
        });
    }

    /// <summary>定義が指すスクリプトのパス</summary>
    public static string? FileOf(JsonObject? def) => def?["script"].Text() is { Length: > 0 } file ? file : null;

    /// <summary>values のうち、宣言があって正しい値だけ</summary>
    public JsonObject? Known(IEnumerable<KeyValuePair<string, JsonNode?>>? values)
    {
        if (values == null) return null;
        var wrong = Invalid(values).ToHashSet();
        return new JsonObject(values.Where(v => !wrong.Contains(v.Key)).Select(v => KeyValuePair.Create(v.Key, v.Value?.DeepClone())));
    }

    /// <summary>アセットに書いた輪郭線の色（正しくなければ null）</summary>
    public static string? LineColor(JsonObject? def) => def?["lineColor"].Text() is { } color && MapColor.TryParse(color, out _) ? color : null;

    /// <summary>スクリプトを実行した後の engine から、宣言を読む</summary>
    public static ScriptProperties Read(Engine engine)
    {
        var json = engine.Evaluate("typeof properties === 'undefined' ? null : JSON.stringify(properties)");
        if (!json.IsString()) return None;
        if (JsonNode.Parse(json.AsString()) is not JsonObject all) return new([], ["properties"]);
        var items = new List<ScriptProperty>();
        var wrong = new List<string>();
        foreach (var (key, node) in all)
            if (node is JsonObject o && One(key, o) is { } p) items.Add(p); else wrong.Add(key);
        return new(items, wrong);
    }

    static ScriptProperty? One(string key, JsonObject o)
    {
        var usual = o["default"];
        ScriptPropertyType? type = o["type"].Text() switch
        {
            "number" => ScriptPropertyType.Number, "color" => ScriptPropertyType.Color, "choice" => ScriptPropertyType.Choice, "flag" => ScriptPropertyType.Flag,
            "image" => ScriptPropertyType.Image, "pattern" => ScriptPropertyType.Pattern,
            "curve" => ScriptPropertyType.Curve, "points" => ScriptPropertyType.Points,
            null when o["type"] == null => o["options"] != null ? ScriptPropertyType.Choice : usual?.GetValueKind() switch
            {
                JsonValueKind.Number => ScriptPropertyType.Number, JsonValueKind.String => ScriptPropertyType.Color, JsonValueKind.True or JsonValueKind.False => ScriptPropertyType.Flag, _ => null,
            },
            _ => null,
        };
        if (type is not { } t) return null;
        var options = (o["options"] as JsonObject)?.Where(x => x.Value?.GetValueKind() == JsonValueKind.String).Select(x => (x.Key, (string)x.Value!)).ToList() ?? [];
        var p = new ScriptProperty(key, o["label"].Text() ?? key, t, usual?.DeepClone(), o["min"].Number(), o["max"].Number(), options);
        return (usual == null || p.Accepts(usual)) && (t != ScriptPropertyType.Choice || options.Count > 0) ? p : null;
    }

    /// <summary>初めの値に、layers（アセットの values、使う所の values）を順に重ねる</summary>
    public JsonObject Merge(params JsonObject?[] layers)
    {
        var o = new JsonObject((Items ?? []).Where(p => p.Default != null).Select(p => KeyValuePair.Create(p.Key, (JsonNode?)p.Default!.DeepClone())));
        foreach (var layer in layers)
            foreach (var (k, v) in layer ?? []) o[k] = v?.DeepClone();
        return o;
    }

    /// <summary>values のうち、宣言に無いか、値が合わないキー</summary>
    public IEnumerable<string> Invalid(IEnumerable<KeyValuePair<string, JsonNode?>>? values) =>
        Items == null ? [] : (values ?? []).Where(x => Items.FirstOrDefault(p => p.Key == x.Key)?.Accepts(x.Value) != true).Select(x => x.Key);
}

/// <summary>スクリプトを動かす所。ファイル・通信・.NET の型には触れない。文の数と記憶域に上限があり、同じ入力なら必ず同じ結果になる（Math.random と時刻は使えない）</summary>
public static class ScriptEngine
{
    const int MaxStatements = 5_000_000;
    const long MaxMemory = 128L << 20;

    /// <summary>スクリプトを実行する（関数と定数を決める所まで）</summary>
    public static Engine Run(string source, string file)
    {
        var engine = new Engine(o =>
        {
            o.MaxStatements(MaxStatements); o.LimitMemory(MaxMemory); o.LimitRecursion(200); o.TimeoutInterval(TimeSpan.FromSeconds(20)); o.Strict();
            o.Interop.AllowGetType = false; o.Interop.AllowSystemReflection = false;
        });
        engine.Execute("delete Math.random; delete globalThis.Date;", "setup");
        engine.Execute(source, file);
        return engine;
    }

    /// <summary>スクリプトの間違いで起きる例外か</summary>
    public static bool IsScriptError(Exception e) =>
        e is TimeoutException or JintException or Acornima.ParseErrorException or InvalidCastException or ArgumentException or InvalidOperationException or NullReferenceException;
}
