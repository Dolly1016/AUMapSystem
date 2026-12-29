using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AUMapSystem.Core;

namespace AUMapSystem.Operations;

/// <summary>操作の一覧。[Operation] を付けた型から作るので、操作を足せばここにも出る</summary>
public static class OperationCatalog
{
    static readonly Dictionary<string, Type> ByName = typeof(Operation).Assembly.GetTypes()
        .Where(t => t.GetCustomAttribute<OperationAttribute>() != null).ToDictionary(t => t.GetCustomAttribute<OperationAttribute>()!.Name, StringComparer.Ordinal);

    public static IEnumerable<string> Names => ByName.Keys.Order(StringComparer.Ordinal);

    public static OperationAttribute Of(Operation op) => op.GetType().GetCustomAttribute<OperationAttribute>()!;

    public static IEnumerable<(string Key, PropertyInfo Property)> Arguments(string name) => ModelShape.Keys(ByName[name]);

    /// <summary>JSON の操作を読む（"op"・"as" は除いて渡す）</summary>
    public static Operation Parse(string name, JsonObject arguments)
    {
        if (!ByName.TryGetValue(name, out var type)) throw Unknown(name);
        ModelShape.Check(type, arguments, name);
        foreach (var (key, p) in ModelShape.Keys(type))
            if (Required(p) && arguments[key] == null) throw new OperationException("op.error.missing", new { path = $"{name}.{key}" });
        try { return (Operation)arguments.Deserialize(type, ModelJson.Options)!; }
        catch (Exception e) when (Faults.IsJson(e))
        {
            throw new OperationException("op.error.badValue", new { path = name + ((e as JsonException)?.Path?.TrimStart('$') ?? "") });
        }
    }

    static bool Required(PropertyInfo p) => p.GetCustomAttribute<RequiredMemberAttribute>() != null;

    /// <summary>説明のキー: 操作ごとの物（op.&lt;操作&gt;.&lt;引数&gt;）を先に、無ければ共通の物（op.arg.&lt;引数&gt;）</summary>
    public static string ArgumentText(string name, string key) =>
        UiText.Has($"op.{name}.{key}") ? UiText.T($"op.{name}.{key}") : UiText.T($"op.arg.{key}");

    /// <summary>知らない名前の誤り。同じまとまりの操作か、まとまりの一覧を添える</summary>
    static OperationException Unknown(string name)
    {
        var near = Names.Where(n => n.StartsWith(name.Split('.')[0] + ".", StringComparison.Ordinal)).ToList();
        return new("op.error.unknownOp", new { name, groups = string.Join(", ", near.Count > 0 ? near : Names.Select(n => n.Split('.')[0]).Distinct()) });
    }

    /// <summary>名前か、まとまり（"door" なら door.add・door.set など）に当たる操作。無ければ OperationException</summary>
    public static IEnumerable<string> Matching(string name)
    {
        if (ByName.ContainsKey(name)) return [name];
        var group = Names.Where(n => n.StartsWith(name + ".", StringComparison.Ordinal)).ToList();
        return group.Count > 0 ? group : throw Unknown(name);
    }

    /// <summary>操作の名前と、1 行の説明だけ</summary>
    public static JsonObject Summary(IEnumerable<string> names) => new(names.Select(n => KeyValuePair.Create(n, (JsonNode?)UiText.T($"op.{n}"))));

    /// <summary>操作の説明（引数の型と、型の中身も）</summary>
    public static JsonObject Describe(IEnumerable<string> names)
    {
        var types = new SortedDictionary<string, JsonObject>(StringComparer.Ordinal);
        var ops = new JsonArray();
        foreach (var name in names)
        {
            ops.Add(new JsonObject
            {
                ["op"] = name, ["description"] = UiText.T($"op.{name}"),
                ["arguments"] = new JsonArray(Arguments(name).Select(a => (JsonNode)new JsonObject
                {
                    ["name"] = a.Key, ["type"] = ModelShape.Describe(a.Property.PropertyType, types), ["required"] = Required(a.Property), ["description"] = ArgumentText(name, a.Key),
                }).ToArray()),
            });
        }
        return new JsonObject { ["operations"] = ops, ["types"] = new JsonObject(types.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value))) };
    }
}
