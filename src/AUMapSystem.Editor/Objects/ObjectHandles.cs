using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using static AUMapSystem.Editor.Ops;

namespace AUMapSystem.Editor;

/// <summary>つまんだ物: 編集の見出しのキー、カーソルの位置と修飾キー → 操作、途中の姿を見せた後にすること</summary>
public sealed record ObjectGrab(string LabelKey, Func<RoomPoint, KeyModifiers, JsonObject> Move, Action? Shown = null);

/// <summary>
/// 選んだオブジェクトのつまみ: カスタムの形（当たり判定・影）の頂点と中点、カメラが写す範囲、3D モデルの向きと大きさ。オブジェクト自体を動かす操作も作る。
/// 建物エディタと、主な画面のビュー（屋外）で共通。座標は、オブジェクトを置いた所の座標系（toScreen で画面にする）
/// </summary>
public sealed class ObjectHandles(Func<double, double, Point> toScreen)
{
    public static readonly IBrush ColliderBrush = new SolidColorBrush(Color.FromRgb(90, 230, 120)), ShadowBrush = new SolidColorBrush(Color.FromRgb(190, 120, 255));
    static readonly IBrush ViewLine = new SolidColorBrush(Color.FromRgb(90, 200, 250)), ViewFill = new SolidColorBrush(Color.FromArgb(28, 90, 200, 250));
    static readonly string[] ShapeKinds = ["collider", "shadow"];
    readonly ModelHandles models = new(toScreen);
    const double LineReach = 6;
    /// <summary>画像の無いオブジェクトの、画面の四角の大きさ</summary>
    const double EmptySize = 16;

    /// <summary>カスタムの形（collider / shadow）の、選んだ頂点</summary>
    public (string Kind, int Index)? SelectedPoint { get; set; }

    // ---------------------------------------------------------------- 操作

    public static JsonObject SetObject(string id, params (string, JsonNode?)[] set) => Op("object.set", ("object", id), ("set", Of(set)));
    static JsonObject SetView(string id, (string, JsonNode?) value) => SetObject(id, ("deviceSettings", Of(value)));
    static JsonObject SetShape(PlacedObject o, string kind, IEnumerable<RoomPoint> points) => SetObject(o.Id, (kind, Value(ShapeOf(o, kind)! with { Points = points.ToList() })));

    /// <summary>オブジェクト自体を、押した所 at からドラッグで動かす</summary>
    public static ObjectGrab Move(PlacedObject o, RoomPoint at) => new("object.move.label",
        (q, mods) => SetObject(o.Id, ("at", Value(PointSnap.OnGrid(o.At.X + q.X - at.X, o.At.Y + q.Y - at.Y, mods.HasFlag(KeyModifiers.Alt))))));

    // ---------------------------------------------------------------- 画像

    /// <summary>描く順（奥から）: 背面・ジャスト・前面の順に、その中は y の大きい（奥の）物から</summary>
    public static List<ObjectInfo> InOrder(IEnumerable<ObjectInfo> objects) =>
        objects.OrderBy(x => x.Layer switch { ObjectLayers.Under => -1, ObjectLayers.Back => 0, ObjectLayers.Just => 1, _ => 2 }).ThenByDescending(x => x.Placed.At.Y).ToList();

    public static Bitmap? Image(ObjectInfo info) => AssetImages.Get(info.Pack, info.Image);

    /// <summary>オブジェクトの画像を描く（左右の反転も）</summary>
    public void DrawImage(DrawingContext ctx, ObjectInfo info, Bitmap image)
    {
        var r = Rect(info);
        using (info.FlipX ? ctx.PushTransform(new Matrix(-1, 0, 0, 1, r.Left + r.Right, 0)) : default) ctx.DrawImage(image, r);
    }

    /// <summary>煙などのパーティクルの、時刻 time の姿。Among Us のデータが無ければ、表示できないことを示す模様</summary>
    public void DrawParticles(DrawingContext ctx, ObjectInfo info, double time)
    {
        if (Image(info) is not { } image) return;
        if (!GameAssets.Extracted) { DrawImage(ctx, info, image); return; }
        DrawParticles(ctx, info.Particles!, image, info.Placed.At.X, info.Placed.At.Y, time);
    }

    /// <summary>位置 (x, y) から出る粒を描く（ゲームと同じく、画像を正方形に伸ばす）</summary>
    public void DrawParticles(DrawingContext ctx, ParticleSpec spec, Bitmap image, double x, double y, double time)
    {
        double unit = toScreen(1, 0).X - toScreen(0, 0).X;
        foreach (var p in GameAssets.Extracted ? spec.At(time) : [new ParticleItem(0, 0, spec.Size, 0)])
        {
            var at = toScreen(x + p.X, y + p.Y);
            double size = p.Size * unit;
            using (ctx.PushTransform(Matrix.CreateRotation(-p.Angle * Math.PI / 180) * Matrix.CreateTranslation(at.X, at.Y))) ctx.DrawImage(image, new Rect(-size / 2, -size / 2, size, size));
        }
    }

