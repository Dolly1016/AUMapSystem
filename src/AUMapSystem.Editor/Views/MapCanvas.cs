using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using AUMapSystem.Operations;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;

namespace AUMapSystem.Editor;

/// <summary>
/// マップのビュー。画像は aumap-render の画像で、その上に、選んだ物とドラッグ中の位置を描く。
/// 建物とスポーン地点は、ドラッグで動かす（1/4 単位）。接続した建物と通路は、位置が相手で決まるので動かせない。
/// 屋外のオブジェクトは、建物エディタと同じつまみで動かす（0.05 単位。Alt で細かく）。建物の中に落とすと、その建物に移す。
/// 移動装置は、全体か、選んでから端のつまみを動かす。建物の上で離した端は、その建物と一緒に動く。
/// 空いたドアの印から、ほかの建物の空いたドアの印へドラッグすると、つなぐ
/// </summary>
public sealed class MapCanvas : WorldCanvas
{
    const double DragStart = 4, Step = 0.25, FlattenTolerance = 0.02, MarkRadius = 5, MarkReach = 8;
    static readonly IBrush Connected = new SolidColorBrush(Color.FromRgb(90, 230, 140)), Front = new SolidColorBrush(Color.FromRgb(255, 140, 40)), Side = new SolidColorBrush(Color.FromRgb(255, 90, 200));

    /// <summary>ドアの印。Free は、接続にも通路にも使っていない</summary>
    sealed record DoorMark(string Building, string Door, WorldPoint At, bool IsFront, bool IsConnected, bool Free);

    MapProject? project;
    /// <summary>何も無い所の色（aumap-render の画像と同じ）</summary>
    static readonly IBrush Outside = new SolidColorBrush(Color.FromRgb(0x20, 0x25, 0x2B));
    MapPicture? picture, detail;
    readonly Dictionary<string, List<WorldPoint>> outlines = new(StringComparer.OrdinalIgnoreCase);
    readonly List<DoorMark> doors = new();
    IReadOnlySet<string> hidden = new HashSet<string>();
    DoorMark? linking;
    Point linkTo;
    List<WorldPoint>? ghost;
    string? selected, pressed;
    Point pressedAt;
    Vector delta;
    bool moving;
    readonly ObjectHandles handles;
    readonly TransportHandles transports;
    /// <summary>移動装置のドラッグ: つまんだ所、始めの姿、動かした姿</summary>
    (TransportPart Part, PlacedTransport Start, PlacedTransport Now)? carried;
    /// <summary>屋外のオブジェクトのドラッグ: つまんだ物、最後の操作、その操作を適用した姿</summary>
    (ObjectGrab Grab, bool Whole)? grab;
    JsonObject? grabbed;
    MapProject? trial;

    public MapCanvas() => (handles, transports) = (new(ToScreen), new(ToScreen));

    public event Action<string?>? Picked;
    public event Action<string, WorldPoint>? BuildingMoved;
    /// <summary>スポーン地点（Spawns.InitialKey か MeetingKey）を動かした</summary>
    public event Action<string, WorldPoint>? SpawnMoved;

    /// <summary>屋外のオブジェクトを変えた（見出し、操作）</summary>
    public event Action<string, JsonObject>? ObjectChanged;
    /// <summary>知らせ（ステータスバーに出す）</summary>
    public event Action<string>? Message;

    /// <summary>空いたドアから、別の建物の空いたドアへドラッグした（始めたドア、離したドア）</summary>
    public event Action<DoorRef, DoorRef>? DoorLinked;
    /// <summary>ドアの印を右クリックした</summary>
    public event Action<DoorRef>? DoorMenuRequested;

    /// <summary>置こうとしている建物の輪郭（未配置の建物をドラッグしている間）</summary>
    public List<WorldPoint>? Ghost { get => ghost; set { ghost = value; InvalidateVisual(); } }

