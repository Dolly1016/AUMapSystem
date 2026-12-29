using AUMapSystem.Core;
using AUMapSystem.Imaging;

namespace AUMapSystem.Operations;

/// <summary>前面マスクを変える操作。object・edge・partition のどれか 1 つで、付ける物を指す（柵は、同じ設定で続く辺をまとめて変える）</summary>
public abstract record FrontMaskOperation : Operation
{
    /// <summary>置いてある建物。書かなければ屋外</summary>
    public string? Building { get; init; }
    public string? Object { get; init; }
    public string? Edge { get; init; }
    public int? Partition { get; init; }
    string label = "";
    protected override string LabelName(MapDraft draft) => label;

    protected FrontMaskOwner Owner(MapDraft draft)
    {
        if (new object?[] { Object, Edge, Partition }.Count(x => x != null) != 1 || Object == null && Building == null) throw new OperationException("op.error.frontMaskOwner");
        var host = draft.Host(Building);
        FrontMaskOwner owner;
        if (Object != null)
        {
            var o = draft.Object(host, Object);
            if (o.Device == Devices.Vent) throw new OperationException("op.error.frontMaskVent");
            owner = FrontMaskOwner.Of(host, o);
        }
        else if (Partition is { } p)
        {
            Indexed.At(host.Loaded!.Building.Interior?.Partitions, p);
            owner = FrontMaskOwner.OfPartition(host, p);
        }
        else
        {
            var b = host.Loaded!.Building;
            var edge = draft.Edge(b, Edge!);
            owner = FrontMaskOwner.OfEdge(host, MapDraft.Outline(b).Vertices.FindIndex(v => ReferenceEquals(v, edge)));
        }
        if (Object == null && owner.Railing == null) throw new OperationException("op.error.noRailing");
        label = owner.Label(draft.Project);
        return owner;
    }

    /// <summary>カスタムのマスク画像と、塗るレイヤー・重ねる所。まだ無ければ作る</summary>
    protected (string File, MaskImage Image, MaskImage.Layer Layer, MaskPlacement Placement) Open(MapDraft draft, BuildingImage? picture)
    {
        var owner = Owner(draft);
        if (owner.Mask?.Custom == null)
        {
            FrontMaskEdits.Put(draft, owner, Customized(draft, owner, picture));
            owner = Owner(draft);
        }
        var file = owner.Mask!.Custom!;
        var image = draft.MaskImage(file);
        var placement = owner.Place(draft.Project, image.Width, image.Height) ?? throw new OperationException("op.error.frontMaskImage", new { name = label });
        return (file, image, FrontMaskEdits.Layer(image), placement);
    }

    /// <summary>カスタムにした設定。前に塗った画像があれば、それを使う</summary>
    protected static FrontMask Customized(MapDraft draft, FrontMaskOwner owner, BuildingImage? picture) =>
        owner.Mask is { Image: { } image } before && draft.Files.Exists(image) ? before with { Use = ObjectShapeUses.Custom } : FrontMaskEdits.Create(draft, owner, picture);
}

[Operation("frontMask.set", "op.label.setFrontMask")]
public sealed record SetFrontMask : FrontMaskOperation
{
    /// <summary>asset / custom / none</summary>
    public required string Use { get; init; }
    public BuildingImage? Picture { get; init; }

    public override string? Apply(MapDraft draft)
    {
        if (!ObjectShapeUses.Known(Use)) throw new OperationException("op.error.badValue", new { path = "use" });
        var owner = Owner(draft);
        // 塗った画像は、使わなくしても残す（カスタムに戻すと、また使う）
        FrontMaskEdits.Put(draft, owner, Use == ObjectShapeUses.Custom ? Customized(draft, owner, Picture)
            : (owner.Mask ?? new()) with { Use = Use == ObjectShapeUses.Asset ? null : Use });
        return null;
    }
}

