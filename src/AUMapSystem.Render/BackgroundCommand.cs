using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AUMapSystem.Core;
using AUMapSystem.Drawing;
using AUMapSystem.Operations;

namespace AUMapSystem.Render;

/// <summary>
/// 背景 1 つを、生成と同じように色ごとの面に塗り分けた形（ワールド座標）。
/// --ops で操作を渡すと、それを適用した後の背景にする（マップの入力は変えない）
/// </summary>
static class BackgroundCommand
{
    public static int Run(string[] args)
    {
        var line = new CommandLine(args, ["--background", "--ops"], []);
        line.AtMost(1);
        var map = line.Map();
        var id = line.Value("--background") ?? throw new UsageException("--background を指定してください");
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
        int k = project.Map.Backgrounds?.FindIndex(b => Names.Same(b.Id, id)) ?? -1;
        if (k < 0) throw new UsageException($"背景「{id}」がありません");
        var bg = project.Map.Backgrounds![k];
        var faces = MeshBuilder.Faces(project, bg, PaintSources.For(project), diags, project.AumapFile, $"/backgrounds/{k}");

        // ほかの背景・建物の診断は出さない
        var log = new DiagnosticLog();
        log.AddRange(diags.Items.Where(d => Regex.IsMatch(d.Pointer ?? "", $"^/backgrounds/{k}(/|$)")));
        CommandOutput.Print(new JsonObject
        {
            ["ok"] = !log.HasErrors, ["revision"] = revision, ["background"] = bg.Id, ["seconds"] = Math.Round(sw.Elapsed.TotalSeconds, 2),
            ["faces"] = new JsonArray(faces.Select(f => (JsonNode)new JsonObject
            {
                ["base"] = f.Base, ["color"] = MapColor.Hex(f.Color), ["area"] = Math.Round(f.Geometry.Area, 4), ["polygons"] = BuildingCommand.Polygons(f.Geometry, default),
            }).ToArray()),
            ["diagnostics"] = CommandOutput.Diagnostics(log, project),
        });
        return log.HasErrors ? ExitCodes.Failed : ExitCodes.Ok;
    }
}
