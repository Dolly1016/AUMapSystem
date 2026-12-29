using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Imaging;

namespace AUMapSystem.Operations;

/// <summary>aumap-render building で描いた建物の画像。File は PNG（マップのディレクトリからの相対パスか絶対パス）、Rect は結果の rect</summary>
public sealed record BuildingImage
{
    /// <summary>PNG（マップのディレクトリからの相対パスか絶対パス）</summary>
    public string File { get; init; } = "";
    /// <summary>[左, 下, 右, 上]（建物の座標）</summary>
    public double[] Rect { get; init; } = [];

    internal Rgba8Image Read(MapDraft draft, double ppu)
    {
        Rgba8Image image;
        try { image = Png.Load(draft.Files.FullPath(File)); }
        catch (Exception e) when (Faults.IsUnreadable(e)) { throw new OperationException("op.error.imageFile", new { file = File, message = e.Message }); }
        bool fits = Rect.Length == 4 && Math.Abs((Rect[2] - Rect[0]) * ppu - image.Width) <= 1 && Math.Abs((Rect[3] - Rect[1]) * ppu - image.Height) <= 1;
        return fits ? image : throw new OperationException("op.error.imageRect", new { file = File, width = image.Width, height = image.Height, ppu });
    }
}

/// <summary>調整レイヤーの設定（maskLayer.set で変える所）</summary>
public sealed record MaskLayerSettings
{
    /// <summary>切り替えるバリエーションの名前（例: Shadow）</summary>
    public string? Dimension { get; init; }
    /// <summary>塗った所のバリエーションの値（例: On）</summary>
    public string? Value { get; init; }
    /// <summary>適用先（MaskTargets）。書かなければマスク画像の設定（それも無ければ、すべて）</summary>
    public List<string>? Targets { get; init; }
    /// <summary>適用する領域（領域の設定の ID か、部屋の UID）。書かなければマスク画像の設定（それも無ければ、建物全体）</summary>
    public List<string>? Regions { get; init; }

    public string LayerName => $"{Dimension}={Value}";

    /// <summary>マスク画像 mask のレイヤー name の設定</summary>
    public static MaskLayerSettings Of(Mask mask, string name)
    {
        var parts = name.Split('=');
        var own = mask.Layers?.FirstOrDefault(kv => Names.Same(kv.Key, name)).Value as JsonObject;
        static List<string>? List(JsonNode? n) => (n as JsonArray)?.Select(x => (string)x!).ToList();
        return new() { Dimension = parts[0].Trim(), Value = parts[^1].Trim(), Targets = List(own?["targets"]) ?? mask.Targets, Regions = List(own?["regions"]) ?? mask.Regions };
    }

    /// <summary>名前（UID や表示名）を確かめて、整えた物</summary>
    internal MaskLayerSettings Checked(MapDraft draft, Building b)
    {
        string Part(string? s, string key) => Texts.Clean(s) is { } t && !t.Contains('=') && !t.StartsWith('#') ? t : throw new OperationException("op.error.badValue", new { path = key });
        foreach (var t in Targets ?? [])
            if (!MaskTargets.All.Contains(t)) throw new OperationException("op.error.maskTarget", new { target = t, targets = string.Join("・", MaskTargets.All) });
        if (Targets is { Count: 0 }) throw new OperationException("op.error.badValue", new { path = "targets" });
        string Region(string r) => (b.Interior?.Regions?.Items ?? new()).FirstOrDefault(i => Names.Same(i.Id, r))?.Id ?? draft.Room(r).Id;
        return this with { Dimension = Part(Dimension, "dimension"), Value = Part(Value, "value"), Regions = Regions?.Select(Region).ToList() };
    }

    /// <summary>この設定を書いたマスク画像の設定。マスク画像の設定と同じ所は書かない。oldName のレイヤーの設定は消す</summary>
    internal Mask WriteTo(Mask mask, string? oldName)
    {
        var layers = mask.Layers?.DeepClone().AsObject() ?? new JsonObject();
        foreach (var key in layers.Select(kv => kv.Key).Where(k => oldName != null && Names.Same(k, oldName) || Names.Same(k, LayerName)).ToList()) layers.Remove(key);
        var own = new JsonObject();
        void Put(string key, List<string>? value, List<string>? common)
        {
            if (value != null && !value.SequenceEqual(common ?? [])) own[key] = new JsonArray(value.Select(v => (JsonNode)v).ToArray());
        }
        Put("targets", Targets, mask.Targets);
        Put("regions", Regions, mask.Regions);
        if (own.Count > 0) layers[LayerName] = own;
        return mask with { Layers = layers.Count > 0 ? layers : null };
    }
}

