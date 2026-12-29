using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Operations;

namespace AUMapSystem.Cli;

static class ChangeCommands
{
    public static int Ops(string[] args)
    {
        var line = new CommandLine(args, [], ["--names"]);
        var names = line.Positional.Count > 0 ? line.Positional.SelectMany(OperationCatalog.Matching).Distinct().ToList() : OperationCatalog.Names;
        CommandOutput.Print(line.Has("--names") ? OperationCatalog.Summary(names) : OperationCatalog.Describe(names));
        return ExitCodes.Ok;
    }

    public static int Apply(string[] args)
    {
        var line = new CommandLine(args, ["--ops", "--author", "--label"], ["--dry-run", "--allow-errors"]);
        line.AtMost(1);
        var map = line.Project();
        var request = ChangeRequest.Parse(CommandLine.ReadInput(line.Value("--ops") ?? throw new UsageException("--ops を指定してください")));
        request = request with { Author = line.Value("--author") ?? request.Author, Label = line.Value("--label") ?? request.Label };
        bool dryRun = line.Has("--dry-run"), allow = line.Has("--allow-errors");
        var r = Changes.Apply(map, request, dryRun, allow);
        bool ok = allow || r.NewErrors.Count == 0;
        var newErrors = new DiagnosticLog();
        newErrors.AddRange(r.NewErrors);
        CommandOutput.Print(new JsonObject
        {
            ["ok"] = ok, ["applied"] = r.Change != null, ["dryRun"] = dryRun, ["change"] = r.Change?.Number, ["label"] = r.Label,
            // 書かなかったときの版は、今のファイルの物
            ["revision"] = (r.Change != null ? r.Project.Files : new ProjectFiles(r.Project.Root)).Revision(r.Project.AumapFile),
            ["added"] = new JsonArray(r.Added.Select(a => (JsonNode)new JsonObject { ["index"] = a.Op, ["op"] = a.Operation, ["as"] = a.Alias, ["id"] = a.Id }).ToArray()),
            ["notes"] = ProjectCommands.Strings(r.Notes),
            ["files"] = ProjectCommands.Strings(r.Files),
            ["newErrors"] = CommandOutput.Diagnostics(newErrors, r.Project),
            ["diagnostics"] = CommandOutput.Diagnostics(r.Diagnostics, r.Project),
        });
        return ok ? ExitCodes.Ok : ExitCodes.Failed;
    }

    public static int History(string[] args)
    {
        var line = new CommandLine(args, ["--limit"], ["--ops"]);
        line.AtMost(1);
        int limit = line.Value("--limit") is { } l ? Number(l, "--limit") : 20;
        var all = ProjectStore.History(Path.GetDirectoryName(line.Project())!);
        var reverted = all.Where(c => c.Reverts != null).Select(c => c.Reverts!.Value).ToHashSet();
        CommandOutput.Print(new JsonObject
        {
            ["ok"] = true, ["count"] = all.Count, ["undoable"] = ProjectStore.LastUndoable(all)?.Number,
            ["changes"] = new JsonArray(all.AsEnumerable().Reverse().Take(limit).Select(c => (JsonNode)Describe(c, reverted.Contains(c.Number), line.Has("--ops"))).ToArray()),
        });
        return ExitCodes.Ok;
    }

    public static int Revert(string[] args)
    {
        var line = new CommandLine(args, ["--author"], []);
        line.AtMost(2);
        var record = Changes.Revert(line.Project(), line.Positional.Count > 1 ? Number(line.Positional[1], "番号") : null, line.Value("--author"));
        CommandOutput.Print(new JsonObject { ["ok"] = true, ["change"] = Describe(record, false, false) });
        return ExitCodes.Ok;
    }

    static int Number(string text, string what) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : throw new UsageException($"{what} は数で指定してください: {text}");

    static JsonObject Describe(ChangeRecord c, bool reverted, bool ops)
    {
        var o = new JsonObject
        {
            ["number"] = c.Number, ["time"] = c.Time.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture), ["author"] = c.Author, ["label"] = c.Label,
            ["reverts"] = c.Reverts, ["reverted"] = reverted, ["files"] = ProjectCommands.Strings(c.Files.Select(f => f.Path)),
        };
        if (ops) o["ops"] = c.Ops?.DeepClone();
        return o;
    }
}