    /// <summary>選んだシステムの構成要素の位置と、そのうち選んだ物</summary>
    public (IReadOnlyList<WorldPoint> All, WorldPoint? Chosen) Marks { get => marks; set { marks = value; InvalidateVisual(); } }
    (IReadOnlyList<WorldPoint> All, WorldPoint? Chosen) marks = ([], null);

    void DrawMarks(DrawingContext ctx)
    {
        const double r = 11;
        foreach (var at in marks.All)
        {
            var c = ToScreen(at.X, at.Y);
            ctx.DrawEllipse(null, new Pen(Brushes.Black, 5), c, r, r);
            ctx.DrawEllipse(null, new Pen(at == marks.Chosen ? AppTheme.Handle : AppTheme.Accent, 2.5), c, r, r);
        }
    }

    public string? Selected { get => selected; set { selected = value; InvalidateVisual(); } }

    /// <summary>ドラッグの間に読み直されたマップ。離すまで待つ（変更を書いた後の読み直しは遅れて届くので、すぐに次のドラッグを始めると、途中で届く）</summary>
    (MapProject? Project, IReadOnlySet<string>? Hidden)? waiting;

    void ShowWaiting()
    {
        if (waiting is not { } next) return;
        waiting = null;
        Show(next.Project, next.Hidden);
    }

    public void Show(MapProject? p, IReadOnlySet<string>? hidden = null)
    {
        if (Dragging && project != null) { waiting = (p, hidden); return; }
        waiting = null;
        project = p;
        this.hidden = hidden ?? new HashSet<string>();
        (linking, ghost, grab, grabbed, trial, carried) = (null, null, null, null, null, null);
        handles.Validate(SelectedObject);
        outlines.Clear();
        doors.Clear();
        foreach (var (id, lb) in p?.Buildings ?? new Dictionary<string, LoadedBuilding>())
            if (lb.Building.Outline.AsVertices() is { } o) outlines[id] = Curves.Flatten(o, FlattenTolerance).Select(q => q.Place(lb.Origin)).ToList();
        foreach (var (id, lb) in p?.Buildings ?? new Dictionary<string, LoadedBuilding>())
            foreach (var d in lb.Building.Doors ?? [])
                if (MapLayout.Anchor(p!, lb.Building, d) is { } a)
                    doors.Add(new(id, d.Id, new WorldPoint(a.X + lb.Origin.X, a.Y + lb.Origin.Y), a.Side is "south" or "north", p!.Layout.ConnectionOf(id, d.Id) != null, DoorLinks.Free(p, id, d.Id)));
        InvalidateVisual();
    }

    /// <summary>マップの全体の画像と、その上に重ねる、見えている所の画像</summary>
    public void Show(MapPicture? whole, MapPicture? detail) { (picture, this.detail) = (whole, detail); InvalidateVisual(); }

    MapPlay? play;
    AnimationTimer? timer;

    /// <summary>動かして見せる画像（null なら、動かない画像を見せる）</summary>
    public MapPlay? Play
    {
        get => play;
        set { play = value; (timer ??= new AnimationTimer(InvalidateVisual)).Running = play != null; InvalidateVisual(); }
    }

    /// <summary>画面に見えているワールドの範囲</summary>
    public ViewRect Visible
    {
        get
        {
            var a = ToWorld(new Point(0, Bounds.Height));
            var b = ToWorld(new Point(Bounds.Width, 0));
            return new ViewRect(a.X, a.Y, b.X, b.Y);
        }
    }

    public void Fit(ViewRect r) => Fit(r.X0, r.Y0, r.X1, r.Y1);

