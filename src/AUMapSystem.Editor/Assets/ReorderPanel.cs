using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace AUMapSystem.Editor;

/// <summary>
/// つかんで上下に動かせる行の並び（パターンのパターンの優先順）。行の左のつまみをドラッグすると、離した所へ動かす（Moved）。
/// 動かせない行（Add の movable が false。表の見出し・パターンの既定）は、つまみを出さず、動かせる行の間にだけ入れる。
/// 列をそろえるには、行の Grid の列に SharedSizeGroup を付ける（この並びが Grid.IsSharedSizeScope）
/// </summary>
public sealed class ReorderPanel : Panel
{
    readonly StackPanel _rows = new() { Spacing = 2 };
    readonly Border _insert = new() { Height = 2, Background = AppTheme.Accent, IsVisible = false };
    readonly List<(Control Row, bool Movable)> _items = new();
    int _dragging = -1, _dropBefore = -1;
    Point _pressAt;
    bool _started;

    /// <summary>動かせる行の中で from 番目を、before 番目の上へ動かした（動かす前の番号。before が動かせる行の数なら一番下）</summary>
    public event Action<int, int>? Moved;

    public ReorderPanel()
    {
        Grid.SetIsSharedSizeScope(this, true);
        Children.Add(_rows);
        Children.Add(new Canvas { Children = { _insert }, IsHitTestVisible = false });
    }

    /// <summary>行を足す。movable なら、左につまみを付ける</summary>
    public void Add(Control content, bool movable)
    {
        int index = _items.Count;
        Control grip = movable ? Icons.Make(Icons.Grip, 14, AppTheme.Dim) : new Border { Width = 14 };
        var gripBox = new Border { Child = grip, Padding = new Thickness(2, 0, 6, 0), Background = Brushes.Transparent, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        if (movable)
        {
            gripBox.Cursor = new Cursor(StandardCursorType.SizeNorthSouth);
            gripBox.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(gripBox).Properties.IsLeftButtonPressed) return;
                _dragging = index; _pressAt = e.GetPosition(this); _started = false;
                e.Pointer.Capture(gripBox);
                e.Handled = true;
            };
            gripBox.PointerMoved += (_, e) =>
            {
                if (_dragging < 0) return;
                var p = e.GetPosition(this);
                if (!_started && Math.Abs(p.Y - _pressAt.Y) < 5) return;
                _started = true;
                UpdateInsert(e.GetPosition(_rows).Y);
            };
            gripBox.PointerReleased += (_, e) =>
            {
                e.Pointer.Capture(null);
                if (_dragging >= 0 && _started) Drop(Enumerable.Range(0, _items.Count).Where(i => _items[i].Movable).ToList().IndexOf(_dragging), _dropBefore);
                _dragging = -1; _started = false; _insert.IsVisible = false;
            };
        }
        var dock = new DockPanel();
        DockPanel.SetDock(gripBox, Dock.Left);
        dock.Children.Add(gripBox);
        dock.Children.Add(content);
        _items.Add((dock, movable));
        _rows.Children.Add(dock);
    }

    /// <summary>ドラッグ中: 入れる所（動かせる行の間）を決めて、線を出す</summary>
    void UpdateInsert(double y)
    {
        var movable = Enumerable.Range(0, _items.Count).Where(i => _items[i].Movable).ToList();
        if (movable.Count == 0) return;
        _dropBefore = movable.Count;   // 一番下の動かせる行の下
        double lineY = _items[movable[^1]].Row.Bounds.Bottom;
        for (int k = 0; k < movable.Count; k++)
        {
            var b = _items[movable[k]].Row.Bounds;
            if (y < b.Y + b.Height / 2) { _dropBefore = k; lineY = b.Y; break; }
        }
        Canvas.SetTop(_insert, lineY - 1);
        _insert.Width = _rows.Bounds.Width;
        _insert.IsVisible = true;
    }

    /// <summary>動かせる行の中で、from 番目を before 番目の上へ（before が数なら一番下）。番号は動かせる行の中の番号</summary>
    public void Drop(int from, int before)
    {
        if (from < 0 || before == from || before == from + 1) return;
        Moved?.Invoke(from, before);
    }
}
