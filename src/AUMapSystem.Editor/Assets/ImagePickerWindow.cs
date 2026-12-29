using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;

namespace AUMapSystem.Editor;

/// <summary>
/// 画像を選ぶウィンドウ（アセットのウィンドウの画像の欄の「画像を変更」）。アセットパックのメディアの画像（外部に公開・非公開のどちらも）を、プレビュー付きで並べる。
/// 「ディスクから画像を取り込む」なら、選んだファイルを Import に返す（取り込むのは、開いた側）
/// </summary>
public sealed class ImagePickerWindow : Window
{
    readonly AssetPack pack;
    readonly AssetGrid grid = new() { TileSize = 96 };
    readonly TextBox search = new() { PlaceholderText = UiText.T("AssetViews._search.1"), MinHeight = 26, Padding = new Thickness(6, 2), Width = 220 };
    readonly Button ok = new() { Content = UiText.T("AssetViews._ok.1"), IsEnabled = false, Padding = new Thickness(16, 4) };

    /// <summary>選んだ画像（アセットパックの中のパス。選ばなければ null）</summary>
    public string? Result { get; private set; }
    /// <summary>取り込むファイル（選ばなければ null）</summary>
    public string? Import { get; private set; }

    public ImagePickerWindow(AssetPack pack, string? current)
    {
        this.pack = pack;
        Title = UiText.T("image.change");
        Width = 760; Height = 520; MinWidth = 520; MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = AppTheme.ListBackground;

        var import = new Button { Content = UiText.T("image.import"), Padding = new Thickness(12, 4) };
        var cancel = new Button { Content = UiText.T("AssetViews.AssetPickerWindow.3"), Padding = new Thickness(12, 4) };
        import.Click += async (_, _) => { if ((await PickFiles(this, false)).FirstOrDefault() is { } file) ChooseFile(file); };
        cancel.Click += (_, _) => Close();
        ok.Click += (_, _) => Choose(grid.Current);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } };
        DockPanel.SetDock(import, Dock.Left);
        var buttons = new DockPanel { Margin = new Thickness(8), Children = { import, right } };
        search.HorizontalAlignment = HorizontalAlignment.Left;
        search.Margin = new Thickness(8, 8, 8, 4);
        DockPanel.SetDock(search, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        Content = new DockPanel { Children = { search, buttons, grid } };

        grid.Selected += _ => ok.IsEnabled = true;
        grid.Activated += Choose;
        search.TextChanged += (_, _) => Fill();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key == Key.Enter && grid.Current != null) { Choose(grid.Current); e.Handled = true; }
        };
        Fill();
        if (Entries().FirstOrDefault(e => string.Equals(e.Name, current, StringComparison.OrdinalIgnoreCase)) is { } now) grid.Select(now);
    }

    /// <summary>並べる画像（メディアの画像の、画像のアセットとしての形）</summary>
    internal IEnumerable<AssetEntry> Entries()
    {
        var q = search.Text?.Trim() ?? "";
        return pack.Files.Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && f.Contains(q, StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase)
            .Select(f => new AssetEntry(AssetKind.Image, pack, f, f, f, null));
    }

    void Fill() => grid.Show(Entries(), e => AssetPack.IsPrivate(e.Name) ? UiText.T("media.private") : null);

    internal void Choose(AssetEntry? e)
    {
        if (e == null) return;
        Result = e.Name;
        Close();
    }

    internal void ChooseFile(string file)
    {
        Import = file;
        Close();
    }

    /// <summary>ディスクから PNG を選ぶ</summary>
    public static async Task<List<string>> PickFiles(Window owner, bool multiple)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = UiText.T("AssetEditorWindow.PickImages.1"), AllowMultiple = multiple, FileTypeFilter = [new FilePickerFileType(UiText.T("AssetEditorWindow.Images.1")) { Patterns = ["*.png"] }],
        });
        return files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
    }
}
