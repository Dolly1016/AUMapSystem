using System.Globalization;
using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Drawing;
using AUMapSystem.Operations;

namespace AUMapSystem.Render;

/// <summary>マップを 1 枚の画像にする（見て確かめる用）。結果に、ワールド座標と画素の対応も書く。--ops で操作を渡すと、それを適用した後のマップを描く（入力は変えない）</summary>
static class ImageCommand
{
    const double DefaultMaxPpu = 100;
    const int DefaultMax = 1600, Limit = 8192;

    public static int Run(string[] args)
    {
        var line = new CommandLine(args, ["--out", "--building", "--rect", "--ppu", "--max", "--show", "--only", "--hide", "--ops", "--time", "--camera", "--layers", "--eye", "--sight"], ["--no-cache", "--whole", "--washing", "--impostor"]);
        line.AtMost(1);
        var map = line.Map();
        var path = Path.GetFullPath(line.Value("--out") ?? throw new UsageException("--out を指定してください"));
        if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) throw new UsageException("--out は .png で終わるファイルにしてください");
        var show = Flags<MapOverlays>(line.Value("--show"), "--show");
        var parts = line.Value("--only") is { } only ? Flags<MapParts>(only, "--only") : MapParts.All;
        double? time = line.Value("--time") is not { } t ? null : double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds is >= 0 and <= 1e6 ? seconds : throw new UsageException("--time は 0 以上の秒数にしてください");
        WorldPoint? camera = line.Value("--camera") is not { } at ? null : Numbers(at) is [var cx, var cy] ? new WorldPoint(cx, cy) : throw new UsageException("--camera は x,y で指定してください");
        Viewer? viewer = line.Value("--eye") is not { } eye ? null : Numbers(eye) is [var ex, var ey] ? new Viewer(new WorldPoint(ex, ey), line.Has("--impostor"), line.Value("--sight") is { } far ? Positive(far, "--sight") : Viewer.DefaultRange) : throw new UsageException("--eye は x,y で指定してください");
        var rect = line.Value("--rect") is { } r ? ParseRect(r) : null;
        if ((rect != null ? 1 : 0) + (line.Has("--building") ? 1 : 0) + (line.Has("--whole") ? 1 : 0) > 1) throw new UsageException("--rect・--building・--whole は、どれか 1 つだけ指定してください");

