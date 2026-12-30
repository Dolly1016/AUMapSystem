using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>glTF（.gltf と .glb）。形と、基本の色だけを読む。骨や動きは読まない（置いたときの姿勢になる）</summary>
sealed class GltfFile
{
    /// <summary>形の読み方が変わる拡張。これが要るファイルは読めない</summary>
    static readonly string[] Unreadable = ["KHR_draco_mesh_compression", "EXT_meshopt_compression"];

    readonly JsonElement root;
    readonly string directory;
    readonly byte[][] buffers;
    readonly ModelMaterial[] materials;
    readonly ModelFile.Builder build = new();
    static readonly ModelMaterial None = new("surface");

    GltfFile(JsonElement root, byte[]? binary, string directory)
    {
        (this.root, this.directory) = (root, directory);
        if (List("extensionsRequired").Select(e => e.GetString()).FirstOrDefault(e => Unreadable.Contains(e)) is { } extension)
            throw new DrawException($"圧縮した glTF は読めません（{extension}）。圧縮しないで書き出してください");
        buffers = [.. List("buffers").Select(b => b.TryGetProperty("uri", out var uri) ? Uri(uri.GetString()!) : binary ?? throw new FormatException("buffer がありません"))];
        var images = new Dictionary<int, Texture>();
        materials = [.. List("materials").Select((m, i) =>
        {
            string name = m.TryGetProperty("name", out var n) ? n.GetString()! : $"material{i}";
            bool both = m.TryGetProperty("doubleSided", out var d) && d.GetBoolean();
            if (!m.TryGetProperty("pbrMetallicRoughness", out var look)) return new ModelMaterial(name, TwoSided: both);
            SKColor? color = look.TryGetProperty("baseColorFactor", out var f) ? new SKColor(Srgb(f[0].GetSingle()), Srgb(f[1].GetSingle()), Srgb(f[2].GetSingle())) : null;
            Texture? texture = null;
            if (look.TryGetProperty("baseColorTexture", out var t) && Item("textures", t.GetProperty("index").GetInt32()).TryGetProperty("source", out var source))
            {
                int at = source.GetInt32();
                if (!images.TryGetValue(at, out texture)) texture = images[at] = Texture.Of(Image(Item("images", at)));
            }
            return new ModelMaterial(name, color ?? (texture == null ? SKColors.White : null), texture, both);
        })];
    }

