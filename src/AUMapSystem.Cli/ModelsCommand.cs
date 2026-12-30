using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Cli;

/// <summary>置いた 3D モデルの一覧。描いて仕上げるための指定も出す</summary>
static class ModelsCommand
{
    public static int Run(string[] args)
    {
        var line = new CommandLine(args, [], ["--all"]);
        line.AtMost(1);
        var p = MapProject.Load(line.Map(), new DiagnosticLog());
        var placed = ObjectHost.All(p).Concat(p.Unplaced.Select(u => ObjectHost.Find(p, u.Building.Id)).OfType<ObjectHost>())
            .SelectMany(h => h.Objects.Where(o => o.Model != null && (o.Model.Unfinished || line.Has("--all"))).Select(o => (Host: h, Object: o, Model: o.Model!)));
        CommandOutput.Print(new JsonObject
        {
            ["ok"] = true,
            // 同じ姿の物は、1 枚の画像で足りる
            ["models"] = new JsonArray([.. placed.GroupBy(x => (x.Model.File, x.Model.Turn, x.Model.Down, x.Model.Forward, x.Model.Left, x.Model.Height, x.Model.Unfinished, x.Model.Unfinished ? null : x.Object.Object)).Select(g => (JsonNode)Describe(p, g.ToList()))]),
        });
        return ExitCodes.Ok;
    }

    static JsonObject Describe(MapProject p, List<(ObjectHost Host, PlacedObject Object, ObjectModel Model)> same)
    {
        var (_, first, m) = same[0];
        var spec = new JsonObject();
        if (same.Any(x => x.Object.Console != null || x.Object.Device != null)) spec["use"] = true;
        spec["view"] = new JsonObject { ["turn"] = m.Turn, ["down"] = m.Down ?? ObjectModel.UsualDown };
        var mesh = new JsonObject { ["solid"] = "mesh", ["file"] = p.Files.FullPath(m.File).Replace('\\', '/'), ["height"] = Math.Round(m.Height * ObjectModel.Ppu, 1), ["color"] = "#888888" };
        if (m.Rotate.Any(a => a != 0)) mesh["rotate"] = new JsonArray([.. m.Rotate.Select(a => (JsonNode)a)]);
        spec["parts"] = new JsonArray(mesh);
        return new JsonObject
        {
            ["name"] = Named.ObjectLabel(p, first), ["finished"] = !m.Unfinished,
            ["objects"] = new JsonArray([.. same.Select(x => (JsonNode)new JsonObject { ["building"] = x.Host.Building, ["buildingName"] = x.Host.Name, ["object"] = x.Object.Id, ["at"] = new JsonArray(x.Object.At.X, x.Object.At.Y) })]),
            ["picture"] = m.Picture == null ? null : p.Files.FullPath(m.Picture).Replace('\\', '/'), ["asset"] = first.Object,
            ["spec"] = spec,
        };
    }
}