        var diags = new DiagnosticLog();
        var project = MapProject.Load(map, diags);
        var revision = project.Files.Revision(project.AumapFile);
        if (line.Value("--ops") is { } ops)
        {
            var request = ChangeRequest.Parse(CommandLine.ReadInput(ops));
            diags = new DiagnosticLog();
            project = Changes.Preview(project, request.Ops, diags);
        }
        var result = MapBuilder.Run(project, diags, images: parts.HasFlag(MapParts.Buildings), line.Has("--no-cache") ? null : new BuildCache(project));
        var hidden = line.Values("--hide").Select(h => Hidden(project, h)).ToHashSet();
        var view = rect ?? (line.Value("--building") is { } b ? BuildingView(project, result, b) : line.Has("--whole") ? MapImage.WholeView(project, result) : MapImage.DefaultView(project, result));
        double longest = Math.Max(view.Width, view.Height);
        double ppu = line.Value("--ppu") is { } p ? Positive(p, "--ppu") : Math.Min(DefaultMaxPpu, (line.Value("--max") is { } m ? Positive(m, "--max") : DefaultMax) / longest);
        if (longest * ppu > Limit) throw new UsageException($"画像が大きすぎます（長い辺は {Limit} 画素まで）");
        var image = MapImage.Draw(project, result, GameData.Load(), view, ppu, show, parts, hidden, time, camera, line.Has("--washing"), viewer);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Png.Save(image, path);
        var output = new JsonObject
        {
            ["ok"] = !diags.HasErrors, ["revision"] = revision, ["out"] = path, ["size"] = new JsonArray(image.Width, image.Height),
            ["rect"] = Rect(view), ["ppu"] = Math.Round(ppu, 6),
            ["pixel"] = "px = (x - rect[0]) * ppu, py = (rect[3] - y) * ppu",
            ["diagnostics"] = CommandOutput.Diagnostics(diags, project),
        };
        output["doors"] = ModelJson.ToNode(result.Doors);
        if (line.Has("--whole")) output["view"] = Rect(MapImage.DefaultView(project, result));
        if (line.Value("--layers") is { } dir) output["layers"] = Layers(MapImage.Layers(project, result, GameData.Load(), view, ppu, hidden), result, Path.GetFullPath(dir));
        CommandOutput.Print(output);
        return diags.HasErrors ? ExitCodes.Failed : ExitCodes.Ok;
    }

    /// <summary>隠す物の、生成した物での名前（背景か、屋外のオブジェクトか、移動装置か、マップに置いた建物・通路）</summary>
    static string Hidden(MapProject project, string selector) =>
        project.Map.Scenery?.FirstOrDefault(s => Names.Same(s.Id, selector)) is { } s ? s.Id
        : project.Map.Backgrounds?.FirstOrDefault(b => Names.Same(b.Id, selector)) is { } b ? MeshBuilder.BackgroundName(b.Id)
        : project.Map.Objects?.FirstOrDefault(o => Names.Same(o.Id, selector)) is { } x ? x.Id
        : project.Map.Transports?.FirstOrDefault(t => Names.Same(t.Id, selector)) is { } t ? t.Id
        : Named.BuildingId(project, selector) ?? throw new UsageException($"景色・背景・屋外のオブジェクト・移動装置・建物「{selector}」がありません");

    static double Round(double v) => Math.Round(v, 4);
    static JsonArray Rect(WorldRect r) => new(Round(r.X0), Round(r.Y0), Round(r.X1), Round(r.Y1));

    /// <summary>一緒に動く物ごとの画像を書く（動かして見るため）。景色は、色ごとの画像と、粒の設定（SceneryOutput）</summary>
    static JsonObject Layers(List<MapLayer> layers, MapBuildResult result, string dir)
    {
        Directory.CreateDirectory(dir);
        string Save(Rgba8Image image, string name) { var file = Path.Combine(dir, name); Png.Save(image, file); return file; }
        var items = new JsonArray();
        for (int i = 0; i < layers.Count; i++)
        {
            var x = layers[i];
            if (x.Scenery is { } s)
            {
                var output = result.Manifest["scenery"]!["items"]!.AsArray().First(o => (string)o!["id"]! == s.Id)!.DeepClone();
                items.Add(new JsonObject { ["scenery"] = output, ["files"] = new JsonArray(s.Colors.Select((c, k) => (JsonNode)Save(SceneryBuilder.Tint(result.SceneryImages[s.Image], c), $"layer{i}_{k}.png")).ToArray()) });
                continue;
            }
            var o = new JsonObject { ["file"] = Save(x.Image!, $"layer{i}.png"), ["rect"] = Rect(x.Rect) };
            if (x.Parallax is { } p) (o["by"], o["from"]) = (new JsonArray(p.ByX, p.ByY), new JsonArray(p.FromX, p.FromY));
            items.Add(o);
        }
        return new JsonObject { ["items"] = items, ["indoors"] = result.Manifest["scenery"]?["indoors"]?.DeepClone() };
    }

    static double[] Numbers(string text) => text.Split(',').Select(s => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && double.IsFinite(x) ? x : throw new UsageException($"数として読めません: {s}")).ToArray();

    static WorldRect BuildingView(MapProject project, MapBuildResult result, string selector)
    {
        var lb = Named.Building(project, selector) ?? throw new UsageException($"マップに置いた建物「{selector}」がありません");
        return MapImage.BoundsOf(result, lb.Placement.Id) ?? throw new UsageException($"建物「{selector}」を生成できませんでした（aumap-render build で診断を確かめてください）");
    }

    static double Positive(string text, string what) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) && v > 0 ? v : throw new UsageException($"{what} は 0 より大きい数で指定してください: {text}");

    static WorldRect ParseRect(string text)
    {
        var v = text.Split(',').Select(s => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && double.IsFinite(x) ? x : double.NaN).ToArray();
        return v.Length == 4 && v[0] < v[2] && v[1] < v[3] ? new WorldRect(v[0], v[1], v[2], v[3]) : throw new UsageException($"--rect は x0,y0,x1,y1（x0 < x1、y0 < y1）で指定してください: {text}");
    }

    /// <summary>「,」で区切った名前</summary>
    static T Flags<T>(string? text, string option) where T : struct, Enum
    {
        var all = Enum.GetValues<T>().ToDictionary(v => v.ToString(), v => Convert.ToInt32(v, CultureInfo.InvariantCulture), StringComparer.OrdinalIgnoreCase);
        int flags = 0;
        foreach (var s in (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            flags |= all.TryGetValue(s, out var v) && v != 0 ? v : throw new UsageException($"{option} に知らない物があります: {s}");
        return (T)Enum.ToObject(typeof(T), flags);
    }
}
