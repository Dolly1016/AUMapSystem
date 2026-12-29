using AUMapSystem.Core;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AUMapSystem.Editor;

/// <summary>
/// ミニマップのビュー。画像は aumap-render minimap の画像で、その上に、部屋ごとの部屋名・人数・ドアサボタージュのボタンを描く。
/// サボタージュのボタンも出す。
///   左ドラッグ  動かす。Shift を押している間は、人数を部屋名の真下に、部屋名を人数の真上にそろえる
/// 動かした部屋名には、部屋の重心の印（＋）も出す
/// </summary>
public sealed class MinimapCanvas : RoomsCanvas, IDisposable
{
    internal enum Item { Label, Count, Door }

    const double DragStart = 4;
    static readonly IBrush Ground = new SolidColorBrush(Color.FromRgb(20, 22, 26)), DoorButton = new SolidColorBrush(Color.FromRgb(170, 30, 30));

    /// <summary>人数の印（ゲームの、プレイヤーの画像）</summary>
    readonly Bitmap countIcon = new(GameData.Load().CountIconPath);
    MapPicture? picture;
    string? selected;
    /// <summary>ドラッグ中のサボタージュのボタン: 種類、押した所、押したときの位置</summary>
    (string Kind, Point Pressed, WorldPoint From)? button;
    /// <summary>ドラッグ中の物: 押した所と、押したときの位置</summary>
    (string Room, Item Item, Point Pressed, MinimapPlaces From)? drag;

    public MinimapCanvas(RoomsEdit edit) : base(edit) { }

    public string? Selected { get => selected; set { selected = value; InvalidateVisual(); } }

    public void Show(MapPicture next)
    {
        picture?.Image.Dispose();
        picture = next;
        InvalidateVisual();
    }

    public void Dispose()
    {
        picture?.Image.Dispose();
        picture = null;
        countIcon.Dispose();
    }

    public override void Refresh() => InvalidateVisual();

    public override void FitAll() { if (picture is { Rect: var r }) Fit(r.X0, r.Y0, r.X1, r.Y1); }

    // ---------------------------------------------------------------- 描く

    bool IsSelected(MapRoom room) => selected != null && Names.Same(selected, room.Id);

    /// <summary>部屋名の文字の大きさ（ゲームでの見え方に近い、ミニマップの単位で 0.22）</summary>
    double FontSize => Math.Clamp(0.22 * edit.MapScale * Scale, 8, 40);

    Rect LabelBox(MapRoom room, WorldPoint at)
    {
        var name = new FormattedText(Named.GameRoom(edit.Project.Map, room), System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, NameFace, FontSize, null);
        return Around(at, Math.Max(30, name.Width), FontSize * 1.3);
    }

    double IconHeight => FontSize * 0.9;
    double IconWidth => IconHeight * countIcon.PixelSize.Width / countIcon.PixelSize.Height;
    Rect CountBox(WorldPoint at) => Around(at, IconWidth * 2 + 6, IconHeight + 6);

    internal Rect DoorBox(WorldPoint at) { double s = Math.Clamp(0.3 * edit.MapScale * Scale, 12, 48); return Around(at, s, s); }

