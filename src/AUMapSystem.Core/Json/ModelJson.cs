using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace AUMapSystem.Core;

/// <summary>入力のデータの JSON の読み書き（型 ⇔ 正規の書式の文字列）</summary>
public static class ModelJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Options)
                                              ?? throw new JsonException(UiText.T("ModelJson.Options.1"));

    /// <summary>JSON の木にする（建物は、書く前に整える。Building.ForSave）</summary>
    public static JsonNode ToNode<T>(T value) => value is Building b
        ? JsonSerializer.SerializeToNode(b.ForSave(), Options)!
        : JsonSerializer.SerializeToNode(value, Options)!;

    /// <summary>正規の書式で書く（DataModel.md の 6 章）</summary>
    public static string Write<T>(T value) => CanonicalJson.Write(ToNode(value));
}

/// <summary>outline: mode が link なら LinkOutline、それ以外（visible / floor / 省略）は VertexOutline</summary>
internal sealed class OutlineConverter : JsonConverter<Outline>
{
    static readonly string[] VertexKeys = { "mode", "vertices", "wallOverrides", "doorSideLines", "wallTopOverlay" };

    public override Outline Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        var obj = JsonNode.Parse(ref r)?.AsObject() ?? throw new JsonException(UiText.T("ModelJson.Read.1"));
        var mode = obj["mode"]?.GetValue<string>();
        if (mode == "link")
            return new LinkOutline
            {
                Ends = obj["ends"]?.Deserialize<List<LinkEnd>>(o) ?? new(), Via = obj["via"]?.Deserialize<List<WorldPoint>>(o), Width = obj["width"]?.GetValue<double>(),
                Corner = obj["corner"]?.GetValue<string>(), CornerSize = obj["cornerSize"]?.GetValue<double>(), Frames = obj["frames"]?.Deserialize<CorridorFrames>(o),
            };
        if (mode is not (null or "visible" or "floor"))
            throw new JsonException(UiText.T("ModelJson.Read.4", new { mode = mode }));
        return new VertexOutline
        {
            ModeValue = mode,
            Vertices = obj["vertices"]?.Deserialize<List<Vertex>>(o) ?? new(),
            WallOverrides = obj["wallOverrides"]?.Deserialize<List<WallOverride>>(o),
            DoorSideLines = obj["doorSideLines"]?.GetValue<bool>(),
            WallTopOverlay = obj["wallTopOverlay"]?.Deserialize<WallTopOverlay>(o),
            Extra = Rest(obj, VertexKeys),
        };
    }

    static Dictionary<string, JsonElement>? Rest(JsonObject obj, string[] known)
    {
        var rest = obj.Where(kv => !known.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => JsonSerializer.SerializeToElement(kv.Value));
        return rest.Count > 0 ? rest : null;
    }

    public override void Write(Utf8JsonWriter w, Outline v, JsonSerializerOptions o)
    {
        w.WriteStartObject();
        v.WriteProperties(w, o);
        w.WriteEndObject();
    }
}

/// <summary>頂点: id（UID）と name は書いてあれば読む。id が無ければ仮の UID（Transient）。書くときは、id が空なら書かない</summary>
public sealed class VertexConverter : JsonConverter<Vertex>
{
    public override Vertex Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        var obj = JsonNode.Parse(ref r)!.AsObject();
        var id = obj["id"]?.GetValue<string>();
        return new Vertex
        {
            Id = string.IsNullOrEmpty(id) ? Uids.New(Uids.Vertex) : id,
            Transient = string.IsNullOrEmpty(id),
            Name = obj["name"]?.GetValue<string>(),
            At = obj["at"].Deserialize<RoomPoint>(o),
            Edge = obj["edge"]?.Deserialize<EdgeProps>(o),
        };
    }

    public override void Write(Utf8JsonWriter w, Vertex v, JsonSerializerOptions o)
    {
        w.WriteStartObject();
        if (!string.IsNullOrEmpty(v.Id)) w.WriteString("id", v.Id);
        if (v.Name != null) w.WriteString("name", v.Name);
        w.WritePropertyName("at"); JsonSerializer.Serialize(w, v.At, o);
        if (v.Edge != null) { w.WritePropertyName("edge"); JsonSerializer.Serialize(w, v.Edge, o); }
        w.WriteEndObject();
    }
}
