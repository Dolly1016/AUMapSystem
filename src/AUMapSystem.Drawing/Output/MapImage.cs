using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using AUMapSystem.Core;
using NetTopologySuite.Geometries;
using SkiaSharp;

namespace AUMapSystem.Drawing;

/// <summary>画像にする範囲（ワールド座標）</summary>
public sealed record WorldRect(double X0, double Y0, double X1, double Y1)
{
    public double Width => X1 - X0;
    public double Height => Y1 - Y0;
    public WorldRect Union(WorldRect o) => new(Math.Min(X0, o.X0), Math.Min(Y0, o.Y0), Math.Max(X1, o.X1), Math.Max(Y1, o.Y1));
    public WorldRect Grow(double d) => new(X0 - d, Y0 - d, X1 + d, Y1 + d);
}

/// <summary>画像に重ねて出す物</summary>
[Flags]
public enum MapOverlays { None = 0, Colliders = 1, Rooms = 2, Doors = 4, Names = 8, Vertices = 16, Spawn = 32, Grid = 64 }

/// <summary>画像に描くマップの部分</summary>
[Flags]
public enum MapParts { Ground = 1, Backgrounds = 2, Buildings = 4, Scenery = 8, All = Ground | Backgrounds | Buildings | Scenery }

/// <summary>一緒に動く物ごとに分けた、マップの画像 1 枚か、景色 1 つ（奥から）。Parallax は、カメラに合わせてずらす割合</summary>
public sealed record MapLayer(Rgba8Image? Image, WorldRect Rect, ParallaxShift? Parallax, SceneryOutput? Scenery);

/// <summary>
/// 生成した物を 1 枚の画像に重ねる（ゲームと同じ前後関係: z の大きい物から）。確かめるための画像で、ゲームでは使わない。
/// 画素の位置は (x − X0) × ppu、(Y1 − y) × ppu
/// </summary>
public sealed class MapImage
{
    /// <summary>何も無い所の色（マップの背景色を決めていないとき）</summary>
    static readonly SKColor Outside = new(0x20, 0x25, 0x2B);
    /// <summary>地面は、いちばん奥の景色より手前、ほかの物より奥</summary>
    const double GroundZ = 40;
    /// <summary>除染室の煙の z（プラグインと同じ）</summary>
    const double SmokeZ = -1;
    static readonly SKColor Ground = new(0x4A, 0x52, 0x5C);
    static readonly SKTypeface Face = SKFontManager.Default.MatchCharacter('あ') ?? SKTypeface.Default;

    readonly MapProject project;
    readonly MapBuildResult result;
    readonly GameData game;
    /// <summary>描く物（隠した物を除く）</summary>
    readonly List<BuiltObject> objects;
    readonly IReadOnlySet<string>? hidden;
    WorldRect view;
    double ppu;
    SKCanvas canvas;
    /// <summary>カメラの位置。null なら、背景をずらさない</summary>
    readonly WorldPoint? camera;
    /// <summary>動く物を描く時刻（秒）。null なら、動かないときの姿</summary>
    readonly double? time;
    /// <summary>除染中の姿を描く（除染中だけ表示する物と、煙）</summary>
    readonly bool washing;

    MapImage(MapProject project, MapBuildResult result, GameData game, WorldRect view, double ppu, SKCanvas canvas, IReadOnlySet<string>? hidden, double? time, WorldPoint? camera, bool washing = false)
    {
        this.camera = camera;
        this.washing = washing;
        this.time = time;
        this.hidden = hidden;
        objects = result.Objects.Where(o => hidden?.Contains(o.Id) != true).ToList();
        (this.project, this.result, this.game, this.view, this.ppu, this.canvas) = (project, result, game, view, ppu, canvas);
    }

    /// <summary>建物の画像の範囲（出力の無い建物は null）</summary>
    public static WorldRect? BoundsOf(MapBuildResult result, string building) =>
        result.Objects.FirstOrDefault(o => o.Id == building) is { } o ? Bounds(o.Output) : null;

    static IEnumerable<JsonObject> OutdoorObjects(JsonObject output) => output["objects"]!.AsArray().OfType<JsonObject>();