/// <summary>マスク画像の置き場所（建物の座標での左下）と、1 単位あたりの画素</summary>
/// <param name="FlipX">マスク画像を左右に反転して重ねる（反転したオブジェクトの前面マスク）</param>
public readonly record struct MaskPlacement(RoomPoint Origin, double Ppu, int Width, int Height, bool FlipX = false)
{
    /// <summary>基準の頂点が無ければ null</summary>
    public static MaskPlacement? Of(MapProject project, Building b, Mask mask, MaskImage image) =>
        MapDraft.Outline(b).Vertices.FirstOrDefault(v => Names.Same(v.Id, mask.Anchor.Vertex)) is { } v
            ? new(new RoomPoint(v.At.X + mask.Anchor.Offset.X, v.At.Y + mask.Anchor.Offset.Y), mask.Ppu ?? project.Map.Style?.Ppu ?? 100, image.Width, image.Height) : null;

    /// <summary>建物の座標 → マスク画像の画素の座標（右・下が正）</summary>
    public (double X, double Y) Pixel(RoomPoint p) => ((p.X - Origin.X) * Ppu is var x && FlipX ? Width - x : x, (Origin.Y + Height / Ppu - p.Y) * Ppu);

    /// <summary>建物の画像と同じ範囲の、新しいマスク画像と、その左下。範囲は picture と同じ（無ければ、輪郭の範囲に、壁の分のゆとりを足す）</summary>
    internal static (MaskImage Image, RoomPoint Origin) New(MapDraft draft, Building b, BuildingImage? picture)
    {
        const double Side = 1, Top = 3;
        double ppu = draft.Map.Style?.Ppu ?? 100;
        if (picture != null)
        {
            var drawn = picture.Read(draft, ppu);
            return (MaskImage.Create(drawn.Width, drawn.Height, drawn.Data), new RoomPoint(picture.Rect[0], picture.Rect[1]));
        }
        var points = AUMapSystem.Geometry.Curves.Flatten(MapDraft.Outline(b), 0.25 / ppu);
        var (x0, y0) = (points.Min(p => p.X) - Side, points.Min(p => p.Y) - Side);
        return (MaskImage.Create((int)Math.Ceiling((points.Max(p => p.X) + Side - x0) * ppu), (int)Math.Ceiling((points.Max(p => p.Y) + Top - y0) * ppu), null), new RoomPoint(x0, y0));
    }
}

/// <summary>マスク画像を変える操作。mask を省略すると、建物の最初の編集できるマスク画像</summary>
public abstract record MaskOperation : BuildingOperation
{
    public string? Mask { get; init; }
    protected string LayerLabel = "";
    protected override string LabelName(MapDraft draft) => LayerLabel;

    protected Mask? Find(MapDraft draft, Building b) => Mask != null ? draft.Mask(b, Mask) : b.Masks?.FirstOrDefault(m => MaskImage.CanEdit(m.Image));

    protected (Building Building, Mask Mask, MaskImage Image) Get(MapDraft draft)
    {
        var b = draft.RoomBuilding(Building);
        var mask = Find(draft, b) ?? throw new OperationException("op.error.noMask", new { building = b.DisplayName });
        return (b, mask, draft.MaskImage(mask));
    }

    /// <summary>調整レイヤー: 名前（"バリエーション=値"）か、"#番号"（調整レイヤーだけを、下から 0 で数える）</summary>
    protected static MaskImage.Layer Pick(MaskImage image, string selector)
    {
        var layers = image.Layers.Where(l => l.Adjusts).ToList();
        var found = selector.StartsWith('#') ? int.TryParse(selector[1..], out var i) && i >= 0 && i < layers.Count ? [layers[i]] : [] : layers.Where(l => Names.Same(l.Name, selector)).ToList();
        var names = string.Join(", ", layers.Select(l => l.Name));
        return found.Count switch
        {
            1 => found[0],
            0 => throw new OperationException("op.error.unknownLayer", new { name = selector, names }),
            _ => throw new OperationException("op.error.ambiguousLayer", new { name = selector }),
        };
    }

    protected static void CheckName(MaskImage image, string name, int? except)
    {
        if (image.Layers.Any(l => l.Key != except && Names.Same(l.Name, name))) throw new OperationException("BuildingEditSession.public.2", new { layerName = name });
    }

