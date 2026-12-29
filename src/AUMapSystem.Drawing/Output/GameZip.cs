using System.IO.Compression;
using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Drawing;

/// <summary>
/// ゲームで遊ぶためのマップの zip。出力のディレクトリの目録（MapManifest.json）と、目録の files のファイルを入れる。
/// 同じ出力からはいつも同じバイト列になるようにする（並びは目録 → files の順、時刻は 1980-01-01 に固定）。
/// ゲームのプラグイン（AUMapRuntime）は、zip の sha256 で全員が同じマップを持っているかを比べる
/// </summary>
public static class GameZip
{
    static readonly DateTimeOffset FixedTime = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>既定の書き出し先: プロジェクトの build/&lt;目録の name&gt;.zip</summary>
    public static string DefaultPath(MapProject project, string outDir)
    {
        var name = Manifest(outDir)["name"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(project.AumapPath);
        return Path.Combine(project.Root, "build", name + ".zip");
    }

    static JsonNode Manifest(string outDir)
        => JsonNode.Parse(File.ReadAllText(Path.Combine(outDir, OutputFiles.ManifestFile))) ?? throw new InvalidDataException(OutputFiles.ManifestFile);

    /// <summary>出力のディレクトリ（aumap-render build の出力）を zip にする。入れたファイルの名前を返す</summary>
    public static List<string> Write(string outDir, string zipPath)
    {
        var names = new List<string> { OutputFiles.ManifestFile };
        names.AddRange((Manifest(outDir)["files"]?.AsArray() ?? new JsonArray()).Select(f => f!.GetValue<string>()));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(zipPath))!);
        var tmp = zipPath + ".tmp";
        using (var fs = File.Create(tmp))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            foreach (var n in names)
            {
                var e = zip.CreateEntry(n, CompressionLevel.Optimal);
                e.LastWriteTime = FixedTime;
                using var s = e.Open();
                s.Write(File.ReadAllBytes(Path.Combine(outDir, n)));
            }
        File.Move(tmp, zipPath, true);
        return names;
    }
}
