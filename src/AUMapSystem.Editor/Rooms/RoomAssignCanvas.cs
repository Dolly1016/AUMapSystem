using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NetTopologySuite.Geometries;
using Point = Avalonia.Point;

namespace AUMapSystem.Editor;

/// <summary>
/// 部屋割りのビュー: すべての領域（部屋の建物の領域と、通路）を、割り当てた部屋の色で塗る。
///   左クリック      左の一覧で選んだ部屋を割り当てる（「割り当てない」を選んでいれば外す）
///   右クリック      部屋を選ぶメニュー
///   Alt+クリック    その領域の部屋を一覧で選ぶ
/// </summary>
public sealed class RoomAssignCanvas : RoomsCanvas
{
    static readonly IBrush Unassigned = new SolidColorBrush(Color.FromArgb(60, 160, 160, 170));

    RoomArea? hover;

    /// <summary>左クリックで割り当てる部屋（RoomListPanel.None は外す、null は何もしない）</summary>
    public string? Brush { get; set; }

    public RoomAssignCanvas(RoomsEdit edit) : base(edit) { }

    public override void Refresh()
    {
        hover = hover is { } h ? edit.Areas.FirstOrDefault(a => a.Building == h.Building && a.Corridor == h.Corridor && a.Index == h.Index) : null;
        InvalidateVisual();
    }

    public override void FitAll()
    {
        if (edit.Areas.Count == 0) return;
        var all = new Envelope();
        foreach (var a in edit.Areas) all.ExpandToInclude(a.Shape.EnvelopeInternal);
        Fit(all.MinX - 1, all.MinY - 1, all.MaxX + 1, all.MaxY + 1);
    }

    RoomArea? AreaAt(WorldPoint w)
    {
        var p = new NetTopologySuite.Geometries.Point(w.X, w.Y);
        return edit.Areas.OrderBy(a => a.Corridor).FirstOrDefault(a => a.Shape.Covers(p));   // 通路より、部屋の建物を先に
    }

    string Describe(RoomArea a) => UiText.T("RoomAssignWindow.Describe.3", new
    {
        buildingId = Named.BuildingLabel(edit.Project, a.Building),
        corridor = a.Corridor ? UiText.T("RoomAssignWindow.Describe.1") : UiText.T("RoomAssignWindow.Describe.2", new { index = a.Index }),
    }) + (edit.RoomOf(a) is { } r ? Named.RoomLabel(edit.Project, r) : UiText.T("RoomAssignWindow.Describe.4"));

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(AppTheme.Document, new Rect(Bounds.Size));
        if (Waiting) { AppLayout.DrawWaiting(ctx, Bounds.Size, UiText.T("RoomAssignWindow.Render.1")); return; }
        foreach (var a in edit.Areas.OrderByDescending(a => a.Corridor))
        {
            int i = IndexOf(edit.RoomOf(a));
            ctx.DrawGeometry(i >= 0 ? RoomColors.Brush(i, 150) : Unassigned, new Pen(i >= 0 ? RoomColors.Brush(i) : AppTheme.Dim, 1, i >= 0 ? null : DashStyle.Dash), Geometry(a.Shape));
        }
        if (hover != null) ctx.DrawGeometry(null, new Pen(Brushes.White, 2.5), Geometry(hover.Shape));
        foreach (var (room, _, at) in edit.Placed()) Text(ctx, room.DisplayName, ToScreen(at.X, at.Y), 14, Brushes.White, bold: true);
    }

    protected override void OnHover(Point screen, WorldPoint world)
    {
        var a = AreaAt(world);
        if (a == hover) return;
        hover = a;
        Say(a != null ? Describe(a) : "");
        InvalidateVisual();
    }

    protected override void OnLeftPress(Point screen, WorldPoint world, KeyModifiers mods)
    {
        if (AreaAt(world) is not { } a) return;
        if (mods.HasFlag(KeyModifiers.Alt)) { Pick(edit.RoomOf(a) ?? RoomListPanel.None); return; }
        if (Brush == null) { Say(UiText.T("RoomAssignWindow.OnLeftPress.1")); return; }
        edit.Assign(a, Brush == RoomListPanel.None ? null : Brush);
        Say(Describe(a));
    }

    protected override void OnRightClick(Point screen, WorldPoint world)
    {
        if (AreaAt(world) is { } a) MenuOf(a).Open(this);
    }

    internal ContextMenu MenuOf(RoomArea a)
    {
        var menu = new ContextMenu();
        var now = edit.RoomOf(a);
        void Add(object header, bool? selected, Action run)
        {
            var item = new MenuItem { Header = header };
            if (selected is { } s) (item.ToggleType, item.IsChecked) = (MenuItemToggleType.Radio, s);
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        for (int i = 0; i < edit.Rooms.Count; i++)
        {
            var r = edit.Rooms[i];
            Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8,
                Children = { new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(2), Background = RoomColors.Brush(i) }, new TextBlock { Text = r.DisplayName } },
            }, now != null && Names.Same(now, r.Id), () => { edit.Assign(a, r.Id); Pick(r.Id); });
        }
        if (edit.Rooms.Count > 0) menu.Items.Add(new Separator());
        Add(UiText.T("RoomAssignWindow.OnRightClick.1"), now == null, () => edit.Assign(a, null));
        Add(UiText.T("RoomAssignWindow.OnRightClick.2"), null, () => { if (edit.AddRoom(a) is { } id) Pick(id); });
        return menu;
    }
}
