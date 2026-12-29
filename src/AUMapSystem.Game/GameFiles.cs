using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Game;

/// <summary>このプログラムが分かっている失敗（使う人に知らせて終わる）</summary>
public sealed class PackException(string message) : Exception(message);

/// <summary>読むゲームのファイル</summary>
public sealed record GameFiles(string Root, string MapsBundle, string GameAssembly, string Metadata)
{
    const string BundleName = "initialmaps_assets_all.bundle";

    /// <summary>ゲームのディレクトリ（書かなければ、GameLibraries が最初に見つけた物）と、その中の読むファイル</summary>
    public static GameFiles Find(string? root)
    {
        root ??= GameLibraries.Find().FirstOrDefault()?.Path ?? throw new PackException(UiText.T("gameImport.gameNotFound"));
        if (!Directory.Exists(root)) throw new PackException(UiText.T("gameImport.folderMissing", new { path = root }));
        var data = Path.Combine(root, "Among Us_Data");
        var aa = Path.Combine(data, "StreamingAssets", "aa");
        // 配信先（Steam / Epic など）ごとにディレクトリが分かれている（aa/<配信先>/<プラットフォーム>/）
        var bundle = Directory.Exists(aa) ? Directory.GetFiles(aa, BundleName, SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal).FirstOrDefault() : null;
        if (bundle == null) throw new PackException(UiText.T("gameImport.fileMissing", new { file = BundleName, dir = aa }));
        var ga = Path.Combine(root, "GameAssembly.dll");
        var md = Path.Combine(data, "il2cpp_data", "Metadata", "global-metadata.dat");
        if (!File.Exists(ga)) throw new PackException(UiText.T("gameImport.fileMissing", new { file = "GameAssembly.dll", dir = root }));
        if (!File.Exists(md)) throw new PackException(UiText.T("gameImport.fileMissing", new { file = "global-metadata.dat", dir = Path.GetDirectoryName(md) }));
        return new GameFiles(root, bundle, ga, md);
    }

    /// <summary>どのゲームの、どの時点のファイルか。変わっていれば、抽出し直す</summary>
    public JsonObject Stamp => new()
    {
        ["game"] = Root, ["list"] = GameAssets.ListHash, ["bundleSize"] = new FileInfo(MapsBundle).Length, ["bundleTime"] = File.GetLastWriteTimeUtc(MapsBundle).Ticks,
    };

    /// <summary>dir に抽出してある物が、このゲームの物か</summary>
    public bool UpToDate(string dir)
    {
        var stamp = Path.Combine(dir, "media", GameAssets.StampFile);
        return File.Exists(stamp) && File.ReadAllText(stamp) == Stamp.ToJsonString();
    }
}
