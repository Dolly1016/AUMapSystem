using System.Diagnostics;
using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Drawing;
using AUMapSystem.Operations;

namespace AUMapSystem.Render;

/// <summary>
/// 部屋を割り当てる領域（部屋の建物の領域と、通路）の形。座標はワールド座標。画像は描かない。
/// --ops で操作を渡すと、それを適用した後の領域と診断を出す（マップの入力は変えない）
/// </summary>
static class RegionsCommand
{
    public static int Run(string[] args)
    {
        var line = new CommandLine(args, ["--ops"], []);
        line.AtMost(1);
        var map = line.Map();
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
        CommandOutput.Print(new JsonObject
        {
            ["ok"] = !diags.HasErrors, ["revision"] = revision, ["seconds"] = Math.Round(sw.Elapsed.TotalSeconds, 2),
            ["regions"] = Regions(result, project),
            ["diagnostics"] = CommandOutput.Diagnostics(diags, project),
        });
        return diags.HasErrors ? ExitCodes.Failed : ExitCodes.Ok;
    }

    internal static JsonArray Regions(MapBuildResult result, MapProject project) => new(result.RoomPieces.Select(p => (JsonNode)new JsonObject
    {
        ["building"] = p.BuildingId, ["corridor"] = !project.Buildings[p.BuildingId].Building.Outline.IsRoom, ["index"] = p.Index, ["region"] = p.Item?.Id, ["room"] = p.RoomId,
        ["polygons"] = BuildingCommand.Polygons(p.Shape, default),
    }).ToArray());
}
