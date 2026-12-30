using System.Globalization;
using System.Numerics;
using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>OBJ と、その色（MTL）</summary>
static class ObjFile
{
    static readonly ModelMaterial None = new("surface");

    public static ModelFile Read(string path)
    {
        var (build, points, uvs) = (new ModelFile.Builder(), new List<int>(), new List<Vector2>());
        var materials = new Dictionary<string, ModelMaterial>();
        var material = None;
        foreach (var line in File.ReadLines(path))
            switch (Words(line))
            {
                case ["v", var x, var y, var z, ..]: points.Add(build.Point(new(Number(x), Number(y), Number(z)))); break;
                case ["vt", var u, var v, ..]: uvs.Add(new(Number(u), 1 - Number(v))); break;
                case ["mtllib", ..]:
                    // 名前に空白があってもよい。色のファイルが無ければ、色なしで描く
                    var colors = Path.Combine(Path.GetDirectoryName(path)!, line.Trim()[6..].Trim());
                    if (File.Exists(colors)) foreach (var found in Materials(colors)) materials[found.Name] = found;
                    break;
                case ["o" or "g", var part, ..]: build.Part = part; break;
                case ["usemtl", var name, ..]: material = materials.GetValueOrDefault(name) ?? (materials[name] = new(name)); break;
                case ["f", _, _, _, ..] words:
                    var corners = words[1..].Select(Corner).ToArray();
                    for (int k = 2; k < corners.Length; k++) build.Triangle(corners[0], corners[k - 1], corners[k], material);
                    break;
            }
        return build.Build();

        ModelCorner Corner(string word)
        {
            var parts = word.Split('/');
            return new(points[Index(parts[0], points.Count)], parts.Length > 1 && parts[1] != "" ? uvs[Index(parts[1], uvs.Count)] : default);
        }
        // 1 から数える。負の数は、後ろから
        static int Index(string text, int count) => int.Parse(text, CultureInfo.InvariantCulture) is var i && i < 0 ? count + i : i - 1;
    }

    static IEnumerable<ModelMaterial> Materials(string path)
    {
        ModelMaterial? material = null;
        foreach (var line in File.ReadAllLines(path))
            switch (Words(line))
            {
                case ["newmtl", var name, ..]:
                    if (material != null) yield return material;
                    material = new(name);
                    break;
                case ["Kd", var r, var g, var b, ..] when material != null: material = material with { Color = Srgb(Number(r), Number(g), Number(b)) }; break;
                case ["map_Kd", ..] when material != null:
                    var image = Path.Combine(Path.GetDirectoryName(path)!, line.Trim()[6..].Trim());
                    // 画像があるときの色は、作るソフトによって意味が違うので使わない
                    if (File.Exists(image)) material = material with { Texture = Texture.Of(File.ReadAllBytes(image)), Color = null };
                    break;
            }
        if (material != null) yield return material;
    }

    static string[] Words(string line) => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    static float Number(string text) => float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
    static SKColor Srgb(float r, float g, float b) => new(GltfFile.Srgb(r), GltfFile.Srgb(g), GltfFile.Srgb(b));
}
