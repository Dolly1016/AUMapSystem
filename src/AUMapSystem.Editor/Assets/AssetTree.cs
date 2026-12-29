using System.Text.Json.Nodes;
using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace AUMapSystem.Editor;

/// <summary>木の大きな分類</summary>
public enum AssetCategory { Building, Mesh, Sound, Theme }

/// <summary>
/// 木での、アセットの種類。パターンは種別で床と壁に分ける（種別の無いパターンも壁に出し、壁の種別を選ばせる）。アセットテーマは建物とマップに分ける。ほかの種類は 1 つ
/// </summary>
public sealed class AssetGroup
{
    readonly string? labelKey;
    readonly Func<JsonObject?, bool> holds;
    readonly (string Key, string Value)? first;

    /// <summary>種類の全部</summary>
    AssetGroup(AssetCategory category, AssetKind kind) => (Category, Kind, holds) = (category, kind, _ => true);
    /// <summary>種類の一部: holds に合う物。first は、足したアセットに初めに入れる値</summary>
    AssetGroup(AssetCategory category, AssetKind kind, string labelKey, Func<JsonObject?, bool> holds, (string Key, string Value) first) : this(category, kind) => (this.labelKey, this.holds, this.first) = (labelKey, holds, first);

    public static readonly AssetGroup FloorPattern = new(AssetCategory.Building, AssetKind.Pattern, "asset.group.floorPattern", d => PatternUses.Of(d) == PatternUses.Floor, ("use", PatternUses.Floor)),
        WallPattern = new(AssetCategory.Building, AssetKind.Pattern, "asset.group.wallPattern", d => PatternUses.Of(d) != PatternUses.Floor, ("use", PatternUses.Wall)),
        MapTheme = new(AssetCategory.Theme, AssetKind.Theme, "theme.map", d => AssetThemes.TypeOf(d) == AssetThemes.Map, ("type", AssetThemes.Map)),
        BuildingTheme = new(AssetCategory.Theme, AssetKind.Theme, "theme.building", d => AssetThemes.TypeOf(d) != AssetThemes.Map, ("type", AssetThemes.Building));

    /// <summary>木に出す順</summary>
    public static readonly IReadOnlyList<AssetGroup> All =
    [
        FloorPattern, WallPattern,
        .. new[] { AssetKind.Door, AssetKind.Window, AssetKind.Pillar, AssetKind.Railing, AssetKind.FloorRim, AssetKind.Frame, AssetKind.Object, AssetKind.Task, AssetKind.Minigame }.Select(k => new AssetGroup(AssetCategory.Building, k)),
        .. new[] { AssetKind.ScatterBrush, AssetKind.MeshStamp }.Select(k => new AssetGroup(AssetCategory.Mesh, k)),
        .. new[] { AssetKind.Sound, AssetKind.Footstep, AssetKind.Ambient }.Select(k => new AssetGroup(AssetCategory.Sound, k)),
        MapTheme, BuildingTheme,
    ];

    public AssetCategory Category { get; }
    public AssetKind Kind { get; }
    public string Label => labelKey == null ? Kind.Name : UiText.T(labelKey);
    /// <summary>足したアセットに、初めに入れる値</summary>
    public JsonObject First => first is var (key, value) ? Ops.Of((key, value)) : new();

    public static AssetGroup Of(AssetEntry e) => All.First(g => g.Kind == e.Kind && g.holds(e.Def));
    public static string Name(AssetCategory c) => UiText.T(c switch { AssetCategory.Theme => "theme.kind", AssetCategory.Mesh => "asset.tree.meshAssets", AssetCategory.Sound => "asset.tree.soundAssets", _ => "asset.tree.assets" });
}

/// <summary>
/// アセットのウィンドウの左の木: アセットパック ─ メディア（ディレクトリ ─ 画像）・建物アセット・メッシュアセット・アセットテーマ（種類 ─ 表示名の / で区切ったまとまり ─ アセット）。
/// 上の欄で、表示名から探せる。行の右端に、検査のエラー・警告の印（その行を含む行にも、中で一番重い印）
/// </summary>
public sealed class AssetTree : DockPanel
{
    /// <summary>行の右端の、検査の印を入れる所の目印</summary>
    const string MarkSlot = "mark";
    static readonly AssetSelection Root = new AssetSelection.Pack();

    readonly AssetEdit edit;
    readonly TextBox search = new() { PlaceholderText = UiText.T("AssetEditorWindow._search.1"), MinHeight = 26, Padding = new Thickness(6, 2) };
    readonly TreeView tree = new();
    readonly Dictionary<AssetSelection, TreeViewItem> rows = new();
    /// <summary>閉じた行（木を作り直しても閉じたまま）</summary>
    readonly HashSet<AssetSelection> collapsed = new();
    DiagnosticLog check = new();
    bool filling;

