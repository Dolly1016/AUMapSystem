using System.Text.Json;
using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace AUMapSystem.Editor;

/// <summary>ウィンドウを開く。スタート画面と主な画面の、どちらからでも同じ開き方にする。最後のウィンドウを閉じるまで、アプリは続く</summary>
public static class AppWindows
{
    /// <summary>開いているアセットプロジェクト（マップとは別に開く）</summary>
    static readonly List<AssetWindow> assetProjects = new();
    static readonly List<MainWindow> maps = new();
    static StartWindow? start;
    internal static IReadOnlyList<MainWindow> Maps => maps;

    static FilePickerFileType MapType => new(UiText.T("picker.mapType")) { Patterns = ["*" + MapProject.Extension] };
    static FilePickerFileType AssetType => new(UiText.T("picker.assetType")) { Patterns = ["*" + AssetProject.Extension] };

    /// <summary>マップかアセットプロジェクトを読む。読めなければ、理由を error に入れて null</summary>
    public static MapSession? Session(string path, out string? error)
    {
        error = File.Exists(path) ? null : path + UiText.T("start.recent.missing");
        if (error != null) return null;
        MapSession session;
        try { session = new MapSession(path); }
        catch (Exception e) when (Faults.IsFile(e) || e is JsonException or DiagnosticException) { error = e.Message; return null; }
        Settings.Shared.AddRecent(path);
        return session;
    }

    /// <summary>マップかアセットプロジェクトを、そのウィンドウで開く。開けなければ、理由を返す</summary>
    public static string? Open(string path)
    {
        string? error;
        if (MapProject.IsAssetFile(path)) OpenAssetProject(path, out error);
        else if (Session(path, out error) is { } session) Show(new MainWindow(session));
        return error;
    }

    /// <summary>アセットプロジェクトを開く（もう開いていれば、前に出す）</summary>
    public static AssetWindow? OpenAssetProject(string path, out string? error)
    {
        error = null;
        path = Path.GetFullPath(path);
        if (assetProjects.FirstOrDefault(w => string.Equals(w.Session.AumapPath, path, StringComparison.OrdinalIgnoreCase)) is { } open) { open.Activate(); return open; }
        if (Session(path, out error) is not { } project) return null;
        var window = new AssetWindow(project);
        assetProjects.Add(window);
        window.Closed += (_, _) => { assetProjects.Remove(window); project.Dispose(); };
        Show(window);
        return window;
    }

    /// <summary>スタート画面を開く（もう開いていれば、前に出す）</summary>
    public static StartWindow Start()
    {
        if (start != null) { start.Activate(); return start; }
        start = new StartWindow();
        start.Closed += (_, _) => start = null;
        Show(start);
        return start;
    }

    static void Show(Window w)
    {
        w.Show();
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d) d.MainWindow = w;
    }

    internal static void Track(MainWindow w)
    {
        maps.Add(w);
        w.Closed += (_, _) => maps.Remove(w);
    }

    /// <summary>ゲームから取り込み直した: 開いているマップとアセットプロジェクトを、新しいデータで読み直す</summary>
    public static void GameDataChanged()
    {
        GameData.Forget();
        SoundPlayer.Forget();
        foreach (var w in maps) w.Session?.Reload();
        foreach (var w in assetProjects) w.Session.Reload();
    }

    /// <summary>指定してある Among Us が、前に抽出したときから変わっていれば、裏で抽出し直す（起動したとき）。Among Us が無ければ、何もしない</summary>
    public static async Task UpdateGameData(GameImportProgress.Import? import = null)
    {
        if (Settings.Shared.GameExe is not { } exe || !File.Exists(exe)) return;
        void Say(string key, object? values = null) { foreach (var w in maps) w.Session?.Say(UiText.T(key, values)); }
        import ??= (folder, progress, cancel) => Tools.Game(progress, cancel, "import", folder, "--if-changed");
        string? error = null;
        bool started = false;
        try
        {
            var result = await import(Path.GetDirectoryName(exe)!, _ => Dispatcher.UIThread.Post(() => { if (!started) { started = true; Say("gameImport.updating"); } }), default);
            if (result.ExitCode != ExitCodes.Ok) error = result.ErrorMessage;
            else if ((bool?)result.Output["extracted"] == true) { GameDataChanged(); Say("gameImport.updated"); }
        }
        catch (Exception e) when (Faults.IsProcess(e)) { error = e.Message; }
        if (error != null) Say("gameImport.failed", new { error });
    }

    static async Task<string?> Pick(Window owner, string title, FilePickerFileType type) =>
        (await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = UiText.T(title), AllowMultiple = false, FileTypeFilter = [type] })).FirstOrDefault()?.TryGetLocalPath();

    public static Task<string?> PickMap(Window owner) => Pick(owner, "picker.openMap", MapType);
    public static Task<string?> PickAssetProject(Window owner) => Pick(owner, "picker.openAssets", AssetType);
}
