using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using static AUMapSystem.Editor.Ops;
using G = NetTopologySuite.Geometries.Geometry;
using Point = Avalonia.Point;

namespace AUMapSystem.Editor;

/// <summary>建物エディタのモード</summary>
public enum EditorMode { View, Shape, Region, Paint, Objects }

/// <summary>
/// 建物エディタの表示と操作。座標は建物の座標系（y が上）。
///   表示     生成した建物の画像に、輪郭（データ）を重ねる
///   概形     輪郭。頂点をドラッグで動かす、まっすぐな辺の中点（○）をドラッグで頂点を追加する、Delete で選んだ頂点を削除する。
///            辺をクリックで選ぶ（Shift+クリックで、前に選んだ辺からの続いた辺をまとめて選ぶ）。曲線の辺を 1 本選ぶと、制御点（○）をドラッグで動かせる。
///            ドアの印（◆）をドラッグで、辺の上を動かす。左の一覧で壁の装飾を選ぶと、かかる辺を橙色で出す
///   領域     領域の境界（interior.partitions）と領域の設定（interior.regions）。境界の点をドラッグで動かす、境界の中点（○）をドラッグで点を追加する、
///            境界の線をクリックで境界を選ぶ、領域の中をクリックで領域を選ぶ、基準点（◆）をドラッグで動かす。Delete で選んだ点か境界を削除する
///   ペイント 選んだ調整レイヤーを、左ドラッグで塗る（ブラシの設定は PaintBrush）。塗った所は、色を付けて重ねて見せる
///            前面マスクの位置を選んでいる間は、どのモードでも、押した所の y を位置にする（BuildingCanvas.FrontDepth）
///   オブジェクト 画像を押して選び、ドラッグで動かす、Delete で削除する。当たり判定（緑）・影（紫）の形と、基準点を出す。
///            カスタムの形は、頂点をドラッグで動かし、辺の中点（○）をドラッグで頂点を追加し、右クリックで削除する
/// 点のドラッグは PointSnap でスナップする（ふつうは 0.05 の格子、Alt で自由、Shift で前後の点・辺にそろえる）。
/// 変えるときは、操作を BuildingEdit に渡す（ドラッグの途中は Preview、離したら Apply）
/// </summary>
public sealed partial class BuildingCanvas : WorldCanvas
{
    readonly BuildingEdit edit;
    BuildingPicture? picture;
    EditorMode mode = EditorMode.View;

    public EditorMode Mode
    {
        get => mode;
        set { if (mode == value) return; mode = value; stroke = null; cursor = null; ClearSelection(); RefreshOverlay(true); }
    }

    /// <summary>選んだ物が変わった（右のパネルを作り直す合図）</summary>
    public event Action? SelectionChanged;
    public event Action<string>? Message;
    /// <summary>ドラッグのスナップの理由（null はドラッグを終えた）。ステータスバーに出す</summary>
    public event Action<string?>? SnapInfo;

    public BuildingCanvas(BuildingEdit edit)
    {
        this.edit = edit;
        handles = new(ToScreen);
        Scale = 60;
        edit.Changed += () => { ValidateSelection(); ValidateLayer(); InvalidateVisual(); };
        edit.Renewed += Follow;
    }

    Building B => edit.Building;
    List<Vertex> Vertices => edit.Outline.Vertices;
    List<Partition> Parts => B.Interior?.Partitions ?? new();
    List<RegionItem> RegionItems => B.Interior?.Regions?.Items ?? new();

    public void Show(BuildingPicture p)
    {
        picture?.Image?.Dispose();
        picture = p;
        InvalidateVisual();
        if (SelectedRegionAt != null) SelectionChanged?.Invoke();   // 選んだ領域の形が変わったかもしれない
    }

    /// <summary>除染室のドアか</summary>
    public bool InDecontamination(string door) => picture?.Washing.Any(d => Names.Same(d.Door, door)) == true;

    /// <summary>除染室の領域（設定の ID。既定なら null）のドア</summary>
    public IEnumerable<string> DecontaminationDoors(string? region) => (picture?.Washing ?? []).Where(d => d.Region == null ? region == null : region != null && Names.Same(d.Region, region)).Select(d => d.Door);

    public void FitAll()
    {
        double x0 = Vertices.Min(v => v.At.X), x1 = Vertices.Max(v => v.At.X), y0 = Vertices.Min(v => v.At.Y), y1 = Vertices.Max(v => v.At.Y);
        if (picture is { Image: not null, Rect: var r }) (x0, y0, x1, y1) = (Math.Min(x0, r.X), Math.Min(y0, r.Y), Math.Max(x1, r.Right), Math.Max(y1, r.Bottom));
        Fit(x0, y0, x1, y1);
    }

