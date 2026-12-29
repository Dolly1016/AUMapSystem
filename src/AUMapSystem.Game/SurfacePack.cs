using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Imaging;

namespace AUMapSystem.Game;

/// <summary>
/// 床・壁のメディアのパック amongUsSurfaces。
/// ゲームの部屋の画像（RoomSprites）から、surface_spec.json（メディアごとに、元の画像・範囲・周期・使い道。この中に埋め込んである）のとおりに切り出す。
///   Airship の画像（名前が _main で終わる）は 0.7 倍にする（船を 0.7 倍で置くので、そのままだと 1.43 倍の大きさに見える）
///   パターンはどれもバリエーション Light（Lit・Shadow）を持つ（Shadow は色に掛けて作る）。画像はパターンの非公開のメディア（private/patterns/&lt;名前&gt;/lit.png・shadow.png）
///   目録は名前をキーにした形（マップからは、名前から決まる UID で指す。作り直しても同じ UID）
/// </summary>
public static class SurfacePack
{
    /// <summary>1.4.0: Airship の電気室と MIRA HQ のドアを足したバージョン</summary>
    const double AirshipScale = 0.7;
    /// <summary>影の差分の色の掛け方（組み込みの床 floor_tiles_shade・壁 wall_panel_shade と同じ）</summary>
    static readonly float[] ShadeFloor = { 0.74f, 0.77f, 0.84f }, ShadeWall = { 0.84f, 0.82f, 0.80f };

    /// <summary>切り出し方（メディアの順）</summary>
    public static JsonArray Spec()
    {
        using var s = typeof(SurfacePack).Assembly.GetManifestResourceStream("surface_spec.json")!;
        return JsonNode.Parse(s)!.AsArray();
    }

    /// <summary>切り出しの元の部屋の画像の名前</summary>
    public static HashSet<string> Sources(JsonArray spec) => spec.Select(s => s!["src"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);

    static double ScaleOf(JsonNode s) => s["scale"]?.GetValue<double>() ?? (s["src"]!.GetValue<string>().EndsWith("_main", StringComparison.OrdinalIgnoreCase) ? AirshipScale : 1.0);

    static double? Num(JsonNode? n) => n?.GetValue<double>();

    /// <summary>メディアを切り出す（名前 → (切り出し方, 画像)）。元の画像が無いメディアは飛ばして知らせる</summary>
    public static List<(JsonObject Spec, Rgba8Image Tile)> Build(JsonArray spec, IReadOnlyDictionary<string, Rgba8Image> sprites, Action<string> log)
    {
        var outp = new List<(JsonObject, Rgba8Image)>();
        int k = 0;
        foreach (var node in spec)
        {
            var s = node!.AsObject();
            string name = s["name"]!.GetValue<string>(), src = s["src"]!.GetValue<string>();
            log(UiText.T("gameImport.surfaceTile", new { name = name, i = ++k, n = spec.Count }));
            if (!sprites.TryGetValue(src, out var im)) { log(UiText.T("gameImport.surfaceSourceMissing", new { name = name, src = src })); continue; }
            var rect = s["rect"]!.AsArray().Select(v => v!.GetValue<int>()).ToArray();
            double scale = ScaleOf(s);
            SurfaceTiles.FImage t;
            if (s["kind"]!.GetValue<string>() == "floor")
            {
                var period = s["period"] as JsonArray;
                var size = s["size"] is JsonArray sz ? ((int, int)?)(sz[0]!.GetValue<int>(), sz[1]!.GetValue<int>()) : null;
                t = SurfaceTiles.FloorTile(im, rect, Num(period?[0]), Num(period?[1]), size, s["exact"]?.GetValue<bool>() ?? false, scale);
            }
            else t = SurfaceTiles.WallTile(im, rect, Num(s["px"]), s["width"]?.GetValue<int>(), scale);
            if (s["flatten"] is JsonArray fl) t = SurfaceTiles.Flatten(t, fl.Select(v => (float)v!.GetValue<double>()).ToArray());
            for (int i = 3; i < t.D.Length; i += 4) if (t.D[i] >= 250) t.D[i] = 255;   // 端の 254 などは不透明に
            outp.Add((s, t.ToRgba8()));
        }
        return outp;
    }

    /// <summary>パックの中身（目録と、画像のファイル）</summary>
    public static (JsonObject Patterns, SortedDictionary<string, byte[]> Files) Content(List<(JsonObject Spec, Rgba8Image Tile)> tiles)
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var patterns = new JsonObject();
        foreach (var (s, tile) in tiles)
        {
            string name = s["name"]!.GetValue<string>(), kind = s["kind"]!.GetValue<string>();
            var dir = $"private/patterns/{name}/";
            files[dir + "lit.png"] = Png.Encode(tile);
            files[dir + "shadow.png"] = Png.Encode(SurfaceTiles.Shade(SurfaceTiles.FImage.From(tile), kind == "floor" ? ShadeFloor : ShadeWall).ToRgba8());
            var d = new JsonObject
            {
                ["use"] = s["use"]!.GetValue<string>(),
                ["dimensions"] = new JsonArray("Light"),
                ["default"] = new JsonArray("Lit"),
                ["textures"] = new JsonArray(
                    new JsonObject { ["at"] = new JsonArray("Lit"), ["image"] = dir + "lit.png" },
                    new JsonObject { ["at"] = new JsonArray("Shadow"), ["image"] = dir + "shadow.png" }),
                ["source"] = s["src"]!.GetValue<string>(),
            };
            if (s["stretch"] is JsonArray range) d[PatternStretch.Key] = new PatternStretch(Num(range[0])!.Value, Num(range[1])!.Value).Written();
            if (ScaleOf(s) != 1) d["sourceScale"] = ScaleOf(s);
            patterns[name] = d;
        }
        return (patterns, files);
    }
}
