using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AUMapSystem.Editor;

/// <summary>
/// ゲームの部屋の一覧（部屋割りとミニマップのウィンドウの左）: 色・名前・種類・割り当てた領域の数。
/// assign なら（部屋割り）、追加と削除のボタンと、一番上に、部屋を外すとき用の「（割り当てない）」を出す
/// </summary>
public sealed class RoomListPanel : StackPanel
{
    /// <summary>「（割り当てない）」を選んでいる</summary>
    public const string None = "";

    readonly ListBox list = new() { MinHeight = 200, MaxHeight = 560 };
    readonly RoomsEdit edit;
    readonly bool assign;
    bool filling;

    /// <summary>選んだ部屋の UID（「割り当てない」は None、何も選んでいなければ null）</summary>
    public string? Selected { get; private set; }
    public event Action<string?>? SelectionChanged;

    public RoomListPanel(RoomsEdit edit, bool assign)
    {
        (this.edit, this.assign) = (edit, assign);
        Spacing = 6;
        var add = new Button { Content = UiText.T("RoomListPanel.RoomListPanel.2") };
        var remove = new Button { Content = UiText.T("RoomListPanel.RoomListPanel.3") };
        ToolTip.SetTip(add, UiText.T("RoomListPanel.RoomListPanel.4"));
        ToolTip.SetTip(remove, UiText.T("RoomListPanel.RoomListPanel.5"));
        add.Click += (_, _) => { if (edit.AddRoom() is { } id) Select(id); };
        remove.Click += (_, _) => { if (edit.Room(Selected) is { } room) { edit.RemoveRoom(room.Id); Select(None); } };
        Children.Add(new TextBlock { Text = UiText.T("RoomListPanel.RoomListPanel.1"), FontWeight = FontWeight.Bold });
        if (assign) Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { add, remove } });
        Children.Add(list);
        list.SelectionChanged += (_, _) =>
        {
            if (filling) return;
            Selected = (list.SelectedItem as Control)?.Tag as string;
            SelectionChanged?.Invoke(Selected);
        };
        edit.Changed += Refresh;
        edit.Renewed += renew => { if (Selected is { Length: > 0 } id) { Selected = renew(id); SelectionChanged?.Invoke(Selected); } };
        Refresh();
    }

    public void Select(string? id)
    {
        Selected = id;
        Refresh();
        SelectionChanged?.Invoke(Selected);
    }

    public void Refresh()
    {
        if (edit.Previewing) return;   // ドラッグの途中。一覧に出す物は変わらない
        filling = true;
        var counts = edit.Areas.GroupBy(a => edit.RoomOf(a) ?? None, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var items = new List<Control>();
        if (assign) items.Add(Item(None, null, UiText.T("RoomListPanel.Refresh.1"), UiText.T("RoomListPanel.Refresh.2"), counts.GetValueOrDefault(None)));
        items.AddRange(edit.Rooms.Select((r, i) => Item(r.Id, RoomColors.Brush(i), r.DisplayName, r.SystemType ?? UiText.T("RoomListPanel.Refresh.3"), counts.GetValueOrDefault(r.Id))));
        list.ItemsSource = items;
        list.SelectedItem = items.FirstOrDefault(c => Selected != null && string.Equals(c.Tag as string, Selected, StringComparison.OrdinalIgnoreCase));
        filling = false;
    }

    static Control Item(string id, IBrush? color, string name, string sub, int areas) => new StackPanel
    {
        Orientation = Orientation.Horizontal, Spacing = 8, Tag = id,
        Children =
        {
            new Border
            {
                Width = 14, Height = 14, CornerRadius = new CornerRadius(3), Background = color ?? Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center,
                BorderBrush = color == null ? AppTheme.Dim : null, BorderThickness = new Thickness(color == null ? 1 : 0),
            },
            new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center },
            new TextBlock { Text = UiText.T("RoomListPanel.Item.1", new { sub, areas }), Foreground = AppTheme.Dim, FontSize = 12, VerticalAlignment = VerticalAlignment.Center },
        },
    };
}
