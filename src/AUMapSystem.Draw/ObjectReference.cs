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
                ["ok"] = true, ["object"] = Everything(typeof(ObjectSpec)), ["shade"] = Members(typeof(Shade)),
                ["forms"] = Summaries(forms), ["materials"] = Materials(), ["marks"] = Summaries(marks), ["everyForm"] = Everything(typeof(Form)), ["everyMark"] = Members(typeof(Mark)),
            };
        var type = forms.Concat(marks).FirstOrDefault(k => k.Name == kind).Type
            ?? throw new UsageException($"種類は {string.Join("・", forms.Concat(marks).Select(k => k.Name))} のどれかです: {kind}");
        return new() { ["ok"] = true, ["description"] = MemberText.Of(type), ["members"] = Members(type) };
    }

    /// <param name="kind">立体の種類。null なら、全体と種類の一覧</param>
    public static JsonObject DescribeSolids(string? kind)
    {
        var solids = Kinds(typeof(Solid));
        if (kind == null)
            return new()
            {
                ["ok"] = true, ["model"] = Everything(typeof(ModelSpec)), ["view"] = Members(typeof(View)), ["solids"] = Summaries(solids), ["everySolid"] = Everything(typeof(Solid)),
                ["materials"] = Materials(), ["marks"] = Summaries(Kinds(typeof(Mark))),
            };
        var type = solids.FirstOrDefault(k => k.Name == kind).Type ?? throw new UsageException($"立体の種類は {string.Join("・", solids.Select(k => k.Name))} のどれかです: {kind}");
        return new() { ["ok"] = true, ["description"] = MemberText.Of(type), ["members"] = Members(type) };
    }

    static JsonObject Materials() => new(Surface.Kinds.Select(k => KeyValuePair.Create(k.Name, (JsonNode?)k.Description)));

    static List<(string Name, Type Type)> Kinds(Type root) => root.GetCustomAttributes<JsonDerivedTypeAttribute>().Select(a => ((string)a.TypeDiscriminator!, a.DerivedType)).ToList();

    static JsonObject Summaries(List<(string Name, Type Type)> kinds) => new(kinds.Select(k => KeyValuePair.Create(k.Name, (JsonNode?)MemberText.Of(k.Type))));

    /// <summary>受け継いだ項目も含めた、すべての項目</summary>
    static JsonObject Everything(Type type)
    {
        var members = Members(type);
        for (var from = type.BaseType; from != null && from != typeof(object); from = from.BaseType)
            foreach (var (name, about) in Members(from)) members.TryAdd(name, about?.DeepClone());
        return members;
    }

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
