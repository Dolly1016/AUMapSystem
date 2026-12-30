using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using AUMapSystem.Operations;
using Avalonia;
using Avalonia.Controls;
using static AUMapSystem.Editor.Ops;

namespace AUMapSystem.Editor;

/// <summary>
/// 建物エディタの右のパネル: キャンバスで選んだ物の設定を出して、変えられるようにする。
///   表示          建物の名前
///   概形          選んだ頂点の位置、選んだ辺（1 本か、続いた何本か）の設定、選んだ壁の装飾・ドア。何も選んでいなければ、建物全体のアセット
///   領域          選んだ領域の設定、選んだ境界の壁・通行口・ドア・点。何も選んでいなければ、既定の設定
///   ペイント      前面マスクを塗るなら、その位置
///   オブジェクト  選んだオブジェクト
/// 変えるたびに、1 回で元に戻せる編集にする（BuildingEdit.Apply）
/// </summary>
public sealed partial class BuildingPanel : ScrollViewer
{
    /// <summary>ScrollViewer の見た目（テンプレート）を使う。継承した型は、そのままでは ScrollViewer のテンプレートが当たらず、スクロールしない</summary>
    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    readonly PropertySheet sheet = new(110) { Margin = new Thickness(10, 8) };
    readonly BuildingEdit edit;
    readonly BuildingCanvas canvas;
    /// <summary>スライドバーを動かしている間（パネルを作り直すと、バーを放してしまうので、作り直さない）</summary>
    bool sliding;

    /// <summary>前面マスクを塗る物を選んだ（操作でその物を指す引数の、名前と値）</summary>
    public event Action<string, JsonNode>? PaintFrontRequested;

    public BuildingPanel(BuildingEdit edit, BuildingCanvas canvas)
    {
        (this.edit, this.canvas) = (edit, canvas);
        Content = sheet;
        Width = 320;
        Background = AppTheme.Panel;
        canvas.SelectionChanged += Refresh;
        edit.Changed += Refresh;
        Refresh();
    }

    Building B => edit.Building;
    List<Vertex> Vertices => edit.Outline.Vertices;
    MapProject Project => edit.Project;
    WallStyle? Style => Project.Map.Style?.Wall;
    static string T(string key) => UiText.T(key);
    static string N(double v) => PropertySheet.N(v);
    static string P(RoomPoint p) => PropertySheet.P(p.X, p.Y);

    void Apply(string labelKey, params JsonObject[] ops) => edit.Apply(T(labelKey), ops);

    /// <summary>スライドバー: 動かしている間は途中の姿を見せて、放したら 1 つの編集にする</summary>
    void Slider(string key, double value, double min, double max, string labelKey, Func<double, JsonObject> op) =>
        sheet.SliderField(key, value, min, max, PointSnap.Grid,
            v => { sliding = true; edit.Preview(op(v)); canvas.InvalidateVisual(); },
            v => { sliding = false; if (v == value) edit.CancelPreview(); else Apply(labelKey, op(v)); });

    public void Refresh()
    {
        if (sliding) return;
        sheet.Clear();
        switch (canvas.Mode)
        {
            case EditorMode.Shape: ShowShape(); break;
            case EditorMode.Region: ShowRegion(); break;
            case EditorMode.Objects: ShowObject(); break;
            case EditorMode.Paint when canvas.FrontOwner is { } painted:
                sheet.Title(UiText.T("frontMask.layer", new { name = painted.Label(Project) }));
                FrontDepth(painted);
                break;
            default:
                sheet.EditableTitle(B.Name, B.Id, T("BuildingEditPanel.ShowBuilding.1"), null, n => Apply("BuildingEditPanel.ShowBuilding.2", SetBuilding(("name", n))));
                break;
        }
        sheet.Refocus();
    }

    static JsonObject SetBuilding(params (string, JsonNode?)[] set) => Op("building.set", ("set", Of(set)));

    // ---------------------------------------------------------------- 概形

    void ShowShape()
    {
        if (canvas.SelectedFeature is { } f) ShowFeature(f.Kind, f.Index);
        else if (Vertices.Find(v => canvas.SelectedVertex is { } id && Names.Same(v.Id, id)) is { } vertex) ShowVertex(vertex);
        else if (canvas.SelectedEdges.Count > 0) ShowEdges(canvas.SelectedEdges.Select(id => Vertices.FindIndex(v => Names.Same(v.Id, id))).ToList());
        else
        {
            sheet.Title(T("BuildingEditPanel.ShowShape.14"), UiText.T("BuildingEditPanel.ShowShape.15", new { vsCount = Vertices.Count }));
            sheet.Section(T("BuildingEditPanel.ShowShape.16"));
            sheet.AssetField(T("theme.building"), B.Theme, MapDefault(Project.Map.Style?.Themes?.Building), AssetPurpose.BuildingTheme, Project, r => Apply("theme.building", SetBuilding(("theme", r))));
            FloorField(null, B.Interior?.Regions?.Default?.Floor, null, "BuildingEditPanel.ShowShape.17");
            BuildingWallFields();
        }
    }

    void ShowVertex(Vertex v)
    {
        sheet.EditableTitle(v.Name, Named.VertexLabel(edit.Outline, v) + T("BuildingEditPanel.ShowShape.1"), null, null,
            n => Apply("BuildingEditPanel.ShowShape.4", Op("vertex.set", ("vertex", edit.V(v.Id)), ("set", Of(("name", n))))));
        sheet.Section(T("BuildingEditPanel.ShowShape.7"));
        PointFields("x", "y", v.At, "BuildingEditPanel.ShowShape.8", at => canvas.MoveVertex(v.Id, at));
        var refs = VertexReferences.All(B).Where(r => Names.Same(r.Id, v.Id)).Select(r => r.Pointer).ToList();
        sheet.Section(T("BuildingEditPanel.ShowShape.9"));
        if (refs.Count == 0) sheet.Hint(T("BuildingEditPanel.ShowShape.10"));
        foreach (var r in refs) sheet.Note(r);
        bool few = Vertices.Count <= 3;
        sheet.Button(T("BuildingEditPanel.ShowShape.11"), canvas.DeleteSelected, refs.Count == 0 && !few,
            refs.Count > 0 ? T("BuildingEditPanel.ShowShape.12") : few ? T("BuildingEditPanel.ShowShape.13") : null);
    }

    /// <summary>位置の 2 つの欄</summary>
    void PointFields(string x, string y, RoomPoint at, string labelKey, Func<RoomPoint, JsonObject> op)
    {
        sheet.NumberField(x, at.X, null, v => { if (v is { } n) Apply(labelKey, op(new RoomPoint(n, at.Y))); });
        sheet.NumberField(y, at.Y, null, v => { if (v is { } n) Apply(labelKey, op(new RoomPoint(at.X, n))); });
    }

