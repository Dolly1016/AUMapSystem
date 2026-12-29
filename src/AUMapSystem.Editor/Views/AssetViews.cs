using AUMapSystem.Core;
using Avalonia.Controls.Primitives;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Media;
using Avalonia;

namespace AUMapSystem.Editor;

/// <summary>パックの中の画像を、表示用の画像にして覚えておく（読めなければ null）</summary>
public static class AssetImages
{
    static readonly Dictionary<string, Bitmap?> cache = new();

    public static Bitmap? Get(AssetPack pack, string? inner)
    {
        if (inner == null) return null;
        var key = pack.FileKey(inner);
        if (cache.TryGetValue(key, out var b)) return b;
        try
        {
            var bytes = pack.Read(inner);
            b = bytes == null ? null : new Bitmap(new MemoryStream(bytes));
        }
        catch (Exception e) when (Faults.IsLibrary(e)) { b = null; }
        return cache[key] = b;
    }

    /// <summary>ファイルの画像</summary>
    public static Bitmap? File(string path)
    {
        var key = $"{path}|{System.IO.File.GetLastWriteTimeUtc(path).Ticks}";
        if (cache.TryGetValue(key, out var b)) return b;
        try { b = new Bitmap(path); } catch (Exception e) when (Faults.IsLibrary(e)) { b = null; }
        return cache[key] = b;
    }
}

/// <summary>Among Us のデータが無くて表示できないときの模様（どの画面でも同じ物）</summary>
public static class UnavailableView
{
    static readonly Dictionary<(int, int), Bitmap> made = new();

    public static void Draw(DrawingContext ctx, Rect r)
    {
        var size = (Math.Max(1, (int)r.Width), Math.Max(1, (int)r.Height));
        if (!made.TryGetValue(size, out var b)) made[size] = b = new Bitmap(new MemoryStream(Unavailable.Png(size.Item1, size.Item2)));
        ctx.DrawImage(b, r);
    }
}

/// <summary>アセットのプレビュー。描き方は種類ごと（AssetPainter）</summary>
public sealed class AssetPreview : Control
{
    const double Cell = 8;
    static readonly IBrush Light = new SolidColorBrush(Color.FromRgb(58, 60, 68)), Dark = new SolidColorBrush(Color.FromRgb(48, 50, 57));

    readonly AssetPainter painter;
    readonly AssetPicture picture;

    public AssetPreview(AssetEntry e)
    {
        painter = AssetPainter.Of(e.Kind);
        picture = new(e, painter.Image(e), InvalidateVisual);
        ClipToBounds = true;
    }

    public override void Render(DrawingContext ctx)
    {
        var r = new Rect(Bounds.Size);
        // 透明な所が分かるように、市松パターンの地
        for (double y = 0; y < r.Height; y += Cell)
            for (double x = 0; x < r.Width; x += Cell)
                ctx.FillRectangle(((int)(x / Cell) + (int)(y / Cell)) % 2 == 0 ? Light : Dark, new Rect(x, y, Math.Min(Cell, r.Width - x), Math.Min(Cell, r.Height - y)));
        painter.Paint(ctx, r, picture);
    }
}

/// <summary>
/// アセットの並び（プレビューの付いたタイル）。アセット一覧と、目的別のアセットビューアで共通。
/// タイルを押すと Selected、ダブルクリックで Activated。使い道（Uses）があれば、タイルの下に小さく出す
/// </summary>
public sealed class AssetGrid : ScrollViewer
{
    /// <summary>ScrollViewer の見た目（テンプレート）を使う。継承した型は、そのままでは ScrollViewer のテンプレートが当たらず、スクロールしない</summary>
    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    readonly WrapPanel _wrap = new() { Margin = new Thickness(4) };
    readonly List<(Border Tile, AssetEntry Entry)> _tiles = new();
    public AssetEntry? Current { get; private set; }

    internal IEnumerable<AssetEntry> Entries => _tiles.Select(t => t.Entry);
    public event Action<AssetEntry>? Selected;
    public event Action<AssetEntry>? Activated;
    public double TileSize { get; init; } = 92;

    public AssetGrid() { Content = _wrap; HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled; }

