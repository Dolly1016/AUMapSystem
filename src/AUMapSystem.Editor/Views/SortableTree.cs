using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace AUMapSystem.Editor;

/// <summary>
/// 並べ替えられる一覧の 1 行か、まとまりの見出し（Children を持つ）。
///   Icon       行の左のアイコン（Icons の線の形。null なら無し）
///   Sub        名前の右に薄く出す補足
///   Visible    右端の目のボタン（null なら出さない）
///   Movable    ドラッグで動かせる（同じまとまりの中だけ。SortableTree.CanDrop で、さらに絞れる）
///   Draggable  一覧の外へドラッグできる（DraggedOut・DroppedOut で知らせる）
///   Add        見出しの右端の ＋ を押したとき（Button を渡すので、メニューを出すときの位置に使う）
/// </summary>
public sealed class SortNode
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    public string? Sub { get; init; }
    public string? Icon { get; init; }
    public bool? Visible { get; init; }
    public bool Movable { get; init; }
    public bool Draggable { get; init; }
    public string? Tip { get; init; }
    public ContextMenu? Menu { get; init; }
    public List<SortNode>? Children { get; init; }
    /// <summary>Children を持つが、見出しではなく行として出す（選べて、ダブルクリックもできる）</summary>
    public bool IsRow { get; init; }
    public Action<Button>? Add { get; init; }
    public string? AddTip { get; init; }
}

/// <summary>
/// 並べ替えられる一覧。主な画面のヒエラルキー（HierarchyPanel）と同じ見せ方:
///   行は木（TreeView）の行で、アイコン・名前・薄い補足、右端に目のボタン。まとまりは薄い見出しで、右端に ＋。
///   行をドラッグして、同じまとまりの動かせる行の上か下に落とすと並べ替える（落とす所に線を出す）。
///   少し（6 画素）動かすまでは始めない。2 度目の押下（ダブルクリック）では始めない。
/// 並べ替えは Moved で知らせるだけで、並びを変えるのは使う側（ルールの範囲の外へは、CanDrop で落とせなくする）
/// </summary>
public sealed class SortableTree : Panel
{
    readonly TreeView _tree = new();
    readonly Canvas _overlay = new() { IsHitTestVisible = false };
    readonly Border _dropLine = new() { Height = 2, Background = AppTheme.Accent, IsVisible = false };
    readonly Dictionary<string, (TreeViewItem Item, SortNode Node, SortNode? Parent)> _rows = new();
    readonly List<string> _order = new();
    readonly HashSet<string> _collapsed = new();
    bool _syncing;

    /// <summary>選んだ行が変わった（まとまりの見出しや、何も選んでいなければ null）</summary>
    public event Action<string?>? Selected;
    /// <summary>行 key を、行 target の上（after なら下）へ動かしたい</summary>
    public event Action<string, string, bool>? Moved;
    /// <summary>目のボタンを押した（行、新しい値）</summary>
    public event Action<string, bool>? VisibilityChanged;
    /// <summary>行をダブルクリックした</summary>
    public event Action<string>? Activated;
    /// <summary>Draggable の行を、一覧の外へドラッグしている・離した（外でも中でも。離した所は、使う側が見る）</summary>
    public event Action<string, PointerEventArgs>? DraggedOut, DroppedOut;
    /// <summary>行 key を、行 target の上下に落とせるか（同じまとまりの動かせる行どうしであることは、先に見る）</summary>
    public Func<string, string, bool>? CanDrop { get; set; }