    void ShowEdges(List<int> idx)
    {
        int n = Vertices.Count;
        var props = idx.Select(i => Vertices[i].Edge).ToList();
        var all = List(idx.Select(i => $"#{i}"));
        JsonObject Set(string key, JsonNode? value) => Op("edge.set", ("edges", all.DeepClone()), ("set", Of((key, value))));
        string Label(int i) => Named.VertexLabel(edit.Outline, Vertices[i % n]);
        string from = Label(idx[0]), to = Label(idx[^1] + 1);
        bool one = idx.Count == 1;
        sheet.Title(one ? UiText.T("BuildingEditPanel.ShowEdges.1", new { idx = $"{from} → {to}" }) : UiText.T("BuildingEditPanel.ShowEdges.2", new { idxCount = idx.Count }),
            one ? T("BuildingEditPanel.ShowEdges.3") : UiText.T("BuildingEditPanel.ShowEdges.4", new { fromL = from, toL = to }));

        // ---- 選んだ辺に追加する
        JsonObject Span() => Of(("from", $"#{idx[0]}"), ("to", $"#{(idx[^1] + 1) % n}"));
        void Add(string labelKey, FeatureKind kind, JsonObject op, Func<int> count) { if (edit.Apply(T(labelKey), op) != null) canvas.SelectFeature(kind, count() - 1); }
        sheet.Section(T("BuildingEditPanel.ShowEdges.5"));
        sheet.Buttons(
            (T("BuildingEditPanel.ShowEdges.6"), () => Add("BuildingEditPanel.ShowEdges.7", FeatureKind.Pillar, NewPillar(Span()), () => B.Interior!.Pillars!.Count), canvas.NewPillarType != null, UiText.T("BuildingEditPanel.ShowEdges.8", new { fromL = from, toL = to })),
            (T("BuildingEditPanel.ShowEdges.9"), () => Add("BuildingEditPanel.ShowEdges.9", FeatureKind.Shading, NewShading(Span()), () => B.Walls!.Shading!.Count), true, UiText.T("BuildingEditPanel.ShowEdges.10", new { fromL = from, toL = to })),
            (T("BuildingEditPanel.ShowEdges.11"), () => Add("BuildingEditPanel.ShowEdges.12", FeatureKind.WallOverride, NewOverride(idx[0]), () => edit.Outline.WallOverrides!.Count), one && (props[0]?.WallKind ?? B.Walls?.Kind ?? Style?.Kind) != WallKinds.Open, T(one ? "BuildingEditPanel.ShowEdges.13" : "BuildingEditPanel.ShowEdges.14")),
            (T("door.add"), () => canvas.AddDoor(Vertices[idx[0]].Id), one && canvas.CanAddDoor(Vertices[idx[0]].Id), null),
            (T("opening.add"), () => canvas.AddOpening(Vertices[idx[0]].Id), one && canvas.CanAddOpening(Vertices[idx[0]].Id), null),
            (T("window.add"), () => canvas.AddWindow(Vertices[idx[0]].Id), one && canvas.CanAddWindow(Vertices[idx[0]].Id), null),
            (T("window.full.add"), () => canvas.FillWindow(idx.Select(i => Vertices[i].Id)), idx.Any(i => canvas.CanFillWindow(Vertices[i].Id)), null),
            (T("ceiling.add"), () => canvas.AddCeiling(idx), canvas.CanAddCeiling(idx), null));

        // ---- 形
        sheet.Section(T("BuildingEditPanel.ShowEdges.15"));
        sheet.Row(T(one ? "BuildingEditPanel.ShowEdges.16" : "BuildingEditPanel.ShowEdges.17"), N(idx.Sum(i => Polyline.Distance(Vertices[i].At, Vertices[(i + 1) % n].At))));
        string[] kinds = ["line", "bezier", "arc", "circle"];
        var used = props.Select(e => e?.Curve is not { } c ? "line" : c.Bezier != null ? "bezier" : c.Arc != null ? "arc" : "circle").Distinct().ToList();
        void Curve(string kind) => Apply(kind == "line" ? "BuildingEditPanel.ShowEdges.23" : "BuildingEditPanel.ShowEdges.24",
            idx.Select(i => canvas.SetCurve(Vertices[i].Id, ShapeFeatures.NewCurve(edit.Outline, i, kind))).ToArray());
        sheet.Choice(T("BuildingEditPanel.ShowEdges.18"), [T("BuildingEditPanel.ShowEdges.19"), T("BuildingEditPanel.ShowEdges.20"), T("BuildingEditPanel.ShowEdges.21"), T("BuildingEditPanel.ShowEdges.22")],
            used.Count == 1 ? Array.IndexOf(kinds, used[0]) : -1, k => Curve(kinds[k]));
        sheet.Buttons(
            (T("BuildingEditPanel.ShowEdges.25"), () => Curve("arc"), true, null),
            (T("BuildingEditPanel.ShowEdges.27"), () => Curve("bezier"), true, null),
            (T("BuildingEditPanel.ShowEdges.29"), () => Curve("line"), props.Any(e => e?.Curve != null), null));
        if (one && props[0]?.Curve is { } curve) CurveFields(idx[0], curve);

        // ---- 壁
        sheet.Section(T("BuildingEditPanel.ShowEdges.30"));
        var usual = B.Walls?.Kind ?? Style?.Kind ?? WallKinds.Shell;
        string?[] walls = [null, WallKinds.Shell, WallKinds.Embedded, WallKinds.Line, WallKinds.Open];
        var wall = props.Select(e => e?.WallKind).Distinct().ToList();
        sheet.Choice(T("BuildingEditPanel.ShowEdges.35"), [ChoiceItem.Default(UiText.T("BuildingEditPanel.ShowEdges.36", new { defKind = WallKindName(usual) })), .. walls.Skip(1).Select(k => new ChoiceItem(WallKindName(k)))],
            wall.Count == 1 ? Array.IndexOf(walls, wall[0]) : -1, k =>
            {
                var op = Set("wallKind", walls[k]);
                if ((walls[k] ?? usual) != WallKinds.Open) foreach (var key in new[] { "railing", "floorRim" }) op["set"]![key] = null;   // 壁のある辺には付かない物
                Apply("BuildingEditPanel.ShowEdges.39", op);
            });
        var open = props.Select(e => (e?.WallKind ?? usual) == WallKinds.Open).ToList();
        if (open.All(x => x)) OpenEdgeFields(props, Set);
        else
        {
            WallFaceField(idx, Set);
            WallSizeFields(props, Set);
        }

        // ---- この辺の壁の装飾（押すと、それを選ぶ）
        var on = ShapeFeatures.List(B, Project).Where(f => !f.IsEdgeProperty && f.Edges.Any(e => idx.Any(i => Names.Same(e, Vertices[i].Id)))).ToList();
        if (on.Count == 0) return;
        sheet.Section(UiText.T("BuildingEditPanel.ShowEdges.40", new { onCount = on.Count }));
        foreach (var f in on) sheet.Button($"{ShapeFeatures.KindName(f.Kind)}: {f.Label}", () => canvas.SelectFeature(f.Kind, f.Index));
    }