    /// <summary>動いている姿を描く（隠れている間は何も描かない）</summary>
    public void DrawMoving(DrawingContext ctx, ObjectInfo info, MotionState state)
    {
        if (state.Frame < 0) return;
        var image = info.Animation?.Frames?.ElementAtOrDefault(state.Frame) is { } frame ? AssetImages.Get(info.Pack, frame) : null;
        image ??= Image(info);
        if (image == null) return;
        var at = info.Placed.At;
        Point pivot = toScreen(at.X, at.Y), to = toScreen(at.X + state.X, at.Y + state.Y + state.Lift);
        using (ctx.PushTransform(Matrix.CreateTranslation(-pivot.X, -pivot.Y) * Matrix.CreateScale(state.Scale, state.Scale) * Matrix.CreateRotation(-state.Angle * Math.PI / 180) * Matrix.CreateTranslation(to.X, to.Y)))
        using (ctx.PushOpacity(state.Alpha)) DrawImage(ctx, info, image);
    }

    /// <summary>基準点が動く道筋（位置が変わらなければ、描かない）</summary>
    public void DrawPath(DrawingContext ctx, ObjectInfo info, MotionClock clock)
    {
        if (clock.X.Length + clock.Y.Length + clock.Lift.Length == 0) return;
        var a = info.Animation!;
        double loop = AnimationChannel.Loop([.. a.X ?? [], .. a.Y ?? [], .. a.Lift ?? []]);
        var path = Enumerable.Range(0, 241).Select(i => i * loop / 240).Select(t =>
            toScreen(info.Placed.At.X + MotionWave.Sum(clock.X, t), info.Placed.At.Y + MotionWave.Sum(clock.Y, t) + MotionWave.Sum(clock.Lift, t))).ToList();
        ctx.DrawGeometry(null, new Pen(AppTheme.Accent, 1.5, DashStyle.Dash), new PolylineGeometry(path, false));
    }

    /// <summary>オブジェクトの画像の、画面の四角（画像が無ければ基準点のまわりの小さな四角）</summary>
    public Rect Rect(ObjectInfo info)
    {
        if (Image(info) is { } bmp)
        {
            var r = info.Rect(bmp.PixelSize.Width, bmp.PixelSize.Height);
            return new Rect(toScreen(r[0], r[3]), toScreen(r[2], r[1]));
        }
        return new Rect(toScreen(info.Placed.At.X, info.Placed.At.Y) - new Point(EmptySize / 2, EmptySize / 2), new Size(EmptySize, EmptySize));
    }

    /// <summary>当たり判定・影の形の線</summary>
    public void DrawShapes(DrawingContext ctx, ObjectInfo info, double width, IDashStyle? dash)
    {
        foreach (var (pts, brush) in new[] { (info.Collider, ColliderBrush), (info.Shadow, ShadowBrush) })
            if (pts != null)
                ctx.DrawGeometry(null, new Pen(brush, width, dash), new PolylineGeometry(pts.Append(pts[0]).Select(q => toScreen(info.Placed.At.X + q.X, info.Placed.At.Y + q.Y)).ToList(), false));
    }

    // ---------------------------------------------------------------- つまみ

    /// <summary>選んだオブジェクト o の、画面の点にあるつまみ（無ければ null）。at は押した所</summary>
    public ObjectGrab? Press(MapProject project, PlacedObject? o, Point screen, RoomPoint at)
    {
        if (o == null) return null;
        var handles = Shape(o).ToList();
        if (EditHandles.Nearest(handles.Select(h => h.Screen).ToList(), screen) is not (var i and >= 0)) return Model(project, o) is { } image && models.Press(o, image, screen) is { } grab ? grab : PressView(project, o, screen, at);
        var h = handles[i];
        var pts = Custom(o, h.Kind)!;
        int index = h.Mid ? h.Index + 1 : h.Index;
        if (!h.Mid) SelectedPoint = (h.Kind, h.Index);
        return new(h.Mid ? "object.shape.insert.label" : "object.shape.move.label", (q, mods) =>
        {
            var g = PointSnap.OnGrid(q.X, q.Y, mods.HasFlag(KeyModifiers.Alt));
            var rel = new RoomPoint(Math.Round(g.X - o.At.X, 4), Math.Round(g.Y - o.At.Y, 4));
            return SetShape(o, h.Kind, h.Mid ? pts.Take(index).Append(rel).Concat(pts.Skip(index)) : pts.Select((x, k) => k == index ? rel : x));
        }, () => SelectedPoint = (h.Kind, index));
    }

    /// <summary>画面の点にある、カスタムの形の頂点を削除する操作（頂点が無ければ null）。3 つより少なくはしない（Few）</summary>
    public (JsonObject? Op, bool Few)? RemovePoint(PlacedObject? o, Point screen)
    {
        if (o == null) return null;
        var handles = Shape(o).Where(h => !h.Mid).ToList();
        if (EditHandles.Nearest(handles.Select(h => h.Screen).ToList(), screen) is not (var i and >= 0)) return null;
        var (kind, index, _, _) = handles[i];
        var pts = Custom(o, kind)!;
        return pts.Count <= 3 ? (null, true) : (SetShape(o, kind, pts.Where((_, k) => k != index)), false);
    }

