using AUMapSystem.Core;
using AUMapSystem.Geometry;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Point = Avalonia.Point;

namespace AUMapSystem.Editor;

// 描くことと、画面の点にある物を探すこと
public sealed partial class BuildingCanvas
{
    static IBrush Color(byte r, byte g, byte b, byte a = 255) => new SolidColorBrush(Avalonia.Media.Color.FromArgb(a, r, g, b));
    static readonly IBrush Line = Color(120, 255, 160), LineDim = Color(120, 255, 160, 150), Sel = Color(255, 210, 60);
    static readonly IBrush Part = Color(110, 200, 255), PartDim = Color(110, 200, 255, 110), PassageBrush = Color(255, 150, 60, 200), DoorBrush = Color(90, 230, 140, 220);
    static readonly IBrush RegionFill = Color(255, 210, 60, 70), Knob = Color(30, 30, 30), FeatureBrush = Color(255, 140, 40, 220), FeatureRange = Color(255, 90, 200);
    static readonly Typeface Face = new("Yu Gothic UI");

    double Tolerance => 0.25 / (edit.Project.Map.Style?.Ppu ?? 100);

    public Point ToScreen(RoomPoint p) => ToScreen(p.X, p.Y);

    /// <summary>生成した当たり判定・影の線が、今の建物の物か</summary>
    internal bool BuiltLinesFit => picture != null && picture.Version == edit.Version && !edit.Previewing;

    /// <summary>辺 i（頂点 i から次の頂点まで）を折れ線にした点（両端を含む）</summary>
    List<RoomPoint> EdgePoints(int i) => Curves.EdgeLine(edit.Outline, i, Tolerance);

    /// <summary>辺 i の壁を、設定が無いときに内壁・外壁のどちらとして描くか。左右を向く辺（壁面が見えない）は空、曲線で両方あれば null</summary>
    internal string? UsualWallFace(int i)
    {
        var pts = EdgePoints(i);
        var sides = pts.Zip(pts.Skip(1), (a, b) => (b.X - a.X) / Math.Max(1e-9, Polyline.Distance(a, b)) * (Ccw ? 1 : -1)).Where(s => Math.Abs(s) > 0.02).Select(s => s > 0 ? WallFaces.Outer : WallFaces.Inner).Distinct().ToList();
        return sides.Count == 0 ? "" : sides.Count == 1 ? sides[0] : null;
    }

    bool Ccw => Curves.IsCcw(Vertices.Select(v => v.At).ToList());

    void Draw(DrawingContext ctx, IPen pen, IEnumerable<RoomPoint> pts) => ctx.DrawGeometry(null, pen, new PolylineGeometry(pts.Select(ToScreen).ToList(), false));

    RenderOptions Pixels => new() { BitmapInterpolationMode = Scale > 100 ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality };

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(AppTheme.Document, new Rect(Bounds.Size));
        if (picture is { Image: { } image, Rect: var r })
            using (ctx.PushRenderOptions(Pixels)) ctx.DrawImage(image, new Rect(ToScreen(r.X, r.Bottom), ToScreen(r.Right, r.Y)));
        DrawObjects(ctx);
        var o = edit.Loaded.Origin;
        Underlays.Draw(ctx, edit.Project, (x, y) => ToScreen(x - o.X, y - o.Y), _ => true);
        if (Mode == EditorMode.Region) DrawRegions(ctx);
        if (Mode == EditorMode.Paint) DrawPaint(ctx);