    /// <summary>内壁・外壁のどちらとして描くか。左右を向く辺だけなら、壁面が見えないので出さない</summary>
    void WallFaceField(List<int> idx, Func<string, JsonNode?, JsonObject> set)
    {
        var usual = idx.Select(i => canvas.UsualWallFace(i)).Where(f => f != "").Distinct().ToList();
        if (usual.Count == 0) return;
        string?[] faces = [null, WallFaces.Inner, WallFaces.Outer];
        var written = idx.Select(i => Vertices[i].Edge?.WallFace).Distinct().ToList();
        sheet.Choice(T("edge.wallFace"), [ChoiceItem.Default(UiText.T("property.default", new { value = usual is [{ } one] ? ShapeFeatures.WallFaceName(one) : T("edge.wallFace.mixed") })), .. faces.Skip(1).Select(f => new ChoiceItem(ShapeFeatures.WallFaceName(f!)))],
            written.Count == 1 ? Array.IndexOf(faces, written[0]) : -1, k => Apply("edge.wallFace.label", set("wallFace", faces[k])));
    }

    /// <summary>壁の高さ・厚さ</summary>
    void WallSizeFields(List<EdgeProps?> props, Func<string, JsonNode?, JsonObject> set)
    {
        var heights = props.Select(e => e?.WallHeight).Distinct().ToList();
        sheet.NumberField(T("BuildingEditPanel.ShowEdges.31"), heights.Count == 1 ? heights[0] : null,
            heights.Count == 1 ? UiText.T("BuildingEditPanel.ShowEdges.32", new { defH = N(B.Walls?.Height ?? Style?.Height ?? 0.7) }) : null, h => Apply("BuildingEditPanel.ShowEdges.34", set("wallHeight", h)));
        var thickness = props.Select(e => e?.WallThickness).Distinct().ToList();
        sheet.NumberField(T("edge.wallThickness"), thickness.Count == 1 ? thickness[0] : null,
            thickness.Count == 1 ? UiText.T("edge.wallThickness.default", new { value = N(B.Walls?.Thickness ?? Style?.Thickness ?? 0.3) }) : null, t => Apply("edge.wallThickness", set("wallThickness", t)));
    }

    /// <summary>壁なしの辺の、柵と床の縁</summary>
    void OpenEdgeFields(List<EdgeProps?> props, Func<string, JsonNode?, JsonObject> set)
    {
        double? Same(Func<EdgeProps?, double?> read) => props.Select(read).Distinct().ToList() is [var v] ? v : null;
        RailingFields(props.Select(e => e?.Railing).ToList(), v => set("railing", v), ("edge", edit.V(canvas.SelectedEdges[0])));

        var rims = props.Select(e => e?.FloorRim).ToList();
        var types = rims.Select(r => r?.Type).Distinct().ToList();
        JsonObject Rim(params (string, JsonNode?)[] values) => set("floorRim", Of(values));
        sheet.Section(T("edge.floorRim"));
        sheet.AssetField(T("edge.floorRim"), types.Count == 1 ? types[0] : null, null, AssetPurpose.FloorRimType, Project, r => Apply("edge.floorRim", Rim(("type", r), ("values", null))));
        var usual = types is [{ } type] ? FloorRimStyle.Of(Project, new FloorRim { Type = type }) : null;
        string Usual(double? v) => v is { } n ? UiText.T("asset.default", new { value = N(n) }) : "0";
        sheet.NumberField(T("edge.floorRim.width"), Same(e => e?.FloorRim?.Width), Usual(usual?.Width), v => Apply("edge.floorRim.width", Rim(("width", v))));
        sheet.NumberField(T("edge.floorRim.height"), Same(e => e?.FloorRim?.Height), Usual(usual?.Height), v => Apply("edge.floorRim.height", Rim(("height", v))));
        if (rims.Any(r => r == null)) return;
        var color = rims.Select(r => r!.Color).Distinct().ToList() is [var c0] ? c0 : null;
        sheet.ColorField(T("edge.floorRim.color"), color, usual?.Color ?? B.Walls?.Color ?? AssetThemes.CapColor(Project), c => Apply("edge.floorRim.color", Rim(("color", c))),
            reset: color == null ? null : () => Apply("edge.floorRim.color", Rim(("color", null))));
        if (types is [{ } one]) Properties(FloorRimStyle.Section, one, rims.Select(r => r!.Values), "edge.floorRim", v => Rim(("values", v)));
    }

    /// <summary>柵・床の縁・柱・窓のアセットの、プロパティ（書かなければ、アセットの値）</summary>
    void Properties(string section, string type, IEnumerable<Dictionary<string, JsonNode?>?> values, string label, Func<JsonObject, JsonObject> set, double aspect = 1) =>
        ScriptFields.Used(sheet, Project, section, type, values, v => Apply(label, set(v)), aspect);

    /// <summary>柵（辺の柵と、領域の境界の柵）。選んだ物で値が同じなら、その値。違えば何も出さない</summary>
    /// <param name="target">操作で、（最初の）柵を指す引数</param>
    void RailingFields(List<Railing?> railings, Func<JsonNode?, JsonObject> set, (string Key, JsonNode Value) target)
    {
        double? Same(Func<Railing, double?> read) => railings.Select(r => read(r!)).Distinct().ToList() is [var v] ? v : null;
        var types = railings.Select(r => r?.Type).Distinct().ToList();
        sheet.Section(T("edge.railing"));
        sheet.AssetField(T("edge.railing"), types.Count == 1 ? types[0] : null, null, AssetPurpose.RailingType, Project, r => Apply("edge.railing", set(r == null ? null : Of(("type", r), ("values", null)))));
        if (types is not [{ } type]) return;
        var def = Project.AssetType("railings", type)?.Def;
        string Usual(string key, double fallback) => UiText.T("asset.default", new { value = N(def?[key] is JsonValue v && v.TryGetValue<double>(out var d) ? d : fallback) });
        sheet.NumberField(T("edge.railing.height"), Same(r => r.Height), Usual("height", 0.25), v => Apply("edge.railing.height", set(Of(("height", v)))));
        sheet.NumberField(T("edge.railing.spacing"), Same(r => r.Spacing), Usual("spacing", 0.5), v => Apply("edge.railing.spacing", set(Of(("spacing", v)))));
        // 前面マスクは、ひと続きの柵で 1 つ
        if (railings.Select(r => r!.FrontMask).Distinct().ToList() is [var mask]) FrontMaskFields(mask, target);
        Properties("railings", type, railings.Select(r => r!.Values), "edge.railing", v => set(Of(("values", v))));
    }

