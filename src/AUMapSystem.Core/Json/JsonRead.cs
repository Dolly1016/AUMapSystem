using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>JSON の値の読み方。無いか、型が違えば null（どちらかを知らせるのは、検査の役目）</summary>
public static class JsonRead
{
    public static string? Text(this JsonNode? node) => node?.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : null;

    /// <summary>プログラムで作った整数の値も読める</summary>
    public static double? Number(this JsonNode? node) =>
        node?.GetValueKind() == JsonValueKind.Number ? double.Parse(node.ToJsonString(), CultureInfo.InvariantCulture) : null;

    public static bool? Flag(this JsonNode? node) => node?.GetValueKind() switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null };

    /// <summary>数の並び（1 つでも数でなければ null）</summary>
    public static double[]? Numbers(this JsonNode? node) =>
        node is JsonArray list && list.Select(Number).ToList() is var numbers && numbers.All(n => n != null) ? [.. numbers.Select(n => n!.Value)] : null;

    /// <summary>点の並び（[[x, y], …]）</summary>
    public static List<(double X, double Y)>? Points(this JsonNode? node) =>
        node is JsonArray list && list.Select(Numbers).ToList() is var points && points.All(p => p is { Length: 2 }) ? points.Select(p => (p![0], p[1])).ToList() : null;
}
