using AUMapSystem.Core;
using System.Text.Json;

namespace AUMapSystem.Editor;

/// <summary>
/// ユーザーごとの設定（最近開いたマップ・アセットプロジェクト）。%LOCALAPPDATA%/AUMapEditor/settings.json。プロジェクトには書かない。
/// ウィンドウどうしで 1 つを使う（Shared。別々に読むと、後から書いたウィンドウが、ほかのウィンドウの足した物を消すため）
/// </summary>
public sealed class Settings
{
    public List<string> RecentMaps { get; set; } = new();
    /// <summary>最近開いたアセットプロジェクト（.auasset）</summary>
    public List<string> RecentAssets { get; set; } = new();
    /// <summary>Among Us.exe。指定していなければ null（ゲームの画像は表示できず、音は鳴らせない）</summary>
    public string? GameExe { get; set; }

    /// <summary>初回のセットアップで、Among Us の場所を後で指定することにした</summary>
    public bool SetupLater { get; set; }

    /// <summary>初回のセットアップ（Among Us.exe を指定して、画像と音を抽出する）がまだか</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool NeedsSetup => GameExe == null && !SetupLater;

    static Settings? shared;
    public static Settings Shared => shared ??= Load();

    /// <summary>false なら、変えてもファイルに書かない（確認用に --shot で起動したとき。確認で開いた写しを、最近開いたマップに残さない）</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Persist { get; set; } = true;

    static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AUMapEditor", "settings.json");

    public static Settings Load()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new() : new(); }
        catch (Exception e) when (Faults.IsUnreadable(e)) { return new(); }
    }

    /// <summary>最近開いた物に足す（.auasset はアセットプロジェクトの一覧、ほかはマップの一覧）</summary>
    public void AddRecent(string path)
    {
        path = Path.GetFullPath(path);
        var list = path.EndsWith(".auasset", StringComparison.OrdinalIgnoreCase) ? RecentAssets : RecentMaps;
        list.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, path);
        if (list.Count > 10) list.RemoveRange(10, list.Count - 10);
        Save();
    }

    /// <summary>ファイルに書く（Persist でなければ書かない）</summary>
    public void Save()
    {
        if (!Persist) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e) when (Faults.IsFile(e)) { }   // 設定を書けなくても続ける
    }
}