    void FrontMaskFields(FrontMask? mask, (string Key, JsonNode Value) target)
    {
        void Paint() => PaintFrontRequested?.Invoke(target.Key, target.Value);
        sheet.Choice(T("frontMask"), [T("object.shape.none"), T("object.shape.custom")], mask?.Custom != null ? 1 : 0, i =>
        {
            if (i == 1) Paint();
            else Apply("frontMask.set.label", Op("frontMask.set", (target.Key, target.Value.DeepClone()), ("use", mask?.Image != null ? ObjectShapeUses.None : ObjectShapeUses.Asset)));
        });
        sheet.Button(T("frontMask.paint"), Paint);
        if (mask?.Custom != null && canvas.FrontOwner is { } owner) FrontDepth(owner);
    }

    void FrontDepth(FrontMaskOwner owner) => FrontDepthFields.Add(sheet, owner.Selector, owner.Mask, owner.DepthY, (label, op) => Apply(label, op), canvas.PickDepth);

    static string WallKindName(string? kind) => ShapeFeatures.WallKindName(kind);

    /// <summary>壁沿いの柱 2 本（間隔は、ほかの壁沿いの柱と同じ）</summary>
    JsonObject NewPillar(JsonObject along) =>
        Op("pillar.add", ("set", Of(("type", canvas.NewPillarType), ("along", along), ("count", 2), ("span", B.Interior?.Pillars?.FirstOrDefault(p => p.Along != null && p.Type != null)?.Span ?? 0.8))));

    /// <summary>壁の影（値は、ほかの壁の影の最初の物と同じ）</summary>
    JsonObject NewShading(JsonObject along) =>
        Op("wallShading.add", ("set", Of(("along", along), ("set", Value(B.Walls?.Shading?.FirstOrDefault()?.Set ?? new Dictionary<string, string>())), ("blend", 1))));

    /// <summary>辺の全体を、今の見た目でない方にする外壁設定</summary>
    JsonObject NewOverride(int i)
    {
        var now = Vertices[i].Edge?.WallKind ?? B.Walls?.Kind ?? Style?.Kind ?? WallKinds.Shell;
        return Op("wallOverride.add", ("set", Of(("edge", $"#{i}"), ("range", new JsonArray(0, 1)), ("kind", now == WallKinds.Embedded ? WallKinds.Shell : WallKinds.Embedded))));
    }

    /// <summary>1 本の曲線の辺の中身（制御点・通過点・円の割合）</summary>
    void CurveFields(int i, Curve c)
    {
        var id = Vertices[i].Id;
        sheet.Section(UiText.T("BuildingEditPanel.CurveFields.1", new { c = ShapeFeatures.CurveName(c) }));
        if (c.Bezier is { } points)
        {
            JsonObject Set(IEnumerable<RoomPoint> ps) => canvas.SetCurve(id, c with { Bezier = ps.ToList() });
            for (int k = 0; k < points.Count; k++)
            {
                int at = k;
                PointFields(UiText.T("BuildingEditPanel.CurveFields.2", new { k }), UiText.T("BuildingEditPanel.CurveFields.4", new { k }), points[k], "BuildingEditPanel.CurveFields.3", p => Set(points.Select((x, j) => j == at ? p : x)));
            }
            if (points.Count == 1) SmoothButtons(i, p => Set([p]));
            sheet.Buttons(
                (T("BuildingEditPanel.CurveFields.5"), () => Apply("BuildingEditPanel.CurveFields.6", Set(points.Append(points[^1]))), true, T("BuildingEditPanel.CurveFields.7")),
                (T("BuildingEditPanel.CurveFields.8"), () => Apply("BuildingEditPanel.CurveFields.9", Set(points.SkipLast(1))), points.Count > 1, T("BuildingEditPanel.CurveFields.10")));
        }
        else if (c.Arc is { } through)
        {
            JsonObject Set(RoomPoint p) => canvas.SetCurve(id, c with { Arc = p });
            PointFields(T("BuildingEditPanel.CurveFields.11"), T("BuildingEditPanel.CurveFields.13"), through, "BuildingEditPanel.CurveFields.12", Set);
            var (o, inner) = PointSnap.Semicircle(Vertices[i].At, Vertices[(i + 1) % Vertices.Count].At, Curves.IsCcw(Vertices.Select(v => v.At).ToList()));
            sheet.Buttons(
                (T("BuildingEditPanel.CurveFields.14"), () => Apply("BuildingEditPanel.CurveFields.15", Set(o)), true, UiText.T("BuildingEditPanel.CurveFields.16", new { o = P(o) })),
                (T("BuildingEditPanel.CurveFields.17"), () => Apply("BuildingEditPanel.CurveFields.15", Set(inner)), true, UiText.T("BuildingEditPanel.CurveFields.18", new { iN = P(inner) })));
            SmoothButtons(i, Set);
        }
        else if (c.Circle is { } circle)
        {
            JsonObject Set(CircleCurve cc) => canvas.SetCurve(id, c with { Circle = cc });
            sheet.NumberField(T("BuildingEditPanel.CurveFields.20"), circle.Fraction, null, f => { if (f is > 0 and <= 1) Apply("BuildingEditPanel.CurveFields.21", Set(circle with { Fraction = f.Value })); else Refresh(); });
            sheet.Choice(T("BuildingEditPanel.CurveFields.22"), [T("BuildingEditPanel.CurveFields.23"), T("BuildingEditPanel.CurveFields.24")], circle.Bulge == "in" ? 1 : 0,
                k => Apply("BuildingEditPanel.CurveFields.25", Set(circle with { Bulge = k == 1 ? "in" : null })));
            sheet.Check(T("BuildingEditPanel.CurveFields.26"), circle.Divider == true, T("BuildingEditPanel.CurveFields.27"), v => Apply("BuildingEditPanel.CurveFields.28", Set(circle with { Divider = v ? true : null })));
        }
    }

    /// <summary>曲線の点を、前後の辺となめらかにつながる点に置くボタン</summary>
    void SmoothButtons(int edge, Func<RoomPoint, JsonObject> set)
    {
        var points = PointSnap.ForCurvePoint(B, edge, 0).Points.Where(p => p.ShiftOnly).ToList();
        if (points.Count > 0)
            sheet.Buttons(points.Select(p => (T(p.Smooth switch { PointSnap.Smooth.Both => "BuildingEditPanel.SmoothButtons.1", PointSnap.Smooth.Prev => "BuildingEditPanel.SmoothButtons.2", _ => "BuildingEditPanel.SmoothButtons.3" }),
                (Action)(() => Apply("BuildingEditPanel.SmoothButtons.4", set(p.P))), true, (string?)$"{p.Reason}: {P(p.P)}")).ToArray());
    }

