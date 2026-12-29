using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AUMapSystem.Core;

namespace AUMapSystem.Operations;

/// <summary>
/// 設定の一部だけの変更（操作の set）。書いたキーだけを変え、書かないキーは今のまま（並びと、曲線・形は丸ごと置き換える）。null は「書かない」（既定）に戻す。
/// ただし null に「無し」の意味がある値（外壁のパターンなど）では null を書く。これを既定に戻すのは、操作の clear
/// </summary>
[JsonConverter(typeof(PatchConverterFactory))]
public sealed class Patch<T>(JsonObject json) where T : class
{
    public bool Has(string key) => json.ContainsKey(key);

    public T Apply(T current, IEnumerable<string>? clear = null)
    {
        var merged = JsonSerializer.SerializeToNode(current, ModelJson.Options)!.AsObject();
        Merge(typeof(T), merged, json);
        foreach (var path in clear ?? []) Clear(merged, path);
        return merged.Deserialize<T>(ModelJson.Options)!;
    }

    static void Merge(Type type, JsonObject target, JsonObject patch)
    {
        var keys = ModelShape.IsRecord(type) ? ModelShape.Keys(type).ToDictionary(k => k.Key, k => k.Property.PropertyType) : null;
        foreach (var (key, value) in patch)
        {
            var kt = keys?.GetValueOrDefault(key);
            if (value == null && !(kt != null && ModelShape.NullHasMeaning(kt))) target.Remove(key);
            else if (value is JsonObject o && target[key] is JsonObject inner && kt != null && ModelShape.Mergeable(kt)) Merge(ModelShape.Unwrap(kt), inner, o);
            else target[key] = value?.DeepClone();
        }
    }

    static void Clear(JsonObject target, string path)
    {
        var parts = path.Split('.');
        foreach (var p in parts[..^1])
            if (target[p] is JsonObject inner) target = inner;
            else return;   // もともと書いていない
        target.Remove(parts[^1]);
    }
}

sealed class PatchConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type t) => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Patch<>);
    public override JsonConverter CreateConverter(Type t, JsonSerializerOptions o) =>
        (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(t.GetGenericArguments()[0]))!;

    sealed class Converter<T> : JsonConverter<Patch<T>> where T : class
    {
        public override Patch<T> Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => new(JsonNode.Parse(ref r)!.AsObject());
        public override void Write(Utf8JsonWriter w, Patch<T> v, JsonSerializerOptions o) => throw new NotSupportedException();
    }
}