    /// <summary>屋外のオブジェクトの画像と、ベント・移動装置の範囲</summary>
    static IEnumerable<WorldRect> OutdoorBounds(MapProject project, MapBuildResult result) =>
        result.Objects.Where(o => o.Kind == BuiltObject.Outdoor).SelectMany(o => OutdoorObjects(o.Output)).Select(o => ObjectBounds(result, o)).Concat(Devices.Vents(project).Where(v => v.Host.IsOutdoor).Select(v => new WorldRect(v.At.X, v.At.Y, v.At.X, v.At.Y).Grow(0.5)))
            .Concat(PlacedTransport.Usable(project).Select(t => TransportShapes.Bounds(t) is var b ? new WorldRect(b.X0, b.Y0, b.X1, b.Y1) : null!));

    static WorldRect ObjectBounds(MapBuildResult result, JsonObject o)
    {
        var image = result.ObjectImages[(string)o["image"]!];
        var (w, h) = image.Pack.ImageSize(image.Inner)!.Value;
        var ((x, y), (px, py), scale) = (Point(o["at"]!), Point(o["pivot"]!), 1 / o["ppu"]!.GetValue<double>());
        return new WorldRect(x - px * w * scale, y - py * h * scale, x + (1 - px) * w * scale, y + (1 - py) * h * scale);
    }

    /// <summary>既定の範囲: すべての建物とスポーン地点と屋外のオブジェクト（建物が無ければ地面）</summary>
    public static WorldRect DefaultView(MapProject project, MapBuildResult result)
    {
        var buildings = result.Objects.Where(o => o.Kind == BuiltObject.Room).Select(o => Bounds(o.Output)).ToList();
        if (buildings.Count == 0) return project.Map.Ground?.Rect is { } g ? new WorldRect(g[0], g[1], g[2], g[3]) : new WorldRect(-15, -10, 15, 10);
        double r = Spawns.Radius(project.Map);
        var spawns = new[] { Spawns.Initial(project.Map), Spawns.Meeting(project.Map) }.Select(p => new WorldRect(p.X, p.Y, p.X, p.Y).Grow(r));
        return buildings.Concat(spawns).Concat(OutdoorBounds(project, result)).Aggregate((a, b) => a.Union(b)).Grow(0.5);
    }

    /// <summary>描く物がすべて入る範囲: 地面・背景・建物・スポーン地点（この外は、何も無い所の色だけ）</summary>
    public static WorldRect WholeView(MapProject project, MapBuildResult result)
    {
        var view = DefaultView(project, result);
        if (result.Manifest["ground"]?["rect"]?.AsArray().Select(v => v!.GetValue<double>()).ToArray() is { } g) view = view.Union(new WorldRect(g[0], g[1], g[2], g[3]));
        return result.Objects.Where(o => o.Kind != BuiltObject.Outdoor).Select(o => o.Kind == BuiltObject.Mesh ? MeshBounds(o.Output) : Bounds(o.Output)).OfType<WorldRect>().Aggregate(view, (a, b) => a.Union(b));
    }