    // ---------------------------------------------------------------- 壁の装飾・ドア

    /// <summary>頂点の選択（値は頂点の番号）</summary>
    void VertexChoice(string key, string current, Action<string> commit) =>
        sheet.Choice(key, Vertices.Select(v => Named.VertexLabel(edit.Outline, v)).ToList(), Vertices.FindIndex(v => Names.Same(v.Id, current)), i => commit($"#{i}"));

    void ShowFeature(FeatureKind kind, int k)
    {
        var f = ShapeFeatures.List(B, Project).First(x => x.Kind == kind && x.Index == k);
        if (kind == FeatureKind.Door)
        {
            var d = B.Doors![k];
            sheet.EditableTitle(d.Name, d.Id, UiText.T(d.Doorless == true ? "opening.title" : "BuildingEditPanel.ShowFeature.2", new { label = f.Label }), null, n => Apply("BuildingEditPanel.ShowFeature.3", SetDoor(d.Id, ("name", n))));
        }
        else sheet.Title(ShapeFeatures.KindName(kind), f.Label);
        sheet.Row(T("BuildingEditPanel.ShowFeature.4"), f.Edges.Count > 0 ? string.Join("、", f.Edges.Select(e => Named.VertexLabel(B, e))) : null);
        switch (kind)
        {
            case FeatureKind.WallOverride: ShowOverride(k, edit.Outline.WallOverrides![k]); break;
            case FeatureKind.Pillar: ShowPillar(k, B.Interior!.Pillars![k]); break;
            case FeatureKind.Shading: ShowShading(k, B.Walls!.Shading![k]); break;
            case FeatureKind.Door: ShowDoor(B.Doors![k]); break;
            case FeatureKind.Window: ShowWindow(null, k, B.Windows![k]); break;
            case FeatureKind.Ceiling: ShowCeiling(k, B.Ceilings![k]); break;
        }
    }

    void ShowOverride(int k, WallOverride ov)
    {
        JsonObject Set(string key, JsonNode? value) => Op("wallOverride.set", ("index", k), ("set", Of((key, value))));
        sheet.Section(T("BuildingEditPanel.ShowOverride.1"));
        VertexChoice(T("BuildingEditPanel.ShowOverride.2"), ov.Edge, e => Apply("BuildingEditPanel.ShowOverride.3", Set("edge", e)));
        // 範囲の端は、割合かドアの名前で書く
        var doors = (B.Doors ?? new()).Where(d => Names.Same(d.Edge, ov.Edge)).Select(d => d.DisplayName).ToList();
        string Show(RangePoint r) => r.Door != null ? Named.DoorLabel(B, r.Door) : r.ToString();
        RangePoint Read(string text) => ShapeFeatures.ParseRangePoint(text) is { Door: { } name } && Named.Door(B, name) is { } door ? RangePoint.OfDoor(door.Id) : ShapeFeatures.ParseRangePoint(text);
        string tip = doors.Count > 0 ? UiText.T("BuildingEditPanel.ShowOverride.4", new { doorsOnEdge = string.Join("、", doors) }) : T("BuildingEditPanel.ShowOverride.5");
        for (int e = 0; e < 2; e++)
        {
            int end = e;
            sheet.TextField(T(e == 0 ? "BuildingEditPanel.ShowOverride.6" : "BuildingEditPanel.ShowOverride.8"), ov.Range.Length > e ? Show(ov.Range[e]) : null, tip,
                t => Apply("BuildingEditPanel.ShowOverride.7", Set("range", Value(ov.Range.Select((r, j) => j == end ? Read(t) : r).ToArray()))));
        }
        var (_, t0, t1, error) = WallOverrideRanges.Resolve(edit.Outline, B.Doors, ov);
        sheet.Row(T("BuildingEditPanel.ShowOverride.9"), error == null ? $"{N(t0)}〜{N(t1)}" : UiText.T("BuildingEditPanel.ShowOverride.10", new { err = error }), error != null);
        string[] kinds = [WallKinds.Shell, WallKinds.Embedded, WallKinds.Line];
        sheet.Section(T("BuildingEditPanel.ShowOverride.12"));
        sheet.Choice(T("BuildingEditPanel.ShowOverride.12"), kinds.Select(WallKindName).ToList(), Array.IndexOf(kinds, ov.Kind), i => Apply("BuildingEditPanel.ShowOverride.13", Set("kind", kinds[i])));
        sheet.Button(T("BuildingEditPanel.ShowOverride.14"), () => Apply("BuildingEditPanel.ShowOverride.15", Op("wallOverride.remove", ("index", k))));
    }

    void SpanFields(VertexSpan along, string labelKey, Func<string, JsonNode?, JsonObject> set)
    {
        sheet.Section(T("BuildingEditPanel.ShowPillar.1"));
        VertexChoice(T("BuildingEditPanel.ShowPillar.2"), along.From, v => Apply(labelKey, set("along", Of(("from", v)))));
        VertexChoice(T("BuildingEditPanel.ShowPillar.4"), along.To, v => Apply(labelKey, set("along", Of(("to", v)))));
    }