    protected static void Put(MapDraft draft, Building b, Mask before, Mask after) =>
        draft.Set(b with { Masks = b.Masks!.Select(m => ReferenceEquals(m, before) ? after : m).ToList() });
}

[Operation("maskLayer.add", "BuildingEditSession.public.3")]
public sealed record AddMaskLayer : MaskOperation
{
    public required string Dimension { get; init; }
    public required string Value { get; init; }
    public List<string>? Targets { get; init; }
    public List<string>? Regions { get; init; }
    public BuildingImage? Picture { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var b = draft.RoomBuilding(Building);
        var settings = new MaskLayerSettings { Dimension = Dimension, Value = Value, Targets = Targets, Regions = Regions }.Checked(draft, b);
        LayerLabel = settings.LayerName;
        if (Find(draft, b) is not { } mask)
        {
            (mask, var created) = Create(draft, b);
            draft.SetImage(mask.Image, created);
            draft.Set(b = b with { Masks = (b.Masks ?? new()).Append(mask).ToList() });
        }
        var image = draft.MaskImage(mask);
        CheckName(image, settings.LayerName, null);
        draft.SetImage(mask.Image, image.Add(settings.LayerName));
        Put(draft, b, mask, settings.WriteTo(mask, null));
        return null;
    }

    /// <summary>新しいマスク画像。最初の頂点を基準にする</summary>
    (Mask, MaskImage) Create(MapDraft draft, Building b)
    {
        var vertices = MapDraft.Outline(b).Vertices;
        var (image, (x0, y0)) = MaskPlacement.New(draft, b, Picture);
        var id = "paint";
        for (int i = 2; (b.Masks ?? new()).Any(m => Names.Same(m.Id, id)); i++) id = $"paint{i}";
        return (new Mask
        {
            Id = id, Image = draft.NewImageFile(ProjectFiles.MaskDir, b),
            Anchor = new MaskAnchor { Vertex = vertices[0].Id, Offset = new Offset(Texts.Round(x0 - vertices[0].At.X), Texts.Round(y0 - vertices[0].At.Y)) },
        }, image);
    }
}

[Operation("maskLayer.set", "BuildingEditSession.ConfigureMaskLayer.2")]
public sealed record SetMaskLayer : MaskOperation
{
    public required string Layer { get; init; }
    public required Patch<MaskLayerSettings> Set { get; init; }
    public List<string>? Clear { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var (b, mask, image) = Get(draft);
        var layer = Pick(image, Layer);
        var settings = Set.Apply(MaskLayerSettings.Of(mask, layer.Name), Clear).Checked(draft, b);
        LayerLabel = settings.LayerName;
        CheckName(image, settings.LayerName, layer.Key);
        if (settings.LayerName != layer.Name) draft.SetImage(mask.Image, image.Rename(layer.Key, settings.LayerName));
        Put(draft, b, mask, settings.WriteTo(mask, layer.Name));
        return null;
    }
}

[Operation("maskLayer.order", "BuildingEditSession.MoveMaskLayer.1")]
public sealed record OrderMaskLayer : MaskOperation
{
    public required string Layer { get; init; }
    public string? Before { get; init; }
    public string? After { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var (_, mask, image) = Get(draft);
        var (layer, target) = (Pick(image, Layer), Pick(image, ListEdits.Target(Before, After)));
        LayerLabel = layer.Name;
        draft.SetImage(mask.Image, image.Move(layer.Key, target.Key, Before != null));
        return null;
    }
}

[Operation("maskLayer.remove", "op.label.removeMaskLayer")]
public sealed record RemoveMaskLayer : MaskOperation
{
    public required string Layer { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var (b, mask, image) = Get(draft);
        var layer = Pick(image, Layer);
        LayerLabel = layer.Name;
        draft.SetImage(mask.Image, image.Remove(layer.Key));
        var layers = mask.Layers?.DeepClone().AsObject();
        if (layers?.Select(kv => kv.Key).FirstOrDefault(k => Names.Same(k, layer.Name)) is { } key) layers.Remove(key);
        Put(draft, b, mask, mask with { Layers = layers is { Count: > 0 } ? layers : null });
        return null;
    }
}

[Operation("maskLayer.paint", "BuildingEditSession.Label.1")]
public sealed record PaintMaskLayer : MaskOperation
{
    /// <summary>硬さを省略したとき</summary>
    public const double DefaultHardness = 0.96;