    /// <summary>矩形が全部見えていなければ、今見えている範囲と矩形の両方が見えるようにする</summary>
    public void Reveal(ViewRect r)
    {
        var v = Visible;
        if (!BuildingSpot.Within(v, r)) Fit(Math.Min(v.X0, r.X0), Math.Min(v.Y0, r.Y0), Math.Max(v.X1, r.X1), Math.Max(v.Y1, r.Y1));
    }

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(picture == null ? AppTheme.Document : ColorEditor.Parse(project?.Map.BackgroundColor) is { } sky ? new SolidColorBrush(sky) : Outside, new Rect(Bounds.Size));
        if (play != null)
            using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = Avalonia.Media.Imaging.BitmapInterpolationMode.MediumQuality })) play.Draw(ctx, ToScreen, Visible, AnimationTimer.Now);
        else foreach (var p in new[] { picture, detail }.OfType<MapPicture>())
            using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality }))
                ctx.DrawImage(p.Image, new Rect(ToScreen(p.Rect.X0, p.Rect.Y1), ToScreen(p.Rect.X1, p.Rect.Y0)));
        if (project == null) return;
        var pen = new Pen(AppTheme.Accent, 2);
        Underlays.Draw(ctx, project, ToScreen, Shown, moving ? pressed : null, delta);
        if (UnderlayOf(selected) is { } under && Shown(under.Id) && Underlays.RectOf(project, under) is { } ur)
            DrawRing(ctx, [new(ur.X0, ur.Y0), new(ur.X1, ur.Y0), new(ur.X1, ur.Y1), new(ur.X0, ur.Y1)], moving && pressed == under.Id ? delta : default, pen);
        foreach (var key in new[] { Spawns.InitialKey, Spawns.MeetingKey }.Where(Shown)) DrawSpawn(ctx, key, key == selected ? pen : new Pen(AppTheme.Dim));
        if (selected != null && Shown(selected) && outlines.TryGetValue(selected, out var ring)) DrawRing(ctx, ring, default, pen);
        if (moving && pressed != null && outlines.TryGetValue(pressed, out var moved)) DrawRing(ctx, moved, delta, new Pen(AppTheme.Handle, 2));
        foreach (var d in doors.Where(d => Shown(d.Building)))
            ctx.DrawEllipse(d.IsConnected ? Connected : d.IsFront ? Front : Side, new Pen(Brushes.Black), ToScreen(d.At.X, d.At.Y), MarkRadius, MarkRadius);
        DrawObject(ctx);
        if ((carried?.Now ?? SelectedTransport) is { } t && Shown(t.Spec.Id)) DrawTransport(ctx, t);
        DrawMarks(ctx);
        var drawing = new Pen(AppTheme.Handle, 2, DashStyle.Dash);
        if (ghost != null) DrawRing(ctx, ghost, default, drawing);
        if (linking == null || !moving) return;
        ctx.DrawLine(drawing, ToScreen(linking.At.X, linking.At.Y), linkTo);
        if (LinkTarget(linkTo) is { } target) ctx.DrawEllipse(null, new Pen(AppTheme.Handle, 2), ToScreen(target.At.X, target.At.Y), MarkRadius * 2, MarkRadius * 2);
    }

    void DrawRing(DrawingContext ctx, List<WorldPoint> ring, Vector move, IPen pen)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(ToScreen(ring[0].X + move.X, ring[0].Y + move.Y), false);
            foreach (var q in ring.Skip(1)) c.LineTo(ToScreen(q.X + move.X, q.Y + move.Y));
            c.EndFigure(true);
        }
        ctx.DrawGeometry(null, pen, g);
    }

    void DrawSpawn(DrawingContext ctx, string key, IPen pen)
    {
        var at = Spawns.CenterOf(project!.Map, key);
        var move = moving && pressed == key ? delta : default;
        double r = Spawns.Radius(project.Map) * Scale;
        var center = ToScreen(at.X + move.X, at.Y + move.Y);
        ctx.DrawEllipse(null, pen, center, r, r);
        ctx.DrawEllipse(pen.Brush, null, center, 3, 3);
    }

    // ---------------------------------------------------------------- 屋外のオブジェクト

    PlacedObject? SelectedObject => (trial ?? project)?.Map.Objects?.FirstOrDefault(o => selected != null && Names.Same(o.Id, selected));

    /// <summary>描く順（奥から）の、屋外のオブジェクト</summary>
    List<ObjectInfo> Objects() => ObjectHandles.InOrder((project?.Map.Objects ?? []).Where(o => Shown(o.Id)).Select(o => ObjectInfo.Of(project!, o)).OfType<ObjectInfo>());

    /// <summary>選んだオブジェクトの枠・形・つまみ。ドラッグしている間は、動かした先の画像も</summary>
    void DrawObject(DrawingContext ctx)
    {
        if (SelectedObject is not { } o || !Shown(o.Id)) return;
        var p = trial ?? project!;
        if (ObjectInfo.Of(p, o) is { } info)
        {
            if (trial != null && ObjectHandles.Image(info) is { } image) handles.DrawImage(ctx, info, image);
            handles.DrawShapes(ctx, info, 2, null);
            ctx.DrawRectangle(null, new Pen(AppTheme.Accent, 2), handles.Rect(info));
            EditHandles.Vertex(ctx, ToScreen(o.At.X, o.At.Y), true);
        }
        handles.Draw(ctx, p, o);
        if (trial != null && grab?.Whole == true && BuildingAt(new WorldPoint(o.At.X, o.At.Y)) is { } to) DrawRing(ctx, outlines[to], default, new Pen(AppTheme.Handle, 2));
    }

    // ---------------------------------------------------------------- 移動装置

    PlacedTransport? SelectedTransport => project?.Map.Transports?.FirstOrDefault(t => selected != null && Names.Same(t.Id, selected)) is { } t ? PlacedTransport.Of(project, t) : null;

    /// <summary>移動装置を動かした（移動装置の UID、操作）</summary>
    public event Action<string, JsonObject>? TransportMoved;

    void DrawTransport(DrawingContext ctx, PlacedTransport t)
    {
        transports.Draw(ctx, t, moving && carried != null);
        if (!moving || carried is not { } c) return;
        // 端が建物の座標になる建物
        foreach (var to in new[] { c.Part == TransportPart.To ? null : BuildingAt(t.From), c.Part == TransportPart.From ? null : BuildingAt(t.To) }.OfType<string>().Distinct()) DrawRing(ctx, outlines[to], default, new Pen(AppTheme.Handle, 2));
    }

    void Carry(PlacedTransport t, TransportPart part, Point screen)
    {
        (pressed, linking, carried, pressedAt, moving) = (null, null, (part, t, t), screen, false);
        InvalidateVisual();
    }

    void ReleaseTransport()
    {
        var c = carried!.Value;
        (carried, moving) = (null, false);
        InvalidateVisual();
        if (c.Now != c.Start) TransportMoved?.Invoke(c.Start.Spec.Id, TransportHandles.Op(project!, c.Now, c.Part, BuildingAt));
    }

    /// <summary>位置にある建物（重なっていれば、手前の物）</summary>
    public string? BuildingAt(WorldPoint w) => outlines.Where(o => Shown(o.Key) && Inside(o.Value, w)).OrderBy(o => project!.Layout.Rank(o.Key)).Select(o => o.Key).FirstOrDefault();   // 順の先が手前

    void Grab(ObjectGrab g, bool whole, Point screen)
    {
        (grab, pressedAt, moving) = ((g, whole), screen, false);
        InvalidateVisual();
    }

    void DragObject(WorldPoint world, KeyModifiers mods)
    {
        var op = grab!.Value.Grab.Move(new RoomPoint(world.X, world.Y), mods);
        try { trial = Changes.Preview(project!, [op.DeepClone()], new DiagnosticLog()); }
        catch (ChangeException e) { Message?.Invoke(e.Message); return; }
        grabbed = op;
        grab.Value.Grab.Shown?.Invoke();
        InvalidateVisual();
    }

    void ReleaseObject()
    {
        var (g, op, o) = (grab!.Value, grabbed, SelectedObject);
        (grab, grabbed, trial, moving) = (null, null, null, false);
        InvalidateVisual();
        if (op == null || o == null) return;
        if (g.Whole && BuildingAt(new WorldPoint(o.At.X, o.At.Y)) is { } to)
        {
            var origin = project!.Buildings[to].Origin;
            ObjectChanged?.Invoke("object.transfer.label", Ops.Op("object.transfer", ("object", o.Id), ("to", to), ("at", Ops.Value(new RoomPoint(Math.Round(o.At.X - origin.X, 4), Math.Round(o.At.Y - origin.Y, 4))))));
        }
        else ObjectChanged?.Invoke(g.Grab.LabelKey, op);
    }

    // ---------------------------------------------------------------- 選ぶ・動かす

    UnderlaySpec? UnderlayOf(string? id) => project?.Map.Underlays?.FirstOrDefault(u => id != null && Names.Same(u.Id, id));

    /// <summary>参考画像を動かした</summary>
    public event Action<string, WorldPoint>? UnderlayMoved;

    string? PickAt(Point screen, WorldPoint w)
    {
        if (project == null) return null;
        foreach (var key in new[] { Spawns.MeetingKey, Spawns.InitialKey }.Where(Shown))
        {
            var at = Spawns.CenterOf(project.Map, key);
            if (Point.Distance(ToScreen(at.X, at.Y), screen) <= 8) return key;
        }
        if (PlacedTransport.All(project).LastOrDefault(t => Shown(t.Spec.Id) && t.Length > 0 && transports.Hit(t, screen, w)) is { } transport) return transport.Spec.Id;
        var building = BuildingAt(w);
        // 背面の物は、建物の奥にある
        return Enumerable.Reverse(Objects()).FirstOrDefault(x => (building == null || x.Layer != ObjectLayers.Back) && handles.Rect(x).Contains(screen))?.Placed.Id ?? building;
    }

    bool Shown(string key) => !hidden.Contains(key);

    /// <summary>画面の点の近くにあるドアの印</summary>
    DoorMark? DoorAt(Point p, bool free) => doors.Where(d => Shown(d.Building) && (d.Free || !free)).Select(d => (Mark: d, Distance: Point.Distance(ToScreen(d.At.X, d.At.Y), p)))
        .Where(d => d.Distance <= MarkReach).OrderBy(d => d.Distance).Select(d => d.Mark).FirstOrDefault();

    DoorMark? LinkTarget(Point p) => DoorAt(p, true) is { } d && !Names.Same(d.Building, linking!.Building) ? d : null;

    static bool Inside(List<WorldPoint> ring, WorldPoint p)
    {
        bool inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            if ((ring[i].Y > p.Y) != (ring[j].Y > p.Y) && p.X < (ring[j].X - ring[i].X) * (p.Y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X) inside = !inside;
        return inside;
    }

    static bool IsSpawn(string key) => key is Spawns.InitialKey or Spawns.MeetingKey;
    bool Movable(string key) => IsSpawn(key) || !project!.Layout.Parent.ContainsKey(key);

    protected override void OnLeftPress(Point screen, WorldPoint world, KeyModifiers mods)
    {
        var at = new RoomPoint(world.X, world.Y);
        if (project != null && SelectedObject is { } now && Shown(now.Id) && handles.Press(project, now, screen, at) is { } handle)
        {
            (pressed, linking) = (null, null);
            Grab(handle, false, screen);
            return;
        }
        if (SelectedTransport is { } chosen && Shown(chosen.Spec.Id) && transports.Press(chosen, screen) is { } end)
        {
            Carry(chosen, end, screen);
            return;
        }
        // 一覧で選んだ参考画像は、その上を押せば動かせる（選んでいない参考画像は、押しても選ばない）
        if (UnderlayOf(selected) is { } u && Shown(u.Id) && Underlays.RectOf(project!, u) is { } r && world.X >= r.X0 && world.X <= r.X1 && world.Y >= r.Y0 && world.Y <= r.Y1)
        {
            (pressed, pressedAt, delta, moving, linking) = (u.Id, screen, default, false, null);
            return;
        }
        handles.SelectedPoint = null;
        linking = DoorAt(screen, true);
        linkTo = screen;
        var key = linking?.Building ?? PickAt(screen, world);
        Selected = key;
        Picked?.Invoke(key);
        if (linking == null && SelectedObject is { } o)
        {
            pressed = null;
            Grab(ObjectHandles.Move(o, at), true, screen);
            return;
        }
        if (linking == null && SelectedTransport is { } t)
        {
            Carry(t, TransportPart.Whole, screen);
            return;
        }
        (pressed, pressedAt, delta, moving) = (linking == null && key != null && Movable(key) ? key : null, screen, default, false);
    }

    protected override void OnDrag(Point screen, WorldPoint world, KeyModifiers mods)
    {
        if (pressed == null && linking == null && grab == null && carried == null || !moving && Point.Distance(screen, pressedAt) < DragStart) return;
        moving = true;
        if (grab != null) { DragObject(world, mods); return; }
        if (linking != null) { linkTo = screen; InvalidateVisual(); return; }
        var from = ToWorld(pressedAt);
        if (carried is { } c)
        {
            carried = c with { Now = TransportHandles.Moved(c.Start, c.Part, world.X - from.X, world.Y - from.Y, mods.HasFlag(KeyModifiers.Alt)) };
            InvalidateVisual();
            return;
        }
        delta = new Vector(Math.Round((world.X - from.X) / Step) * Step, Math.Round((world.Y - from.Y) / Step) * Step);
        InvalidateVisual();
    }

    protected override void OnLeftRelease(Point screen, WorldPoint world)
    {
        Release(screen, world);
        ShowWaiting();
    }

    void Release(Point screen, WorldPoint world)
    {
        if (grab != null) { ReleaseObject(); return; }
        if (carried != null) { ReleaseTransport(); return; }
        if (linking is { } from)
        {
            var to = moving ? LinkTarget(screen) : null;
            (linking, moving) = (null, false);
            InvalidateVisual();
            if (to != null) DoorLinked?.Invoke(new DoorRef { Building = from.Building, Door = from.Door }, new DoorRef { Building = to.Building, Door = to.Door });
            return;
        }
        var (key, move) = (pressed, moving ? delta : default);
        (pressed, moving) = (null, false);
        InvalidateVisual();
        if (key == null || project == null || move == default) return;
        if (IsSpawn(key))
        {
            var c = Spawns.CenterOf(project.Map, key);
            SpawnMoved?.Invoke(key, new WorldPoint(c.X + move.X, c.Y + move.Y));
        }
        else if (UnderlayOf(key) is { } u) UnderlayMoved?.Invoke(key, new WorldPoint(u.At.X + move.X, u.At.Y + move.Y));
        else if (project.Buildings.TryGetValue(key, out var lb)) BuildingMoved?.Invoke(key, new WorldPoint(lb.Origin.X + move.X, lb.Origin.Y + move.Y));
    }

    protected override void OnRightClick(Point screen, WorldPoint world)
    {
        if (project != null && handles.RemovePoint(SelectedObject, screen) is { } removed)
        {
            if (removed.Few) Message?.Invoke(UiText.T("object.shape.minPoints"));
            else ObjectChanged?.Invoke("object.shape.delete.label", removed.Op!);
        }
        else if (DoorAt(screen, false) is { } d) DoorMenuRequested?.Invoke(new DoorRef { Building = d.Building, Door = d.Door });
    }

    /// <summary>輪郭 o の建物の真ん中が画面の点に来るように置いたときの原点（0.5 単位）。ビューの外なら null</summary>
    public WorldPoint? PlaceAt(VertexOutline o, Point screen)
    {
        if (!new Rect(Bounds.Size).Contains(screen)) return null;
        var w = ToWorld(screen);
        var (xs, ys) = (o.Vertices.Select(v => v.At.X).ToList(), o.Vertices.Select(v => v.At.Y).ToList());
        return new WorldPoint(AddDialog.Half(w.X - (xs.Min() + xs.Max()) / 2), AddDialog.Half(w.Y - (ys.Min() + ys.Max()) / 2));
    }
}
