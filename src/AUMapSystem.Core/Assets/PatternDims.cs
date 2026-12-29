using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>
/// パターンの次元（差分の軸）。次元は名前と値の並びを持つセレクター（例 Wetness: Dry / Grout Wet / Soaked）。
/// ツールが前もって作る次元は Shadow（影）と Alt で、どちらも値は Off・On。ほかの次元はアセットの開発者が名前を付けて足す。
///
/// パターンの定義:
/// <code>
/// "dimensions": [ { "name": "Shadow", "values": ["Off", "On"] }, { "name": "Wetness", "values": ["Dry", "Grout Wet", "Soaked"] } ],
/// "textures":   [ { "at": ["On", "Soaked"], "image": … },     上から順に見て、条件を満たす最初の画像を使う（優先順位）
///                 { "at": ["On", null], "image": … },         null は Don't Care（どの値でもよい）。後ろの次元を書かなければ Don't Care
///                 { "at": [], "image": … } ],                 全部 Don't Care は「デフォルト」。いつも一番下に置く
/// "default":    ["Off", "Dry"]                                 建物が値を書かなかったときの状態（書かなければ、次元ごとに最初の値）
/// </code>
/// 古い形も読む: dimensions が名前だけの並び（値は textures の at から）。次元 Light（Lit・Shadow）は、Shadow（Off・On）と読み替える
/// （ゲームの床・壁のパック、建物の壁の影・床の差分、マスクの PSD のレイヤー名「Light=Shadow」）
/// </summary>
public static class PatternDims
{
    public const string Shadow = "Shadow", Alt = "Alt", Off = "Off", On = "On";

    /// <summary>ツールが前もって作る次元</summary>
    public static readonly (string Name, string[] Values)[] Builtins = { (Shadow, new[] { Off, On }), (Alt, new[] { Off, On }) };

    /// <summary>ツールが前もって作る次元か</summary>
    public static bool IsBuiltin(string name) => Builtins.Any(b => Names.Same(b.Name, name));

    /// <summary>次元の名前の読み替え（Light → Shadow）</summary>
    public static string Dimension(string name) => Names.Same(name, "Light") ? Shadow : name;

    /// <summary>次元 dim の値の読み替え（Light の Lit → Off、Shadow → On）。dim は書いたままの名前</summary>
    public static string Value(string dim, string value) =>
        !Names.Same(dim, "Light") ? value : Names.Same(value, "Lit") ? Off : Names.Same(value, "Shadow") ? On : value;

    /// <summary>次元の定義（名前と値）</summary>
    public sealed record Dim(string Name, List<string> Values);

    /// <summary>画像 1 つ: 次元ごとの条件（値。null は Don't Care）と画像（無ければ null）</summary>
    public sealed record Texture(List<string?> At, string? Image)
    {
        /// <summary>全部 Don't Care（デフォルト）</summary>
        public bool IsDefault => At.All(a => a == null);
    }

    /// <summary>読んだパターンの定義（読み替えた後）。Textures は優先順（デフォルトは一番下）</summary>
    public sealed record Definition(List<Dim> Dims, List<Texture> Textures, List<string>? Default)
    {
        /// <summary>値を書かなかったときの画像: 状態（default か、次元ごとに最初の値）の条件を満たす最初の物。無ければ null</summary>
        public Texture? Usual
        {
            get
            {
                var state = Default ?? Dims.Select(d => d.Values.FirstOrDefault() ?? "").ToList();
                return Textures.FirstOrDefault(t => t.At.Select((a, k) => a == null || k < state.Count && Names.Same(a, state[k])).All(x => x));
            }
        }
    }

    /// <summary>パターンの定義を読む（textures が無ければ null。image だけのパターン）</summary>
    public static Definition? Read(JsonObject? def)
    {
        if (def?["textures"] is not JsonArray tex) return null;
        var raw = def["dimensions"] is JsonArray da ? da.ToList() : new List<JsonNode?>();
        var written = raw.Select(n => n is JsonObject o ? o["name"]?.GetValue<string>() ?? "" : n?.GetValue<string>() ?? "").ToList();
        var dims = written.Select(w => new Dim(Dimension(w), new List<string>())).ToList();
        for (int i = 0; i < dims.Count; i++)
        {
            if (raw[i] is JsonObject o && o["values"] is JsonArray vs)
                foreach (var v in vs) Add(dims[i].Values, Value(written[i], v!.GetValue<string>()));
            else if (Builtins.FirstOrDefault(b => Names.Same(b.Name, dims[i].Name)) is { Name: not null } b)
                foreach (var v in b.Values) Add(dims[i].Values, v);
        }
        var textures = new List<Texture>();
        foreach (var t in tex)
        {
            var at = new List<string?>();
            if (t?["at"] is JsonArray a) at.AddRange(a.Select((x, i) => x == null ? null : i < written.Count ? Value(written[i], x.GetValue<string>()) : x.GetValue<string>()));
            else if (t?["at"] is JsonValue one) at.Add(written.Count > 0 ? Value(written[0], one.GetValue<string>()) : one.GetValue<string>());
            while (at.Count < dims.Count) at.Add(null);
            for (int i = 0; i < Math.Min(at.Count, dims.Count); i++) if (at[i] is { } v) Add(dims[i].Values, v);   // 古い形: 値は at から
            textures.Add(new Texture(at, t?["image"]?.GetValue<string>()));
        }
        // デフォルト（全部 Don't Care）は一番下
        textures = textures.Where(x => !x.IsDefault).Concat(textures.Where(x => x.IsDefault)).ToList();
        List<string>? dflt = def["default"] switch
        {
            JsonArray a => a.Select((x, i) => i < written.Count ? Value(written[i], x!.GetValue<string>()) : x!.GetValue<string>()).ToList(),
            JsonValue v => new() { written.Count > 0 ? Value(written[0], v.GetValue<string>()) : v.GetValue<string>() },
            _ => null,
        };
        return new Definition(dims, textures, dflt);
    }

    static void Add(List<string> values, string v) { if (!values.Any(x => Names.Same(x, v))) values.Add(v); }

    /// <summary>
    /// 定義を書く（新しい形）。textures は優先順で、デフォルトは一番下に置く。default は書いてあれば残す
    /// </summary>
    public static void Write(JsonObject def, Definition d)
    {
        def["dimensions"] = new JsonArray(d.Dims.Select(x => (JsonNode)new JsonObject { ["name"] = x.Name, ["values"] = new JsonArray(x.Values.Select(v => (JsonNode)JsonValue.Create(v)!).ToArray()) }).ToArray());
        var ordered = d.Textures.Where(x => !x.IsDefault).Concat(d.Textures.Where(x => x.IsDefault));
        def["textures"] = new JsonArray(ordered.Select(t =>
        {
            var o = new JsonObject { ["at"] = new JsonArray(t.At.Select(a => a == null ? null : (JsonNode)JsonValue.Create(a)!).ToArray()) };
            if (t.Image != null) o["image"] = t.Image;
            return (JsonNode)o;
        }).ToArray());
        if (d.Default != null) def["default"] = new JsonArray(d.Default.Select(v => (JsonNode)JsonValue.Create(v)!).ToArray());
        else def.Remove("default");
    }
}