    public static ModelFile Read(string path)
    {
        var data = File.ReadAllBytes(path);
        byte[]? binary = null;
        ReadOnlyMemory<byte> json = data;
        if (data.AsSpan().StartsWith("glTF"u8))
        {
            // 12 バイトの見出しの後に、[長さ, 種類, 中身] が並ぶ
            for (int at = 12; at + 8 <= data.Length;)
            {
                int length = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at)), kind = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at + 4));
                if (kind == 0x4E4F534A) json = data.AsMemory(at + 8, length);
                else if (kind == 0x004E4942) binary = data[(at + 8)..(at + 8 + length)];
                at += 8 + length;
            }
        }
        using var document = JsonDocument.Parse(json);
        var file = new GltfFile(document.RootElement, binary, Path.GetDirectoryName(Path.GetFullPath(path))!);
        file.AddScene();
        return file.build.Build();
    }

    void AddScene()
    {
        if (root.TryGetProperty("scenes", out _))
        {
            int scene = root.TryGetProperty("scene", out var s) ? s.GetInt32() : 0;
            if (Item("scenes", scene).TryGetProperty("nodes", out var nodes)) foreach (var node in nodes.EnumerateArray()) AddNode(node.GetInt32(), Matrix4x4.Identity, 0);
        }
        else for (int i = 0; i < List("meshes").Count(); i++) AddMesh(i, Matrix4x4.Identity);
    }

    void AddNode(int index, Matrix4x4 parent, int depth)
    {
        if (depth > 100) throw new FormatException("nodes が輪になっています");
        var node = Item("nodes", index);
        var place = Local(node) * parent;
        if (node.TryGetProperty("name", out var name)) build.Part = name.GetString()!;
        if (node.TryGetProperty("mesh", out var mesh)) AddMesh(mesh.GetInt32(), place);
        if (node.TryGetProperty("children", out var children)) foreach (var child in children.EnumerateArray()) AddNode(child.GetInt32(), place, depth + 1);
    }

    static Matrix4x4 Local(JsonElement node)
    {
        float[]? Numbers(string name) => node.TryGetProperty(name, out var v) ? [.. v.EnumerateArray().Select(x => x.GetSingle())] : null;
        if (Numbers("matrix") is { } m) return new(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]);
        var place = Matrix4x4.Identity;
        if (Numbers("scale") is { } s) place *= Matrix4x4.CreateScale(s[0], s[1], s[2]);
        if (Numbers("rotation") is { } r) place *= Matrix4x4.CreateFromQuaternion(new(r[0], r[1], r[2], r[3]));
        if (Numbers("translation") is { } t) place *= Matrix4x4.CreateTranslation(t[0], t[1], t[2]);
        return place;
    }

    void AddMesh(int index, Matrix4x4 place)
    {
        const int TrianglesMode = 4;
        foreach (var part in Item("meshes", index).GetProperty("primitives").EnumerateArray())
        {
            if (part.TryGetProperty("mode", out var mode) && mode.GetInt32() != TrianglesMode) continue;
            var attributes = part.GetProperty("attributes");
            var material = part.TryGetProperty("material", out var m) ? materials[m.GetInt32()] : None;
            int[] points = [.. Accessor(attributes.GetProperty("POSITION").GetInt32()).Select(p => build.Point(Vector3.Transform(new(p[0], p[1], p[2]), place)))];
            Vector2[]? uvs = attributes.TryGetProperty("TEXCOORD_0", out var uv) ? [.. Accessor(uv.GetInt32()).Select(p => new Vector2(p[0], p[1]))] : null;
            int[] order = part.TryGetProperty("indices", out var i) ? [.. Accessor(i.GetInt32()).Select(p => (int)p[0])] : [.. Enumerable.Range(0, points.Length)];
            // 鏡のように裏返す置き方なら、面の向きも裏返す
            bool mirrored = place.GetDeterminant() < 0;
            ModelCorner Corner(int at) => new(points[order[at]], uvs?[order[at]] ?? default);
            for (int t = 0; t + 2 < order.Length; t += 3) build.Triangle(Corner(t), Corner(mirrored ? t + 2 : t + 1), Corner(mirrored ? t + 1 : t + 2), material);
        }
    }

    /// <summary>数の並び。1 つずつが、点や番号</summary>
    float[][] Accessor(int index)
    {
        var accessor = Item("accessors", index);
        if (accessor.TryGetProperty("sparse", out _)) throw new DrawException("sparse を使った glTF は読めません");
        int count = accessor.GetProperty("count").GetInt32(), type = accessor.GetProperty("componentType").GetInt32();
        int parts = accessor.GetProperty("type").GetString() switch { "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, var other => throw new FormatException($"type {other}") };
        bool normalized = accessor.TryGetProperty("normalized", out var n) && n.GetBoolean();
        var view = Item("bufferViews", accessor.GetProperty("bufferView").GetInt32());
        var (size, most) = type switch { 5120 => (1, 127f), 5121 => (1, 255f), 5122 => (2, 32767f), 5123 => (2, 65535f), 5125 => (4, 1f), 5126 => (4, 1f), _ => throw new FormatException($"componentType {type}") };
        int start = Offset(view) + Offset(accessor), stride = view.TryGetProperty("byteStride", out var step) ? step.GetInt32() : size * parts;
        var data = buffers[view.GetProperty("buffer").GetInt32()];
        return [.. Enumerable.Range(0, count).Select(i => Enumerable.Range(0, parts).Select(k => Value(start + i * stride + k * size)).ToArray())];

        static int Offset(JsonElement e) => e.TryGetProperty("byteOffset", out var o) ? o.GetInt32() : 0;
        float Value(int at)
        {
            var from = data.AsSpan(at);
            float value = type switch
            {
                5120 => (sbyte)from[0], 5121 => from[0], 5122 => BinaryPrimitives.ReadInt16LittleEndian(from), 5123 => BinaryPrimitives.ReadUInt16LittleEndian(from),
                5125 => BinaryPrimitives.ReadUInt32LittleEndian(from), _ => BinaryPrimitives.ReadSingleLittleEndian(from),
            };
            return normalized ? value / most : value;
        }
    }

    byte[] Image(JsonElement image)
    {
        if (image.TryGetProperty("uri", out var uri)) return Uri(uri.GetString()!);
        var view = Item("bufferViews", image.GetProperty("bufferView").GetInt32());
        int start = view.TryGetProperty("byteOffset", out var o) ? o.GetInt32() : 0;
        return buffers[view.GetProperty("buffer").GetInt32()][start..(start + view.GetProperty("byteLength").GetInt32())];
    }

    /// <summary>ファイルの中に埋め込んだデータか、となりのファイル</summary>
    byte[] Uri(string uri) => uri.StartsWith("data:") ? Convert.FromBase64String(uri[(uri.IndexOf(',') + 1)..]) : File.ReadAllBytes(Path.Combine(directory, System.Uri.UnescapeDataString(uri)));

    IEnumerable<JsonElement> List(string name) => root.TryGetProperty(name, out var list) ? list.EnumerateArray() : [];
    JsonElement Item(string list, int index) => root.GetProperty(list)[index];

    /// <summary>光の強さ（0〜1）を、画面の色にする</summary>
    public static byte Srgb(float linear) => (byte)MathF.Round(255 * Math.Clamp(linear <= 0.0031308f ? linear * 12.92f : 1.055f * MathF.Pow(linear, 1 / 2.4f) - 0.055f, 0, 1));
}
