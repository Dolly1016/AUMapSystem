using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace AUMapSystem.Editor;

/// <summary>
/// 初回のセットアップ。ライブラリで見つけた Among Us を使うか尋ね、使わなければ Among Us.exe を指定してもらい、そのディレクトリから取り込む。取り込めたら、設定に exe を書いて Completed を出す。
/// 取り込めなければ、理由を欄に出し、指定し直せる。後で指定することもできる
/// </summary>
public sealed class SetupWindow : Window
{
    internal const string Exe = "Among Us.exe";

    readonly Settings settings;
    readonly Button pick = new() { Content = UiText.T("setup.pickExe"), Padding = new Thickness(16, 6), HorizontalAlignment = HorizontalAlignment.Left };
    readonly Button later = new() { Content = UiText.T("setup.later"), Padding = new Thickness(16, 6) };
    internal readonly GameImportProgress Progress;
    internal readonly FoundGames Found;

    /// <summary>セットアップが終わった</summary>
    public event Action? Completed;

    public SetupWindow(Settings settings, GameImportProgress.Import? import = null, FoundGames.Finder? find = null)
    {
        this.settings = settings;
        Progress = new GameImportProgress(import) { IsVisible = false };
        Found = new FoundGames(find);
        Found.Chosen += folder => _ = Import(Path.Combine(folder, Exe));
        Title = UiText.T("setup.title");
        Width = 640; Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = AppTheme.Panel;
        pick.Classes.Add("accent");
        pick.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = UiText.T("setup.pickExe"), AllowMultiple = false, FileTypeFilter = [new FilePickerFileType(Exe) { Patterns = [Exe] }],
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is { } exe) await Import(exe);
        };
        later.Click += (_, _) =>
        {
            settings.SetupLater = true;
            settings.Save();
            Completed?.Invoke();
        };
        var top = new StackPanel { Spacing = 16, Margin = new Thickness(24, 24, 24, 12), Children = { new TextBlock { Text = UiText.T("setup.message"), TextWrapping = TextWrapping.Wrap, FontSize = 14 }, Found, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { pick, later } } } };
        DockPanel.SetDock(top, Dock.Top);
        Content = new DockPanel { Children = { top, new Border { Margin = new Thickness(24, 0, 24, 24), Child = Progress } } };
        Closing += (_, _) => Progress.Cancel();
        Opened += async (_, _) => await Found.Ask(pick);
    }

    internal async Task Import(string exe)
    {
        pick.IsEnabled = later.IsEnabled = Found.IsEnabled = false;
        Progress.IsVisible = true;
        try
        {
            if (!await Progress.Run(Path.GetDirectoryName(exe)!)) return;
            settings.GameExe = Path.GetFullPath(exe);
            settings.Save();
            Completed?.Invoke();
        }
        finally { pick.IsEnabled = later.IsEnabled = Found.IsEnabled = true; }
    }
}