    internal TreeView Tree => tree;
    internal TextBox SearchBox => search;
    internal TreeViewItem? Row(AssetSelection key) => rows.GetValueOrDefault(key);

    public AssetSelection Current { get; private set; } = Root;

    /// <summary>選んだ</summary>
    public event Action? Selected;
    public event Action<AssetGroup>? AddRequested;
    public event Action? AddMediaRequested;
    public event Action<AssetSelection>? RemoveRequested;
    public event Action<string, bool>? PublishRequested;
    /// <summary>ファイルを落とした</summary>
    public event Action<IReadOnlyList<string>>? Dropped;

    public AssetTree(AssetEdit edit)
    {
        this.edit = edit;
        Width = 290;
        Margin = new Thickness(8);
        SetDock(search, Dock.Top);
        Children.Add(search);
        // 横には広げない（長い名前は省いて、行の右端の印を木の右端にそろえる）
        ScrollViewer.SetHorizontalScrollBarVisibility(tree, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        tree.Margin = new Thickness(0, 6, 0, 0);
        Children.Add(tree);
        tree.SelectionChanged += (_, _) =>
        {
            if (filling || (tree.SelectedItem as TreeViewItem)?.Tag is not AssetSelection key || key == Current) return;
            Current = key;
            Selected?.Invoke();
        };
        search.TextChanged += (_, _) => Fill();
        DragDrop.SetAllowDrop(tree, true);
        tree.AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.DataTransfer.TryGetFiles() is { Length: > 0 } ? DragDropEffects.Copy : DragDropEffects.None);
        tree.AddHandler(DragDrop.DropEvent, (_, e) => Drop((e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>().ToList()));
    }

    internal void Drop(IReadOnlyList<string> files) => Dropped?.Invoke(files);

    public void Select(AssetSelection key)
    {
        Current = key;
        filling = true;
        tree.SelectedItem = rows.GetValueOrDefault(key);
        filling = false;
        Selected?.Invoke();
    }

    /// <summary>今の中身と、その検査の結果で作り直す。選んでいた物が無くなっていれば、その上のまとまりを選ぶ</summary>
    public void Refresh(DiagnosticLog validated)
    {
        check = validated;
        Current = Current.InPlace(edit);
        Fill();
    }

    /// <summary>メディアの画像と、images/ からのパス。非公開の画像は private/ から、objects/ の画像はそのままのパス</summary>
    public static IEnumerable<(string Path, string Rel)> Images(AssetPack pack) =>
        pack.Files.Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase)
            .Select(f => (f, f.StartsWith("images/", StringComparison.OrdinalIgnoreCase) ? f["images/".Length..] : AssetPack.IsPrivate(f) ? f[AssetPack.PrivateFolder.Length..] : f));

    void Fill()
    {
        var q = search.Text?.Trim() ?? "";
        bool Hit(string name) => q == "" || name.Contains(q, StringComparison.OrdinalIgnoreCase);
        filling = true;
        rows.Clear();
        tree.Items.Clear();

        var info = edit.Info;
        var root = Item(Root, info == null ? UiText.T("AssetEditorWindow.ShowSelected.1")
            : !string.IsNullOrWhiteSpace(info.Name) ? info.Name : info.Id.Length > 0 ? info.Id : Path.GetFileNameWithoutExtension(edit.Project.AumapPath));
        tree.Items.Add(root);

        var media = Item(new AssetSelection.Media(), UiText.T("asset.tree.media"));
        var images = Item(new AssetSelection.Images(), UiText.T("asset.tree.images"), Plus(UiText.T("asset.addMedia", new { kind = UiText.T("asset.tree.images") }), () => AddMediaRequested?.Invoke()));
        root.Items.Add(media);
        media.Items.Add(images);
        TreeViewItem Folder(string rel)
        {
            if (rel == "") return images;
            var key = new AssetSelection.Images(rel);
            if (rows.TryGetValue(key, out var row)) return row;
            var (parent, name) = Split(rel.TrimEnd('/'));
            // 非公開の画像の、アセットごとのディレクトリ（patterns/<UID>/ など）は、アセットの表示名で出す
            if (AssetPack.Sections.Contains(parent.TrimEnd('/')) && edit.Pack.ByUid(name) is { } owner) name = owner.Name;
            row = Item(key, name);
            Folder(parent).Items.Add(row);
            return row;
        }
        foreach (var (path, rel) in Images(edit.Pack).Where(x => Hit(x.Path)))
        {
            var (folder, name) = Split(rel);
            Folder(folder).Items.Add(Item(new AssetSelection.File(path), name, Publish(path)));
        }

        foreach (var category in Enum.GetValues<AssetCategory>())
        {
            var top = Item(new AssetSelection.Category(category), AssetGroup.Name(category));
            root.Items.Add(top);
            foreach (var group in AssetGroup.All.Where(g => g.Category == category))
            {
                top.Items.Add(Item(new AssetSelection.Group(group), group.Label, Plus(UiText.T("asset.add", new { kind = group.Label }), () => AddRequested?.Invoke(group))));
                TreeViewItem Sub(string prefix)
                {
                    var key = new AssetSelection.Group(group, prefix);
                    if (rows.TryGetValue(key, out var row)) return row;
                    var (parent, name) = Split(prefix.TrimEnd('/'));
                    row = Item(key, name);
                    Sub(parent).Items.Add(row);
                    return row;
                }
                foreach (var e in edit.Entries.Where(e => AssetGroup.Of(e) == group && Hit(e.Name)))
                {
                    var (prefix, name) = Split(e.Name);
                    Sub(prefix).Items.Add(Item(new AssetSelection.Asset(e.Uid!), name));
                }
            }
        }
        ShowMarks();
        tree.SelectedItem = rows.GetValueOrDefault(Current);
        filling = false;
    }

