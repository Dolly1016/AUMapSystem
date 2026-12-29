using AUMapSystem.Core;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AUMapSystem.Game;

/// <summary>ライブラリで見つけた Among Us</summary>
/// <param name="Store">steam か epic</param>
/// <param name="Path">Among Us.exe のあるディレクトリ</param>
public sealed record InstalledGame(string Store, string Path);

/// <summary>Steam、次に Epic Games のライブラリから、Among Us を探す</summary>
public static class GameLibraries
{
    const string Exe = "Among Us.exe";

    /// <summary>見つけた順（Steam が先）</summary>
    public static List<InstalledGame> Find() => Find(SteamFolders(), EpicFolder());

    /// <param name="steams">Steam のディレクトリ</param>
    /// <param name="epic">Epic Games Launcher の Data ディレクトリ</param>
    public static List<InstalledGame> Find(IEnumerable<string> steams, string epic) =>
        steams.SelectMany(InSteam).Select(p => new InstalledGame("steam", p)).Concat(InEpic(epic).Select(p => new InstalledGame("epic", p)))
            .Where(g => File.Exists(Path.Combine(g.Path, Exe)))
            .Select(g => g with { Path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(g.Path)) })
            .DistinctBy(g => g.Path, StringComparer.OrdinalIgnoreCase).ToList();

    static IEnumerable<string> SteamFolders()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        if (key?.GetValue("SteamPath") is string path) yield return path;
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
    }

    static string EpicFolder()
    {
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Epic Games\EpicGamesLauncher");
        if (key?.GetValue("AppDataPath") is string path) return path;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data");
    }

    /// <summary>ライブラリの一覧は steamapps/libraryfolders.vdf</summary>
    static IEnumerable<string> InSteam(string steam)
    {
        var libraries = Regex.Matches(Read(Path.Combine(steam, "steamapps", "libraryfolders.vdf")), "\"path\"\\s+\"([^\"]+)\"").Select(m => m.Groups[1].Value.Replace(@"\\", @"\"));
        return libraries.Prepend(steam).Select(l => Path.Combine(l, "steamapps", "common", "Among Us"));
    }

    /// <summary>入れたゲームごとに Manifests/*.item（JSON）がある</summary>
    static IEnumerable<string> InEpic(string data)
    {
        var manifests = Path.Combine(data, "Manifests");
        if (!Directory.Exists(manifests)) yield break;
        foreach (var file in Directory.GetFiles(manifests, "*.item").Order(StringComparer.Ordinal))
        {
            JsonNode? item;
            try { item = JsonNode.Parse(Read(file)); }
            catch (JsonException) { continue; }
            if ((string?)item?["InstallLocation"] is { Length: > 0 } folder && (bool?)item["bIsIncompleteInstall"] != true) yield return folder;
        }
    }

    /// <summary>読めなければ空（ほかの場所は探し続ける）</summary>
    static string Read(string file)
    {
        try { return File.Exists(file) ? File.ReadAllText(file) : ""; }
        catch (Exception e) when (Faults.IsFile(e)) { return ""; }
    }
}
