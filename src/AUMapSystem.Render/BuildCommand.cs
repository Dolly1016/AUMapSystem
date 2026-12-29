using System.Diagnostics;
using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Drawing;

namespace AUMapSystem.Render;

/// <summary>マップ全体のゲーム用の出力を作る。--zip で、ゲームで遊ぶための zip も作る</summary>
static class BuildCommand
{
    public static int Run(string[] args)
    {
        var line = new CommandLine(args, ["--out", "--zip-out"], ["--no-cache", "--no-image", "--zip"]);
        line.AtMost(1);
        var sw = Stopwatch.StartNew();
        var diags = new DiagnosticLog();
        var project = MapProject.Load(line.Map(), diags);
        var revision = project.Files.Revision(project.AumapFile);
        var dir = Path.GetFullPath(line.Value("--out") ?? OutputFiles.DefaultDir(project));
        if (!GameAssets.Extracted && GameAssets.Baked(project).ToList() is { Count: > 0 } baked) diags.Add(DiagnosticCode.GameDataMissing, project.AumapFile, null, new { patterns = string.Join(", ", baked) });
        var result = MapBuilder.Run(project, diags, !line.Has("--no-image"), line.Has("--no-cache") ? null : new BuildCache(project));
        var written = OutputFiles.Write(result, dir);
        JsonObject? zip = null;
        if ((line.Has("--zip") || line.Has("--zip-out")) && !diags.HasErrors)
        {
            var path = Path.GetFullPath(line.Value("--zip-out") ?? GameZip.DefaultPath(project, dir));
            var names = GameZip.Write(dir, path);
            zip = new JsonObject { ["path"] = path, ["files"] = names.Count, ["sha256"] = AssetStore.Sha256(path) };
        }
        CommandOutput.Print(new JsonObject
        {
            ["ok"] = !diags.HasErrors, ["revision"] = revision, ["out"] = dir, ["seconds"] = Math.Round(sw.Elapsed.TotalSeconds, 2),
            ["written"] = new JsonArray(written.Order(StringComparer.Ordinal).Select(x => (JsonNode)x).ToArray()),
            ["objects"] = new JsonArray(result.Objects.Select(o => (JsonNode)new JsonObject
            {
                ["id"] = o.Id, ["name"] = Named.BuildingLabel(project, o.Id), ["kind"] = o.Kind, ["cached"] = o.Cached, ["seconds"] = Math.Round(o.Seconds, 2),
            }).ToArray()),
            ["zip"] = zip,
            ["diagnostics"] = CommandOutput.Diagnostics(diags, project),
        });
        return diags.HasErrors ? ExitCodes.Failed : ExitCodes.Ok;
    }
}