    public SortableTree()
    {
        _overlay.Children.Add(_dropLine);
        Children.Add(_tree);
        Children.Add(_overlay);
        _tree.AddHandler(PointerPressedEvent, DragPressed, RoutingStrategies.Bubble, handledEventsToo: true);
        _tree.AddHandler(PointerMovedEvent, DragMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        _tree.AddHandler(PointerReleasedEvent, DragReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        _tree.SelectionChanged += (_, _) => { if (!_syncing) Selected?.Invoke(Current); };
    }

    /// <summary>選んでいる行（見出しや、何も選んでいなければ null）</summary>
    public string? Current => (_tree.SelectedItem as TreeViewItem)?.Tag as string;

    /// <summary>行の並び（上から。見出しは含まない）。画面のテスト用</summary>
    public IReadOnlyList<string> Keys => _order;

    /// <summary>行の名前（上から）。画面のテスト用</summary>
    public IReadOnlyList<string> Labels => _order.Select(k => _rows[k].Node.Label).ToList();

    /// <summary>行のメニュー（画面のテスト用）</summary>
    internal ContextMenu? MenuOf(string key) => _rows.TryGetValue(key, out var r) ? r.Node.Menu : null;

    public string LabelOf(string key) => _rows.TryGetValue(key, out var r) ? r.Node.Label : key;

    /// <summary>行（画面のテスト用）</summary>
    internal TreeViewItem? ItemFor(string key) => _rows.TryGetValue(key, out var r) ? r.Item : null;

    /// <summary>見出しの ＋（画面のテスト用）</summary>
    internal Button? AddButtonFor(string key) =>
        _rows.TryGetValue(key, out var r) && r.Item.Header is DockPanel d ? d.Children.OfType<Button>().FirstOrDefault() : null;

    /// <summary>一覧を作り直す（select の行を選ぶ。知らせは出さない）</summary>
    public void Show(IEnumerable<SortNode> nodes, string? select)
    {
        _syncing = true;
        try
        {
            _tree.Items.Clear();
            _rows.Clear();
            _order.Clear();
            foreach (var n in nodes) _tree.Items.Add(Make(n, null));
            _tree.SelectedItem = select != null && _rows.TryGetValue(select, out var r) ? r.Item : null;
        }
        finally { _syncing = false; }
    }

    /// <summary>行を選ぶ（知らせは出さない）</summary>
    public void Select(string? key)
    {
        _syncing = true;
        _tree.SelectedItem = key != null && _rows.TryGetValue(key, out var r) ? r.Item : null;
        _syncing = false;
    }

    TreeViewItem Make(SortNode n, SortNode? parent)
    {
        var item = new TreeViewItem { Tag = n.Key, IsExpanded = !_collapsed.Contains(n.Key), Header = n.Children != null && !n.IsRow ? Heading(n) : Row(n) };
        item.PropertyChanged += (_, e) => { if (e.Property == TreeViewItem.IsExpandedProperty) { if (item.IsExpanded) _collapsed.Remove(n.Key); else _collapsed.Add(n.Key); } };
        if (n.Menu != null) item.ContextMenu = n.Menu;
        if (n.Tip != null) ToolTip.SetTip(item, n.Tip);
        _rows[n.Key] = (item, n, parent);
        if (n.Children != null)
        {
            if (n.IsRow) _order.Add(n.Key);
            foreach (var c in n.Children) item.Items.Add(Make(c, n));
        }
        else _order.Add(n.Key);
        if (n.Children == null || n.IsRow)
        {
            item.DoubleTapped += (_, e) => { Activated?.Invoke(n.Key); e.Handled = true; };
        }
        return item;
    }

    /// <summary>まとまりの見出し: 薄い名前と、右端に ＋（行と同じく木の右端まで伸びる）</summary>
    static Control Heading(SortNode n)
    {
        var text = new TextBlock { Text = n.Label, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center };
        var dock = new DockPanel();
        if (n.Add is { } add)
        {
            var plus = new Button { Content = new TextBlock { Text = "+", FontWeight = FontWeight.Bold }, Padding = new Thickness(7, 0), MinHeight = 0, VerticalAlignment = VerticalAlignment.Center, Tag = "add/" + n.Key };
            if (n.AddTip != null) ToolTip.SetTip(plus, n.AddTip);
            plus.Click += (_, e) => { add(plus); e.Handled = true; };
            DockPanel.SetDock(plus, Dock.Right);
            dock.Children.Add(plus);
        }
        dock.Children.Add(text);
        return dock;
    }

    /// <summary>行: 左にアイコン・名前・薄い補足、右端に目のボタン（あれば）。隠した物は薄くする</summary>
    Control Row(SortNode n)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (n.Icon != null) line.Children.Add(Icons.Line(n.Icon, 16, AppTheme.Dim));
        line.Children.Add(new TextBlock { Text = n.Label, VerticalAlignment = VerticalAlignment.Center });
        if (n.Sub != null) line.Children.Add(new TextBlock { Text = n.Sub, Opacity = 0.55, VerticalAlignment = VerticalAlignment.Center });
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Background = Brushes.Transparent };
        grid.Children.Add(line);
        if (n.Visible is { } visible)
        {
            var toggle = new VisibilityToggle(visible);
            line.Opacity = visible ? 1 : 0.45;
            toggle.Toggled += v => { line.Opacity = v ? 1 : 0.45; VisibilityChanged?.Invoke(n.Key, v); };
            Grid.SetColumn(toggle, 1);
            grid.Children.Add(toggle);
        }
        return grid;
    }