    void ShowPillar(int k, Pillar p)
    {
        JsonObject Set(string key, JsonNode? value) => Op("pillar.set", ("index", k), ("set", Of((key, value))));
        // ---- 位置
        void Placed(string label, string op) { int count = B.Interior!.Pillars!.Count; if (edit.Apply(T(label), Op(op, ("index", k))) != null) canvas.SelectPillar(op == "pillar.opposite" ? count : k, null); }
        if (p.Along != null)
        {
            SpanFields(p.Along, "BuildingEditPanel.ShowPillar.3", Set);
            sheet.NumberField(T("BuildingEditPanel.ShowPillar.10"), p.Count, "1", c => Apply("BuildingEditPanel.ShowPillar.11", Set("count", c is { } v ? Math.Max(1, (int)Math.Round(v)) : null)));
            sheet.NumberField(T("BuildingEditPanel.ShowPillar.12"), p.Span, "1", v => Apply("BuildingEditPanel.ShowPillar.13", Set("span", v)));
            sheet.Button(T("op.label.placePillar"), () => Placed("op.label.placePillar", "pillar.place"));
        }
        else if (p.Edge != null)
        {
            sheet.Section(T("pillar.positions"));
            var positions = p.Positions ?? [];
            for (int j = 0; j < positions.Count; j++)
            {
                int i = j;
                sheet.NumberField(UiText.T("pillar.position", new { number = i + 1 }), positions[i], null, v =>
                {
                    if (v is { } at) Apply("pillar.move", canvas.SetPositions(k, positions.Select((x, n) => n == i ? at : x)));
                    else if (positions.Count > 1) Apply("BuildingEditPanel.ShowPillar.17", canvas.RemovePillar(k, i));
                    else Refresh();
                });
            }
            sheet.Button(T("op.label.addPillar"), () => canvas.AddPosition(k));
        }
        else if (p.At is { } at) PointFields("x", "y", at, "pillar.move", q => Set("at", Value(q)));

        // ---- 柱
        var type = p.Type == null ? null : Project.AssetType("pillars", p.Type);
        sheet.Section(T("BuildingEditPanel.ShowPillar.6"));
        sheet.AssetField(T("BuildingEditPanel.ShowPillar.7"), p.Type, T("BuildingEditPanel.ShowPillar.8"), AssetPurpose.PillarType, Project,
            r => Apply("BuildingEditPanel.ShowPillar.9", Op("pillar.set", ("index", k), ("set", Of(("type", r), ("values", null))))), allowNone: false);
        if (p.OnWall)
        {
            sheet.Choice(T("pillar.side"), [T("pillar.side.inside"), T("pillar.side.outside")], p.Outside ? 1 : 0, i => Apply("pillar.side", Set("side", i == 1 ? PillarSides.Outside : null)));
            sheet.NumberField(T("BuildingEditPanel.ShowPillar.14"), p.Offset, "0", v => Apply("BuildingEditPanel.ShowPillar.15", Set("offset", v)));
        }
        var usual = p.OnWall ? T("pillar.height.wall") : type?.Def["height"].Number() is { } own ? UiText.T("asset.default", new { value = N(own) }) : UiText.T("property.default", new { value = N(MapLayout.WallOf(Project, B).Height) });
        if (p.Type != null) sheet.NumberField(T("asset.pillar.height"), p.Override?["height"].Number(), usual, v => Apply("pillar.height", Set("override", Of(("height", v)))));
        if (p.Type is { } reference) Properties("pillars", reference, [p.Values], "BuildingEditPanel.ShowPillar.6", v => Set("values", v));
        sheet.Buttons(
            (T("op.label.oppositePillar"), () => Placed("op.label.oppositePillar", "pillar.opposite"), p.OnWall, null),
            (T("BuildingEditPanel.ShowPillar.16"), () => Apply("BuildingEditPanel.ShowPillar.17", Op("pillar.remove", ("index", k))), true, null));
    }

    void ShowCeiling(int k, WallCeiling c)
    {
        const string Label = "op.label.setCeiling";
        SpanFields(c.Along, Label, (key, value) => BuildingCanvas.SetCeiling(k, (key, value)));

        // ---- 天井の線の、選んだ点
        if (canvas.SelectedCeilingPoint is { } i && i < c.Line.Count && CeilingLines.Of(edit.Outline, c.Along) is { } frame)
        {
            sheet.Section(UiText.T("ceiling.point", new { number = i + 1 }));
            JsonObject Point(LinePoint p) => BuildingCanvas.SetLine(k, c.Line.Select((q, j) => j == i ? p : q));
            var at = c.Line[i].At;
            if (i > 0 && i < c.Line.Count - 1)
                sheet.NumberField(T("ceiling.point.x"), Math.Round(at.X * frame.Width, 4), null, v => { if (v is { } x) Apply("ceiling.point.move", Point(c.Line[i] with { At = at with { X = x / frame.Width } })); else Refresh(); });
            sheet.NumberField(T("ceiling.point.y"), at.Y, null, v => { if (v is { } y) Apply("ceiling.point.move", Point(c.Line[i] with { At = at with { Y = y } })); else Refresh(); });
            if (i < c.Line.Count - 1)
            {
                string[] kinds = ["line", "bezier", "arc"];
                sheet.Choice(T("ceiling.point.next"), kinds.Select(x => T($"ceiling.curve.{x}")).ToList(), c.Line[i].Curve switch { { Bezier: not null } => 1, { Arc: not null } => 2, _ => 0 }, x => canvas.CurveCeiling(k, i, kinds[x]));
            }
            if (canvas.CanRemoveCeilingPoint) sheet.Button(T("ceiling.point.remove"), canvas.DeleteSelected);
        }

        // ---- 面
        sheet.Section(T("ceiling.face"));
        int now = c.Window != null ? 2 : c.Pattern != null ? 1 : 0;
        string? First(AssetKind kind, string? purpose) => AssetCatalog.List(Project).FirstOrDefault(e => e.Kind == kind && (purpose == null || e.Def?["use"]?.GetValue<string>() != purpose))?.Ref;
        var (pattern, window) = (AssetThemes.InnerWallOf(Project, B) ?? First(AssetKind.Pattern, "floor"), canvas.NewWindowType);
        sheet.Choice(T("ceiling.face"), [new ChoiceItem(T("ceiling.face.whole")), new ChoiceItem(T("ceiling.face.pattern"), Enabled: pattern != null || now == 1), new ChoiceItem(T("ceiling.face.window"), Enabled: window != null || now == 2)], now, x => Apply(Label, x switch
        {
            1 => BuildingCanvas.SetCeiling(k, ("pattern", pattern)),
            2 => BuildingCanvas.SetCeiling(k, ("window", window)),
            _ => BuildingCanvas.SetCeiling(k, ("pattern", null), ("window", null)),
        }));
        if (c.Pattern != null)
            sheet.AssetField(T("ceiling.face.pattern"), c.Pattern, null, AssetPurpose.InnerWallPattern, Project, r => Apply(Label, BuildingCanvas.SetCeiling(k, ("pattern", r))), allowNone: false);
        if (c.Window != null)
            sheet.AssetField(T("ceiling.face.window"), c.Window, null, AssetPurpose.WindowType, Project, r => Apply(Label, BuildingCanvas.SetCeiling(k, ("window", r), ("values", null))), allowNone: false);
        if (!c.Whole) sheet.NumberField(T("ceiling.ledge"), c.Ledge, "0", v => Apply(Label, BuildingCanvas.SetCeiling(k, ("ledge", v))));
        sheet.Choice(T("ceiling.cap"), [T("ceiling.cap.on"), T("ceiling.cap.off")], c.Cap == false ? 1 : 0, x => Apply(Label, BuildingCanvas.SetCeiling(k, ("cap", x == 1 ? false : null))));
        if (c.Window is { } type) Properties(WindowStyle.Section, type, [c.Values], Label, v => BuildingCanvas.SetCeiling(k, ("values", v)));
        sheet.Button(T("ceiling.remove"), () => Apply("ceiling.remove", Op("ceiling.remove", ("index", k))));
    }