    /// <summary>無くなった頂点を選択から外す</summary>
    public void Validate(PlacedObject? o)
    {
        if (SelectedPoint is { } p && !(o != null && Custom(o, p.Kind)?.Count > p.Index)) SelectedPoint = null;
    }

    /// <summary>選んだオブジェクト o のつまみを描く</summary>
    public void Draw(DrawingContext ctx, MapProject project, PlacedObject? o)
    {
        if (o == null) return;
        if (Model(project, o) is { } image) models.Draw(ctx, o, image);
        if (View(project, o) is { } view)
            foreach (var half in view.Half)
            {
                var r = ViewRect(o, view.Info, half);
                ctx.DrawRectangle(ViewFill, new Pen(ViewLine, 2), r);
                foreach (var corner in Corners(r)) EditHandles.Vertex(ctx, corner, false);
            }
        foreach (var (kind, i, p, mid) in Shape(o))
            if (mid) EditHandles.Midpoint(ctx, p);
            else EditHandles.Vertex(ctx, p, SelectedPoint == (kind, i));
    }

    /// <summary>置いた 3D モデルの、画像の四角（3D モデルでなければ null）</summary>
    Rect? Model(MapProject project, PlacedObject o) => o.Model != null && ObjectInfo.Of(project, o) is { } info ? Rect(info) : null;

    // ---- カスタムの形

    static ObjectShapeSpec? ShapeOf(PlacedObject o, string kind) => kind == "shadow" ? o.Shadow : o.Collider;

    /// <summary>カスタムにした形の点（基準点から）。カスタムでなければ null</summary>
    static List<RoomPoint>? Custom(PlacedObject o, string kind) => ShapeOf(o, kind) is { Use: ObjectShapeUses.Custom, Points: { } pts } ? pts : null;

    /// <summary>カスタムの形の頂点・中点の、画面の位置</summary>
    IEnumerable<(string Kind, int Index, Point Screen, bool Mid)> Shape(PlacedObject o)
    {
        foreach (var kind in ShapeKinds)
        {
            if (Custom(o, kind) is not { } pts) continue;
            for (int i = 0; i < pts.Count; i++)
            {
                var m = Polyline.Middle(pts[i], pts[(i + 1) % pts.Count]);
                yield return (kind, i, toScreen(o.At.X + pts[i].X, o.At.Y + pts[i].Y), false);
                yield return (kind, i, toScreen(o.At.X + m.X, o.At.Y + m.Y), true);
            }
        }
    }

    // ---- カメラが写す範囲

    /// <summary>カメラが写す範囲の四角（マップにあるモニターの画面ごとに 1 つ。モニターがなければ、切り替える画面の物）。カメラでなければ null</summary>
    static (DeviceInfo Info, List<(double Width, double Height)> Half)? View(MapProject project, PlacedObject o)
    {
        if (o.Device != Devices.Camera || DeviceInfo.Of(project, o) is not { } info) return null;
        var screens = Devices.Placed(project).Where(d => d.Object.Device == Devices.Monitor).Select(d => d.Info.Screen).Distinct().ToList();
        return (info, (screens.Count == 0 ? [MonitorScreens.Switch] : screens).Select(info.ViewHalf).ToList());
    }

    Rect ViewRect(PlacedObject o, DeviceInfo info, (double Width, double Height) half)
    {
        double x = o.At.X + info.ViewOffset.X, y = o.At.Y + info.ViewOffset.Y;
        return new Rect(toScreen(x - half.Width, y + half.Height), toScreen(x + half.Width, y - half.Height));
    }

    static Point[] Corners(Rect r) => [r.TopLeft, r.TopRight, r.BottomRight, r.BottomLeft];

    /// <summary>写す範囲の角をドラッグすると大きさ、辺をドラッグすると中心が変わる</summary>
    ObjectGrab? PressView(MapProject project, PlacedObject o, Point screen, RoomPoint at)
    {
        if (View(project, o) is not { } view) return null;
        var info = view.Info;
        foreach (var half in view.Half)
        {
            var r = ViewRect(o, info, half);
            if (EditHandles.Nearest(Corners(r), screen) >= 0)
            {
                double aspect = half.Width / half.Height;
                RoomPoint center = new(o.At.X + info.ViewOffset.X, o.At.Y + info.ViewOffset.Y);
                return new("device.view.label",
                    (q, _) => SetView(o.Id, ("viewSize", Math.Clamp(Math.Round(Math.Max(Math.Abs(q.X - center.X) / aspect, Math.Abs(q.Y - center.Y)) * 20) / 20, 0.5, DeviceKind.MaxViewSize))));
            }
            if (!r.Inflate(LineReach).Contains(screen) || r.Deflate(LineReach).Contains(screen)) continue;
            return new("device.view.label",
                (q, mods) => SetView(o.Id, ("viewOffset", Value(PointSnap.OnGrid(info.ViewOffset.X + q.X - at.X, info.ViewOffset.Y + q.Y - at.Y, mods.HasFlag(KeyModifiers.Alt))))));
        }
        return null;
    }
}