    public void Show(IEnumerable<AssetEntry> entries, Func<AssetEntry, string?>? note = null)
    {
        _wrap.Children.Clear(); _tiles.Clear();
        foreach (var e in entries)
        {
            var stack = new StackPanel { Spacing = 2, Width = TileSize };
            stack.Children.Add(new AssetPreview(e) { Width = TileSize, Height = TileSize * 0.75 });
            stack.Children.Add(new TextBlock { Text = e.Kind.ShortName(e), TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12 });
            if (note?.Invoke(e) is { } n)
                stack.Children.Add(new TextBlock { Text = n, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 11, Foreground = AppTheme.Accent });
            var tile = new Border { Child = stack, Padding = new Thickness(4), Margin = new Thickness(2), CornerRadius = new CornerRadius(3), Cursor = new Cursor(StandardCursorType.Hand) };
            ToolTip.SetTip(tile, UiText.T("AssetViews.Show.1", new { refValue = e.Kind.FullName(e), kind = e.Kind.Name }));
            tile.PointerPressed += (_, ev) =>
            {
                Select(e);
                if (ev.ClickCount == 2) Activated?.Invoke(e);
                ev.Handled = true;
            };
            _tiles.Add((tile, e));
            _wrap.Children.Add(tile);
        }
        if (Current != null && !_tiles.Any(t => t.Entry == Current)) Current = null;
        Paint();
    }

    /// <summary>選んだ印だけを変える（スクロールも知らせもしない）</summary>
    public void Mark(AssetEntry? e)
    {
        Current = e;
        Paint();
    }

    public void Select(AssetEntry? e)
    {
        Mark(e);
        if (e != null)
        {
            if (_tiles.FirstOrDefault(t => t.Entry == e).Tile is { } tile) tile.BringIntoView();
            Selected?.Invoke(e);
        }
    }

    void Paint()
    {
        foreach (var (tile, e) in _tiles) tile.Background = e == Current ? AppTheme.RowSelected : Brushes.Transparent;
    }
}

/// <summary>アセットの詳しい中身（右のパネル。アセット一覧と目的別のアセットビューアで共通）</summary>
public static class AssetDetails
{
    public static void Fill(PropertySheet sheet, AssetEntry? e, IReadOnlyCollection<string>? uses, double previewHeight = 160)
    {
        sheet.Clear();
        if (e == null) { sheet.Title(UiText.T("AssetViews.Fill.1")); return; }
        sheet.Title(e.Kind.ShortName(e), UiText.T("AssetViews.Fill.3", new { kind = e.Kind.Name, id = e.Pack.Id, version = (e.Pack.Version != "" ? " " + e.Pack.Version : "") }));
        sheet.Children.Add(new AssetPreview(e) { Height = previewHeight, Margin = new Thickness(0, 4) });
        if (e.Kind.HasSound)
        {
            SoundFields.PlayButtons(sheet, e);
            if (SoundPlayer.Length(e) is { } length) sheet.Row(UiText.T("sound.length"), UiText.T("sound.seconds", new { value = PropertySheet.N(Math.Round(length, 2)) }));
        }
        if (e.Kind == AssetKind.Image) sheet.Row(UiText.T("AssetViews.Fill.4"), e.Ref);   // アセットの参照は UID なので出さない
        if (e.Kind == AssetKind.Pattern) sheet.Row(UiText.T("AssetViews.Fill.5"), PatternUses.Name(AssetCatalog.UseOf(e)), dim: AssetCatalog.UseOf(e) == null);
        if (e.PreviewImage != null)
        {
            // 非公開のアセット（private/）は、パスを出さない（このアセットの見た目としてだけ出す）
            sheet.Row(UiText.T("AssetViews.Fill.6"), AssetPack.IsPrivate(e.PreviewImage) ? UiText.T("AssetViews.Fill.7") : e.PreviewImage, dim: AssetPack.IsPrivate(e.PreviewImage));
            if (e.Pack.ImageSize(e.PreviewImage) is { } sz) sheet.Row(UiText.T("AssetViews.Fill.8"), UiText.T("AssetViews.Fill.9", new { width = sz.Width, height = sz.Height }));
        }
        var dims = AssetCatalog.Dimensions(e.Def);
        if (dims.Count > 0)
        {
            sheet.Section(UiText.T("AssetViews.Fill.10"));
            foreach (var (d, vals) in dims) sheet.Row(d, string.Join("、", vals));
        }
        if (uses != null)
        {
            sheet.Section(UiText.T("AssetViews.Fill.11", new { usesCount = uses.Count }));
            if (uses.Count == 0) sheet.Hint(UiText.T("AssetViews.Fill.12"));
            foreach (var u in uses) sheet.Note(u);
        }
        if (e.Def != null)
        {
            sheet.Section(UiText.T("AssetViews.Fill.13"));
            sheet.Children.Add(new SelectableTextBlock
            {
                Text = AssetCatalog.PublicDef(e.Def).ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }),
                FontFamily = new FontFamily("Consolas"), FontSize = 11, TextWrapping = TextWrapping.Wrap, MaxHeight = 260,
            });
        }
    }
}

/// <summary>
/// アセット一覧（主な画面の下のタブと、アセットパックのウィンドウ）。上に種類の絞り込みと検索、中にアセットのタイル、右に選んだアセットの内容。
/// 見えていない間は並べ直さず、見えたときに並べる（編集のたびに、隠れたタブのタイルを作らないように）
/// </summary>
public sealed class AssetListPanel : DockPanel
{
    static readonly AssetKind?[] Kinds = [null, .. AssetKind.Listed];