    /// <param name="partition">領域の境界の壁の窓なら、境界の番号</param>
    void ShowWindow(int? partition, int k, WallWindow w)
    {
        JsonObject Set(params (string, JsonNode?)[] set) => BuildingCanvas.SetWindow(partition, k, set);
        sheet.Section(T("BuildingEditPanel.ShowShape.7"));
        if (partition == null) VertexChoice(T("BuildingEditPanel.ShowOverride.2"), w.Edge ?? "", e =>
            Apply("window.move", w.At is { } old ? Set(("edge", e), ("at", canvas.ClampWindowAt(w, old, edge: Vertices[int.Parse(e[1..])].Id))) : Set(("edge", e))));
        bool full = w.Full == true;
        // 大きさを指定する窓に戻すと、アセットの大きさで真ん中に置く
        sheet.Choice(T("window.range"), [T("window.range.size"), T("window.range.full")], full ? 1 : 0, i => Apply("op.label.setWindow", Set(("full", i == 1 ? true : null))));
        if (full) { }
        else if (w.Positions is { } positions)
        {
            for (int j = 0; j < positions.Count; j++)
            {
                int i = j;
                sheet.NumberField(UiText.T("window.position", new { number = i + 1 }), positions[i], null, v =>
                {
                    if (v is { } at) Apply("window.move", BuildingCanvas.SetWindowPositions(partition, k, positions.Select((x, n) => n == i ? at : x)));
                    else if (positions.Count > 1) Apply("window.remove", canvas.RemoveWindow(partition, k, i));
                    else Refresh();
                });
            }
            sheet.Button(T("window.position.add"), () => canvas.AddWindowPosition(partition, k));
        }
        else
        {
            var (min, max) = canvas.WindowRange(w, partition: partition);
            if (!w.Spread)
            {
                double at = w.At ?? (min + max) / 2;
                string from = T(partition == null ? "BuildingEditPanel.ShowDoor.2" : "window.at.partition");
                if (max > min) Slider(from, at, min, max, "window.move", v => Set(("at", v)));
                else sheet.Row(from, N(at));
            }
            sheet.NumberField(T("window.count"), w.Count, "1", v => Apply("op.label.setWindow", Set(("count", v is { } n && Math.Round(n) > 1 ? (int)Math.Round(n) : null))));
            if (w.Count is > 1)
            {
                sheet.NumberField(T("window.spacing"), w.Spacing, T("window.spacing.even"), v => Apply("op.label.setWindow", Set(("spacing", v is > 0 ? v : null))));
                sheet.Button(T("window.place"), () => canvas.PlaceWindow(partition, k));
            }
        }

        sheet.Section(T("asset.kind.window"));
        sheet.AssetField(T("BuildingEditPanel.ShowPillar.7"), w.Type, null, AssetPurpose.WindowType, Project,
            r => Apply("op.label.setWindow", Set(("type", r), ("values", null))), allowNone: false);
        var usual = WindowStyle.Of(Project.AssetType(WindowStyle.Section, w.Type)?.Def);
        void Size(string key, string name, double? value, double rest) =>
            sheet.NumberField(T(key), value, UiText.T("asset.default", new { value = N(rest) }), v => Apply(key, Set((name, v))));
        if (!full)
        {
            Size("asset.window.width", "width", w.Width, usual.Width);
            Size("asset.window.height", "height", w.Height, usual.Height);
            Size("asset.window.bottom", "bottom", w.Bottom, usual.Bottom);
        }
        string Shade(bool stays) => T(stays ? "window.shadow.stays" : "window.shadow.gone");
        sheet.Choice(T("asset.window.shadow"), [ChoiceItem.Default(UiText.T("asset.default", new { value = Shade(usual.Shadow) })), new(Shade(true)), new(Shade(false))],
            w.Shadow switch { null => 0, true => 1, false => 2 }, i => Apply("asset.window.shadow", Set(("shadow", i == 0 ? null : i == 1))));
        if (full)
        {
            string Lines(bool on) => T(on ? "asset.window.innerLines.on" : "asset.window.innerLines.off");
            sheet.Choice(T("asset.window.innerLines"), [ChoiceItem.Default(UiText.T("asset.default", new { value = Lines(usual.InnerLines) })), new(Lines(true)), new(Lines(false))],
                w.InnerLines switch { null => 0, true => 1, false => 2 }, i => Apply("asset.window.innerLines", Set(("innerLines", i == 0 ? null : i == 1))));
            if (partition == null) sheet.NumberField(T("asset.window.floor"), w.Floor, UiText.T("asset.default", new { value = usual.Floor is { } length ? N(length) : T("asset.window.floor.foot") }), v => Apply("asset.window.floor", Set(("floor", v))));
        }
        if (w.Type is { } type)
        {
            var run = full ? canvas.RunOf(partition, k) : null;
            var size = WindowStyle.Of(Project, w);
            // 描いた線と点は、続いた壁の全部に書く
            Properties(WindowStyle.Section, type, [w.Values], "op.label.setWindow", v => run != null && v.Single() is var (key, value) && (value is JsonObject || w.Values?.GetValueOrDefault(key) is JsonObject)
                ? BuildingCanvas.SetCurve(partition, k, key, value?.DeepClone()) : Set(("values", v)), run != null ? run.Width / run.Height : size.Width / Math.Max(0.01, size.Height));
        }
        sheet.Button(T("window.remove"), canvas.DeleteSelected);
    }

    void ShowShading(int k, WallShadingLayer ly)
    {
        JsonObject Set(string key, JsonNode? value) => Op("wallShading.set", ("index", k), ("set", Of((key, value))));
        SpanFields(ly.Along, "BuildingEditPanel.ShowShading.1", Set);
        sheet.Section(T("BuildingEditPanel.ShowShading.2"));
        // 消した値は null を書く（set は、書いたキーだけを変える）
        sheet.TextField(T("BuildingEditPanel.ShowShading.3"), string.Join("、", ly.Set.Select(kv => $"{kv.Key}={kv.Value}")), T("BuildingEditPanel.ShowShading.4"), t =>
        {
            var values = ShapeFeatures.ParseSet(t);
            Apply("BuildingEditPanel.ShowShading.5", Set("set", Of(ly.Set.Keys.Union(values.Keys).Select(key => (key, (JsonNode?)values.GetValueOrDefault(key))).ToArray())));
        });
        sheet.NumberField(T("BuildingEditPanel.ShowShading.6"), ly.Blend, "1", b => Apply("BuildingEditPanel.ShowShading.7", Set("blend", b ?? 1)));
        sheet.Choice(T("BuildingEditPanel.ShowShading.8"), [T("BuildingEditPanel.ShowShading.9"), T("BuildingEditPanel.ShowShading.10")], ly.Profile.Interpolation == "smooth" ? 1 : 0,
            i => Apply("BuildingEditPanel.ShowShading.11", Set("profile", Of(("interpolation", i == 1 ? "smooth" : null)))));
        sheet.Row(T("BuildingEditPanel.ShowShading.12"), UiText.T("BuildingEditPanel.ShowShading.13", new { pointsCount = ly.Profile.Points.Count }));
        sheet.Button(T("BuildingEditPanel.ShowShading.14"), () => Apply("BuildingEditPanel.ShowShading.15", Op("wallShading.remove", ("index", k))));
    }