    /// <summary>最後の / で分ける（前は / で終わる。無ければ空）</summary>
    static (string Parent, string Name) Split(string path) => (path[..(path.LastIndexOf('/') + 1)], path[(path.LastIndexOf('/') + 1)..]);

    TreeViewItem Item(AssetSelection key, string text, Control? trailing = null)
    {
        bool searching = !string.IsNullOrWhiteSpace(search.Text);
        var header = new DockPanel();
        var slot = new Border { Width = 22, Tag = MarkSlot };
        SetDock(slot, Dock.Right);
        header.Children.Add(slot);
        if (trailing != null) { SetDock(trailing, Dock.Right); header.Children.Add(trailing); }
        header.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var row = new TreeViewItem { Header = header, Tag = key, IsExpanded = searching || !collapsed.Contains(key) };
        if (key.Removable)
        {
            var remove = new MenuItem { Header = UiText.T("tree.remove") };
            remove.Click += (_, _) => RemoveRequested?.Invoke(key);
            row.ContextMenu = new ContextMenu { Items = { remove } };
        }
        row.PropertyChanged += (_, e) =>
        {
            if (e.Property != TreeViewItem.IsExpandedProperty || filling || searching) return;
            if (row.IsExpanded) collapsed.Remove(key); else collapsed.Add(key);
        };
        return rows[key] = row;
    }

    static Button Plus(string tip, Action click)
    {
        var b = new Button { Content = new TextBlock { Text = "+", FontWeight = FontWeight.Bold }, Padding = new Thickness(7, 0), MinHeight = 0, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(b, tip);
        b.Click += (_, e) => { click(); e.Handled = true; };
        return b;
    }

    /// <summary>公開・非公開の印（objects/ の画像はいつも公開で、切り替えない）</summary>
    MediaPublishToggle Publish(string path)
    {
        var t = new MediaPublishToggle(!AssetPack.IsPrivate(path), canToggle: !path.StartsWith(AssetPack.ObjectsFolder, StringComparison.OrdinalIgnoreCase));
        t.Toggled += on => PublishRequested?.Invoke(path, on);
        return t;
    }

    /// <summary>診断の場所（/節/UID/…）の物</summary>
    public AssetSelection? At(string? pointer) => pointer?.Split('/', StringSplitOptions.RemoveEmptyEntries) switch
    {
        ["id" or "version" or "name", ..] => Root,
        [var section, var key, ..] when edit.Pack.Find(section, key) is { } item => new AssetSelection.Asset(item.Uid),
        _ => null,
    };

    void ShowMarks()
    {
        foreach (var g in check.Items.Where(d => d.Severity != Severity.Info).GroupBy(d => At(d.Pointer)))
        {
            if (g.Key == null || !rows.TryGetValue(g.Key, out var row)) continue;
            var worst = g.Min(d => d.Severity);
            Mark(row, worst, string.Join("\n", g.Where(d => d.Severity == worst).Select(d => d.Message)));
            for (var up = row.Parent as TreeViewItem; up != null && up != rows[Root]; up = up.Parent as TreeViewItem) Mark(up, worst, null);
        }
    }

    static Border MarkOf(TreeViewItem row) => ((DockPanel)row.Header!).Children.OfType<Border>().First(b => MarkSlot.Equals(b.Tag));
    /// <summary>行の印（無ければ null）</summary>
    internal static Severity? SeverityOf(TreeViewItem row) => (MarkOf(row).Child as SeverityIcon)?.Severity;

    /// <summary>行に印を付ける（もう重い印があれば、そのまま）</summary>
    static void Mark(TreeViewItem row, Severity severity, string? tip)
    {
        if (SeverityOf(row) <= severity) return;
        var icon = new SeverityIcon(severity) { HorizontalAlignment = HorizontalAlignment.Center };
        if (tip != null) ToolTip.SetTip(icon, tip);
        MarkOf(row).Child = icon;
    }
}