/// <summary>塗った所を描く位置</summary>
[Operation("frontMask.depth", "op.label.setFrontMaskDepth")]
public sealed record SetFrontMaskDepth : FrontMaskOperation
{
    /// <summary>front / just / at</summary>
    public required string Depth { get; init; }
    /// <summary>at の位置（建物の座標。屋外ならワールド）。書かなければ、ジャストの位置</summary>
    public double? Y { get; init; }

    public override string? Apply(MapDraft draft)
    {
        if (!FrontMaskDepths.Known(Depth)) throw new OperationException("op.error.badValue", new { path = "depth" });
        if (Y != null && Depth != FrontMaskDepths.At) throw new OperationException("op.error.badValue", new { path = "y" });
        var owner = Owner(draft);
        // オブジェクトは、動かしたときに付いて行くように、基準点からのずれで書く
        double? y = Depth == FrontMaskDepths.At ? Math.Round((Y ?? owner.JustY) - (owner.Object?.At.Y ?? 0), 4) : null;
        FrontMaskEdits.Put(draft, owner, (owner.Mask ?? new()) with { Depth = Depth == FrontMaskDepths.Front ? null : Depth, Y = y });
        return null;
    }
}

[Operation("frontMask.paint", "op.label.paintFrontMask")]
public sealed record PaintFrontMask : FrontMaskOperation
{
    public required List<RoomPoint> Points { get; init; }
    /// <summary>ブラシの直径（建物の座標の長さ）</summary>
    public required double Size { get; init; }
    public double? Hardness { get; init; }
    public double? Opacity { get; init; }
    public bool? Erase { get; init; }
    public BuildingImage? Picture { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var (file, image, layer, placement) = Open(draft, Picture);
        draft.SetImage(file, PaintMaskLayer.Stroke(image, layer, placement, Points, Size, Hardness, Opacity, Erase));
        return null;
    }
}

/// <summary>多角形の中を、すべて塗る（消す）</summary>
[Operation("frontMask.fill", "op.label.fillFrontMask")]
public sealed record FillFrontMask : FrontMaskOperation
{
    public required List<RoomPoint> Points { get; init; }
    public bool? Erase { get; init; }
    public BuildingImage? Picture { get; init; }

    public override string? Apply(MapDraft draft)
    {
        if (Points.Count < 3) throw new OperationException("op.error.badValue", new { path = "points" });
        var (file, image, layer, placement) = Open(draft, Picture);
        var ring = Points.Select(placement.Pixel).ToList();
        bool Inside(double x, double y)
        {
            bool inside = false;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
                if (ring[i].Y > y != ring[j].Y > y && x < ring[i].X + (y - ring[i].Y) / (ring[j].Y - ring[i].Y) * (ring[j].X - ring[i].X)) inside = !inside;
            return inside;
        }
        bool any = false;
        var filled = FrontMaskEdits.Fill(image, layer, (x, y, a) =>
        {
            if (!Inside(x + 0.5, y + 0.5)) return a;
            any = true;
            return (byte)(Erase == true ? 0 : 255);
        });
        if (!any) throw new OperationException("op.error.paintOutside", new { layer = layer.Name });
        draft.SetImage(file, filled);
        return null;
    }
}

[Operation("frontMask.import", "op.label.importFrontMask")]
public sealed record ImportFrontMask : FrontMaskOperation
{
    /// <summary>PSD（マップのディレクトリからの相対パスか絶対パス）。今のマスク画像と同じ範囲</summary>
    public required string File { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var (file, _, _, _) = Open(draft, null);
        byte[] bytes;
        try { bytes = System.IO.File.ReadAllBytes(draft.Files.FullPath(File)); }
        catch (Exception e) when (Faults.IsFile(e) || e is ArgumentException) { throw new OperationException("op.error.imageFile", new { file = File, message = e.Message }); }
        draft.SetImage(file, MapDraft.Open(bytes, File));
        return null;
    }
}