    internal readonly ComboBox Kind = new() { MinWidth = 120 };
    internal readonly TextBox Search = new() { PlaceholderText = UiText.T("AssetViews._search.1"), Width = 200, MinHeight = 26, Padding = new Thickness(6, 2) };
    internal readonly AssetGrid Grid = new() { TileSize = 84 };
    internal readonly TextBlock Count = new() { VerticalAlignment = VerticalAlignment.Center, Foreground = AppTheme.Dim, Margin = new Thickness(8, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    readonly PropertySheet detail = new(70) { Margin = new Thickness(10, 6) };
    IReadOnlyList<AssetPack> packs = [];
    MapProject? project;
    List<AssetEntry> all = [];
    Dictionary<string, SortedSet<string>> usage = new();
    string? selected;
    bool stale, attached;

    /// <summary>kind は、初めに選んでおく種類（null ならすべて）。extra は、上の帯の右端に置く物</summary>
    public AssetListPanel(AssetKind? kind, Control? extra = null)
    {
        Background = AppTheme.ListBackground;
        Kind.ItemsSource = Kinds.Select(k => k == null ? UiText.T("AssetViews.AssetListPanel.1") : k.Name).ToList();
        Kind.SelectedIndex = Array.IndexOf(Kinds, kind);
        Kind.SelectionChanged += (_, _) => Fill();
        Search.TextChanged += (_, _) => Fill();
        var bar = new DockPanel();
        if (extra != null) { SetDock(extra, Dock.Right); bar.Children.Add(extra); }
        var filter = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Kind, Search } };
        SetDock(filter, Dock.Left);
        bar.Children.AddRange([filter, Count]);              // 幅が足りなければ、件数の文を縮める
        var top = new Border { Background = AppTheme.Header, Padding = new Thickness(8, 4), Child = bar };
        SetDock(top, Dock.Top);
        var side = new ScrollViewer { Content = detail, Width = 330, Background = AppTheme.Panel };
        SetDock(side, Dock.Right);
        Children.AddRange([top, side, Grid]);
        Grid.Selected += e => { selected = e.Ref; Details(e); };
        AssetDetails.Fill(detail, null, null);
        AttachedToVisualTree += (_, _) => { attached = true; if (stale) Refresh(); };
        DetachedFromVisualTree += (_, _) => attached = false;
    }

    /// <summary>packs のアセットを並べる。使用回数は project で数える（選んでいたアセットは、まだあれば選んだまま）</summary>
    public void Show(IReadOnlyList<AssetPack> packs, MapProject project)
    {
        (this.packs, this.project, stale) = (packs, project, true);
        if (attached) Refresh();
    }

    void Refresh()
    {
        stale = false;
        all = AssetCatalog.List(packs, project!.Packs);
        usage = AssetCatalog.Usage(project!);
        Fill();
    }

    void Details(AssetEntry? e) => AssetDetails.Fill(detail, e, e == null ? null : AssetCatalog.UsesOf(usage, e), 110);

    void Fill()
    {
        if (project == null) return;
        var kind = Kinds[Math.Max(Kind.SelectedIndex, 0)];
        var word = Search.Text?.Trim() ?? "";
        var list = all.Where(e => (kind == null || e.Kind == kind) && e.Name.Contains(word, StringComparison.OrdinalIgnoreCase)).ToList();
        Count.Text = packs.Count == 0 ? "" : UiText.T("AssetViews.Fill.16", new { listCount = list.Count, id = string.Join(UiText.T("AssetViews.Fill.15"), packs.Where(p => !p.IsLocal || p.Items.Count > 0 || p.Id == BuiltinAssets.Id).Select(p => p.Id)) });
        var offset = Grid.Offset;
        Grid.Show(list, e => AssetCatalog.UsesOf(usage, e).Count is var n and > 0 ? UiText.T("AssetViews.Fill.17", new { n }) : null);
        var again = list.FirstOrDefault(e => e.Ref == selected);
        Grid.Mark(again);
        Details(again);
        Grid.Offset = offset;
    }
}

/// <summary>
/// 目的別のアセットビューア（設定する欄を押すと開く、小さな別のウィンドウ）。目的に合う種類だけを、使っている物を先にして並べる。
/// 「選ぶ」かダブルクリックで、その参照を返す。allowNone なら「既定に戻す」で空（null）を返す
/// </summary>
public sealed class AssetPickerWindow : Window
{
    readonly AssetGrid _grid = new() { TileSize = 96 };
    readonly PropertySheet _detail = new(64) { Margin = new Thickness(10, 6) };
    readonly TextBox _search = new() { PlaceholderText = UiText.T("AssetViews._search.1"), MinHeight = 26, Padding = new Thickness(6, 2) };
    readonly List<AssetEntry> _all;
    readonly Dictionary<string, SortedSet<string>> _usage;
    readonly IReadOnlyList<string> _uses;
    readonly Button _ok = new() { Content = UiText.T("AssetViews._ok.1"), IsEnabled = false, Padding = new Thickness(16, 4) };