    internal static WorldRect? MeshBounds(JsonObject o)
    {
        var points = o["parts"]!.AsArray().SelectMany(p => p!["vertices"]!.AsArray()).Select(v => Point(v!)).ToList();
        return points.Count == 0 ? null : new WorldRect(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
    }

    internal static WorldRect Bounds(JsonObject o)
    {
        var (x, y) = Point(o["min"]!);
        var (w, h) = Point(o["size"]!);
        return new WorldRect(x, y, x + w, y + h);
    }

    internal static (double X, double Y) Point(JsonNode n) => (n[0]!.GetValue<double>(), n[1]!.GetValue<double>());

    /// <summary>地面を描かなければ、何も無い所は透明。hidden は描かない物（BuiltObject.Id）</summary>
    public static Rgba8Image Draw(MapProject project, MapBuildResult result, GameData game, WorldRect view, double ppu, MapOverlays overlays, MapParts parts = MapParts.All, IReadOnlySet<string>? hidden = null, double? time = null, WorldPoint? camera = null, bool washing = false, Viewer? viewer = null)
    {
        int w = Math.Max(1, (int)Math.Round(view.Width * ppu)), h = Math.Max(1, (int)Math.Round(view.Height * ppu));
        using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            var image = new MapImage(project, result, game, view, ppu, canvas, hidden, time, camera, washing);
            image.DrawScene(parts);
            if (viewer != null) image.DrawDarkness(viewer);
            image.DrawOverlays(overlays);
        }
        var bytes = new byte[w * h * 4];
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try { bitmap.PeekPixels().ReadPixels(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul), pin.AddrOfPinnedObject(), w * 4); }
        finally { pin.Free(); }
        return new Rgba8Image(w, h, bytes);
    }

    /// <summary>
    /// 一緒に動く物ごとに分けた画像と景色（奥から。動かして見るため）。何も無い所は透明。
    /// 動かない物は view の範囲、パララックスのある物は、その物の範囲を描く
    /// </summary>
    public static List<MapLayer> Layers(MapProject project, MapBuildResult result, GameData game, WorldRect view, double ppu, IReadOnlySet<string>? hidden = null)
    {
        var image = new MapImage(project, result, game, view, ppu, null!, hidden, null, null);
        var layers = new List<MapLayer>();
        var still = new List<Item>();
        void Flush()
        {
            if (still.Count > 0) layers.Add(new MapLayer(image.Picture(still, view, ppu), view, null, null));
            still.Clear();
        }
        foreach (var item in image.Items(MapParts.All))
        {
            if (item.Scenery == null && item.Parallax == null) { still.Add(item); continue; }
            Flush();
            if (item.Scenery is { } s) { layers.Add(new MapLayer(null, view, null, s)); continue; }
            var r = item.Bounds!.Grow(0.05);
            layers.Add(new MapLayer(image.Picture([item], r, Math.Min(ppu, LayerPixels / Math.Max(r.Width, r.Height))), r, item.Parallax, null));
        }
        Flush();
        return layers;
    }
    const double LayerPixels = 4096;

    Rgba8Image Picture(List<Item> items, WorldRect view, double ppu)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(Math.Max(1, (int)Math.Round(view.Width * ppu)), Math.Max(1, (int)Math.Round(view.Height * ppu)), SKColorType.Rgba8888, SKAlphaType.Premul));
        using var target = new SKCanvas(bitmap);
        (this.view, this.ppu, canvas) = (view, ppu, target);
        canvas.Clear(SKColors.Transparent);
        foreach (var item in items) item.Draw();
        return SceneryBuilder.Read(bitmap);
    }

    /// <summary>viewer から見えない所を暗くする</summary>
    void DrawDarkness(Viewer viewer)
    {
        using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
        path.AddRect(Rect(view));
        path.AddPoly(viewer.Visible(result).Select(p => At(p.X, p.Y)).ToArray(), true);
        using var dark = new SKPaint { Color = new SKColor(0, 0, 0, 200), IsAntialias = true };
        canvas.DrawPath(path, dark);
        using var mark = new SKPaint { Color = viewer.Impostor ? new SKColor(0xE8, 0x40, 0x40) : new SKColor(0xFF, 0xD6, 0x5A), IsAntialias = true };
        canvas.DrawCircle(At(viewer.At.X, viewer.At.Y), (float)(0.12 * ppu), mark);
    }

    SKPoint At(double x, double y) => new((float)((x - view.X0) * ppu), (float)((view.Y1 - y) * ppu));
    SKRect Rect(double x0, double y0, double x1, double y1) { var a = At(x0, y1); var b = At(x1, y0); return new SKRect(a.X, a.Y, b.X, b.Y); }

    // ---------------------------------------------------------------- マップ

    void DrawScene(MapParts parts)
    {
        bool ground = parts.HasFlag(MapParts.Ground);
        canvas.Clear(ground ? Sky : SKColors.Transparent);
        foreach (var item in Items(parts))
        {
            if (item.Scenery is { } s) { DrawScenery(s); continue; }
            canvas.Save();
            if (item.Parallax is { } p && camera is { } c) canvas.Translate((float)(p.X(c.X) * ppu), (float)(-p.Y(c.Y) * ppu));
            item.Draw();
            canvas.Restore();
        }
    }

    /// <summary>粒を描く。プレイヤーの手前の物は、時刻を決めたときだけ（動かないときの姿では、マップが見えなくなるので描かない）</summary>
    void DrawScenery(SceneryOutput s)
    {
        if (s.Place == SceneryPlaces.Front && time == null) return;
        var at = camera ?? new WorldPoint((view.X0 + view.X1) / 2, (view.Y0 + view.Y1) / 2);
        if (s.HideIndoors && camera != null && SceneryField.Inside(Indoors(result.Manifest), at.X, at.Y)) return;
        var items = new List<SceneryItem>();
        s.Field.Place(time ?? 0, at.X, at.Y, view.X0, view.Y0, view.X1, view.Y1, items);
        var sheet = result.SceneryImages[s.Image];
        var tinted = s.Colors.Select(c => SceneryBuilder.Image(SceneryBuilder.Tint(sheet, c))).ToList();
        using var paint = new SKPaint();
        foreach (var x in items)
        {
            var cell = s.Cells[x.Image];
            double w = cell.W * x.Size / 2, h = cell.H * x.Size / 2;
            var to = Rect(x.X - w, x.Y - h, x.X + w, x.Y + h);
            paint.Color = SKColors.White.WithAlpha((byte)Math.Round(Math.Clamp(x.Alpha, 0, 1) * 255));
            canvas.Save();
            if (x.FlipX) canvas.Scale(-1, 1, to.MidX, to.MidY);
            canvas.DrawImage(tinted[x.Color], new SKRect((float)(cell.X0 * sheet.Width), (float)(cell.Y0 * sheet.Height), (float)(cell.X1 * sheet.Width), (float)(cell.Y1 * sheet.Height)), to,
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
            canvas.Restore();
        }
        foreach (var t in tinted) t.Dispose();
    }

    /// <summary>目録の、建物の中の範囲</summary>
    public static List<double[]> Indoors(JsonObject manifest) =>
        manifest["scenery"]?["indoors"]?.AsArray().Select(r => r!.AsArray().Select(v => v!.GetValue<double>()).ToArray()).ToList() ?? [];

    /// <summary>何も無い所の色</summary>
    SKColor Sky => project.Map.BackgroundColor is { } color ? Color(color) : Outside;

    /// <summary>描く物 1 つ。Bounds は、パララックスのある物の範囲</summary>
    sealed record Item(double Z, Action Draw, ParallaxShift? Parallax = null, WorldRect? Bounds = null, SceneryOutput? Scenery = null);

    /// <summary>描く物を、奥から</summary>
    List<Item> Items(MapParts parts)
    {
        var items = new List<Item>();
        void Add(double z, Action draw) => items.Add(new Item(z, draw));
        if (parts.HasFlag(MapParts.Ground)) Add(GroundZ, DrawGround);
        if (parts.HasFlag(MapParts.Scenery))
            items.AddRange((result.Manifest["scenery"]?["items"]?.AsArray().OfType<JsonObject>() ?? []).Select(SceneryOutput.Read).Where(s => hidden?.Contains(s.Id) != true)
                .Select(s => new Item(s.Z, () => { }, Scenery: s)));
        foreach (var o in objects.Where(o => parts.HasFlag(o.Kind == BuiltObject.Mesh ? MapParts.Backgrounds : MapParts.Buildings)))
        {
            var output = o.Output;
            double z = output["z"]?.GetValue<double>() ?? MapBuilder.ZBase;
            if (o.Kind == BuiltObject.Mesh)
            {
                items.Add(new Item(z, () => DrawMesh(output), output["parallax"] is { } by ? ParallaxOutput.Read(by) : null, MeshBounds(output)));
                continue;
            }
            if (o.Kind == BuiltObject.Outdoor)
            {
                foreach (var x in OutdoorObjects(output).Where(x => hidden?.Contains((string)x["id"]!) != true)) AddObject(items, x);
                continue;
            }
            if (o.Image != null) Add(z, () => DrawPicture(o.Image, Rect(Bounds(output))));
            for (int i = 0; i < (output["doors"]?.AsArray().Count ?? 0); i++)
            {
                int index = i;
                Add(Point(output["doors"]![i]!["center"]!).Y / 1000, () => DrawDoor(output, index));
            }
            foreach (var x in output["objects"]?.AsArray().OfType<JsonObject>() ?? []) AddObject(items, x);
        }
        if (parts.HasFlag(MapParts.Buildings) && Devices.Image(project.Map, Devices.Vent) is { } vent)
        {
            var image = Png.Decode(vent.Pack.Read((string)vent.Def["image"]!)!);
            var (px, py) = Point(vent.Def["pivot"]!);
            var placed = Devices.Vents(project).ToList();   // 出力の番号の順
            foreach (var v in (result.Manifest["vents"]?["items"]?.AsArray().OfType<JsonObject>() ?? []).Where(v => placed[(int)v["id"]!] is var p && hidden?.Contains(p.Host.Building ?? p.Object.Id) != true))
                Add(v["z"]!.GetValue<double>(), () => { var (x, y) = Point(v["at"]!); DrawAt(image, x, y, px, py, vent.Def["ppu"]!.GetValue<double>()); });
        }
        if (washing && parts.HasFlag(MapParts.Buildings))
        {
            var (pack, def) = GameAssets.DecontaminationSmoke;
            var texture = pack.Read((string)def["image"]!)!;
            foreach (var at in (result.Manifest["doorSystems"]?["decontaminations"]?.AsArray() ?? []).SelectMany(d => d!["sprays"]!.AsArray()).Select(p => Point(p!)))
                Add(SmokeZ, () => ParticlePainter.Draw(canvas, ParticleSpec.Of(def)!, texture, time ?? ParticleSpec.StillTime, At(at.X, at.Y), ppu));
        }
        if (parts.HasFlag(MapParts.Buildings))
            foreach (var piece in PlacedTransport.Usable(project).Where(t => hidden?.Contains(t.Spec.Id) != true).SelectMany(TransportShapes.Pieces)) Add(piece.Z, () => DrawTransport(piece));
        return items.OrderByDescending(i => i.Z).ToList();   // z の大きい方が奥
    }

    SKRect Rect(WorldRect r) => Rect(r.X0, r.Y0, r.X1, r.Y1);

    void DrawGround()
    {
        if (result.Manifest["ground"] is not { } ground) return;
        var r = ground["rect"]!.AsArray().Select(v => v!.GetValue<double>()).ToArray();
        if (ground.AsObject().TryGetPropertyValue("floor", out var floor) && floor == null) return;
        var colors = ground["floor"]?["colors"]?.AsArray().Select(c => Color(c!.GetValue<string>())).ToList() ?? [];
        using var paint = new SKPaint { Color = colors.Count > 0 ? colors[0] : Ground };
        canvas.DrawRect(Rect(r[0], r[1], r[2], r[3]), paint);
        if (colors.Count < 2 || ground["floor"]!["tile"]!.GetValue<double>() is not (var tile and > 0) || tile * ppu < 2) return;
        paint.Color = colors[1];
        for (int i = 0; r[0] + i * tile < r[2]; i++)
            for (int j = (i + 1) % 2; r[1] + j * tile < r[3]; j += 2)
                canvas.DrawRect(Rect(r[0] + i * tile, r[1] + j * tile, Math.Min(r[0] + (i + 1) * tile, r[2]), Math.Min(r[1] + (j + 1) * tile, r[3])), paint);
    }

    static SKColor Color(string text)
    {
        var c = MapColor.Parse(text, AssetThemes.DefaultCap).Select(v => (byte)Math.Round(Math.Clamp(v, 0f, 1f) * 255)).ToArray();
        return new SKColor(c[0], c[1], c[2], c[3]);
    }

    void DrawMesh(JsonObject output)
    {
        foreach (var part in output["parts"]!.AsArray())
        {
            var points = part!["vertices"]!.AsArray().Select(v => { var (x, y) = Point(v!); return At(x, y); }).ToArray();
            var triangles = part["triangles"]!.AsArray().Select(i => points[i!.GetValue<int>()]).ToArray();
            using var paint = new SKPaint { Color = Color(part["color"]!.GetValue<string>()) };
            using var path = new SKPath { FillType = SKPathFillType.Winding };
            for (int i = 0; i + 2 < triangles.Length; i += 3) path.AddPoly([triangles[i], triangles[i + 1], triangles[i + 2]], true);
            canvas.DrawPath(path, paint);   // 三角形の間に線が出ないように、ぼかさず 1 つの形で塗る
        }
    }

    void DrawPicture(Rgba8Image image, SKRect to, bool flipX = false, bool flipY = false)
    {
        var info = new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        var pin = GCHandle.Alloc(image.Data, GCHandleType.Pinned);
        try
        {
            using var sk = SKImage.FromPixelCopy(info, pin.AddrOfPinnedObject());
            canvas.Save();
            canvas.Scale(flipX ? -1 : 1, flipY ? -1 : 1, to.MidX, to.MidY);
            canvas.DrawImage(sk, to, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            canvas.Restore();
        }
        finally { pin.Free(); }
    }

    /// <summary>ドア（閉じた画像）</summary>
    void DrawDoor(JsonObject output, int index)
    {
        if (DoorSprites.Place(output, index, game, closed: true) is { } p) DrawPicture(Png.Load(p.Sprite.Image), Rect(p.Left, p.Bottom, p.Right, p.Top), p.FlipX, p.FlipY);
    }

    void AddObject(List<Item> items, JsonObject o)
    {
        if (o["decontaminating"] != null && !washing) return;   // いつもは見えない
        double z = o["z"]!.GetValue<double>();
        if (ParticleSpec.Of(o) is { } particles)
        {
            var (x, y) = Point(o["at"]!);
            var picture = result.ObjectImages[(string)o["image"]!];
            items.Add(new Item(z, () => ParticlePainter.Draw(canvas, particles, picture.Read()!, time ?? ParticleSpec.StillTime, At(x, y), ppu)));
            return;
        }
        var parallax = o["parallax"] is { } by ? ParallaxOutput.Read(by) : null;
        var bounds = parallax == null ? null : ObjectBounds(result, o);
        if (time is not { } now || o["motion"] is not JsonObject motion) { items.Add(new Item(z, () => DrawObject(o, null), parallax, bounds)); return; }
        var state = MotionOutput.Read(motion).At(now);
        if (state.Frame >= 0) items.Add(new Item(motion["depth"]?.GetValue<bool>() == true ? z + state.Y / 1000 : z, () => DrawObject(o, state), parallax, bounds));
    }

    void DrawObject(JsonObject o, MotionState? state)
    {
        var picture = result.ObjectImages[(state is { } s && o["motion"]!["frames"]?[s.Frame] is { } frame ? frame : o["image"]!).GetValue<string>()];
        if (picture.Read() is not { } bytes) return;
        var image = Png.Decode(bytes);
        var (x, y) = Point(o["at"]!);
        var (px, py) = Point(o["pivot"]!);
        double scale = o["ppu"]!.GetValue<double>();
        if (state is not { } m) { DrawAt(image, x, y, px, py, scale); return; }
        (x, y) = (x + m.X, y + m.Y + m.Lift);
        var at = At(x, y);
        canvas.Save();
        canvas.RotateDegrees((float)-m.Angle, at.X, at.Y);
        canvas.Scale((float)m.Scale, (float)m.Scale, at.X, at.Y);
        using var fade = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(m.Alpha * 255)) };
        canvas.SaveLayer(fade);
        DrawAt(image, x, y, px, py, scale);
        canvas.Restore();
        canvas.Restore();
    }

    void DrawTransport(TransportPiece piece)
    {
        var image = TransportPictures.Of(piece, game);
        if (piece.To is { } to)
        {
            // ワイヤは、細い画像を長さの分だけくり返す
            var (a, b) = (At(piece.At.X, piece.At.Y), At(to.X, to.Y));
            float pixel = (float)(piece.Sprite.Pixel * ppu), width = Math.Max(1, image.Height * pixel);
            var pin = GCHandle.Alloc(image.Data, GCHandleType.Pinned);
            try
            {
                using var sk = SKImage.FromPixelCopy(new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul), pin.AddrOfPinnedObject());
                using var shader = sk.ToShader(SKShaderTileMode.Repeat, SKShaderTileMode.Clamp, new SKSamplingOptions(SKFilterMode.Linear), SKMatrix.CreateScale(pixel, width / image.Height));
                using var paint = new SKPaint { Shader = shader, IsAntialias = true };
                canvas.Save();
                canvas.Translate(a.X, a.Y);
                canvas.RotateRadians(MathF.Atan2(b.Y - a.Y, b.X - a.X));
                canvas.Translate(0, -width / 2);
                canvas.DrawRect(0, 0, SKPoint.Distance(a, b), width, paint);
                canvas.Restore();
            }
            finally { pin.Free(); }
            return;
        }
        var r = piece.Bounds!.Value;
        DrawPicture(image, Rect(r.X0, r.Y0, r.X1, r.Y1), piece.ScaleX < 0);
    }

    void DrawAt(Rgba8Image image, double x, double y, double px, double py, double ppu)
    {
        double scale = 1 / ppu, w = image.Width * scale, h = image.Height * scale;
        DrawPicture(image, Rect(x - px * w, y - py * h, x + (1 - px) * w, y + (1 - py) * h));
    }

    // ---------------------------------------------------------------- 重ねて出す物

    void DrawOverlays(MapOverlays show)
    {
        if (show.HasFlag(MapOverlays.Rooms)) DrawRooms();
        if (show.HasFlag(MapOverlays.Grid)) DrawGrid();
        if (show.HasFlag(MapOverlays.Colliders)) DrawColliders();
        if (show.HasFlag(MapOverlays.Spawn)) DrawSpawns();
        if (show.HasFlag(MapOverlays.Doors)) DrawDoorNames();
        if (show.HasFlag(MapOverlays.Vertices)) DrawVertices();
        if (show.HasFlag(MapOverlays.Names))
            foreach (var o in objects.Where(o => o.Kind == BuiltObject.Room))
            {
                var r = Bounds(o.Output);
                Label(Named.BuildingLabel(project, o.Id), (r.X0 + r.X1) / 2, (r.Y0 + r.Y1) / 2, 16, SKColors.White);
            }
    }

    void Label(string text, double x, double y, float size, SKColor color) => Label(canvas, text, At(x, y), size, color);

    /// <summary>縁取りした文字を、p を中心に書く</summary>
    internal static void Label(SKCanvas canvas, string text, SKPoint p, float size, SKColor color)
    {
        using var font = new SKFont(Face, size);
        using var halo = new SKPaint { Color = new SKColor(0, 0, 0, 220), IsStroke = true, StrokeWidth = 4, IsAntialias = true, StrokeJoin = SKStrokeJoin.Round };
        using var fill = new SKPaint { Color = color, IsAntialias = true };
        p.Y += size / 3;
        canvas.DrawText(text, p, SKTextAlign.Center, font, halo);
        canvas.DrawText(text, p, SKTextAlign.Center, font, fill);
    }

    void DrawRooms()
    {
        var hues = new Dictionary<string, SKColor>();
        foreach (var piece in result.RoomPieces)
        {
            if (piece.RoomId == null) continue;
            if (!hues.TryGetValue(piece.RoomId, out var color)) hues[piece.RoomId] = color = SKColor.FromHsv(hues.Count * 137.5f % 360, 70, 100, 90);
            using var paint = new SKPaint { Color = color, IsAntialias = true };
            using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
            foreach (var poly in AUMapSystem.Geometry.Shapes.Polys(piece.Shape))
                foreach (var ring in poly.InteriorRings.Prepend(poly.ExteriorRing)) path.AddPoly(ring.Coordinates.Select(c => At(c.X, c.Y)).ToArray(), true);
            canvas.DrawPath(path, paint);
        }
        foreach (var s in result.RoomShapes) Label($"{s.Room.DisplayName}（{s.Room.SystemType ?? "-"}）", s.LabelAt.X, s.LabelAt.Y, 14, new SKColor(0xFF, 0xF1, 0xA8));
    }

    void DrawColliders()
    {
        using var paint = new SKPaint { Color = new SKColor(0xFF, 0x3B, 0x30), IsStroke = true, StrokeWidth = 2, IsAntialias = true };
        foreach (var o in objects)
            foreach (var line in o.Output["walls"]?.AsArray() ?? [])
            {
                using var path = new SKPath();
                path.AddPoly(line!["points"]!.AsArray().Select(p => { var (x, y) = Point(p!); return At(x, y); }).ToArray(), false);
                canvas.DrawPath(path, paint);
            }
    }

    void DrawDoorNames()
    {
        foreach (var lb in project.Buildings.Values.Where(b => objects.Any(o => o.Id == b.Placement.Id)))
            foreach (var d in lb.Building.Doors ?? new())
                if (MapLayout.Anchor(project, lb.Building, d) is { } a) Label(d.DisplayName, a.X + lb.Origin.X, a.Y + lb.Origin.Y, 13, new SKColor(0x7F, 0xE3, 0xFF));
    }

    void DrawVertices()
    {
        using var paint = new SKPaint { Color = new SKColor(0x8B, 0xFF, 0x9A), IsAntialias = true };
        foreach (var lb in project.Buildings.Values)
            if (lb.Building.Outline.AsVertices() is { } o)
                foreach (var (v, i) in o.Vertices.Select((v, i) => (v, i)))
                {
                    var p = v.At.Place(lb.Origin);
                    canvas.DrawCircle(At(p.X, p.Y), 3, paint);
                    Label(v.Name == null ? $"#{i}" : $"#{i} {v.Name}", p.X, p.Y + 12 / ppu, 12, paint.Color);
                }
    }

    void DrawSpawns()
    {
        using var ring = new SKPaint { Color = new SKColor(0xFF, 0x7A, 0xE0), IsStroke = true, StrokeWidth = 2, IsAntialias = true };
        foreach (var (center, key) in new[] { (Spawns.Initial(project.Map), "spawn.initial"), (Spawns.Meeting(project.Map), "spawn.meeting") }.DistinctBy(x => x.Item1))
        {
            foreach (var p in Spawns.Positions(center, Spawns.Radius(project.Map), Spawns.MaxPlayers)) canvas.DrawCircle(At(p.X, p.Y), (float)(0.2 * ppu), ring);
            Label(UiText.T(key), center.X, center.Y, 13, ring.Color);
        }
    }

    /// <summary>1 単位ごとの線と、5 単位ごとの座標</summary>
    void DrawGrid()
    {
        using var thin = new SKPaint { Color = new SKColor(255, 255, 255, 40), StrokeWidth = 1 };
        using var thick = new SKPaint { Color = new SKColor(255, 255, 255, 110), StrokeWidth = 1 };
        void Lines(double from, double to, Action<int, SKPaint> draw)
        {
            for (int i = (int)Math.Ceiling(from); i <= to; i++)
                if (i % 5 == 0 || ppu >= 8) draw(i, i % 5 == 0 ? thick : thin);
        }
        Lines(view.X0, view.X1, (x, p) =>
        {
            canvas.DrawLine(At(x, view.Y0), At(x, view.Y1), p);
            if (x % 5 == 0) Label(x.ToString(CultureInfo.InvariantCulture), x, view.Y0 + 10 / ppu, 12, SKColors.White);
        });
        Lines(view.Y0, view.Y1, (y, p) =>
        {
            canvas.DrawLine(At(view.X0, y), At(view.X1, y), p);
            if (y % 5 == 0) Label(y.ToString(CultureInfo.InvariantCulture), view.X0 + 14 / ppu, y, 12, SKColors.White);
        });
    }
}
