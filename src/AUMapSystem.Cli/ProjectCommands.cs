using System.Text;
using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Cli;

static class ProjectCommands
{
    /// <summary>新しいマップ（組み込みのアセットと、そのアセットテーマを使う）か、アセットプロジェクトを作る</summary>
    public static int New(string[] args)
    {
        var line = new CommandLine(args, ["--kind", "--name", "--id", "--display-name", "--author"], []);
        line.AtMost(1);
        var place = line.Required(0, "場所（ディレクトリ）");
        var name = line.Value("--name") ?? throw new UsageException("--name を指定してください");
        var id = line.Value("--id") ?? NewProjects.SuggestId(name);
        var kind = line.Value("--kind") ?? "map";
        if (kind is not ("map" or "assets")) throw new UsageException($"--kind は map か assets です: {kind}");
        if (kind == "map" && line.Has("--author")) throw new UsageException("--author は --kind assets と一緒に使用します");

        var problems = NewProjects.LocationProblems(name, place).Select(p => (p.Key, Text: UiText.T("newProject.problem." + p.Key, new { value = p.Value }))).ToList();
        var info = new AssetPackInfo(id, AssetPackInfo.FirstVersion, line.Value("--display-name"), line.Value("--author"));
        if (kind == "assets")
        {
            var log = new DiagnosticLog();
            info.Validate(log, name + AssetProject.Extension);
            problems.AddRange(log.Items.Select(d => (d.Code.ToString(), d.Message)));
        }
        else if (id != "" && NewProjects.MapIdProblem(id) is { } bad) problems.Add((bad.Key, UiText.T("newProject.problem." + bad.Key, new { value = bad.Value })));
        if (problems.Count > 0)
        {
            CommandOutput.Print(CommandOutput.Error(problems[0].Key, string.Join(" ", problems.Select(p => p.Text))));
            return ExitCodes.Failed;
        }
        var path = kind == "map" ? NewProjects.CreateMap(place, name, id, info.Name ?? "") : NewProjects.CreateAssets(place, name, info);
        CommandOutput.Print(new JsonObject { ["ok"] = true, ["path"] = Path.GetFullPath(path) });
        return ExitCodes.Ok;
    }

    /// <summary>読み込みと、参照・値の検査</summary>
    public static int Check(string[] args)
    {
        var line = new CommandLine(args, [], []);
        line.AtMost(1);
        var diags = new DiagnosticLog();
        var project = MapProject.Load(line.Project(), diags);
        CommandOutput.Print(new JsonObject
        {
            ["ok"] = !diags.HasErrors, ["revision"] = project.Files.Revision(project.AumapFile), ["errors"] = diags.Count(Severity.Error), ["warnings"] = diags.Count(Severity.Warning),
            ["diagnostics"] = CommandOutput.Diagnostics(diags, project),
        });
        return diags.HasErrors ? ExitCodes.Failed : ExitCodes.Ok;
    }

    /// <summary>入力を正規の書式に書き直す。書き直すと意味が変わるファイルがあれば、何も書かない</summary>
    public static int Format(string[] args)
    {
        var line = new CommandLine(args, [], []);
        line.AtMost(1);
        var aumap = line.Map();
        using var store = ProjectStore.Open(Path.GetDirectoryName(aumap)!);
        var project = MapProject.Load(aumap, new DiagnosticLog());
        var changes = new Dictionary<string, byte[]?>();
        var refused = new List<string>();
        void Add<T>(string file)
        {
            var text = project.Files.ReadText(file);
            var again = ModelJson.Write(ModelJson.Read<T>(text));
            if (again == text) return;
            if (CanonicalJson.SemanticEquals(JsonNode.Parse(text), JsonNode.Parse(again))) changes[file] = Encoding.UTF8.GetBytes(again);
            else refused.Add(file);
        }
        Add<MapDocument>(project.AumapFile);
        foreach (var f in project.Buildings.Values.Select(b => b.Placement.File).Concat(project.Unplaced.Select(u => u.File))) Add<Building>(f);
        var record = refused.Count == 0 ? store.Commit(changes, UiText.T("op.label.format")) : null;
        CommandOutput.Print(new JsonObject
        {
            ["ok"] = refused.Count == 0, ["change"] = record?.Number, ["formatted"] = Strings(record?.Files.Select(f => f.Path) ?? []), ["refused"] = Strings(refused),
        });
        return refused.Count == 0 ? ExitCodes.Ok : ExitCodes.Failed;
    }

    public static JsonArray Strings(IEnumerable<string> items) => new(items.Select(x => (JsonNode)x).ToArray());
}