    /// <summary>建物の座標の点を含む領域（無ければ null）</summary>
    public (G Shape, string? Id)? RegionAt(RoomPoint p)
    {
        var point = new NetTopologySuite.Geometries.Point(p.X, p.Y);
        foreach (var r in picture?.Regions ?? [])
            if (r.Shape.Covers(point)) return r;
        return null;
    }

    // ---------------------------------------------------------------- 選んでいる物（モードを変えると消す）

    /// <summary>概形: 選んだ頂点</summary>
    public string? SelectedVertex { get; private set; }
    readonly List<string> edges = new();
    string? edgeAnchor;
    /// <summary>概形: 選んだ辺（辺の始点の頂点の ID。輪郭の向きに続いて並ぶ）</summary>
    public IReadOnlyList<string> SelectedEdges => edges;
    /// <summary>概形: 選んだ壁の装飾・ドア（種類と番号）</summary>
    public (FeatureKind Kind, int Index)? SelectedFeature { get; private set; }
    /// <summary>領域: 選んだ境界と、その点（番号。境界の全体なら null）</summary>
    public int? SelectedPartition { get; private set; }
    public int? SelectedPartitionPoint { get; private set; }
    /// <summary>領域: 選んだ境界の、選んだ通行口</summary>
    public int? SelectedPassage { get; private set; }
    /// <summary>領域: 選んだ領域の中の点（領域は、生成した形から、この点を含む物を探す）</summary>
    public RoomPoint? SelectedRegionAt { get; private set; }
    /// <summary>オブジェクト: 選んだオブジェクト</summary>
    public string? SelectedObject { get; private set; }
    /// <summary>オブジェクト: 選んだオブジェクトのつまみ</summary>
    readonly ObjectHandles handles;

    PlacedObject? FindObject(string? id) => id == null ? null : B.Objects?.FirstOrDefault(o => Names.Same(o.Id, id));
    int IndexOf(string? vertex) => vertex == null ? -1 : Vertices.FindIndex(v => Names.Same(v.Id, vertex));

    void Clear()
    {
        SelectedVertex = null; edges.Clear(); edgeAnchor = null; SelectedFeature = null;
        SelectedPosition = null; SelectedCeilingPoint = null; SelectedCurvePoint = null; SelectedPartition = null; SelectedPartitionPoint = null; SelectedPassage = null; SelectedPartitionWindow = null; SelectedRegionAt = null; SelectedObject = null; handles.SelectedPoint = null;
    }

