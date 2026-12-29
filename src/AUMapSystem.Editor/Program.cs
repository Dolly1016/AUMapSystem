using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;

namespace AUMapSystem.Editor;

/// <summary>
/// AUMapEditor の画面。AUMapEditor [&lt;マップ&gt;.aumap | &lt;アセットプロジェクト&gt;.auasset]
/// ファイルを渡さなければ、スタート画面を出す（初めてなら、その前にセットアップ）
/// マップの入力は書かない。変えるときは aumap-cli、画像は aumap-render、ゲームからの取り込みは aumap-game を動かす（Tools・MapSession）
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args) =>
        AppBuilder.Configure(() => new App(args)).UseWin32().UseSkia().UseHarfBuzz().With(UiFonts.Options())
            .With(new SkiaOptions { MaxGpuResourceSizeBytes = 512L * 1024 * 1024 })   // マップの全体の画像を、動かすたびに GPU へ送り直さない
            .StartWithClassicDesktopLifetime(args);
}

public sealed class App(string[] args) : Application
{
    public App() : this([]) { }

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        Styles.Add(new Avalonia.Markup.Xaml.Styling.StyleInclude((Uri?)null) { Source = new Uri("avares://Avalonia.Controls.ColorPicker/Themes/Fluent/Fluent.xaml") });
        DesignTheme.Apply(this, DesignTokens.Current);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Exit += (_, _) => Tools.StopGame();
            var path = args.FirstOrDefault(a => a.EndsWith(MapProject.Extension, StringComparison.OrdinalIgnoreCase) || MapProject.IsAssetFile(a));
            if (path != null) { if (AppWindows.Open(path) is { } error) AppWindows.Start().ShowError(error); }
            else if (Settings.Shared.NeedsSetup)
            {
                var setup = new SetupWindow(Settings.Shared);
                setup.Completed += () => { AppWindows.Start(); setup.Close(); };
                setup.Show();
            }
            else AppWindows.Start();
            _ = AppWindows.UpdateGameData();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
