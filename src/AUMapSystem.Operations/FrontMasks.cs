using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Imaging;

namespace AUMapSystem.Operations;

/// <summary>前面マスクを付ける物: オブジェクト 1 つ・ひと続きの柵（壁なしの辺）・領域の境界の柵の、どれか 1 つ</summary>
public sealed record FrontMaskOwner(ObjectHost Host, PlacedObject? Object, IReadOnlyList<int> Edges, int? Partition)
{
    Building Building => Host.Loaded!.Building;

    public Railing? Railing => Partition is { } p ? Building.Interior?.Partitions?[p].Railing : Edges.Count > 0 ? MapDraft.Outline(Building).Vertices[Edges[0]].Edge?.Railing : null;
    public FrontMask? Mask => Object != null ? Object.FrontMask : Railing?.FrontMask;

    /// <summary>塗った所を描く位置の y（建物の座標。位置を指定したときだけ）</summary>
    public double? DepthY => Mask is { Depth: FrontMaskDepths.At, Y: { } y } ? Object != null ? Math.Round(Object.At.Y + y, 4) : y : null;

    /// <summary>ジャストの位置の y: オブジェクトは基準点、柵は一番南の所</summary>
    public double JustY
    {
        get
        {
            if (Object != null) return Object.At.Y;
            if (Partition is { } p) return Building.Interior!.Partitions![p].Points.Min(q => q.Y);
            var vs = MapDraft.Outline(Building).Vertices;
            return Edges.Min(i => Math.Min(vs[i].At.Y, vs[(i + 1) % vs.Count].At.Y));
        }
    }

    /// <summary>画面に出す名前（オブジェクトの名前か、柵の種類）</summary>
    public string Label(MapProject project) => Object != null ? Named.ObjectLabel(project, Object) : AssetCatalog.Label(project, Railing!.Type);

    /// <summary>操作で、この物を指す引数</summary>
    public (string Key, JsonNode Value) Selector => Object != null ? ("object", Object.Id) : Partition is { } p ? ("partition", p) : ("edge", "#" + Edges[0]);

    public static FrontMaskOwner Of(ObjectHost host, PlacedObject o) => new(host, o, [], null);
    public static FrontMaskOwner OfPartition(ObjectHost host, int partition) => new(host, null, [], partition);

    /// <summary>辺 edge と、同じ設定の柵が続く辺（1 本の柵になる所）</summary>
    public static FrontMaskOwner OfEdge(ObjectHost host, int edge)
    {
        var vs = MapDraft.Outline(host.Loaded!.Building).Vertices;
        string? Key(int i) => vs[i].Edge?.Railing is { } r ? ModelJson.Write(r with { Images = null }) : null;
        var key = Key(edge);
        var run = new List<int> { edge };
        for (int i = (edge + 1) % vs.Count; i != edge && Key(i) == key; i = (i + 1) % vs.Count) run.Add(i);
        for (int i = (edge + vs.Count - 1) % vs.Count; !run.Contains(i) && Key(i) == key; i = (i + vs.Count - 1) % vs.Count) run.Insert(0, i);
        return new(host, null, run, null);
    }

    /// <summary>カスタムの前面マスクを持つ物（同じ画像を使う柵は 1 つにまとめる）</summary>
    public static IEnumerable<FrontMaskOwner> Custom(ObjectHost host)
    {
        IEnumerable<FrontMaskOwner> All()
        {
            foreach (var o in host.Objects) yield return Of(host, o);
            if (host.Loaded?.Building is not { } b || b.Outline.AsVertices() is not { } outline) yield break;
            for (int i = 0; i < outline.Vertices.Count; i++) if (outline.Vertices[i].Edge?.Railing?.FrontMask != null) yield return OfEdge(host, i);
            for (int i = 0; i < (b.Interior?.Partitions?.Count ?? 0); i++) if (b.Interior!.Partitions![i].Railing != null) yield return OfPartition(host, i);
        }
        return All().Where(o => o.Mask?.Custom != null).DistinctBy(o => ProjectFiles.Normalize(o.Mask!.Custom!).ToLowerInvariant());
    }

    /// <summary>マスク画像を重ねる所（建物の座標系。屋外ならワールド）。オブジェクトの画像が無ければ null</summary>
    public MaskPlacement? Place(MapProject project, int width, int height)
    {
        if (Object == null) return new(Mask?.At ?? default, Mask?.Ppu ?? project.Map.Style?.Ppu ?? 100, width, height);
        if (ObjectInfo.Of(project, Object) is not { } info || info.Pack.ImageSize(info.Image) is not var (w, h)) return null;
        var r = info.Rect(w, h);
        return new(new RoomPoint(r[0], r[1]), width / (r[2] - r[0]), width, height, info.FlipX);
    }
}

/// <summary>前面マスクの書き換え</summary>
static class FrontMaskEdits
{
    public static void Put(MapDraft draft, FrontMaskOwner owner, FrontMask? mask)
    {
        if (mask == new FrontMask()) mask = null;
        if (owner.Object is { } o)
        {
            draft.SetObjects(owner.Host, owner.Host.Objects.Select(x => ReferenceEquals(x, o) ? x with { FrontMask = mask } : x));
            return;
        }
        var b = owner.Host.Loaded!.Building;
        if (owner.Partition is { } p) draft.Set(Interiors.Partitions(b, b.Interior!.Partitions!.Select((x, i) => i == p ? x with { Railing = x.Railing! with { FrontMask = mask } } : x)));
        else draft.Set(VertexRules.With(b, MapDraft.Outline(b).Vertices.Select((v, i) => owner.Edges.Contains(i) ? v with { Edge = v.Edge! with { Railing = v.Edge.Railing! with { FrontMask = mask } } } : v)));
    }

