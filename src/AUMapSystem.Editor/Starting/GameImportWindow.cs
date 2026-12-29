using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;

namespace AUMapSystem.Editor;

/// <summary>Among Us の場所を決めるウィンドウ。ディレクトリを選ぶと、画像と音を抽出し、できたら設定に書く。経過は下の欄に出す。閉じると、取り込みも止める</summary>
public sealed class GameImportWindow : Window
{
    internal readonly TextBox Folder = new() { MinWidth = 420 };
    internal readonly GameImportProgress Progress;
    readonly Button run = new() { Content = UiText.T("gameImport.run") };

    internal readonly FoundGames Found;

    public GameImportWindow(GameImportProgress.Import? import = null, FoundGames.Finder? find = null)
    {
        Progress = new GameImportProgress(import);
        Found = new FoundGames(find) { Margin = new Thickness(14, 14, 14, 4) };
        Found.Chosen += folder => { Folder.Text = folder; _ = Run(); };
        Title = UiText.T("gameImport.title");
        Width = 760; Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var browse = new Button { Content = UiText.T("gameImport.browse"), Margin = new Thickness(6, 0, 0, 0) };
        browse.Click += async (_, _) =>
        {
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = UiText.T("gameImport.folder"), AllowMultiple = false });
            if (picked.FirstOrDefault()?.TryGetLocalPath() is { } p) Folder.Text = p;
        };
        run.Classes.Add("accent");
        run.Click += (_, _) => _ = Run();
        DockPanel.SetDock(browse, Dock.Right);
        var sheet = new PropertySheet(150) { Margin = new Thickness(14, 12, 14, 6) };
        sheet.Field(UiText.T("gameImport.folder"), new DockPanel { Children = { browse, Folder } });
        var top = new StackPanel { Children = { Found, sheet, new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 14, 8), Children = { run } } } };
        DockPanel.SetDock(top, Dock.Top);
        Content = new DockPanel { Background = AppTheme.Panel, Children = { top, new Border { Margin = new Thickness(14, 0, 14, 14), Child = Progress } } };
        Closing += (_, _) => Progress.Cancel();
        Opened += async (_, _) =>
        {
            // 指定してあるゲーム。無ければライブラリから探して、使うか尋ねる
            if (Settings.Shared.GameExe is { } exe && File.Exists(exe)) Folder.Text = Path.GetDirectoryName(exe);
            else await Found.Ask(run);
        };
    }

    internal async Task Run()
    {
        run.IsEnabled = Found.IsEnabled = false;
        var folder = (Folder.Text ?? "").Trim();
        try
        {
            if (!await Progress.Run(folder)) return;
            Settings.Shared.GameExe = Path.GetFullPath(Path.Combine(folder, SetupWindow.Exe));
            Settings.Shared.Save();
        }
        finally { run.IsEnabled = Found.IsEnabled = true; }
    }
}
