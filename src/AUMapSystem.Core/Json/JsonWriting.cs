using System.Text.Json;

namespace AUMapSystem.Core;

/// <summary>手で書く変換（JsonConverter）で、プロパティを 1 つずつ書くときの書き方</summary>
internal static class JsonWriting
{
    public static void WriteValue<T>(this Utf8JsonWriter w, string key, T value, JsonSerializerOptions o)
    {
        w.WritePropertyName(key);
        JsonSerializer.Serialize(w, value, o);
    }

    /// <summary>null なら、キーごと書かない</summary>
    public static void WriteOptional<T>(this Utf8JsonWriter w, string key, T? value, JsonSerializerOptions o)
    {
        if (value is not null) w.WriteValue(key, value, o);
    }

    /// <summary>読んだときに知らなかったキーを、そのまま書き戻す</summary>
    public static void WriteExtra(this Utf8JsonWriter w, IReadOnlyDictionary<string, JsonElement>? extra)
    {
        foreach (var (key, value) in extra ?? new Dictionary<string, JsonElement>())
        {
            w.WritePropertyName(key);
            value.WriteTo(w);
        }
    }
}