    /// <summary>結果: (選んだか, 参照。既定に戻すなら null)</summary>
    public (bool Chosen, string? Ref) Result { get; private set; }

    public AssetPickerWindow(MapProject project, AssetPurpose purpose, string? current, bool allowNone, string? noneLabel = null)
    {
        Title = UiText.T("AssetViews.AssetPickerWindow.1", new { purpose = purpose.Name });
        Width = 760; Height = 520; MinWidth = 520; MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = AppTheme.ListBackground;
        _all = AssetCatalog.ForPurpose(project, purpose);
        _usage = AssetCatalog.Usage(project);
        _uses = purpose.Uses;

        var none = new Button { Content = noneLabel ?? UiText.T("AssetViews.AssetPickerWindow.2"), IsVisible = allowNone, Padding = new Thickness(12, 4) };
        var cancel = new Button { Content = UiText.T("AssetViews.AssetPickerWindow.3"), Padding = new Thickness(12, 4) };
        _ok.Click += (_, _) => Choose(_grid.Current);
        none.Click += (_, _) => { Result = (true, null); Close(); };
        cancel.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8), Children = { none, cancel, _ok } };
        var top = new DockPanel { Margin = new Thickness(8, 8, 8, 4) };
        var hint = new TextBlock
        {
            Text = UiText.T("AssetViews.AssetPickerWindow.7", new { current = current ?? UiText.T("AssetViews.AssetPickerWindow.4"), role = (purpose.Role is { } role ? UiText.T("AssetViews.AssetPickerWindow.6", new { role = PatternUses.Name(role), floor = (role != PatternUses.Floor ? UiText.T("AssetViews.AssetPickerWindow.5") : "") }) : ""), uses = string.Join(UiText.T("AssetViews.Fill.15"), _uses) }), Foreground = AppTheme.Dim, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(10, 0, 0, 0),
        };
        DockPanel.SetDock(_search, Dock.Left);
        _search.Width = 220;
        top.Children.Add(_search);
        top.Children.Add(hint);

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(top); root.Children.Add(buttons);
        var side = new ScrollViewer { Content = _detail, Width = 260, Background = AppTheme.Panel };
        DockPanel.SetDock(side, Dock.Right);
        root.Children.Add(side);
        root.Children.Add(_grid);
        Content = root;

        _grid.Selected += e => { _ok.IsEnabled = true; AssetDetails.Fill(_detail, e, AssetCatalog.UsesOf(_usage, e), 120); };
        _grid.Activated += Choose;
        _search.TextChanged += (_, _) => Fill();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key == Key.Enter && _grid.Current != null) { Choose(_grid.Current); e.Handled = true; }
        };
        Closed += (_, _) => { if (purpose.Kind.HasSound) SoundPlayer.Stop(); };
        Fill();
        // 今の値を選んでおく
        var cur = current == null ? null : _all.FirstOrDefault(e => AssetCatalog.Keys(current).Contains(Names.Normalize(e.Ref)))
            ?? _all.FirstOrDefault(e => Names.Same(e.Name, current));
        if (cur != null) _grid.Select(cur); else AssetDetails.Fill(_detail, null, null);
        Opened += (_, _) => _search.Focus();
    }

    void Fill()
    {
        var q = _search.Text?.Trim() ?? "";
        _grid.Show(_all.Where(e => q == "" || e.Name.Contains(q, StringComparison.OrdinalIgnoreCase)),
            e => AssetCatalog.UsesOf(_usage, e).Where(u => _uses.Any(x => u.StartsWith(x))).ToList() is { Count: > 0 } us ? UiText.T("AssetViews.Fill.18", new { usCount = us.Count })
                : e.Kind == AssetKind.Pattern && AssetCatalog.UseOf(e) == null ? UiText.T("AssetViews.Fill.19") : null);
    }

    void Choose(AssetEntry? e)
    {
        if (e == null) return;
        Result = (true, e.Ref);
        Close();
    }

    /// <summary>開いて、選ぶのを待つ（owner の上に、小さなウィンドウで）</summary>
    public static async Task<(bool Chosen, string? Ref)> Pick(Window owner, MapProject project, AssetPurpose purpose, string? current, bool allowNone, string? noneLabel = null)
    {
        var w = new AssetPickerWindow(project, purpose, current, allowNone, noneLabel);
        await w.ShowDialog(owner);
        return w.Result;
    }
}
