using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>
/// 正規の書式（DataModel.md の 6 章）の JSON を書く:
///   インデント 2。配列・オブジェクトは、1 行に書いて（字下げと同じ行の前の文字を含めて）120 文字に収まれば 1 行、収まらなければ 1 要素 1 行。
///   1 行の中は ", " と ": " で区切る。数は最短の表し方（整数は整数で、指数は 1e-05 のように）。文字列は ASCII 以外をそのまま書く
/// </summary>
public static class CanonicalJson
{
    public const int Width = 120;

    public static string Write(JsonNode? node)
    {
        var sb = new StringBuilder();
        Format(sb, node, 0, 0);
        sb.Append('\n');
        return sb.ToString();
    }

    static void Format(StringBuilder sb, JsonNode? v, int indent, int lead)
    {
        if (v is JsonObject o && o.Count > 0 || v is JsonArray a && a.Count > 0)
        {
            var flat = Inline(v);
            if (flat.Length + indent + lead <= Width) { sb.Append(flat); return; }
            var pad = new string(' ', indent + 2);
            if (v is JsonObject obj)
            {
                sb.Append("{\n");
                int i = 0;
                foreach (var (k, x) in obj)
                {
                    var key = Str(k) + ": ";
                    sb.Append(pad).Append(key);
                    Format(sb, x, indent + 2, key.Length);
                    sb.Append(++i < obj.Count ? ",\n" : "\n");
                }
                sb.Append(' ', indent).Append('}');
            }
            else
            {
                var arr = (JsonArray)v!;
                sb.Append("[\n");
                for (int i = 0; i < arr.Count; i++)
                {
                    sb.Append(pad);
                    Format(sb, arr[i], indent + 2, 0);
                    sb.Append(i + 1 < arr.Count ? ",\n" : "\n");
                }
                sb.Append(' ', indent).Append(']');
            }
            return;
        }
        sb.Append(Inline(v));
    }

    static string Inline(JsonNode? v)
    {
        switch (v)
        {
            case null: return "null";
            case JsonObject o:
                return "{" + string.Join(", ", o.Select(kv => Str(kv.Key) + ": " + Inline(kv.Value))) + "}";
            case JsonArray a:
                return "[" + string.Join(", ", a.Select(Inline)) + "]";
            case JsonValue jv:
                var el = jv.TryGetValue<JsonElement>(out var e) ? e : JsonDocument.Parse(jv.ToJsonString()).RootElement;
                return el.ValueKind switch
                {
                    JsonValueKind.String => Str(el.GetString()!),
                    JsonValueKind.Number => Number(el),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    _ => "null",
                };
        }
        return "null";
    }

    /// <summary>数: 整数で書かれていれば整数、そうでなければ最短で元に戻る表し方</summary>
    public static string Number(JsonElement el)
    {
        if (el.TryGetInt64(out var l)) return l.ToString(CultureInfo.InvariantCulture);
        return Number(el.GetDouble());
    }

    public static string Number(double d)
    {
        if (d == Math.Floor(d) && Math.Abs(d) < 1e15) return ((long)d).ToString(CultureInfo.InvariantCulture);
        var s = d.ToString("R", CultureInfo.InvariantCulture);
        int e = s.IndexOf('E');
        if (e < 0) return s;
        var mant = s[..e];
        var exp = int.Parse(s[(e + 1)..], CultureInfo.InvariantCulture);
        return mant + "e" + (exp < 0 ? "-" : "+") + Math.Abs(exp).ToString("00", CultureInfo.InvariantCulture);
    }

    /// <summary>文字列: " \ と制御文字だけを書き換える</summary>
    public static string Str(string s)
    {
        var sb = new StringBuilder(s.Length + 2).Append('"');
        foreach (var c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        return sb.Append('"').ToString();
    }

    static JsonElement Element(JsonValue v) => v.TryGetValue<JsonElement>(out var e) ? e : JsonDocument.Parse(v.ToJsonString()).RootElement;

    /// <summary>意味が同じか（キーの順・数の書き方を問わない）</summary>
    public static bool SemanticEquals(JsonNode? a, JsonNode? b)
    {
        switch (a, b)
        {
            case (null, null): return true;
            case (JsonObject x, JsonObject y):
                return x.Count == y.Count && x.All(kv => y.ContainsKey(kv.Key) && SemanticEquals(kv.Value, y[kv.Key]));
            case (JsonArray x, JsonArray y):
                return x.Count == y.Count && x.Zip(y).All(p => SemanticEquals(p.First, p.Second));
            case (JsonValue x, JsonValue y):
                var ex = Element(x); var ey = Element(y);
                if (ex.ValueKind == JsonValueKind.Number && ey.ValueKind == JsonValueKind.Number) return ex.GetDouble() == ey.GetDouble();
                if (ex.ValueKind == JsonValueKind.String && ey.ValueKind == JsonValueKind.String) return ex.GetString() == ey.GetString();   // エスケープの書き方によらない
                return ex.ValueKind == ey.ValueKind && ex.GetRawText() == ey.GetRawText();
        }
        return false;
    }
}
