using AUMapSystem.Core;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia;

namespace AUMapSystem.Editor;

/// <summary>GroupedList の行。Icon は行の右端に出すアイコンの画像（Icons。線で描く）</summary>
public sealed record GroupedItem<TKey>(TKey Key, string Label, string? Tip = null, string? Icon = null);

/// <summary>GroupedList の見出しと、その行。Add は、見出しの右の追加のボタン（押したボタンを渡す）</summary>
public sealed record GroupedSection<TKey>(string Title, IReadOnlyList<GroupedItem<TKey>> Items, string? Empty = null, (string Tip, Action<Control> Run)? Add = null);

/// <summary>
/// 種類ごとにまとめた一覧（見出しと行）。行を押すと Selected を知らせる。選んでいる行は IsSelected で決め、色を付ける。
/// 色はエラー一覧と同じ（AppTheme の行の色）
/// </summary>
public sealed class GroupedList<TKey> : StackPanel where TKey : notnull
{
    readonly List<(Border Row, TKey Key)> _rows = new();

    /// <summary>行を押した（その行の Key）</summary>
    public event Action<TKey>? Selected;

    /// <summary>行が選ばれているか（Key を受け取る）。Refresh で色を付け直す</summary>
    public Func<TKey, bool> IsSelected { get; set; } = _ => false;

    public GroupedList() { Spacing = 0; }

    public void Show(IEnumerable<GroupedSection<TKey>> groups)
    {
        Children.Clear();
        _rows.Clear();
        foreach (var g in groups)
        {
            var title = new TextBlock
            {
                Text = UiText.T("GroupedList.Show.1", new { title = g.Title, itemsCount = g.Items.Count }), FontWeight = FontWeight.SemiBold, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            };
            var head = new DockPanel { Margin = new Thickness(0, 10, 0, 3) };
            if (g.Add is { } add)
            {
                Button button = null!;
                button = Icons.Tool(Icons.Plus, add.Tip, () => add.Run(button));
                DockPanel.SetDock(button, Dock.Right);
                head.Children.Add(button);
            }
            head.Children.Add(title);
            Children.Add(head);
            if (g.Items.Count == 0 && g.Empty != null)
                Children.Add(new TextBlock { Text = g.Empty, Foreground = AppTheme.Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 0, 0, 2) });
            for (int i = 0; i < g.Items.Count; i++)
            {
                var it = g.Items[i];
                var row = new Border
                {
                    Padding = new Thickness(8, 3), Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
                    Child = Content(it),
                    Tag = i % 2 == 1,
                };
                if (it.Tip != null) ToolTip.SetTip(row, it.Tip);
                row.PointerPressed += (_, e) => { Selected?.Invoke(it.Key); e.Handled = true; };
                _rows.Add((row, it.Key));
                Children.Add(row);
            }
        }
        Refresh();
    }

    static Control Content(GroupedItem<TKey> it)
    {
        var text = new TextBlock { Text = it.Label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        if (it.Icon == null) return text;
        var icon = Icons.Make(it.Icon, 16, AppTheme.Accent, fill: false);
        icon.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(icon, Dock.Right);
        return new DockPanel { Children = { icon, text } };
    }

    /// <summary>選んでいる行の色を付け直す</summary>
    public void Refresh()
    {
        foreach (var (row, key) in _rows)
            row.Background = IsSelected(key) ? AppTheme.RowSelected : row.Tag is true ? AppTheme.RowAlt : Brushes.Transparent;
    }
}