    Rect Around(WorldPoint at, double width, double height) { var p = ToScreen(at.X, at.Y); return new Rect(p.X - width / 2, p.Y - height / 2, width, height); }

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(Ground, new Rect(Bounds.Size));
        if (Waiting || picture is not { } p) { AppLayout.DrawWaiting(ctx, Bounds.Size, UiText.T("MinimapEditorWindow.Render.1")); return; }
        using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
            ctx.DrawImage(p.Image, new Rect(ToScreen(p.Rect.X0, p.Rect.Y1), ToScreen(p.Rect.X1, p.Rect.Y0)));
        var rooms = edit.Placed().Select(r => (r.Room, r.Shape, r.Center, Index: IndexOf(r.Room.Id), Places: edit.PlacesOf(r.Room)!.Value)).ToList();
        foreach (var r in rooms)
        {
            bool on = IsSelected(r.Room);
            ctx.DrawGeometry(on ? RoomColors.Brush(r.Index, 50) : null, new Pen(RoomColors.Brush(r.Index, (byte)(on ? 255 : 110)), on ? 2 : 1, on ? null : DashStyle.Dash), Geometry(r.Shape));
        }
        var frame = new Pen(Brushes.White, 1, DashStyle.Dash);
        foreach (var r in rooms)
        {
            if (r.Room.Minimap?.LabelAt != null) DrawCenter(ctx, ToScreen(r.Center.X, r.Center.Y));
            DrawCount(ctx, r.Places.Count, r.Index);
            Text(ctx, Named.GameRoom(edit.Project.Map, r.Room), ToScreen(r.Places.Label.X, r.Places.Label.Y), FontSize, Brushes.White, bold: true);
            bool door = edit.HasDoorButton(r.Room);
            if (door) DrawDoorButton(ctx, DoorBox(r.Places.Door));
            if (!IsSelected(r.Room)) continue;
            ctx.DrawRectangle(null, frame, LabelBox(r.Room, r.Places.Label));
            ctx.DrawRectangle(null, frame, CountBox(r.Places.Count));
            if (door) ctx.DrawRectangle(null, frame, DoorBox(r.Places.Door).Inflate(3));
        }
        foreach (var b in edit.SabotageButtons()) DrawSabotage(ctx, b.Kind.Id, DoorBox(b.At));
    }

    /// <summary>サボタージュのボタン: 赤い丸に、種類の記号</summary>
    static void DrawSabotage(DrawingContext ctx, string kind, Rect r)
    {
        ctx.DrawEllipse(DoorButton, new Pen(Brushes.Black), r.Center, r.Width / 2, r.Height / 2);
        double s = r.Width / 24 * 0.72;
        using (ctx.PushTransform(Matrix.CreateTranslation(-12, -12) * Matrix.CreateScale(s, s) * Matrix.CreateTranslation(r.Center.X, r.Center.Y)))
            ctx.DrawGeometry(null, new Pen(Brushes.White, 2.6, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), StreamGeometry.Parse(SabotageKind.Icon(kind)));
    }

    static void DrawCenter(DrawingContext ctx, Point c)
    {
        var pen = new Pen(AppTheme.Dim);
        ctx.DrawLine(pen, c - new Point(5, 0), c + new Point(5, 0));
        ctx.DrawLine(pen, c - new Point(0, 5), c + new Point(0, 5));
    }

    /// <summary>人数: 印を 2 つ並べる（ゲームでは、プレイヤーの数だけ並ぶ）</summary>
    void DrawCount(DrawingContext ctx, WorldPoint at, int index)
    {
        var c = ToScreen(at.X, at.Y);
        foreach (int side in new[] { -1, 1 })
            ctx.DrawImage(countIcon, new Rect(c.X + (side - 1) / 2 * IconWidth, c.Y - IconHeight / 2, IconWidth, IconHeight));
    }

    /// <summary>ドアサボタージュのボタン: 赤い角丸の四角に、白いドアの形</summary>
    static void DrawDoorButton(DrawingContext ctx, Rect r)
    {
        ctx.DrawRectangle(DoorButton, new Pen(Brushes.Black), r, r.Width * 0.18, r.Width * 0.18);
        var door = new Rect(r.X + r.Width * 0.3, r.Y + r.Height * 0.2, r.Width * 0.4, r.Height * 0.6);
        ctx.DrawRectangle(null, new Pen(Brushes.White, Math.Max(1.5, r.Width * 0.08)), door);
        ctx.DrawEllipse(Brushes.White, null, new Point(door.Right - door.Width * 0.25, door.Center.Y), r.Width * 0.04, r.Width * 0.04);
    }

    // ---------------------------------------------------------------- 選ぶ・動かす

    (MapRoom Room, Item Item, MinimapPlaces Places)? ItemAt(Point screen)
    {
        if (Waiting) return null;
        foreach (var (room, _, _) in edit.Placed().OrderByDescending(r => IsSelected(r.Room)))   // 選んでいる部屋を先に
        {
            var at = edit.PlacesOf(room)!.Value;
            if (edit.HasDoorButton(room) && DoorBox(at.Door).Contains(screen)) return (room, Item.Door, at);
            if (CountBox(at.Count).Contains(screen)) return (room, Item.Count, at);
            if (LabelBox(room, at.Label).Contains(screen)) return (room, Item.Label, at);
        }
        return null;
    }

    (SabotageKind Kind, WorldPoint At)? ButtonAt(Point screen)
    {
        if (Waiting) return null;
        foreach (var b in edit.SabotageButtons().Reverse())
            if (DoorBox(b.At).Contains(screen)) return b;
        return null;
    }

    protected override void OnHover(Point screen, WorldPoint world) => Cursor = ButtonAt(screen) != null || ItemAt(screen) != null ? new Cursor(StandardCursorType.SizeAll) : Cursor.Default;

    protected override void OnLeftPress(Point screen, WorldPoint world, KeyModifiers mods)
    {
        (drag, button) = (null, null);
        if (ButtonAt(screen) is { } b) { button = (b.Kind.Id, screen, b.At); Say(UiText.T("sabotage.button.selected", new { name = b.Kind.Name })); Pick(null); return; }
        if (ItemAt(screen) is not { } hit) { Pick(null); return; }
        drag = (hit.Room.Id, hit.Item, screen, hit.Places);
        Pick(hit.Room.Id);
    }

    static (string Key, string Label) About(Item item) => item switch
    {
        Item.Label => ("labelAt", "MinimapEditorWindow.OnLeftRelease.1"),
        Item.Count => ("countAt", "MinimapEditorWindow.OnLeftRelease.2"),
        _ => ("doorAt", "minimap.doorButton.label"),
    };

    /// <summary>ドラッグ中の位置を書く操作</summary>
    System.Text.Json.Nodes.JsonObject MoveOp((string Room, Item Item, Point Pressed, MinimapPlaces From) d, Point screen, bool align)
    {
        var from = d.Item switch { Item.Label => d.From.Label, Item.Count => d.From.Count, _ => d.From.Door };
        double x = from.X + (screen.X - d.Pressed.X) / Scale, y = from.Y - (screen.Y - d.Pressed.Y) / Scale;
        if (align && d.Item == Item.Count) x = d.From.Label.X;
        if (align && d.Item == Item.Label) x = d.From.Count.X;
        return RoomsEdit.PlaceOp(d.Room, (About(d.Item).Key, new WorldPoint(x, y)));
    }

    System.Text.Json.Nodes.JsonObject MoveButton((string Kind, Point Pressed, WorldPoint From) b, Point screen) =>
        RoomsEdit.ButtonOp(b.Kind, new WorldPoint(b.From.X + (screen.X - b.Pressed.X) / Scale, b.From.Y - (screen.Y - b.Pressed.Y) / Scale));

    bool align;

    protected override void OnDrag(Point screen, WorldPoint world, KeyModifiers mods)
    {
        if (button is { } b)
        {
            if (edit.Previewing || Point.Distance(screen, b.Pressed) >= DragStart) edit.Preview(MoveButton(b, screen));
            return;
        }
        if (drag is not { } d || !edit.Previewing && Point.Distance(screen, d.Pressed) < DragStart) return;
        align = mods.HasFlag(KeyModifiers.Shift);
        if (align && d.Item != Item.Door) Say(UiText.T(d.Item == Item.Count ? "MinimapEditorWindow.OnDrag.1" : "MinimapEditorWindow.OnDrag.2"));
        edit.Preview(MoveOp(d, screen, align));
    }

    protected override void OnLeftRelease(Point screen, WorldPoint world)
    {
        if (button is { } b)
        {
            button = null;
            if (edit.Previewing) edit.Apply(UiText.T("sabotage.button.label"), MoveButton(b, screen));
            return;
        }
        if (drag is not { } d) return;
        drag = null;
        if (edit.Previewing) edit.Apply(UiText.T(About(d.Item).Label), MoveOp(d, screen, align));
    }
}
