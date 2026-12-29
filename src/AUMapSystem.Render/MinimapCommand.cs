using System.Diagnostics;
using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Drawing;
using AUMapSystem.Operations;

namespace AUMapSystem.Render;

/// <summary>
/// ミニマップの画像と、部屋ごとの部屋名・人数・ドアのボタンの位置（書いていない位置は既定）。座標はワールド座標。
/// --ops で操作を渡すと、それを適用した後のミニマップを描く（マップの入力は変えない）
/// </summary>
static class MinimapCommand
{
    public static int Run(string[] args)
    {
        var line = new CommandLine(args, ["--out", "--ops"], ["--names"]);
        line.AtMost(1);
        var map = line.Map();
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
        var result = MapBuilder.Run(project, diags, images: false);
        var picture = new MinimapPicture(result);
        var image = picture.Draw(project.Map, line.Has("--names"));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Png.Save(image, path);
        var r = picture.Rect;
        CommandOutput.Print(new JsonObject
        {
            ["ok"] = !diags.HasErrors, ["revision"] = revision, ["seconds"] = Math.Round(sw.Elapsed.TotalSeconds, 2),
            ["out"] = path, ["size"] = new JsonArray(image.Width, image.Height),
            ["rect"] = new JsonArray(Round(r.X0), Round(r.Y0), Round(r.X1), Round(r.Y1)), ["ppu"] = Math.Round(picture.Ppu, 6),
            ["pixel"] = "px = (x - rect[0]) * ppu, py = (rect[3] - y) * ppu",
            ["mapScale"] = result.Minimap.Scale,
            ["rooms"] = new JsonArray(result.RoomShapes.Select(s => (JsonNode)new JsonObject
            {
                ["room"] = s.Room.Id, ["name"] = s.Room.Name, ["label"] = Named.GameRoom(project.Map, s.Room), ["center"] = Point(s.Centroid),
                ["labelAt"] = Point(s.LabelAt), ["countAt"] = Point(s.CountAt), ["doorAt"] = picture.HasDoorButton(s.Room) ? Point(s.DoorAt) : null,
            }).ToArray()),
            ["sabotages"] = new JsonArray(result.SabotageButtons.Select(b => (JsonNode)new JsonObject { ["kind"] = b.Kind.Id, ["name"] = b.Kind.Name, ["at"] = b.At is { } at ? Point(at) : null, ["default"] = b.Default }).ToArray()),
            ["regions"] = RegionsCommand.Regions(result, project),
            ["diagnostics"] = CommandOutput.Diagnostics(diags, project),
        });
        return diags.HasErrors ? ExitCodes.Failed : ExitCodes.Ok;
    }

    static double Round(double v) => Math.Round(v, 4) + 0.0;   // −0 を 0 にする
    static JsonArray Point(WorldPoint p) => new(Round(p.X), Round(p.Y));
}
