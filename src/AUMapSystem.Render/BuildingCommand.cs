using System.Diagnostics;
using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Drawing;
using AUMapSystem.Geometry;
using AUMapSystem.Operations;
using NetTopologySuite.Geometries;

namespace AUMapSystem.Render;

/// <summary>
/// 部屋の建物 1 つの画像と、その形（領域・当たり判定・影）。座標は建物の座標系。
/// --ops で操作を渡すと、それを適用した後の建物を描く（マップの入力は変えない）
/// </summary>
static class BuildingCommand
{
    public static int Run(string[] args)
    {
        var line = new CommandLine(args, ["--building", "--out", "--ops"], ["--no-cache", "--no-artwork"]);
        line.AtMost(1);
        var map = line.Map();
        var selector = line.Value("--building") ?? throw new UsageException("--building を指定してください");
        var path = Path.GetFullPath(line.Value("--out") ?? throw new UsageException("--out を指定してください"));
        if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) throw new UsageException("--out は .png で終わるファイルにしてください");
        var sw = Stopwatch.StartNew();

        var diags = new DiagnosticLog();
        var project = MapProject.Load(map, diags);
        var revision = project.Files.Revision(project.AumapFile);
        if (line.Value("--ops") is { } ops)
        {
            var request = ChangeRequest.Parse(CommandLine.ReadInput(ops));
            diags = new DiagnosticLog();
            project = Changes.Preview(project, request.Ops, diags);
        }
        var lb = Find(project, selector) ?? throw new UsageException($"部屋の建物「{selector}」がありません");

        // カスタムレイヤーを重ねない画像（カスタムレイヤーに書き出す画像）
        if (line.Has("--no-artwork")) lb = lb with { Building = lb.Building with { Artwork = null } };

        // ほかの建物の診断は出さない
        var log = new DiagnosticLog();
        log.AddRange(diags.Items.Where(d => Names.Same(d.File, lb.Placement.File)));
        var result = RoomBuilder.Build(project, lb, log);
        var systems = result == null ? null : new DoorSystemBuilder(project, new Dictionary<string, RoomBuildResult> { [lb.Placement.Id] = result }, log, [lb]).Output();   // 除染室と迷路の診断
        var image = result == null ? null : Draw(project, lb, result, log, line.Has("--no-cache"));
        var rect = result == null ? null : ObjectsBuilder.LocalCanvas(result, lb);
        if (image != null && !line.Has("--no-artwork"))   // 柵は別のレイヤーなので、ここで重ねる
        {
            double[] Shift(double[] r, int sign) => [r[0] + sign * lb.Origin.X, r[1] + sign * lb.Origin.Y, r[2] + sign * lb.Origin.X, r[3] + sign * lb.Origin.Y];
            (image, var world) = RailingLayers.Over(project, lb, result!, image, Shift(rect!, 1), log);
            rect = Shift(world, -1);
        }
        if (image != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Png.Save(image, path);
        }
        var output = new JsonObject { ["ok"] = image != null && !log.HasErrors, ["revision"] = revision, ["building"] = lb.Building.Id, ["seconds"] = Math.Round(sw.Elapsed.TotalSeconds, 2) };
        if (image != null)
        {
            output["out"] = path;
            output["size"] = new JsonArray(image.Width, image.Height);
        }
        if (result != null)
        {
            output["rect"] = new JsonArray(rect!.Select(v => (JsonNode)Round(v)).ToArray());
            output["regions"] = new JsonArray(result.Regions.Select(r => (JsonNode)new JsonObject
            {
                ["region"] = r.Item?.Id,
                ["polygons"] = Polygons(r.Shape, lb.Origin),
            }).ToArray());
            output["walls"] = Lines(result.Output["walls"], lb.Origin);
            output["shadows"] = Lines(result.Output["shadows"], lb.Origin);
            output["sprays"] = new JsonArray([.. (systems?["decontaminations"]?.AsArray() ?? []).SelectMany(d => d!["sprays"]!.AsArray())
                .Select(p => (JsonNode)new JsonArray(Round((double)p![0]! - lb.Origin.X), Round((double)p[1]! - lb.Origin.Y)))]);
            output["decontaminationDoors"] = new JsonArray([.. DoorSystemBuilder.Decontaminating(lb.Building, result).Select(d => (JsonNode)new JsonObject { ["region"] = d.Region, ["door"] = d.Door })]);
        }
        output["diagnostics"] = CommandOutput.Diagnostics(log, project);
        CommandOutput.Print(output);
        return image != null && !log.HasErrors ? ExitCodes.Ok : ExitCodes.Failed;
    }

    static LoadedBuilding? Find(MapProject project, string selector) =>
        project.RoomBuilding(selector) ?? (Named.BuildingId(project, selector) is { } id ? project.RoomBuilding(id) : null)
        ?? (project.Unplaced.FirstOrDefault(u => u.Building.Name != null && Names.Same(u.Building.Name, selector)) is { } u ? project.RoomBuilding(u.Building.Id) : null);

    /// <summary>画像のキャッシュは、マップ全体の生成とは別の所に置く（重なるほかの建物で切らないので、別の画像になる）</summary>
    static Rgba8Image? Draw(MapProject project, LoadedBuilding lb, RoomBuildResult result, DiagnosticLog log, bool noCache)
    {
        var patterns = new PatternLibrary(project);
        // まだ書いていない画像を使うときは、キャッシュの鍵（ファイルの時刻）で見分けられないので、いつも描く
        bool unsaved = (lb.Building.Masks ?? new()).Select(m => m.Image).Append(lb.Building.Artwork?.Image).Any(f => f != null && project.Files.Pending(f));
        return noCache || unsaved ? RoomRenderer.Render(project, lb, result, patterns, log)
            : new BuildCache(project, Path.Combine(project.Root, "build", "building-cache")).Room(project, lb, result, patterns, log)?.Image;
    }

    /// <summary>形: 多角形ごとに、外周と穴の点の並び（origin からの座標）</summary>
    internal static JsonArray Polygons(NetTopologySuite.Geometries.Geometry shape, WorldPoint origin) =>
        new(Shapes.Polys(shape).Select(p => (JsonNode)new JsonArray(p.InteriorRings.Prepend(p.ExteriorRing).Select(ring => (JsonNode)Ring(ring, origin)).ToArray())).ToArray());

    static double Round(double v) => Math.Round(v, 4);
    static JsonArray Point(double x, double y, WorldPoint origin) => new(Round(x - origin.X), Round(y - origin.Y));
    static JsonArray Ring(LineString ring, WorldPoint origin) => new(ring.Coordinates.Select(c => (JsonNode)Point(c.X, c.Y, origin)).ToArray());

    static JsonArray Lines(JsonNode? lines, WorldPoint origin) => new((lines?.AsArray() ?? []).Select(l => (JsonNode)new JsonArray(l!["points"]!.AsArray()
        .Select(p => (JsonNode)Point(p![0]!.GetValue<double>(), p[1]!.GetValue<double>(), origin)).ToArray())).ToArray());
}
