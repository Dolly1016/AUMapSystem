using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AUMapSystem.Editor;

/// <summary>
/// スタート画面。ファイルを渡さずに起動したときに出す。左に、最近開いたマップとアセットプロジェクト、右に、新規作成・マップを開く・アセットプロジェクトを開く。
/// 開けたら閉じる。開けなければ、理由を出して残る
/// </summary>
public sealed class StartWindow : Window
{
    readonly StackPanel recent = new() { Spacing = 2 };
    readonly TextBlock error = new() { Foreground = Brushes.OrangeRed, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };

    // 画面のテストから触る部品
    internal string Error => error.Text ?? "";

    public StartWindow()
    {
        Title = UiText.T("start.title");
        Width = 920; Height = 580; MinWidth = 700; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = AppTheme.Panel;

        static TextBlock Heading(string key) => new() { Text = UiText.T(key), FontSize = 18, FontWeight = FontWeight.Bold, Margin = new Thickness(0, 0, 0, 6) };
        var actions = new StackPanel
        {
            Spacing = 8, Width = 330,
            Children =
            {
                Heading("start.actions"),
                Action("start.new", null, NewProject),
                Action("start.openMap", "start.openMap.sub", async () => { if (await AppWindows.PickMap(this) is { } p) Open(p); }),
                Action("start.openAssets", "start.openAssets.sub", async () => { if (await AppWindows.PickAssetProject(this) is { } p) Open(p); }),
                error,
            },
        };
        var heading = Heading("start.recent");
        DockPanel.SetDock(heading, Dock.Top);
        var left = new DockPanel { Margin = new Thickness(0, 0, 24, 0), Children = { heading, AppTheme.Framed(new ScrollViewer { Content = recent }) } };
        DockPanel.SetDock(actions, Dock.Right);
        Content = new DockPanel { Margin = new Thickness(28, 22), Children = { actions, left } };
        FillRecent();
    }

    Button Action(string title, string? sub, Func<Task> run)
    {
        var body = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = UiText.T(title), FontSize = 15, FontWeight = FontWeight.SemiBold } } };
        if (sub != null) body.Children.Add(new TextBlock { Text = UiText.T(sub), Foreground = AppTheme.Dim, TextWrapping = TextWrapping.Wrap });
        var b = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(14, 10), MinHeight = 64, Content = body, Tag = title,
        };
        b.Click += async (_, _) => { error.Text = ""; await run(); };
        return b;
    }

    void FillRecent()
    {
        void Group(string title, List<string> paths)
        {
            recent.Children.Add(new TextBlock { Text = UiText.T(title), FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 10, 0, 3) });
            if (paths.Count == 0) recent.Children.Add(new TextBlock { Text = UiText.T("start.recent.empty"), Foreground = AppTheme.Dim, Margin = new Thickness(8, 2) });
            foreach (var p in paths)
            {
                bool exists = File.Exists(p);
                var b = new Button
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                    Background = Brushes.Transparent, Padding = new Thickness(8, 5), IsEnabled = exists, Tag = p,
                    Content = new StackPanel
                    {
                        Spacing = 1,
                        Children =
                        {
                            new TextBlock { Text = Path.GetFileName(p) + (exists ? "" : UiText.T("start.recent.missing")), FontWeight = FontWeight.SemiBold },
                            new TextBlock { Text = Path.GetDirectoryName(p), Foreground = AppTheme.Dim, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis },
                        },
                    },
                };
                ToolTip.SetTip(b, p);
                b.Click += (_, _) => Open(p);
                recent.Children.Add(b);
            }
        }
        Group("start.recent.maps", Settings.Shared.RecentMaps);
        Group("start.recent.assets", Settings.Shared.RecentAssets);
    }

    /// <summary>新規作成の場所の既定: 最近開いたプロジェクトのディレクトリの親。無ければドキュメント</summary>
    internal static string DefaultLocation() =>
        Settings.Shared.RecentMaps.Concat(Settings.Shared.RecentAssets).Select(p => Path.GetDirectoryName(Path.GetDirectoryName(p))).FirstOrDefault(Directory.Exists)
        ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    async Task NewProject()
    {
        var w = new NewProjectWindow(DefaultLocation());
        await w.ShowDialog(this);
        if (w.Result is { } path) Open(path);
    }

    /// <summary>そのウィンドウで開いて、スタート画面を閉じる</summary>
    internal void Open(string path)
    {
        error.Text = "";
        if (AppWindows.Open(path) is { } message) ShowError(message);
        else Close();
    }

    /// <summary>開けなかった理由を出す</summary>
    public void ShowError(string message) => error.Text = message;
}
