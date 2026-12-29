using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Operations;

namespace AUMapSystem.Cli;

static class CatalogCommands
{
    /// <summary>マップで使えるアセットの一覧（操作の引数に書く参照 ref と、選ぶのに要る情報）</summary>
    public static int Assets(string[] args)
    {
        var line = new CommandLine(args, ["--section", "--name"], []);
        line.AtMost(1);
        var project = MapProject.Load(line.Project(), new DiagnosticLog());
        var section = line.Value("--section");
        if (section != null && !AssetPack.Sections.Contains(section)) throw new UsageException($"節は {string.Join("・", AssetPack.Sections)} のどれかです: {section}");
        var found = AssetCatalog.List(project).Where(e => e.Uid != null && (section == null || e.Kind.Section == section)
            && (line.Value("--name") is not { } n || e.Name.Contains(n, StringComparison.OrdinalIgnoreCase))).ToList();
        CommandOutput.Print(new JsonObject
        {
            ["ok"] = true, ["packs"] = ProjectCommands.Strings(project.Packs.Select(p => $"{p.Id} {p.Version}".Trim())),
            ["assets"] = new JsonArray(found.Select(e => (JsonNode)Describe(e)).ToArray()),
        });
        return ExitCodes.Ok;
    }

    /// <summary>ゲームの部屋の種類（systemType）とタスクの種類（taskTypes）の名前</summary>
    public static int GameNames(string[] args)
    {
        new CommandLine(args, [], []).AtMost(0);
        CommandOutput.Print(new JsonObject { ["systemTypes"] = ProjectCommands.Strings(GameTypes.SystemTypes), ["taskTypes"] = ProjectCommands.Strings(GameTypes.TaskTypes) });
        return ExitCodes.Ok;
    }

    /// <summary>アセットの種類と、定義に書く項目</summary>
    public static int Kinds(string[] args)
    {
        var line = new CommandLine(args, [], []);
        if (line.Positional.FirstOrDefault(s => AssetKind.OfSection(s) == null) is { } unknown) throw new UsageException($"節は {string.Join("・", AssetPack.Sections)} のどれかです: {unknown}");
        var types = new Dictionary<string, JsonObject>();
        var kinds = new JsonObject();
        foreach (var kind in AssetKind.Written.Where(k => line.Positional.Count == 0 || line.Positional.Contains(k.Section)))
        {
            var fields = new JsonObject();
            foreach (var f in kind.Fields)
            {
                var o = new JsonObject { ["type"] = f.Type };
                if (f.Values.Length > 0) o["values"] = ProjectCommands.Strings(f.Values);
                o["description"] = f.Description(kind.Section);
                fields[f.Key] = o;
                if (f.Model != null) ModelShape.Describe(f.Model, types);
            }
            kinds[kind.Section] = new JsonObject { ["name"] = kind.Name, ["template"] = kind.Template(), ["fields"] = fields };
        }
        CommandOutput.Print(new JsonObject { ["kinds"] = kinds, ["types"] = new JsonObject(types.Select(t => KeyValuePair.Create(t.Key, (JsonNode?)t.Value))) });
        return ExitCodes.Ok;
    }

    /// <summary>手元にあるアセットパックの一覧。--import なら、先に zip を取り込む</summary>
    public static int Packs(string[] args)
    {
        var line = new CommandLine(args, ["--import"], []);
        line.AtMost(0);
        var store = new AssetStore();
        StoredPack? imported = null;
        if (line.Value("--import") is { } zip)
        {
            var log = new DiagnosticLog();
            try { imported = store.Import(Path.GetFullPath(zip), log); }
            catch (Exception e) when (Faults.IsFile(e) || e is InvalidDataException) { CommandOutput.Print(CommandOutput.Error("pack", e.Message)); return ExitCodes.Failed; }
            if (imported == null)
            {
                var error = CommandOutput.Error("pack", log.Items.First(d => d.Severity == Severity.Error).Message);
                error["diagnostics"] = CommandOutput.Diagnostics(log, null);
                CommandOutput.Print(error);
                return ExitCodes.Failed;
            }
        }
        var result = new JsonObject { ["ok"] = true };
        if (imported != null) result["imported"] = Describe(imported);
        result["packs"] = new JsonArray(store.List().Select(p => (JsonNode)Describe(p)).ToArray());
        CommandOutput.Print(result);
        return ExitCodes.Ok;
    }

    static JsonObject Describe(StoredPack p) => new() { ["id"] = p.Info.Id, ["version"] = p.Info.Version, ["name"] = p.Info.Name, ["author"] = p.Info.Author, ["path"] = p.Path };

    static JsonObject Describe(AssetEntry e)
    {
        var o = new JsonObject { ["ref"] = e.Ref, ["section"] = e.Kind.Section, ["name"] = e.Name };
        foreach (var key in new[] { "width", "ppu", "taskType", "length" })
            if (e.Def?[key] is JsonValue v) o[key] = v.DeepClone();
        e.Kind.Describe(e, o);
        return o;
    }

    /// <summary>診断のコードの一覧。--markdown なら、文書（Diagnostics.md）の表</summary>
    public static int Codes(string[] args)
    {
        var line = new CommandLine(args, [], ["--markdown"]);
        line.AtMost(0);
        var codes = Enum.GetValues<DiagnosticCode>();
        if (!line.Has("--markdown"))
        {
            CommandOutput.Print(new JsonArray(codes.Select(c => (JsonNode)new JsonObject
            {
                ["code"] = DiagnosticText.IdOf(c), ["name"] = c.ToString(), ["severity"] = DiagnosticText.SeverityOf(c).ToString().ToLowerInvariant(),
                ["title"] = DiagnosticText.Title(c), ["message"] = DiagnosticText.Find(c)?.Message, ["detail"] = DiagnosticText.Detail(c),
            }).ToArray()));
            return ExitCodes.Ok;
        }
        static string Cell(string? s) => (s ?? "").Replace("|", "\\|");
        Console.WriteLine("| コード | 名前 | 重さ | 見出し | 本文 |\n|---|---|---|---|---|");
        foreach (var c in codes)
            Console.WriteLine($"| {DiagnosticText.IdOf(c)} | `{c}` | {DiagnosticText.SeverityOf(c) switch { Severity.Error => "エラー", Severity.Warning => "警告", _ => "情報" }} | {Cell(DiagnosticText.Title(c))} | {Cell(DiagnosticText.Find(c)?.Message)} |");
        return ExitCodes.Ok;
    }
}
