using System.Reflection;
using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Drawing;

/// <summary>描くスクリプトで使える命令の一覧。スクリプトに渡すクラスの、小文字で始まる公開の物（説明は、コードのコメント）</summary>
public static class ScriptReference
{
    /// <summary>スクリプトの中での呼び方と、そのクラス</summary>
    static readonly (string Name, Type Type)[] Objects =
    [
        ("g", typeof(ScriptCanvas)), ("path", typeof(ScriptPath)), ("line", typeof(ScriptLine)), ("point", typeof(ScriptPoint)), ("curve", typeof(ScriptCurve)),
        ("pillar", typeof(ScriptPillar)), ("window", typeof(ScriptWindow)), ("frame", typeof(ScriptFrame)), ("fit", typeof(ScriptFit)), ("size", typeof(ScriptSize)),
    ];

    public static JsonObject Describe() => new(Objects.Select(o => KeyValuePair.Create(o.Name, (JsonNode?)new JsonObject { ["description"] = MemberText.Of(o.Type), ["members"] = Members(o.Type) })));

    static JsonObject Members(Type type)
    {
        var members = new JsonObject();
        const BindingFlags Own = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (var p in type.GetProperties(Own).Where(p => char.IsLower(p.Name[0]))) members[p.Name] = Member(Name(p.PropertyType), MemberText.Of(p));
        foreach (var m in type.GetMethods(Own).Where(m => char.IsLower(m.Name[0]) && !m.IsSpecialName))
            members[$"{m.Name}({string.Join(", ", m.GetParameters().Select(Parameter))})"] = Member(Name(m.ReturnType), MemberText.Of(m));
        return members;
    }

    static JsonObject Member(string type, string? description) => new() { ["type"] = type, ["description"] = description };

    static string Parameter(ParameterInfo p) => $"{p.Name}{(p.IsOptional ? "?" : "")}: {Name(p.ParameterType)}{(p is { IsOptional: true, DefaultValue: { } usual } ? $" = {usual}" : "")}";

    static string Name(Type t)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        if (t.IsArray) return $"[{Name(t.GetElementType()!)}]";
        if (Objects.FirstOrDefault(o => o.Type == t).Name is { } known) return known;
        return t == typeof(void) ? "" : t == typeof(double) || t == typeof(int) ? "number" : t == typeof(string) ? "string" : t == typeof(bool) ? "bool"
            : t == typeof(ScriptPaint) ? "paint" : t == typeof(ScriptSpot) ? "{x, y}" : t == typeof(Action) || typeof(Delegate).IsAssignableFrom(t) ? "function" : t.Name == "ObjectInstance" ? "object" : "value";
    }
}
