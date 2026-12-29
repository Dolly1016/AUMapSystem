using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AUMapSystem.Core;

/// <summary>建物基準の座標の点（JSON では [x, y]）</summary>
[JsonConverter(typeof(RoomPointConverter))]
public readonly record struct RoomPoint(double X, double Y)
{
    public WorldPoint Place(WorldPoint origin) => new(origin.X + X, origin.Y + Y);
    public override string ToString() => $"({X.ToString(CultureInfo.InvariantCulture)}, {Y.ToString(CultureInfo.InvariantCulture)})";
}

/// <summary>ワールド座標の点（JSON では [x, y]）。建物基準の点とは型で分ける（混ぜるとコンパイルで止まる）</summary>
[JsonConverter(typeof(WorldPointConverter))]
public readonly record struct WorldPoint(double X, double Y)
{
    public override string ToString() => $"({X.ToString(CultureInfo.InvariantCulture)}, {Y.ToString(CultureInfo.InvariantCulture)})";
}

/// <summary>ずれ（JSON では [dx, dy]）</summary>
[JsonConverter(typeof(OffsetConverter))]
public readonly record struct Offset(double X, double Y);

internal static class PairJson
{
    public static (double, double) Read(ref Utf8JsonReader r)
    {
        if (r.TokenType != JsonTokenType.StartArray) throw new JsonException(UiText.T("Values.static.1"));
        r.Read(); double x = r.GetDouble();
        r.Read(); double y = r.GetDouble();
        r.Read();
        if (r.TokenType != JsonTokenType.EndArray) throw new JsonException(UiText.T("Values.static.2"));
        return (x, y);
    }

    public static void Write(Utf8JsonWriter w, double x, double y)
    {
        w.WriteStartArray(); w.WriteNumberValue(x); w.WriteNumberValue(y); w.WriteEndArray();
    }
}

internal sealed class RoomPointConverter : JsonConverter<RoomPoint>
{
    public override RoomPoint Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) { var (x, y) = PairJson.Read(ref r); return new(x, y); }
    public override void Write(Utf8JsonWriter w, RoomPoint v, JsonSerializerOptions o) => PairJson.Write(w, v.X, v.Y);
}

internal sealed class WorldPointConverter : JsonConverter<WorldPoint>
{
    public override WorldPoint Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) { var (x, y) = PairJson.Read(ref r); return new(x, y); }
    public override void Write(Utf8JsonWriter w, WorldPoint v, JsonSerializerOptions o) => PairJson.Write(w, v.X, v.Y);
}

/// <summary>外壁の上書きの範囲の端: 割合（数）かドアの名前（文字列）</summary>
internal sealed class RangePointConverter : JsonConverter<RangePoint>
{
    public override RangePoint Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => r.TokenType switch
    {
        JsonTokenType.Number => RangePoint.Of(r.GetDouble()),
        JsonTokenType.String => RangePoint.OfDoor(r.GetString()!),
        _ => throw new JsonException(UiText.T("Values.Read.1")),
    };

    public override void Write(Utf8JsonWriter w, RangePoint v, JsonSerializerOptions o)
    {
        if (v.Door != null) w.WriteStringValue(v.Door);
        else JsonSerializer.Serialize(w, v.Fraction ?? 0, o);
    }
}

/// <summary>マップのタスク: "パック/名前" か {"task", "startAt"}</summary>
internal sealed class TaskRefConverter : JsonConverter<TaskRef>
{
    public override TaskRef Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        if (r.TokenType == JsonTokenType.String) return new TaskRef { Task = r.GetString()! };
        if (r.TokenType != JsonTokenType.StartObject) throw new JsonException(UiText.T("Values.Read.2"));
        string? task = null, startAt = null, minigame = null, taskType = null;
        while (r.Read() && r.TokenType != JsonTokenType.EndObject)
        {
            var name = r.GetString(); r.Read();
            switch (name)
            {
                case "task": task = r.GetString(); break;
                case "startAt": startAt = r.TokenType == JsonTokenType.Null ? null : r.GetString(); break;
                case "minigame": minigame = r.TokenType == JsonTokenType.Null ? null : r.GetString(); break;
                case "taskType": taskType = r.TokenType == JsonTokenType.Null ? null : r.GetString(); break;
                default: throw new JsonException(UiText.T("Values.Read.3", new { name = name }));
            }
        }
        return new TaskRef { Task = task ?? throw new JsonException(UiText.T("Values.Read.4")), StartAt = startAt, Minigame = minigame, TaskType = taskType };
    }

    public override void Write(Utf8JsonWriter w, TaskRef v, JsonSerializerOptions o)
    {
        if ((v.StartAt ?? v.Minigame ?? v.TaskType) == null) { w.WriteStringValue(v.Task); return; }
        w.WriteStartObject(); w.WriteString("task", v.Task);
        if (v.StartAt != null) w.WriteString("startAt", v.StartAt);
        if (v.Minigame != null) w.WriteString("minigame", v.Minigame);
        if (v.TaskType != null) w.WriteString("taskType", v.TaskType);
        w.WriteEndObject();
    }
}

internal sealed class OffsetConverter : JsonConverter<Offset>
{
    public override Offset Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) { var (x, y) = PairJson.Read(ref r); return new(x, y); }
    public override void Write(Utf8JsonWriter w, Offset v, JsonSerializerOptions o) => PairJson.Write(w, v.X, v.Y);
}

/// <summary>
/// 「書かない」「null を書く」「値を書く」を区別する値（例: 外壁のパターン。書かなければスタイルの既定、null なら外壁を描かない）。
/// 使う所では [JsonIgnore(Condition = WhenWritingDefault)] を付ける（書かないときは出さない）
/// </summary>
[JsonConverter(typeof(MaybeConverterFactory))]
public readonly record struct Maybe<T>(bool IsSet, T? Value)
{
    public static Maybe<T> Unset => default;
    public static Maybe<T> Of(T? value) => new(true, value);
    public T? Or(T? fallback) => IsSet ? Value : fallback;
}

internal sealed class MaybeConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type t) => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Maybe<>);

    public override JsonConverter CreateConverter(Type t, JsonSerializerOptions o) =>
        (JsonConverter)Activator.CreateInstance(typeof(MaybeConverter<>).MakeGenericType(t.GetGenericArguments()[0]))!;

    private sealed class MaybeConverter<T> : JsonConverter<Maybe<T>>
    {
        public override bool HandleNull => true;

        public override Maybe<T> Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) =>
            r.TokenType == JsonTokenType.Null ? Maybe<T>.Of(default) : Maybe<T>.Of(JsonSerializer.Deserialize<T>(ref r, o));

        public override void Write(Utf8JsonWriter w, Maybe<T> v, JsonSerializerOptions o)
        {
            if (v.Value is null) w.WriteNullValue();
            else JsonSerializer.Serialize(w, v.Value, o);
        }
    }
}