    // ---------------------------------------------------------------- ドラッグでの並べ替え

    string? _dragKey;
    Point _dragFrom;
    bool _dragging;
    (string Target, bool After)? _drop;

    static TreeViewItem? ItemOf(object? source) => (source as Visual)?.FindAncestorOfType<TreeViewItem>(includeSelf: true);

    /// <summary>key を target の上下に落とせるか: 同じまとまりの、動かせる行どうし（と CanDrop）</summary>
    public bool Allowed(string key, string target) =>
        key != target && _rows.TryGetValue(key, out var a) && _rows.TryGetValue(target, out var b)
        && a.Node.Movable && b.Node.Movable && a.Node.Children == null && b.Node.Children == null && a.Parent == b.Parent
        && (CanDrop?.Invoke(key, target) ?? true);

    void DragPressed(object? sender, PointerPressedEventArgs e)
    {
        EndDrag();
        if (!e.GetCurrentPoint(_tree).Properties.IsLeftButtonPressed || e.ClickCount >= 2) return;
        if (ItemOf(e.Source) is { Tag: string key } && _rows.TryGetValue(key, out var r) && (r.Node.Movable || r.Node.Draggable))
        {
            _dragKey = key;
            _dragFrom = e.GetPosition(_tree);
        }
    }

    void DragMoved(object? sender, PointerEventArgs e)
    {
        if (_dragKey == null) return;
        if (!e.GetCurrentPoint(_tree).Properties.IsLeftButtonPressed) { EndDrag(); return; }
        var p = e.GetPosition(_tree);
        if (!_dragging && Math.Abs(p.X - _dragFrom.X) + Math.Abs(p.Y - _dragFrom.Y) < 6) return;
        _dragging = true;
        _drop = null;
        _dropLine.IsVisible = false;
        if (_rows.TryGetValue(_dragKey, out var row) && row.Node.Draggable) { DraggedOut?.Invoke(_dragKey, e); return; }
        if (ItemOf(_tree.InputHitTest(p)) is not { Tag: string target } item || item.Header is not Control header || !Allowed(_dragKey, target)) return;
        bool after = e.GetPosition(header).Y > header.Bounds.Height / 2;
        _drop = (target, after);
        if (header.TranslatePoint(new Point(0, after ? header.Bounds.Height : 0), _overlay) is { } at)
        {
            Canvas.SetLeft(_dropLine, at.X);
            Canvas.SetTop(_dropLine, at.Y - 1);
            _dropLine.Width = header.Bounds.Width;
            _dropLine.IsVisible = true;
        }
    }

    void DragReleased(object? sender, PointerReleasedEventArgs e)
    {
        var key = _dragKey;
        var drop = _dragging ? _drop : null;
        bool dropped = _dragging && key != null && _rows.TryGetValue(key, out var row) && row.Node.Draggable;
        EndDrag();
        if (dropped) { DroppedOut?.Invoke(key!, e); return; }
        if (key != null && drop is { } d) Moved?.Invoke(key, d.Target, d.After);
    }

    void EndDrag()
    {
        _dragKey = null; _dragging = false; _drop = null;
        _dropLine.IsVisible = false;
    }

    /// <summary>確認用: ドラッグで落としたときと同じに動かす（落とせなければ何もしない）</summary>
    public void MoveForCheck(string key, string target, bool after)
    {
        if (Allowed(key, target)) Moved?.Invoke(key, target, after);
    }
}