    static JsonObject SetDoor(string id, params (string, JsonNode?)[] set) => Op("door.set", ("door", id), ("set", Of(set)));

    void ShowDoor(Door d)
    {
        sheet.Section(T("BuildingEditPanel.ShowShape.7"));
        VertexChoice(T("BuildingEditPanel.ShowOverride.2"), d.Edge, e =>
        {
            // 移す先の辺からはみ出さない所に寄せる
            var to = Vertices[int.Parse(e[1..])].Id;
            Apply("BuildingEditPanel.ShowDoor.1", SetDoor(d.Id, ("edge", e), ("at", ShapeFeatures.ClampDoorAt(Project, B, d, d.At, edge: to))));
        });
        if (ShapeFeatures.DoorRange(Project, B, d) is { } range) Slider(T("BuildingEditPanel.ShowDoor.2"), d.At, range.Min, range.Max, "BuildingEditPanel.ShowDoor.3", v => SetDoor(d.Id, ("at", v)));
        else sheet.Row(T("BuildingEditPanel.ShowDoor.2"), N(d.At));
        bool doorless = d.Doorless == true;
        sheet.Section(T(doorless ? "opening" : "BuildingEditPanel.ShowDoor.4"));
        if (doorless)
        {
            sheet.NumberField(T("opening.width"), d.Width, N(ShapeFeatures.DoorWidth(Project, d, MapLayout.Anchor(Project, B, d)?.Side is not ("east" or "west"))), w => { if (w is null or > 0) Apply("opening.width", SetDoor(d.Id, ("width", w))); else Refresh(); });
            sheet.AssetField(T("opening.threshold"), d.Threshold, null, AssetPurpose.FloorPattern, Project, r => Apply("opening.threshold", SetDoor(d.Id, ("threshold", r))));
        }
        else DoorFields(d.Id, d.Type, d.Functional, d.Mechanism, d.Distance, d.Opening, d.CloseSeconds, d.Room);
        // 接続・通路の端に使っているドアは削除できない
        bool used = Project.Layout.ConnectionOf(edit.Id, d.Id) != null || DoorLinks.UsedByCorridor(Project, edit.Id, d.Id);
        var remove = doorless ? "BuildingEditPanel.ShowPartition.26" : "door.remove";
        sheet.Button(T(remove), () => { if (edit.Apply(T(remove), Op("door.remove", ("door", d.Id))) != null) canvas.SelectEdge(d.Edge); }, !used);
    }

    /// <summary>
    /// ドアの種類と、ドアサボタージュの設定（機能的なドアだけ）: タイプ（書かなければ部屋の設定）、指定時間だけ封鎖なら封鎖時間（書かなければ部屋・マップの設定）、
    /// このドアを閉める部屋（自動は、ドアの内側の領域の部屋。境界のドアは南・西の領域）
    /// </summary>
    void DoorFields(string id, string type, bool? functional, string? mechanism, double? distance, string? opening, double? seconds, string? room)
    {
        sheet.AssetField(T("BuildingEditPanel.ShowPillar.7"), type, null, AssetPurpose.DoorType, Project, r => Apply("BuildingEditPanel.ShowDoor.5", SetDoor(id, ("type", r))), allowNone: false);
        sheet.Check(T("door.functional"), functional != false, null, v => Apply("door.functionalLabel", SetDoor(id, ("functional", v ? null : false))));
        if (functional == false) return;
        if (canvas.InDecontamination(id)) { sheet.Row(T("door.mechanism"), T("door.mechanism.decontamination")); return; }
        string?[] kinds = [null, DoorMechanisms.Sensor, DoorMechanisms.Maze, DoorMechanisms.MazeExit];
        sheet.Choice(T("door.mechanism"), [.. kinds.Select(k => new ChoiceItem(T("door.mechanism." + (k ?? "sabotage"))))], Math.Max(0, Array.IndexOf(kinds, mechanism)), i => Apply("door.mechanism.label", SetDoor(id, ("mechanism", kinds[i]))));
        if (mechanism == DoorMechanisms.Sensor)
            sheet.NumberField(T("door.distance"), distance, N(DoorMechanisms.DefaultDistance), v => { if (DoorMechanisms.ValidDistance(v)) Apply("door.distance.label", SetDoor(id, ("distance", v))); else Refresh(); });
        if (mechanism != null) return;
        sheet.Choice(T("door.opening"), DoorOpeningChoices.Items(UiText.T("door.opening.inherit.room", new { value = UsualDoorOpening(room) })), DoorOpeningChoices.Index(opening),
            i => Apply("door.opening.label", SetDoor(id, ("opening", DoorOpeningChoices.Value(i)))));
        var own = room == null ? null : Rooms.FirstOrDefault(r => Names.Same(r.Id, room));
        if ((opening ?? own?.DoorOpening ?? Project.Map.DoorOpening ?? DoorOpenings.Usual) != DoorOpenings.Minigame)
            sheet.NumberField(T("door.closeSeconds"), seconds, N(own?.DoorCloseSeconds ?? Project.Map.DoorCloseSeconds ?? DoorOpenings.DefaultCloseSeconds),
                v => { if (DoorOpenings.ValidSeconds(v)) Apply("door.closeSeconds.label", SetDoor(id, ("closeSeconds", v))); else Refresh(); });
        RoomChoice(T("door.room"), [new(T("door.room.auto"))], room, r => Apply("door.room.label", SetDoor(id, ("room", r))));
    }

    /// <summary>ドアに書かなかったときのタイプ。ドアを閉める部屋が自動なら、建物の中の部屋の設定。部屋によって違えば、そのことを書く</summary>
    string UsualDoorOpening(string? room)
    {
        var regions = B.Interior?.Regions;
        var ids = room != null ? [room] : (regions?.Items ?? []).Select(i => i.Room.IsSet ? i.Room.Value : regions?.Default?.Room.Value).Append(regions?.Default?.Room.Value).OfType<string>().ToList();
        var used = ids.Select(id => Rooms.FirstOrDefault(r => Names.Same(r.Id, id))?.DoorOpening ?? Project.Map.DoorOpening ?? DoorOpenings.Usual).Distinct().ToList();
        return used.Count > 1 ? T("door.opening.byRoom") : DoorOpeningChoices.Name(used is [var one] ? one : Project.Map.DoorOpening ?? DoorOpenings.Usual);
    }

    List<MapRoom> Rooms => Project.Map.Rooms ?? new();

    void RoomChoice(string label, List<ChoiceItem> first, string? room, Action<string?> commit) => RoomChoices.Field(sheet, Project, label, first, room, commit);
}
