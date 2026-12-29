using System.Text.Json;
using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Editor;

/// <summary>操作（aumap-cli の JSON）を短く書く</summary>
public static class Ops
{
    public static JsonObject Of(params (string Key, JsonNode? Value)[] items) => new(items.Select(i => KeyValuePair.Create(i.Key, i.Value)));

    public static JsonObject Op(string name, params (string Key, JsonNode? Value)[] items) => Of([("op", name), .. items]);

    public static JsonArray List(IEnumerable<string> items) => new(items.Select(i => (JsonNode)i).ToArray());

    /// <summary>モデルの値を、入力のファイルと同じ書き方にする</summary>
    public static JsonNode? Value<T>(T value) => JsonSerializer.SerializeToNode(value, ModelJson.Options);
}