    /// <summary>前の選択を消して、選び直す</summary>
    void Select(Action set)
    {
        Clear();
        EndPickDepth();
        set();
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    public void ClearSelection() => Select(() => { });
    public void SelectVertex(string id)
    {
        Select(() => SelectedVertex = id);
        Message?.Invoke(UiText.T("BuildingCanvas.SelectVertex.1", new { id = Named.VertexLabel(B, id) }));
    }

    public void SelectEdge(string id) => Select(() => { edges.Add(id); edgeAnchor = id; });
    public void SelectFeature(FeatureKind kind, int index) => Select(() => SelectedFeature = (kind, index));
    public void SelectPartition(int index, int? point = null) => Select(() => (SelectedPartition, SelectedPartitionPoint) = (index, point));
    public void SelectPassageOf(int partition, int index) => Select(() => (SelectedPartition, SelectedPassage) = (partition, index));
    public void SelectRegion(RoomPoint at) => Select(() => SelectedRegionAt = at);
    public void SelectObject(string? id) => Select(() => SelectedObject = id);

    /// <summary>編集・取り消しの後に、無くなった物を選択から外す</summary>
    void ValidateSelection()
    {
        if (IndexOf(SelectedVertex) < 0) SelectedVertex = null;
        edges.RemoveAll(e => IndexOf(e) < 0);
        if (edgeAnchor != null && !edges.Contains(edgeAnchor)) edgeAnchor = edges.FirstOrDefault();
        if (SelectedFeature is { } f && !ShapeFeatures.List(B).Any(x => x.Kind == f.Kind && x.Index == f.Index)) SelectedFeature = null;
        if (SelectedPartition is { } pi && pi >= Parts.Count) SelectedPartition = null;
        if (SelectedCurvePoint is var (curve, curvePoint) && !(GlassCurves().FirstOrDefault(c => c.Key == curve).Placed?.Curve.Points.Count > curvePoint)) SelectedCurvePoint = null;
        if (SelectedCeilingPoint >= (SelectedCeiling is { } ceiling ? CeilingItems[ceiling].Line.Count : 0)) SelectedCeilingPoint = null;
        if (SelectedPartition is not { } pj) SelectedPartitionPoint = SelectedPassage = SelectedPartitionWindow = null;
        else
        {
            if (SelectedPartitionPoint >= Parts[pj].Points.Count) SelectedPartitionPoint = null;
            if (SelectedPassage >= (Parts[pj].Passages?.Count ?? 0)) SelectedPassage = null;
            if (SelectedPartitionWindow >= WindowsOf(pj).Count) SelectedPartitionWindow = null;
        }
        var positions = SelectedFeature is (FeatureKind.Pillar, var pillar) ? PillarItems[pillar].Positions : SelectedFeature is (FeatureKind.Window, var window) ? WindowItems[window].Positions
            : SelectedPartitionWindow is { } inner ? WindowsOf(SelectedPartition)[inner].Positions : null;
        if (SelectedPosition >= (positions?.Count ?? 0)) SelectedPosition = null;
        if (FindObject(SelectedObject) == null) SelectedObject = null;
        handles.Validate(FindObject(SelectedObject));
    }

    /// <summary>建物が読み直した物に入れ替わる: 選んでいる頂点・辺・オブジェクトを、同じ番号の物に付け替える（数が違えば外す）</summary>
    void Follow(Building before, Building after)
    {
        var (a, b) = (before.Outline.NeedVertices().Vertices, after.Outline.NeedVertices().Vertices);
        string? Vertex(string? id) => id != null && a.Count == b.Count && a.FindIndex(v => Names.Same(v.Id, id)) is var i and >= 0 ? b[i].Id : null;
        SelectedVertex = Vertex(SelectedVertex);
        edgeAnchor = Vertex(edgeAnchor);
        var kept = edges.Select(Vertex).OfType<string>().ToList();
        edges.Clear();
        edges.AddRange(kept);
        var (oa, ob) = (before.Objects ?? new(), after.Objects ?? new());
        SelectedObject = SelectedObject != null && oa.Count == ob.Count && oa.FindIndex(o => Names.Same(o.Id, SelectedObject)) is var k and >= 0 ? ob[k].Id : null;
        FollowLayer(after);
    }

    // ---------------------------------------------------------------- ドラッグ

    /// <summary>ドラッグ 1 回。動かすたびに Move が今の位置の操作を作り、離したら最後の操作を適用する</summary>
    sealed class DragAction
    {
        public required string Label { get; set; }
        /// <summary>カーソルの位置と修飾キー → 操作</summary>
        public required Func<RoomPoint, KeyModifiers, JsonObject?> Move { get; init; }
        /// <summary>途中の姿を見せた後（追加した点を選ぶなど）</summary>
        public Action? Shown { get; init; }
        public string? Done { get; init; }
        public Point Pressed { get; set; }
        public bool Moving { get; set; }
        public JsonObject? Last { get; set; }
    }

    DragAction? drag;
    PointSnap.Targets? targets;
    /// <summary>ドラッグしている点と、スナップした相手（ガイドの線）</summary>
    RoomPoint? dragAt;
    IReadOnlyList<PointSnap.Guide> guides = [];
    bool dragShift;

    /// <summary>点のドラッグ: スナップした位置を at にして、操作を作る</summary>
    Func<RoomPoint, KeyModifiers, JsonObject?> Snapped(Func<RoomPoint, JsonObject> op, Func<PointSnap.Targets>? find = null) => (raw, mods) =>
    {
        bool shift = mods.HasFlag(KeyModifiers.Shift), alt = mods.HasFlag(KeyModifiers.Alt);
        if (targets == null && find != null) targets = find();
        var r = PointSnap.Snap(raw, 1 / Scale, targets ?? new(), shift, alt);
        (dragAt, guides, dragShift) = (r.At, r.Guides, shift);
        SnapInfo?.Invoke(r.Reasons.Count > 0 ? UiText.T("BuildingCanvas.DragTo.1", new { reasons = string.Join("、", r.Reasons) })
            : UiText.T(alt ? "BuildingCanvas.DragTo.2" : shift ? "BuildingCanvas.DragTo.3" : "BuildingCanvas.DragTo.4"));
        return op(r.At);
    };

    protected override void OnLeftPress(Point screen, WorldPoint world, KeyModifiers mods)
    {
        (drag, targets) = (null, null);
        var at = new RoomPoint(world.X, world.Y);
        if (PickingDepth) { PressDepth(at, mods); return; }
        switch (Mode)
        {
            case EditorMode.Shape: PressShape(screen, mods.HasFlag(KeyModifiers.Shift)); break;
            case EditorMode.Region: PressRegion(screen, at); break;
            case EditorMode.Paint: PressPaint(at); break;
            case EditorMode.Objects: PressObjects(screen, at); break;
        }
        if (drag != null) drag.Pressed = screen;
    }

    protected override void OnDrag(Point screen, WorldPoint world, KeyModifiers mods)
    {
        if (drag == null || !drag.Moving && EditHandles.Dist(screen, drag.Pressed) < EditHandles.DragStart) return;
        drag.Moving = true;
        if (drag.Move(new RoomPoint(world.X, world.Y), mods) is not { } op) return;
        if (!edit.Preview(op)) return;
        drag.Last = op;
        drag.Shown?.Invoke();
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    protected override void OnLeftRelease(Point screen, WorldPoint world)
    {
        if (stroke != null) { ReleasePaint(); return; }
        if (drag is not { } d) return;
        (drag, dragAt, guides, targets) = (null, null, [], null);
        SnapInfo?.Invoke(null);
        if (d.Last == null) return;
        if (edit.Apply(d.Label, d.Last) != null)
        {
            d.Shown?.Invoke();
            if (d.Done != null) Message?.Invoke(d.Done);
        }
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    // ---- 概形

    void PressShape(Point screen, bool range)
    {
        if (HitCurveHandle(screen) is { } handle)
        {
            var edge = edges[0];
            drag = new DragAction { Label = UiText.T("BuildingCanvas.OnPointerReleased.3"), Move = Snapped(at => CurvePoint(edge, handle, at), () => PointSnap.ForCurvePoint(B, IndexOf(edge), handle)) };
        }
        else if (SelectedCeiling != null && PressCeiling(screen)) { }
        else if (PressGlassCurve(screen)) { }
        else if (HitVertex(screen) is { } v)
        {
            Select(() => SelectedVertex = v);
            int i = IndexOf(v);
            drag = new DragAction { Label = UiText.T("BuildingCanvas.OnPointerReleased.4"), Move = Snapped(at => MoveVertex(v, at), () => PointSnap.ForVertex(B, i)) };
        }
        else if (HitDoor(screen) is { } k)
        {
            Select(() => SelectedFeature = (FeatureKind.Door, k));
            var door = B.Doors![k];
            drag = new DragAction { Label = UiText.T("BuildingEditPanel.ShowDoor.3"), Move = (at, mods) => MoveDoor(door, at, mods) };
            Message?.Invoke(UiText.T("door.selected", new { name = door.DisplayName }));
        }
        else if (HitWindow(screen) is { } window) PressWindow(window.Index, window.Spot);
        else if (HitPillar(screen) is { } pillar) PressPillar(pillar.Index, pillar.Position);
        else if (HitMidpoint(screen) is { } middle)
        {
            PickEdge(middle, range);
            int i = IndexOf(middle);
            var edge = edit.V(middle);
            drag = new DragAction
            {
                Label = UiText.T("BuildingCanvas.InsertAt.2"),
                Move = Snapped(at => Op("vertex.add", ("edge", edge), ("at", Value(at)))),
                Shown = () => { Clear(); SelectedVertex = Vertices[i + 1].Id; targets ??= PointSnap.ForVertex(B, i + 1); },
            };
        }
        else if (HitEdge(screen) is { } e) PickEdge(e, range);
        else if (!PressCeiling(screen)) ClearSelection();
    }

    void PickEdge(string edge, bool range)
    {
        var anchor = range ? edgeAnchor : null;
        Select(() =>
        {
            edges.AddRange(anchor != null ? ShapeFeatures.EdgeRange(B, anchor, edge) : [edge]);
            edgeAnchor = anchor ?? edge;
        });
        Message?.Invoke(edges.Count == 1 ? UiText.T("BuildingCanvas.PressShape.1", new { edge = Named.VertexLabel(B, edge) }) : UiText.T("BuildingCanvas.PressShape.2", new { edgesCount = edges.Count }));
    }

    public JsonObject MoveVertex(string id, RoomPoint at) => Op("vertex.set", ("vertex", edit.V(id)), ("set", Of(("at", Value(at)))));

    JsonObject CurvePoint(string edge, int handle, RoomPoint at)
    {
        var c = Vertices[IndexOf(edge)].Edge!.Curve!;
        return SetCurve(edge, c.Bezier != null ? c with { Bezier = c.Bezier.Select((q, i) => i == handle ? at : q).ToList() } : c with { Arc = at });
    }

    public JsonObject SetCurve(string edge, Curve? curve) => Op("edge.set", ("edges", List([edit.V(edge)])), ("set", Of(("curve", curve == null ? null : Value(curve)))));

    JsonObject? MoveDoor(Door door, RoomPoint at, KeyModifiers mods)
    {
        int i = IndexOf(door.Edge);
        double pos = ShapeFeatures.ClampDoorAt(edit.Project, B, door, Polyline.Along([Vertices[i].At, Vertices[(i + 1) % Vertices.Count].At], at), mods.HasFlag(KeyModifiers.Alt) ? 0 : PointSnap.Grid);
        SnapInfo?.Invoke(UiText.T("door.dragAt", new { at = PropertySheet.N(pos) }));
        return Op("door.set", ("door", door.Id), ("set", Of(("at", pos))));
    }

    // ---- 領域

    void PressRegion(Point screen, RoomPoint at)
    {
        if (PressGlassCurve(screen)) { }
        else if (HitPartitionPoint(screen) is { } pp)
        {
            SelectPartition(pp.Part, pp.Point);
            var pts = Parts[pp.Part].Points;
            drag = new DragAction { Label = UiText.T("BuildingCanvas.OnPointerReleased.1"), Move = Snapped(q => SetPoints(pp.Part, pts.Select((x, i) => i == pp.Point ? q : x)), () => PartitionTargets(pp.Part, pp.Point)) };
        }
        else if (HitSeed(screen) is { } item)
        {
            SelectRegion(item.Seed);
            drag = new DragAction { Label = UiText.T("BuildingCanvas.OnPointerReleased.2"), Move = Snapped(q => { SelectedRegionAt = q; return SetRegion(item.Id, ("seed", Value(q))); }) };
        }
        else if (HitPartitionWindow(screen) is { } hw) PressWindow(hw.Index, hw.Spot, hw.Part);
        else if (HitPassage(screen) is { } hp)
        {
            SelectPassageOf(hp.Part, hp.Index);
            var (pts, passage) = (Parts[hp.Part].Points, Parts[hp.Part].Passages![hp.Index]);
            drag = new DragAction
            {
                Label = UiText.T("BuildingEditPanel.ShowPartition.22"),
                Move = (q, mods) =>
                {
                    double pos = Polyline.ClampPassage(pts, passage.Width, Polyline.Along(pts, q), mods.HasFlag(KeyModifiers.Alt) ? 0 : PointSnap.Grid);
                    SnapInfo?.Invoke(UiText.T("passage.dragAt", new { at = PropertySheet.N(pos) }));
                    return SetPassage(hp.Part, hp.Index, passage with { At = pos });
                },
            };
            Message?.Invoke(UiText.T("passage.selected", new { j = hp.Index }));
        }
        else if (HitPartitionMidpoint(screen) is { } pm)
        {
            SelectPartition(pm.Part);
            var pts = Parts[pm.Part].Points;
            drag = new DragAction
            {
                Label = UiText.T("BuildingCanvas.PressRegion.1"), Done = UiText.T("BuildingCanvas.PressRegion.2"),
                Move = Snapped(q => SetPoints(pm.Part, pts.Take(pm.Segment + 1).Append(q).Concat(pts.Skip(pm.Segment + 1)))),
                Shown = () => { SelectedPartitionPoint = pm.Segment + 1; targets ??= PartitionTargets(pm.Part, pm.Segment + 1); },
            };
        }
        else if (HitPartitionLine(screen) is { } line) SelectPartition(line);
        else if (RegionAt(at) != null) SelectRegion(PointSnap.OnGrid(at.X, at.Y, true));
        else ClearSelection();
    }

    PointSnap.Targets PartitionTargets(int partition, int point)
    {
        var t = new PointSnap.Targets();
        var pts = Parts[partition].Points;
        foreach (var k in new[] { point - 1, point + 1 })
            if (k >= 0 && k < pts.Count) t.Neighbors.Add(new PointSnap.Neighbor(pts[k], UiText.T("BuildingCanvas.SnapTargets.1", new { k })));
        return t;
    }

    public JsonObject SetPartition(int index, params (string, JsonNode?)[] set) => Op("partition.set", ("partition", index), ("set", Of(set)));
    public JsonObject SetPoints(int index, IEnumerable<RoomPoint> points) => SetPartition(index, ("points", Value(points.ToList())));
    public JsonObject SetPassage(int partition, int index, Passage p) => SetPassages(partition, Parts[partition].Passages!.Select((x, i) => i == index ? p : x));
    public JsonObject SetPassages(int partition, IEnumerable<Passage> list) => SetPartition(partition, ("passages", list.ToList() is { Count: > 0 } l ? Value(l) : null));
    /// <summary>領域の設定を変える（id が null なら既定の設定）</summary>
    public static JsonObject SetRegion(string? id, params (string, JsonNode?)[] set)
    {
        var o = Op("region.set", ("set", Of(set)));
        if (id != null) o["region"] = id;
        return o;
    }

    // ---- オブジェクト

    void PressObjects(Point screen, RoomPoint at)
    {
        if (handles.Press(edit.Project, FindObject(SelectedObject), screen, at) is { } grab)
        {
            drag = Drag(grab);
            SelectionChanged?.Invoke();
            InvalidateVisual();
            return;
        }
        var hit = Enumerable.Reverse(ObjectsInOrder()).FirstOrDefault(x => handles.Rect(x).Contains(screen));
        SelectObject(hit?.Placed.Id);
        if (hit == null) return;
        drag = Drag(ObjectHandles.Move(hit.Placed, at));
        Message?.Invoke(UiText.T("object.selected", new { name = ObjectLabel(hit.Placed) }));
    }

    static DragAction Drag(ObjectGrab grab) => new() { Label = UiText.T(grab.LabelKey), Move = grab.Move, Shown = grab.Shown };

    /// <summary>画面に出す名前: 表示名か、アセットの名前（アセットが無ければ参照のまま）</summary>
    public string ObjectLabel(PlacedObject o) => Named.ObjectLabel(edit.Project, o);

    // ---------------------------------------------------------------- 右クリック

    protected override void OnRightClick(Point screen, WorldPoint world)
    {
        if (PickingDepth) { EndPickDepth(); return; }
        var at = new RoomPoint(world.X, world.Y);
        if (Mode == EditorMode.Shape && HitEdge(screen) is { } edge)
        {
            SelectEdge(edge);
            int i = IndexOf(edge);
            double along = Polyline.Along([Vertices[i].At, Vertices[(i + 1) % Vertices.Count].At], at);
            OpenMenu(("door.add", CanAddDoor(edge), () => AddDoor(edge, along)), ("opening.add", CanAddOpening(edge), () => AddOpening(edge, along)),
                ("window.add", CanAddWindow(edge), () => AddWindow(edge, Polyline.Along(EdgePoints(i), at))),
                ("op.label.addPillar", NewPillarType != null, () => AddPillarOnEdge(edge, at)),
                ("ceiling.add", CanAddCeiling([i]), () => AddCeiling([i])));
        }
        else if (Mode == EditorMode.Shape) OpenMenu(("op.label.addPillar", NewPillarType != null, () => AddPillar(at)));
        else if (Mode == EditorMode.Region && HitPartitionLine(screen) is { } line)
        {
            SelectPartition(line);
            OpenMenu(("BuildingEditPanel.ShowPartition.27", true, () => AddPassage(line, Polyline.Along(Parts[line].Points, at))),
                ("window.add", CanAddWindow(line), () => AddWindow(line, Polyline.Along(WindowLines.Of(Parts[line], 0.01), at))));
        }
        else if (Mode == EditorMode.Objects) RemoveShapePoint(screen);
    }

    /// <summary>最後に開いたメニュー（画面のテスト用）</summary>
    internal ContextMenu? LastMenu { get; private set; }

    void OpenMenu(params (string TextKey, bool Enabled, Action Run)[] items)
    {
        LastMenu = new ContextMenu();
        foreach (var (textKey, enabled, run) in items)
        {
            var item = new MenuItem { Header = UiText.T(textKey), IsEnabled = enabled };
            item.Click += (_, _) => run();
            LastMenu.Items.Add(item);
        }
        LastMenu.Open(this);
    }

    /// <summary>カスタムの形の頂点を削除する（3 つより少なくはしない）</summary>
    void RemoveShapePoint(Point screen)
    {
        if (handles.RemovePoint(FindObject(SelectedObject), screen) is not { } removed) return;
        if (removed.Few) { Message?.Invoke(UiText.T("object.shape.minPoints")); return; }
        edit.Apply(UiText.T("object.shape.delete.label"), removed.Op!);
        handles.SelectedPoint = null;
        SelectionChanged?.Invoke();
    }

    // ---------------------------------------------------------------- 追加・削除

    /// <summary>
    /// 新しいドアの種類: 建物・マップのアセットテーマの、辺の向きに合うドア。テーマに無ければ、このマップでいちばん使っているドアの種類。無ければ最初のドアのアセット
    /// </summary>
    string? NewDoorType(bool horizontal)
    {
        if (AssetThemes.DoorOf(edit.Project, B, horizontal) is { } themed) return themed;
        return edit.Project.Buildings.Values.Select(x => x.Building).Append(B)
            .SelectMany(b => (b.Doors ?? new()).Select(d => d.Type).Concat((b.Interior?.Partitions ?? new()).SelectMany(p => p.Doors ?? new()).Select(d => d.Type)))
            .Where(t => t != "").GroupBy(t => t).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault()
            ?? AssetCatalog.List(edit.Project).FirstOrDefault(e => e.Kind == AssetKind.Door)?.Ref;
    }

    string? EdgeDoorType(int i) => !StraightWall(i) ? null : NewDoorType(Polyline.Horizontal([Vertices[i].At, Vertices[(i + 1) % Vertices.Count].At], 0));

    /// <summary>まっすぐで、壁のある辺か</summary>
    bool StraightWall(int i) => i >= 0 && Vertices[i].Edge?.Curve == null && (Vertices[i].Edge?.WallKind ?? B.Walls?.Kind ?? edit.Project.Map.Style?.Wall?.Kind) != WallKinds.Open;

    /// <summary>通行口（ドアの無い出入り口）を追加できる辺か。ドアのアセットは要らない</summary>
    public bool CanAddOpening(string edge) => StraightWall(IndexOf(edge));

    /// <summary>ドアを追加できる辺か（まっすぐで壁があり、使えるドアのアセットがある）</summary>
    public bool CanAddDoor(string edge) => EdgeDoorType(IndexOf(edge)) != null;

    /// <summary>辺の始点から at の所（null なら真ん中）に、ドアを追加して選ぶ。辺からはみ出さない所に寄せる</summary>
    public void AddDoor(string edge, double? at = null)
    {
        if (EdgeDoorType(IndexOf(edge)) is { } type) Add(new Door { Edge = edge, Type = type }, at, "door.add", ("type", type));
    }

    /// <summary>辺の始点から at の所（null なら真ん中）に、通行口を追加して選ぶ</summary>
    public void AddOpening(string edge, double? at = null)
    {
        if (CanAddOpening(edge)) Add(new Door { Edge = edge, Doorless = true }, at, "opening.add", ("set", Of(("doorless", true))));
    }

    void Add(Door door, double? at, string label, (string, JsonNode?) what)
    {
        int i = IndexOf(door.Edge);
        double middle = Polyline.Distance(Vertices[i].At, Vertices[(i + 1) % Vertices.Count].At) / 2;
        double pos = ShapeFeatures.ClampDoorAt(edit.Project, B, door, at ?? middle, PointSnap.Grid);
        if (edit.Apply(UiText.T(label), Op("door.add", ("edge", edit.V(door.Edge)), ("at", pos), what)) != null) SelectFeature(FeatureKind.Door, B.Doors!.Count - 1);
    }

    /// <summary>境界の真ん中に置くドアの種類（置けなければ null）</summary>
    public string? PartitionDoorType(int partition) => NewDoorType(Polyline.Horizontal(Parts[partition].Points, Polyline.Length(Parts[partition].Points) / 2));

    /// <summary>境界の始点から at の所（null なら真ん中）に、通行口を追加して選ぶ。境界からはみ出さない所に寄せる</summary>
    public void AddPassage(int partition, double? at = null)
    {
        var p = Parts[partition];
        double length = Polyline.Length(p.Points), width = Math.Round(Math.Min(NewPassageWidth, length), 2);
        var passage = new Passage { At = Polyline.ClampPassage(p.Points, width, at ?? length / 2, PointSnap.Grid), Width = width };
        if (edit.Apply(UiText.T("BuildingEditPanel.ShowPartition.27"), SetPassages(partition, (p.Passages ?? new()).Append(passage))) != null)
            SelectPassageOf(partition, Parts[partition].Passages!.Count - 1);
    }

    const double NewPassageWidth = 0.8;

    /// <summary>画面の中央に、横向きの境界を追加して選ぶ</summary>
    public void AddPartition()
    {
        var c = PointSnap.OnGrid(Center.X, Center.Y, false);
        double half = Math.Max(0.5, PointSnap.OnGrid(100 / Scale, 0, false).X);
        var points = new List<RoomPoint> { PointSnap.OnGrid(c.X - half, c.Y, true), PointSnap.OnGrid(c.X + half, c.Y, true) };
        if (edit.Apply(UiText.T("BuildingCanvas.AddPartitionAtView.1"), Op("partition.add", ("points", Value(points)))) == null) return;
        SelectPartition(Parts.Count - 1);
        Message?.Invoke(UiText.T("BuildingCanvas.AddPartitionAtView.2"));
    }

    /// <summary>画面の中央に、アセット asset のオブジェクトを追加して選ぶ</summary>
    public void AddObject(string asset) => AddInCenter("object.add.label", "object.add", ("object", asset));

    /// <summary>画面の中央に、3D モデルのファイルを置いて選ぶ</summary>
    public void AddModel(string file) => AddInCenter("model.place.label", "model.place", ("file", file));

    /// <summary>画面の中央に、ベントを追加して選ぶ（タイプは、マップで決めた物）</summary>
    public void AddVent() => AddInCenter("vent.add.label", "vent.add");

    void AddInCenter(string label, string op, params (string, JsonNode?)[] what)
    {
        if (edit.Apply(UiText.T(label), Op(op, [.. what, ("at", Value(PointSnap.OnGrid(Center.X, Center.Y, false)))])) is not { } added) return;
        SelectObject(added[0]);
        Message?.Invoke(UiText.T("object.added", new { name = ObjectLabel(FindObject(added[0])!) }));
    }

    /// <summary>選んだオブジェクトを、右に複製して選ぶ</summary>
    public void DuplicateSelected()
    {
        if (Mode != EditorMode.Objects || FindObject(SelectedObject) is not { } o) return;
        double step = ObjectInfo.Of(edit.Project, o) is { } info ? Math.Ceiling(handles.Rect(info).Width / Scale * 4) / 4 : 1;
        if (edit.Apply(UiText.T("op.label.duplicateObject"), Op("object.duplicate", ("object", o.Id), ("at", Value(new RoomPoint(Math.Round(o.At.X + step, 4), o.At.Y))))) is not { } added) return;
        SelectObject(added[0]);
    }

    /// <summary>選んだ物を削除する（概形は頂点、領域は境界の点か境界、オブジェクトは選んだオブジェクト）</summary>
    public void DeleteSelected()
    {
        void Remove(string label, string done, JsonObject op)
        {
            if (edit.Apply(UiText.T(label), op) == null) return;
            Message?.Invoke(UiText.T(done));
            SelectionChanged?.Invoke();
            InvalidateVisual();
        }
        if (SelectedCurvePoint != null && SelectedGlass != null)
        {
            // 点を選んでいる間は、窓を消さない
            if (RemoveCurvePoint() is not { } op) return;
            SelectedCurvePoint = null;
            Remove("ceiling.point.remove", "curve.point.deleted", op);
        }
        else if (Mode == EditorMode.Shape && SelectedVertex != null)
            Remove("BuildingCanvas.DeleteSelected.1", "BuildingCanvas.DeleteSelected.2", Op("vertex.remove", ("vertex", edit.V(SelectedVertex))));
        else if (Mode == EditorMode.Shape && SelectedFeature is (FeatureKind.Window, var window)) Remove("window.remove", "window.deleted", RemoveWindow(null, window, SelectedPosition));
        else if (Mode == EditorMode.Shape && SelectedCeiling is { } ceiling)
        {
            if (SelectedCeilingPoint is not { } point) Remove("ceiling.remove", "ceiling.deleted", Op("ceiling.remove", ("index", ceiling)));
            else if (CanRemoveCeilingPoint) Remove("ceiling.point.remove", "ceiling.point.deleted", SetLine(ceiling, Without(CeilingItems[ceiling], point)));
        }
        else if (Mode == EditorMode.Shape && SelectedFeature is (FeatureKind.Pillar, var pillar)) Remove("BuildingEditPanel.ShowPillar.17", "pillar.deleted", RemovePillar(pillar, SelectedPosition));
        else if (Mode == EditorMode.Objects && SelectedObject != null) Remove("object.delete.label", "object.deleted", Op("object.remove", ("object", SelectedObject)));
        else if (Mode == EditorMode.Region && SelectedPartition is { } pi)
        {
            if (SelectedPartitionWindow is { } wk) Remove("window.remove", "window.deleted", RemoveWindow(pi, wk, SelectedPosition));
            else if (SelectedPartitionPoint is { } k)
            {
                var rest = Parts[pi].Points.Where((_, i) => i != k).ToList();
                if (rest.Count >= 2) SelectedPartitionPoint = null;
                Remove("BuildingCanvas.DeleteSelected.3", "BuildingCanvas.DeleteSelected.4", SetPoints(pi, rest));
            }
            else
            {
                SelectedPartition = null;
                Remove("BuildingCanvas.DeleteSelected.5", "BuildingCanvas.DeleteSelected.6", Op("partition.remove", ("partition", pi)));
            }
        }
    }
}
