using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AUMapSystem.Core;

namespace AUMapSystem.Operations;

/// <summary>
/// データの型の形。操作の引数の JSON を、型と突き合わせて確かめる（知らないキーを場所付きで断る）のと、
/// 引数の説明（aumap-cli ops）を型から作るのに使う
/// </summary>
public static class ModelShape
{
    /// <summary>自分の書式で読み書きする型の、書き方</summary>
    static readonly Dictionary<Type, string> Written = new()
    {
        [typeof(string)] = "string", [typeof(bool)] = "bool", [typeof(int)] = "int", [typeof(double)] = "number",
        [typeof(RoomPoint)] = "[x, y]", [typeof(WorldPoint)] = "[x, y]", [typeof(Offset)] = "[dx, dy]",
        [typeof(RangePoint)] = "number | door", [typeof(TaskRef)] = "\"pack/UID\" | {task, startAt, minigame, taskType}",
        [typeof(JsonNode)] = "json", [typeof(JsonObject)] = "{…}",
    };

    /// <summary>書き方をどれか 1 つ選ぶ型。一部だけの変更でも、混ぜずに丸ごと置き換える</summary>
    static readonly Type[] OneOf = [typeof(Curve), typeof(ShapeSpec), typeof(PillarShape)];

    /// <summary>一部だけの変更で、中のキーごとに合わせる型か（そうでなければ丸ごと置き換える）</summary>
    public static bool Mergeable(Type type) => Unwrap(type) is var t && !OneOf.Contains(t) && (IsRecord(t) || IsMap(t));

    /// <summary>型のキー（JSON の名前 → プロパティ）</summary>
    public static IEnumerable<(string Key, PropertyInfo Property)> Keys(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.SetMethod != null && p.GetCustomAttribute<JsonExtensionDataAttribute>() == null
                && p.GetCustomAttribute<JsonIgnoreAttribute>() is null or { Condition: not JsonIgnoreCondition.Always })
            .Select(p => (JsonNamingPolicy.CamelCase.ConvertName(p.Name), p));

    /// <summary>省略できる・一部だけなどの包みを外した型</summary>
    public static Type Unwrap(Type t) =>
        Nullable.GetUnderlyingType(t) ?? (t.IsGenericType && (t.GetGenericTypeDefinition() == typeof(Maybe<>) || t.GetGenericTypeDefinition() == typeof(Patch<>)) ? t.GetGenericArguments()[0] : t);

    /// <summary>null に「無し」の意味がある（書かないのとは違う）値か</summary>
    public static bool NullHasMeaning(Type t) => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Maybe<>);

    static Type? Element(Type t) =>
        t.IsArray ? t.GetElementType() : t != typeof(string) && !IsMap(t) && typeof(IEnumerable).IsAssignableFrom(t) && t.IsGenericType ? t.GetGenericArguments()[0] : null;

    static bool IsMap(Type t) => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Dictionary<,>);

    /// <summary>キーを持つ型（レコード）か</summary>
    public static bool IsRecord(Type type) { var t = Unwrap(type); return !Written.ContainsKey(t) && Element(t) == null && !IsMap(t); }

    /// <summary>json のキーが型に合うかを確かめる。合わなければ OperationException（path はその場所）</summary>
    public static void Check(Type type, JsonNode? json, string path)
    {
        var t = Unwrap(type);
        if (json == null || Written.ContainsKey(t)) return;   // 値の形は、読むときに確かめる
        if (Element(t) is { } element)
        {
            if (json is not JsonArray array) throw new OperationException("op.error.notArray", new { path });
            for (int i = 0; i < array.Count; i++) Check(element, array[i], $"{path}[{i}]");
            return;
        }
        if (json is not JsonObject o) throw new OperationException("op.error.notObject", new { path });
        if (IsMap(t))
        {
            foreach (var (k, v) in o) Check(t.GetGenericArguments()[1], v, $"{path}.{k}");
            return;
        }
        var keys = Keys(t).ToDictionary(x => x.Key, x => x.Property);
        foreach (var (k, v) in o)
        {
            if (!keys.TryGetValue(k, out var property)) throw new OperationException("op.error.unknownKey", new { path = $"{path}.{k}", keys = string.Join(", ", keys.Keys) });
            Check(property.PropertyType, v, $"{path}.{k}");
            CheckText(property, v, $"{path}.{k}");
        }
    }

    /// <summary>使える値の決まっている文字と、色（並びなら、その 1 つずつ）</summary>
    static void CheckText(PropertyInfo property, JsonNode? json, string path)
    {
        if (json is JsonArray list) { for (int i = 0; i < list.Count; i++) CheckText(property, list[i], $"{path}[{i}]"); return; }
        if (json.Text() is not { } text) return;   // 文字でなければ、読むときに断る
        if (property.GetCustomAttribute<ChoicesAttribute>() is { } choices && !choices.Values.Contains(text))
            throw new OperationException("op.error.choice", new { path, value = text, values = string.Join(", ", choices.Values) });
        if (property.GetCustomAttribute<ColorValueAttribute>() != null && !MapColor.TryParse(text, out _)) throw new OperationException("op.error.color", new { path, value = text });
    }

    /// <summary>型の書き方。キーを持つ型は名前で書き、types にその中身を足す</summary>
    public static string Describe(Type type, IDictionary<string, JsonObject> types)
    {
        var t = Unwrap(type);
        var nullable = NullHasMeaning(type) ? " | null" : "";
        if (Written.TryGetValue(t, out var w)) return w + nullable;
        if (Element(t) is { } element) return Describe(element, types) + "[]" + nullable;
        if (IsMap(t)) return "{string: " + Describe(t.GetGenericArguments()[1], types) + "}" + nullable;
        if (!types.ContainsKey(t.Name))
        {
            var fields = new JsonObject();
            types[t.Name] = MemberText.Of(t) is { } about ? new() { ["description"] = about, ["fields"] = fields } : new() { ["fields"] = fields };   // 先に入れて、自分を指す型でも終わるようにする
            foreach (var (key, p) in Keys(t)) fields[key] = Field(p, Describe(p.PropertyType, types));
        }
        return t.Name + nullable;
    }

    static JsonObject Field(PropertyInfo p, string type)
    {
        var o = new JsonObject { ["type"] = p.GetCustomAttribute<ColorValueAttribute>() != null ? "\"#RRGGBB\"" : type };
        if (p.GetCustomAttribute<ChoicesAttribute>() is { } choices) o["values"] = new JsonArray(choices.Values.Select(v => (JsonNode?)v).ToArray());
        o["description"] = MemberText.Of(p);
        return o;
    }
}
