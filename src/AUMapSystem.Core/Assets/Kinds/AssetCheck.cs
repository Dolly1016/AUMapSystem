using System.Text.Json;
using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>
/// アセットの定義 1 つの検査: 値の読み取りと、診断の書き方。
/// 無いと使えない値（AUM1216）・値の誤り（AUM1217）・無くても使えるが見た目が欠ける物（AUM1218）
/// </summary>
sealed class AssetCheck(AssetPack pack, AssetItem item, DiagnosticLog log, string file)
{
    public AssetPack Pack => pack;
    public AssetItem Item => item;
    public JsonObject Def => item.Def;
    public string Asset => $"{pack.Id}/{item.Name}";

    public void Add(DiagnosticCode code, string key, object values) => log.Add(code, file, $"/{item.Section}/{item.Key}/{key}", values);
    public void Missing(string key) => Add(DiagnosticCode.AssetValueMissing, key, new { asset = Asset, key });
    public void Invalid(string key) => Invalid(key, Def[key]);
    public void Invalid(string key, JsonNode? value) => Add(DiagnosticCode.AssetValueInvalid, key, new { asset = Asset, key, value = value?.ToJsonString() ?? "" });

    /// <summary>値が書いてあるか（空の文字は、書いていない）</summary>
    public bool Has(string key) => Def[key] is JsonValue v && (!v.TryGetValue<string>(out var s) || s.Trim().Length > 0);

    /// <summary>0 より大きい数。required なら、無いのも誤り</summary>
    public void Positive(string key, bool required = false)
    {
        if (Def[key] == null) { if (required) Missing(key); }
        else if (Def[key].Number() is not > 0) Invalid(key);
    }

    /// <summary>書いてあれば、min 以上 max 以下の数</summary>
    public void Between(string key, double min, double max = double.PositiveInfinity)
    {
        if (Def[key] != null && !(Def[key].Number() is { } v && v >= min && v <= max)) Invalid(key);
    }

    /// <summary>書いてあれば、真偽</summary>
    public void Flag(string key) { if (Def[key] is { } v && v.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False)) Invalid(key); }

    /// <summary>書いてあれば、色</summary>
    public void Color(string key) { if (Def[key] is { } v && !(v.GetValueKind() == JsonValueKind.String && MapColor.TryParse((string?)v, out _))) Invalid(key); }
}
