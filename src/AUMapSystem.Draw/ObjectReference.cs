using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AUMapSystem.Core;

namespace AUMapSystem.Draw;

/// <summary>小物の指定に書ける物の一覧。説明は、コードのコメントから作る</summary>
static class ObjectReference
{
    /// <param name="kind">形か模様の種類。null なら、全体と種類の一覧</param>
    public static JsonObject Describe(string? kind)
    {
        var (forms, marks) = (Kinds(typeof(Form)), Kinds(typeof(Mark)));
        if (kind == null)
            return new()
            {
                ["ok"] = true, ["object"] = Members(typeof(ObjectSpec)), ["shade"] = Members(typeof(Shade)),
                ["forms"] = Summaries(forms), ["materials"] = new JsonObject(Surface.Kinds.Select(k => KeyValuePair.Create(k.Name, (JsonNode?)k.Description))), ["marks"] = Summaries(marks), ["everyForm"] = Members(typeof(Form)), ["everyMark"] = Members(typeof(Mark)),
            };
        var type = forms.Concat(marks).FirstOrDefault(k => k.Name == kind).Type
            ?? throw new UsageException($"種類は {string.Join("・", forms.Concat(marks).Select(k => k.Name))} のどれかです: {kind}");
        return new() { ["ok"] = true, ["description"] = MemberText.Of(type), ["members"] = Members(type) };
    }

    static List<(string Name, Type Type)> Kinds(Type root) => root.GetCustomAttributes<JsonDerivedTypeAttribute>().Select(a => ((string)a.TypeDiscriminator!, a.DerivedType)).ToList();

    static JsonObject Summaries(List<(string Name, Type Type)> kinds) => new(kinds.Select(k => KeyValuePair.Create(k.Name, (JsonNode?)MemberText.Of(k.Type))));

    static JsonObject Members(Type type) => new(type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Select(p => KeyValuePair.Create(JsonNamingPolicy.CamelCase.ConvertName(p.Name),
        (JsonNode?)new JsonObject { ["type"] = Name(p.PropertyType), ["required"] = p.IsDefined(typeof(System.Runtime.CompilerServices.RequiredMemberAttribute)), ["description"] = MemberText.Of(p) })));

    static string Name(Type t)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        var item = t.IsArray ? t.GetElementType() : t.IsGenericType ? t.GetGenericArguments()[0] : null;
        if (item != null) return $"[{Name(item)}]";
        return t == typeof(string) ? "string" : t == typeof(bool) ? "bool" : t.IsPrimitive ? "number" : JsonNamingPolicy.CamelCase.ConvertName(t.Name);
    }
}