    /// <summary>何も塗っていない（アセットにマスクがあれば、それを写した）、新しいマスク画像を作る</summary>
    public static FrontMask Create(MapDraft draft, FrontMaskOwner owner, BuildingImage? picture)
    {
        MaskImage image;
        RoomPoint? at = null;
        double? ppu = null;
        string folder = owner.Host.Building ?? "outdoor", name = $"front_{owner.Label(draft.Project)}";
        if (owner.Object is { } o)
        {
            var info = ObjectInfo.Of(draft.Project, o with { FrontMask = null });
            if (info == null || info.Pack.Read(info.Image) is not { } bytes) throw new OperationException("op.error.frontMaskImage", new { name = owner.Label(draft.Project) });
            var shown = Png.Decode(bytes);
            image = MaskImage.Create(shown.Width, shown.Height, shown.Data).Add(FrontMaskImage.LayerName);
            if (info.FrontMask is { Pack: { } pack, File: var usual } && pack.Read(usual) is { } given)
            {
                var from = FrontMaskImage.Open(given, usual);
                image = Fill(image, Layer(image), (x, y, _) => (byte)Math.Round(255 * from.At((x + 0.5) * from.Width / shown.Width, (y + 0.5) * from.Height / shown.Height)));
            }
        }
        else
        {
            (image, var origin) = MaskPlacement.New(draft, owner.Host.Loaded!.Building, picture);
            image = image.Add(FrontMaskImage.LayerName);
            (at, ppu) = (Texts.Round(origin), draft.Map.Style?.Ppu ?? 100);
        }
        var file = draft.NewImageFile(ProjectFiles.MaskDir, folder, name, ".psd");
        draft.SetImage(file, image);
        return new FrontMask { Use = ObjectShapeUses.Custom, Image = file, At = at, Ppu = ppu, Depth = owner.Mask?.Depth, Y = owner.Mask?.Y };
    }

    /// <summary>塗るレイヤー（マスクとして読む物の、一番上）</summary>
    public static MaskImage.Layer Layer(MaskImage image) =>
        image.Layers.LastOrDefault(FrontMaskImage.Marks) ?? throw new OperationException("op.error.unknownLayer", new { name = FrontMaskImage.LayerName, names = string.Join(", ", image.Layers.Select(l => l.Name)) });

    /// <summary>レイヤーの不透明度を、画素ごとに決め直す（value は、画素の x・y と今の不透明度から、新しい不透明度）</summary>
    public static MaskImage Fill(MaskImage image, MaskImage.Layer layer, Func<int, int, byte, byte> value)
    {
        var pixels = layer.Pixels.ToRgba();
        for (int i = 0; i < pixels.Length; i += 4)
            if (value(i / 4 % image.Width, i / 4 / image.Width, pixels[i + 3]) is var a && a != pixels[i + 3])
                (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (255, 255, 255, a);
        return image.Paint(layer.Key, PixelTiles.FromRgba(image.Width, image.Height, pixels));
    }

    /// <summary>複製した建物の前面マスク: 画像を、複製の別のファイルに写す（柵の物は、向きを変えるなら、TurnBuilding が別のファイルに書く）</summary>
    public static Building Copy(MapDraft draft, Building b, bool turned)
    {
        var copied = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        FrontMask? Of(FrontMask? m) => m?.Image is { } image ? m with { Image = copied.TryGetValue(image, out var done) ? done : copied[image] = File(draft, image, b.Id) } : m;
        Railing? Rail(Railing? r) => r?.FrontMask == null || turned ? r : r with { FrontMask = Of(r.FrontMask) };
        return b with
        {
            Objects = b.Objects?.Select(o => o.FrontMask == null ? o : o with { FrontMask = Of(o.FrontMask) }).ToList(),
            Outline = MapDraft.Outline(b) with { Vertices = MapDraft.Outline(b).Vertices.Select(v => v.Edge?.Railing?.FrontMask == null ? v : v with { Edge = v.Edge with { Railing = Rail(v.Edge.Railing) } }).ToList() },
            Interior = b.Interior?.Partitions is { } ps ? b.Interior with { Partitions = ps.Select(p => p.Railing?.FrontMask == null ? p : p with { Railing = Rail(p.Railing) }).ToList() } : b.Interior,
        };
    }

    public static FrontMask? Copy(MapDraft draft, string? building, PlacedObject o) =>
        o.FrontMask is { Image: { } image } m ? m with { Image = File(draft, image, building ?? "outdoor") } : o.FrontMask;

    static string File(MapDraft draft, string image, string folder)
    {
        if (draft.Files.Read(image) is not { } bytes) return image;
        var file = draft.NewImageFile(ProjectFiles.MaskDir, folder, Path.GetFileNameWithoutExtension(image), Path.GetExtension(image));
        draft.SetImage(file, new FileBytes(bytes));
        return file;
    }
}