        var ring = Curves.Flatten(edit.Outline, Tolerance);
        Draw(ctx, new Pen(Mode == EditorMode.Shape ? Line : LineDim, Mode == EditorMode.Shape ? 2 : 1), ring.Append(ring[0]));
        if (Mode == EditorMode.Shape) DrawShape(ctx);
        if (Mode != EditorMode.Region)
            foreach (var p in Parts.Where(p => p.Points.Count > 1)) Draw(ctx, new Pen(PartDim, 1, DashStyle.Dash), p.Points);
        DrawGuides(ctx);
        DrawDepth(ctx);
        if (Mode == EditorMode.Paint && !PickingDepth) DrawBrush(ctx);
    }

    // ---------------------------------------------------------------- 概形

    void DrawShape(DrawingContext ctx)
    {
        DrawFeature(ctx);
        foreach (var i in edges.Select(IndexOf).Where(i => i >= 0)) Draw(ctx, new Pen(Sel, 4, lineCap: PenLineCap.Round), EdgePoints(i));
        foreach (var (_, m) in EdgeMidpoints()) EditHandles.Midpoint(ctx, ToScreen(m));
        foreach (var (k, p) in DoorPoints())
            if (SelectedFeature != (FeatureKind.Door, k)) Diamond(ctx, ToScreen(p), 5, DoorBrush, Knob);
        DrawCeilings(ctx);
        DrawWindows(ctx);
        DrawGlassCurves(ctx);
        DrawPillars(ctx);
        foreach (var v in Vertices)
        {
            EditHandles.Vertex(ctx, ToScreen(v.At), SelectedVertex != null && Names.Same(v.Id, SelectedVertex));
            Label(ctx, Named.VertexLabel(edit.Outline, v), ToScreen(v.At) + new Point(7, -16), v.Name == null ? AppTheme.Dim : null);
        }
        DrawCurveHandles(ctx);
    }

    /// <summary>選んだ壁の装飾: かかる辺を橙色に。外壁設定はその範囲を桃色に、ドアはその中心に印</summary>
    void DrawFeature(DrawingContext ctx)
    {
        if (SelectedFeature is not { } sf || ShapeFeatures.List(B).FirstOrDefault(x => x.Kind == sf.Kind && x.Index == sf.Index) is not { } f) return;
        foreach (var i in f.Edges.Select(IndexOf).Where(i => i >= 0)) Draw(ctx, new Pen(FeatureBrush, 6, lineCap: PenLineCap.Round), EdgePoints(i));
        if (f.Kind == FeatureKind.WallOverride)
        {
            var (i, t0, t1, error) = WallOverrideRanges.Resolve(edit.Outline, B.Doors, edit.Outline.WallOverrides![f.Index]);
            if (error != null || i < 0) return;
            var pts = EdgePoints(i);
            double len = Polyline.Length(pts);
            Draw(ctx, new Pen(FeatureRange, 4), Polyline.Part(pts, t0 * len, t1 * len));
        }
        else if (f.Kind == FeatureKind.Door && B.Doors![f.Index] is var door && IndexOf(door.Edge) is var i and >= 0 && Polyline.PointAt(EdgePoints(i), door.At) is { } at)
        {
            Diamond(ctx, ToScreen(at), 7, FeatureRange, Brushes.White);
            Label(ctx, door.DisplayName, ToScreen(at) + new Point(9, 2), FeatureRange);
        }
    }

    /// <summary>1 本だけ選んだ辺が、ベジエか円弧（通過点）なら、その制御点</summary>
    List<RoomPoint>? CurveHandles(out int edge)
    {
        edge = edges.Count == 1 ? IndexOf(edges[0]) : -1;
        var c = edge >= 0 ? Vertices[edge].Edge?.Curve : null;
        return c?.Bezier ?? (c?.Arc is { } through ? [through] : null);
    }

    void DrawCurveHandles(DrawingContext ctx)
    {
        if (CurveHandles(out int i) is not { } hs) return;
        var a = Vertices[i].At; var b = Vertices[(i + 1) % Vertices.Count].At;
        bool arc = Vertices[i].Edge!.Curve!.Arc != null;
        Draw(ctx, new Pen(Sel, 1, DashStyle.Dash), [a, .. hs, b]);
        if (arc)
        {
            // ちょうど半円になる通過点。ドラッグで近づけるとスナップする
            var (o, inner) = PointSnap.Semicircle(a, b, Ccw);
            foreach (var (q, key) in new[] { (o, "BuildingCanvas.RenderCurveHandles.1"), (inner, "BuildingCanvas.RenderCurveHandles.2") })
            {
                ctx.DrawEllipse(null, new Pen(Part, 1.5), ToScreen(q), 7, 7);
                ctx.DrawEllipse(null, new Pen(Part, 1.5), ToScreen(q), 3, 3);
                Label(ctx, UiText.T(key), ToScreen(q) + new Point(9, -14), Part);
            }
        }
        for (int k = 0; k < hs.Count; k++)
        {
            ctx.DrawEllipse(Knob, new Pen(Sel, 2), ToScreen(hs[k]), 5, 5);
            Label(ctx, arc ? UiText.T("BuildingCanvas.RenderCurveHandles.4") : UiText.T("BuildingCanvas.RenderCurveHandles.3", new { k }), ToScreen(hs[k]) + new Point(7, 2), Sel);
        }
    }

    /// <summary>スナップした相手への点線と、勧める点の印</summary>
    void DrawGuides(DrawingContext ctx)
    {
        if (dragAt is not { } at) return;
        var p = ToScreen(at);
        if (dragShift && targets != null)
            foreach (var s in targets.Points.Where(x => x.ShiftOnly)) Diamond(ctx, ToScreen(s.P), 6, null, Part);
        foreach (var g in guides)
        {
            if (g.IsPoint) { ctx.DrawEllipse(null, new Pen(Part, 2.5), p, 9, 9); continue; }
            // 相手の点と今の点を通り、両側へ少し延ばした線
            var f = ToScreen(g.Origin);
            double len = Math.Sqrt(g.Dx * g.Dx + g.Dy * g.Dy);
            var dir = new Point(g.Dx / len, -g.Dy / len);
            double s0 = (f - p).X * dir.X + (f - p).Y * dir.Y;
            ctx.DrawLine(new Pen(Part, 1, DashStyle.Dash), p + dir * (Math.Min(0, s0) - 40), p + dir * (Math.Max(0, s0) + 40));
            ctx.DrawEllipse(null, new Pen(Part, 1.5), f, 6, 6);
        }
    }

    static void Diamond(DrawingContext ctx, Point p, double h, IBrush? fill, IBrush stroke) =>
        ctx.DrawGeometry(fill, new Pen(stroke, 1.5), new PolylineGeometry([p + new Point(0, -h), p + new Point(h, 0), p + new Point(0, h), p + new Point(-h, 0)], true));

    static void Label(DrawingContext ctx, string text, Point at, IBrush? color = null) =>
        ctx.DrawText(new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 11, color ?? Brushes.White), at);

    // ---------------------------------------------------------------- 領域

    void DrawRegions(DrawingContext ctx)
    {
        var region = SelectedRegionAt is { } at ? RegionAt(at) : null;
        if (region is { } reg) ctx.DrawGeometry(RegionFill, new Pen(Sel, 2), Geometry(reg.Shape));
        for (int pi = 0; pi < Parts.Count; pi++)
        {
            var p = Parts[pi];
            if (p.Points.Count < 2) continue;
            bool sel = SelectedPartition == pi;
            Draw(ctx, new Pen(sel ? Sel : Part, sel ? 3 : 2, p.Wall is { IsSet: true, Value: null } ? DashStyle.Dash : null), p.Points);
            foreach (var (ps, j) in (p.Passages ?? new()).Select((x, j) => (x, j)))
            {
                bool chosen = sel && SelectedPassage == j;
                var brush = chosen ? Sel : PassageBrush;
                Draw(ctx, new Pen(brush, chosen ? 8 : 6), Polyline.Part(p.Points, ps.At - ps.Width / 2, ps.At + ps.Width / 2));
                if (Polyline.PointAt(p.Points, ps.At) is { } c) Diamond(ctx, ToScreen(c), chosen ? 7 : 5, brush, Knob);
            }
            foreach (var d in p.Doors ?? new())
            {
                double w = ShapeFeatures.DoorWidth(edit.Project, new Door { Type = d.Type }, Polyline.Horizontal(p.Points, d.At));
                Draw(ctx, new Pen(DoorBrush, 6), Polyline.Part(p.Points, d.At - w / 2, d.At + w / 2));
            }
            DrawWindows(ctx, pi);
            for (int k = 0; k + 1 < p.Points.Count; k++) EditHandles.Midpoint(ctx, ToScreen(Polyline.Middle(p.Points[k], p.Points[k + 1])));
            for (int k = 0; k < p.Points.Count; k++) EditHandles.Vertex(ctx, ToScreen(p.Points[k]), sel && SelectedPartitionPoint == k);
        }
        DrawGlassCurves(ctx);
        foreach (var it in RegionItems)
        {
            bool sel = region?.Id is { } id && Names.Same(id, it.Id);
            Diamond(ctx, ToScreen(it.Seed), 6, sel ? Sel : Knob, Sel);
            Label(ctx, it.Id, ToScreen(it.Seed) + new Point(8, -8), sel ? Sel : null);
        }
    }

    // ---------------------------------------------------------------- オブジェクト

    /// <summary>描く順（奥から）のオブジェクト: 背面・ジャスト・前面の順に、その中は y の大きい（奥の）物から</summary>
    List<ObjectInfo> ObjectsInOrder()
    {
        double[]? canvas = picture is { Image: not null, Rect: var r } ? [r.X, r.Y, r.Right, r.Bottom] : null;
        return ObjectHandles.InOrder((B.Objects ?? new()).Select(o => ObjectInfo.Of(edit.Project, o, canvas: canvas)).OfType<ObjectInfo>());
    }

    AnimationTimer? timer;
    readonly Dictionary<string, MotionClock> clocks = new();
    int clocksOf = -1;

    /// <summary>動く画像を動かして見せる</summary>
    public bool Playing
    {
        get => timer?.Running == true;
        set { (timer ??= new AnimationTimer(InvalidateVisual)).Running = value; InvalidateVisual(); }
    }

    /// <summary>ゲーム用の出力と同じ動き</summary>
    MotionClock ClockOf(ObjectInfo info)
    {
        var id = info.Placed.Id;
        if (clocksOf != edit.Version) { clocks.Clear(); clocksOf = edit.Version; }
        return clocks.TryGetValue(id, out var c) ? c : clocks[id] = info.Animation!.Clock(edit.Id, id, info.FlipX);
    }

    void DrawObjects(DrawingContext ctx)
    {
        bool editing = Mode == EditorMode.Objects;
        foreach (var info in ObjectsInOrder())
        {
            bool sel = SelectedObject != null && Names.Same(SelectedObject, info.Placed.Id);
            // 建物の画像に焼き込むオブジェクトは、画像がまだ今の建物の物でない間だけ、ここに描く
            if (info.Particles != null) handles.DrawParticles(ctx, info, Playing ? AnimationTimer.Now : ParticleSpec.StillTime);
            else if (Playing && info.Animation != null)
                using (ctx.PushRenderOptions(Pixels)) handles.DrawMoving(ctx, info, ClockOf(info).At(AnimationTimer.Now));
            else if ((!info.Bake || sel && !BuiltLinesFit) && ObjectHandles.Image(info) is { } bmp)
                using (ctx.PushRenderOptions(Pixels)) handles.DrawImage(ctx, info, bmp);
            if (!editing) continue;
            // 生成した線を描くときは、選んだオブジェクトの形だけを点線で重ねる
            if (!BuiltLinesFit || sel) handles.DrawShapes(ctx, info, sel ? 2 : 1, BuiltLinesFit ? DashStyle.Dash : null);
            ctx.DrawRectangle(null, new Pen(sel ? Sel : LineDim, sel ? 2 : 1, sel ? null : DashStyle.Dash), handles.Rect(info));
            if (sel && info.Animation != null) handles.DrawPath(ctx, info, ClockOf(info));
            EditHandles.Vertex(ctx, ToScreen(info.Placed.At), sel);
        }
        if (Playing && picture is { Sprays.Count: > 0 })
        {
            var (pack, def) = GameAssets.DecontaminationSmoke;
            if (AssetImages.Get(pack, (string?)def["image"]) is { } smoke)
                foreach (var p in picture.Sprays) handles.DrawParticles(ctx, ParticleSpec.Of(def)!, smoke, p.X, p.Y, AnimationTimer.Now);
        }
        if (!editing) return;
        if (BuiltLinesFit)
            foreach (var (lines, brush) in new[] { (picture!.Shadows, ObjectHandles.ShadowBrush), (picture.Walls, ObjectHandles.ColliderBrush) })
                foreach (var l in lines) ctx.DrawGeometry(null, new Pen(brush, 1.5), new PolylineGeometry(l.Select(q => ToScreen(q.X, q.Y)).ToList(), false));
        handles.Draw(ctx, edit.Project, FindObject(SelectedObject));
    }

    // ---------------------------------------------------------------- 画面の点にある物

    const double VertexReach = 7, LineReach = 6;

    bool Near(RoomPoint p, Point screen, double reach) => ToScreen(p) is var q && Math.Abs(q.X - screen.X) <= reach && Math.Abs(q.Y - screen.Y) <= reach;

    /// <summary>画面の点から折れ線までの距離（画素）</summary>
    double Distance(Point screen, IReadOnlyList<RoomPoint> pts)
    {
        double best = double.MaxValue;
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            Point a = ToScreen(pts[i]), d = ToScreen(pts[i + 1]) - a;
            double l2 = d.X * d.X + d.Y * d.Y, t = l2 == 0 ? 0 : Math.Clamp(((screen.X - a.X) * d.X + (screen.Y - a.Y) * d.Y) / l2, 0, 1);
            best = Math.Min(best, EditHandles.Dist(a + d * t, screen));
        }
        return best;
    }

    /// <summary>番号 0〜count-1 のうち、LineReach 以内でいちばん近い物</summary>
    static int? Closest(int count, Func<int, double> distance)
    {
        var near = Enumerable.Range(0, count).Select(i => (i, d: distance(i))).Where(x => x.d <= LineReach).OrderBy(x => x.d).ToList();
        return near.Count > 0 ? near[0].i : null;
    }

    int? HitCurveHandle(Point screen) => CurveHandles(out _) is { } hs && hs.FindIndex(h => Near(h, screen, VertexReach)) is var k and >= 0 ? k : null;

    string? HitVertex(Point screen) => Vertices.FirstOrDefault(v => Near(v.At, screen, VertexReach))?.Id;

    string? HitEdge(Point screen) => Closest(Vertices.Count, i => Distance(screen, EdgePoints(i))) is { } i ? Vertices[i].Id : null;

    /// <summary>輪郭のドアの中心（番号と位置）。曲線の辺のドアは出さない</summary>
    List<(int Index, RoomPoint At)> DoorPoints()
    {
        var points = new List<(int, RoomPoint)>();
        foreach (var (d, k) in (B.Doors ?? new()).Select((d, k) => (d, k)))
            if (IndexOf(d.Edge) is var i and >= 0 && Vertices[i].Edge?.Curve == null && Polyline.PointAt(EdgePoints(i), d.At) is { } p) points.Add((k, p));
        return points;
    }

    /// <summary>ドアの番号（選んでいるドアを先に）</summary>
    int? HitDoor(Point screen)
    {
        foreach (var (k, p) in DoorPoints().OrderBy(x => SelectedFeature == (FeatureKind.Door, x.Index) ? 0 : 1))
            if (EditHandles.Dist(ToScreen(p), screen) <= EditHandles.HitRadius) return k;
        return null;
    }

    /// <summary>まっすぐな辺の中点（曲線の辺には頂点を追加できないので出さない）</summary>
    List<(string Edge, RoomPoint At)> EdgeMidpoints() =>
        Vertices.Select((v, i) => (v, At: Polyline.Middle(v.At, Vertices[(i + 1) % Vertices.Count].At))).Where(x => x.v.Edge?.Curve == null).Select(x => (x.v.Id, x.At)).ToList();

    string? HitMidpoint(Point screen)
    {
        var ms = EdgeMidpoints();
        return EditHandles.Nearest(ms.Select(m => ToScreen(m.At)).ToList(), screen) is var k and >= 0 ? ms[k].Edge : null;
    }

    /// <summary>境界の番号（選んでいる境界を先に）</summary>
    IEnumerable<int> PartitionsInOrder => Enumerable.Range(0, Parts.Count).OrderBy(i => i == SelectedPartition ? 0 : 1);

    (int Part, int Point)? HitPartitionPoint(Point screen)
    {
        foreach (var pi in PartitionsInOrder)
            if (Parts[pi].Points.FindIndex(p => Near(p, screen, VertexReach)) is var k and >= 0) return (pi, k);
        return null;
    }

    (int Part, int Index)? HitPassage(Point screen)
    {
        foreach (var pi in PartitionsInOrder)
            if ((Parts[pi].Passages ?? new()).FindIndex(p => Distance(screen, Polyline.Part(Parts[pi].Points, p.At - p.Width / 2, p.At + p.Width / 2)) <= LineReach) is var k and >= 0) return (pi, k);
        return null;
    }

    /// <summary>境界の線分の中点（境界の番号と、線分の始めの点の番号）</summary>
    (int Part, int Segment)? HitPartitionMidpoint(Point screen)
    {
        var all = Parts.SelectMany((p, pi) => p.Points.Zip(p.Points.Skip(1), Polyline.Middle).Select((m, k) => (Part: pi, Segment: k, At: ToScreen(m)))).ToList();
        return EditHandles.Nearest(all.Select(x => x.At).ToList(), screen) is var n and >= 0 ? (all[n].Part, all[n].Segment) : null;
    }

    int? HitPartitionLine(Point screen) => Closest(Parts.Count, i => Distance(screen, Parts[i].Points));

    RegionItem? HitSeed(Point screen) => RegionItems.FirstOrDefault(r => EditHandles.Dist(ToScreen(r.Seed), screen) <= EditHandles.HitRadius);
}
