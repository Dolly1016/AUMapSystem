using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Drawing;

/// <summary>
/// 生成した物を出力のディレクトリに書く。中身の変わらないファイルは書かず、前回の目録にあって今回は無いファイルは消す
/// （目録に無いファイルには触らない）
/// </summary>
public static class OutputFiles
{
    public const string ManifestFile = "MapManifest.json";
    public const string DefinitionFile = "MapDefinition.json";

    /// <summary>既定の出力のディレクトリ</summary>
    public static string DefaultDir(MapProject project) => Path.Combine(project.Root, "build", "output");

    /// <summary>書いた（中身が変わった）ファイルの名前</summary>
    public static HashSet<string> Write(MapBuildResult result, string dir)
    {
        Directory.CreateDirectory(dir);
        var files = Files(result).ToList();
        DeleteOld(dir, files.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase));
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, make) in files)
        {
            var path = Path.Combine(dir, name);
            var bytes = make();
            if (File.Exists(path) && new FileInfo(path).Length == bytes.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) continue;
            File.WriteAllBytes(path, bytes);
            written.Add(name);
        }
        return written;
    }

    static IEnumerable<(string Name, Func<byte[]> Make)> Files(MapBuildResult r)
    {
        foreach (var o in r.Objects)
        {
            yield return (o.Id + ".json", () => Json(WithoutLines(o.Output)));
            if (o.Image != null && o.ImageFile is { } img) yield return (img, () => o.Png ?? EdgeBleed.Png(o.Image));
        }
        yield return (ColliderBuilder.File, () => Json(r.Colliders.Value));
        yield return (r.Minimap.Name + ".json", () => Json(r.Minimap.Output));
        yield return (MapRooms.File, () => Json(r.RoomsOutput));
        yield return (r.Minimap.Name + ".png", () => EdgeBleed.Png(r.Minimap.Image));
        foreach (var p in r.MinimapRooms.WithImage()) yield return (p.File, () => EdgeBleed.Png(p.Image!));
        if (r.Definition != null) yield return (DefinitionFile, () => Json(r.Definition));
        foreach (var i in r.ObjectImages.Values.Where(i => i.IsGame && i.Part != null)) yield return (i.MaskFile, () => GameImages.Mask(i));
        foreach (var i in r.ObjectImages.Values.Where(i => !i.IsGame)) yield return (i.File, () => i.Read() ?? throw new FileNotFoundException(i.Inner));
        foreach (var (name, bytes) in r.SoundFiles) yield return (name, () => bytes);
        foreach (var (name, image) in r.SceneryFiles) yield return (name, () => EdgeBleed.Png(image));
        yield return (ManifestFile, () => Json(r.Manifest));   // 目録は最後に
    }

    /// <summary>当たり判定と影の線は、マップ全体の物（ColliderBuilder）だけを書く</summary>
    static JsonObject WithoutLines(JsonObject output)
    {
        var o = output.DeepClone().AsObject();
        foreach (var key in new[] { "walls", "shadows" })
            if (o.ContainsKey(key)) o[key] = new JsonArray();
        return o;
    }

    static byte[] Json(JsonNode node) => Encoding.UTF8.GetBytes(CanonicalJson.Write(node));

    static void DeleteOld(string dir, HashSet<string> names)
    {
        var manifest = Path.Combine(dir, ManifestFile);
        if (!File.Exists(manifest)) return;
        try
        {
            foreach (var f in JsonNode.Parse(File.ReadAllText(manifest))?["files"]?.AsArray() ?? new JsonArray())
            {
                // 目録の名前は、出力のディレクトリの直下のファイルだけ
                if (f?.GetValue<string>() is not { } name || names.Contains(name) || Path.GetFileName(name) != name) continue;
                File.Delete(Path.Combine(dir, name));
            }
        }
        catch (JsonException) { }   // 壊れた目録からは、何も消さない
    }
}
