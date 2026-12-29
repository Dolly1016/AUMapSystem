using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Operations;

namespace AUMapSystem.Cli;

/// <summary>
/// アセットの書き出し。アセットプロジェクトは zip のパックに、マップのローカルアセットは新しいアセットプロジェクトに。
/// --ops で操作を渡すと、それを適用した後の中身を書き出す（入力は変えない）
/// </summary>
static class ExportCommand
{
    public static int Run(string[] args)
    {
        var line = new CommandLine(args, ["--zip", "--project", "--id", "--name", "--author", "--ops"], []);
        line.AtMost(1);
        var path = line.Project();
        var (zip, target) = (line.Value("--zip"), line.Value("--project"));
        if (zip == null == (target == null)) throw new UsageException("--zip か --project の、どちらか一方を指定してください");
        var log = new DiagnosticLog();
        var project = MapProject.Load(path, new DiagnosticLog());
        if (line.Value("--ops") is { } ops) project = Changes.Preview(project, ChangeRequest.Parse(CommandLine.ReadInput(ops)).Ops, new DiagnosticLog());

        string output;
        Action write;
        if (zip != null)
        {
            if (project.PackInfo is not { } info) throw new UsageException("--zip は、アセットプロジェクト（.auasset）に使用します");
            if (new[] { "--id", "--name", "--author" }.FirstOrDefault(line.Has) is { } extra) throw new UsageException($"{extra} は --project と一緒に使用します");
            output = Path.GetFullPath(zip);
            if (!output.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) throw new UsageException("--zip は .zip で終わるファイルにしてください");
            info.Validate(log, project.AumapFile, export: true);
            var pack = project.OwnAssets;
            write = () => AssetProject.WriteZip(output, info, pack.Manifest, pack.Files, pack.Read);
        }
        else
        {
            if (project.IsAssetProject) throw new UsageException("--project は、マップ（.aumap）に使用します");
            var info = new AssetPackInfo(line.Value("--id") ?? throw new UsageException("--id を指定してください"), AssetPackInfo.FirstVersion, line.Value("--name"), line.Value("--author"));
            output = Path.GetFullPath(target!);
            if (!MapProject.IsAssetFile(output)) throw new UsageException($"--project は {AssetProject.Extension} で終わるファイルにしてください");
            info.Validate(log, Path.GetFileName(output));
            write = () => AssetProject.ExportFrom(project.OwnAssets, output, info);
        }
        if (!log.HasErrors)
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                write();
            }
            catch (Exception e) when (Faults.IsFile(e)) { log.Add(DiagnosticCode.EditAssetExportFailed, output, null, new { path = output, error = e.Message }); }
        CommandOutput.Print(new JsonObject { ["ok"] = !log.HasErrors, ["path"] = log.HasErrors ? null : output, ["diagnostics"] = CommandOutput.Diagnostics(log, project) });
        return log.HasErrors ? ExitCodes.Failed : ExitCodes.Ok;
    }
}