    public required string Layer { get; init; }
    public required List<RoomPoint> Points { get; init; }
    /// <summary>ブラシの直径（建物の座標の長さ）</summary>
    public required double Size { get; init; }
    public double? Hardness { get; init; }
    public double? Opacity { get; init; }
    public bool? Erase { get; init; }

    /// <summary>ブラシ（大きさは、マスク画像の画素）</summary>
    public static Brush Brush(MaskPlacement placement, double size, double? hardness, double? opacity, bool? erase) =>
        new(size * placement.Ppu, hardness ?? DefaultHardness, opacity ?? 1, erase == true);

    public override string? Apply(MapDraft draft)
    {
        var (b, mask, image) = Get(draft);
        var layer = Pick(image, Layer);
        LayerLabel = layer.Name;
        var placement = MaskPlacement.Of(draft.Project, b, mask, image) ?? throw new OperationException("op.error.unknownVertex", new { name = mask.Anchor.Vertex, building = b.DisplayName });
        draft.SetImage(mask.Image, Stroke(image, layer, placement, Points, Size, Hardness, Opacity, Erase));
        return null;
    }

    /// <summary>レイヤーに、ブラシで線を 1 本描いた画像</summary>
    internal static MaskImage Stroke(MaskImage image, MaskImage.Layer layer, MaskPlacement placement, List<RoomPoint> points, double size, double? hardness, double? opacity, bool? erase)
    {
        static bool Ratio(double? v) => v is null or >= 0 and <= 1;
        if (points.Count == 0) throw new OperationException("op.error.badValue", new { path = "points" });
        if (size is not (> 0 and <= 1000)) throw new OperationException("op.error.badValue", new { path = "size" });
        if (!Ratio(hardness)) throw new OperationException("op.error.badValue", new { path = "hardness" });
        if (!Ratio(opacity)) throw new OperationException("op.error.badValue", new { path = "opacity" });
        var stroke = new MaskStroke(layer.Pixels, Brush(placement, size, hardness, opacity, erase));
        bool painted = false;
        foreach (var p in points)
        {
            var (x, y) = placement.Pixel(p);
            painted |= stroke.LineTo(x, y) != null;
        }
        return painted ? image.Paint(layer.Key, stroke.Pixels) : throw new OperationException("op.error.paintOutside", new { layer = layer.Name });
    }
}

[Operation("mask.import", "op.label.importMask")]
public sealed record ImportMask : BuildingOperation
{
    public required string Mask { get; init; }
    /// <summary>PSD（マップのディレクトリからの相対パスか絶対パス）</summary>
    public required string File { get; init; }
    string name = "";
    protected override string LabelName(MapDraft draft) => name;

    public override string? Apply(MapDraft draft)
    {
        var b = draft.RoomBuilding(Building);
        name = b.DisplayName;
        var mask = draft.Mask(b, Mask);
        if (!MaskImage.CanEdit(mask.Image)) throw new OperationException("op.error.maskFormat", new { image = mask.Image });
        byte[] bytes;
        try { bytes = System.IO.File.ReadAllBytes(draft.Files.FullPath(File)); }
        catch (Exception e) when (Faults.IsFile(e) || e is ArgumentException) { throw new OperationException("op.error.imageFile", new { file = File, message = e.Message }); }
        draft.SetImage(mask.Image, MapDraft.Open(bytes, File));
        return null;
    }
}

[Operation("artwork.export", "BuildingEditSession.public.4")]
public sealed record ExportArtwork : BuildingOperation
{
    public required BuildingImage Picture { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var b = draft.RoomBuilding(Building);
        double ppu = b.Artwork?.Ppu ?? draft.Map.Style?.Ppu ?? 100;
        var image = Picture.Read(draft, ppu);
        var file = b.Artwork?.Image ?? draft.NewImageFile(ProjectFiles.ArtworkDir, b);
        try
        {
            var current = draft.Files.Read(file) is { } bytes && b.Artwork?.BottomLeft(b) is { } at ? ((byte[], RoomPoint)?)(bytes, at) : null;
            var (psd, corner) = ArtworkImage.Export(image, new RoomPoint(Picture.Rect[0], Picture.Rect[1]), ppu, current, file);
            draft.SetImage(file, new FileBytes(psd));
            draft.Set(b with { Artwork = new Artwork { Image = file, At = corner, Ppu = b.Artwork?.Ppu } });
        }
        catch (Exception e) when (MapDraft.Unreadable(e)) { throw new OperationException("op.error.imageFile", new { file, message = e.Message }); }
        return null;
    }
}
