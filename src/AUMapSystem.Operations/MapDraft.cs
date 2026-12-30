using AUMapSystem.Core;
using AUMapSystem.Geometry;
using AUMapSystem.Imaging;

namespace AUMapSystem.Operations;

/// <summary>
/// 操作を続けて適用する途中のマップ。操作はこれを変え、最後に Changes で、書くファイルの中身にする（ファイルには触らない）。
/// 名前から建物・ドアなどを探すのもここ
/// </summary>
public sealed class MapDraft
{
    MapProject original;
    readonly Dictionary<string, LoadedBuilding> placed;
    readonly List<UnplacedBuilding> unplaced;
    readonly HashSet<string> changedFiles = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> deletedFiles = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>変えた画像（相対パス → 中身。書くときに、ファイルの形にする）</summary>
    readonly Dictionary<string, IFileDraft> images = new(StringComparer.OrdinalIgnoreCase);
    MapDocument map;
    MapProject? project;
    AssetDraft? assets;

    public MapDraft(MapProject project)
    {
        original = this.project = project;
        map = project.Map;
        placed = project.Buildings.ToDictionary(kv => kv.Key, kv => kv.Value);
        unplaced = project.Unplaced.ToList();
    }

    public MapDocument Map
    {
        get => map;
        set { map = value; project = null; }
    }

    /// <summary>ローカルアセットか、アセットプロジェクトの中身</summary>
    public AssetDraft Assets => assets ??= new AssetDraft(original, () => project = null);
    public bool IsAssetProject => original.IsAssetProject;

    /// <summary>今の状態のプロジェクト（建物の位置・接続も今の状態で決めた物）</summary>
    public MapProject Project => project ??= Current();

    /// <summary>操作が自動で直した所（結果に出す文章）</summary>
    public List<string> Notes { get; } = new();
    public void Note(string key, object? args = null) => Notes.Add(UiText.T(key, args));

    MapProject Current()
    {
        var files = Files;
        var from = assets == null ? original : original.WithAssets(files, assets.Info);
        return from.With(map, map.Buildings.Where(pl => placed.ContainsKey(pl.Id)).ToDictionary(pl => pl.Id, pl => new LoadedBuilding(pl, placed[pl.Id].Building)), unplaced.ToList(), files);
    }

    /// <summary>入力のファイルに、変えた画像とアセットを重ねた物（建物と .aumap の変更は入らない）</summary>
    public ProjectFiles Files
    {
        get
        {
            var files = assets == null ? original.Files : original.Files.With(assets.Changes);
            return images.Count == 0 ? files : files.With(images);
        }
    }

    // ---------------------------------------------------------------- アセットパック

    /// <summary>
    /// 使うアセットパックを変える（pack が null なら外す）。続く操作は、変えた後のアセットを指せる。
    /// 未配置の建物が使うアセットが無くなるなら断る（配置した建物とマップの分は、書いた後の検査で分かる）
    /// </summary>
    public void SetPack(string id, AssetPack? pack)
    {
        var packs = Project.Packs.SkipLast(1).ToList();
        int at = packs.FindIndex(p => Names.Same(p.Id, id));
        if (at >= 0)
        {
            var lost = packs[at].Items.Where(i => pack?.Find(i.Section, i.Uid) == null).Select(i => $"\"{packs[at].Id}/{i.Uid}\"").ToList();
            if (unplaced.FirstOrDefault(u => ModelJson.Write(u.Building) is var text && lost.Any(r => text.Contains(r, StringComparison.OrdinalIgnoreCase))) is { } user)
                throw new OperationException("op.error.packUsed", new { id, building = user.Building.DisplayName });
            packs.RemoveAt(at);
        }
        if (pack != null) packs.Insert(at < 0 ? packs.Count : at, pack);
        original = original.WithPacks(packs);
        project = null;
    }

    // ---------------------------------------------------------------- 建物

    IEnumerable<Building> AllBuildings => placed.Values.Select(b => b.Building).Concat(unplaced.Select(u => u.Building));

    public IEnumerable<string?> BuildingNames => AllBuildings.Select(b => b.Name);

    /// <summary>建物（配置済み・未配置）</summary>
    public Building Building(string selector) =>
        Pick(AllBuildings, selector, b => b.Id, b => b.Name, "op.error.unknownBuilding");

    /// <summary>部屋の建物（通路ならエラー）</summary>
    public Building RoomBuilding(string selector) =>
        Building(selector) is { Outline.IsRoom: true } b ? b : throw new OperationException("op.error.notRoomBuilding", new { name = Building(selector).DisplayName });

    public Building Corridor(string selector) =>
        Building(selector) is { Outline.IsRoom: false } b ? b : throw new OperationException("op.error.notCorridor", new { name = Building(selector).DisplayName });

    /// <summary>マップに置いた建物</summary>
    public Building PlacedBuilding(string selector) =>
        Building(selector) is var b && IsPlaced(b.Id) ? b : throw new OperationException("op.error.notPlaced", new { name = b.DisplayName });

    public bool IsPlaced(string id) => placed.ContainsKey(id);

    /// <summary>建物の中身を変える</summary>
    public void Set(Building b)
    {
        project = null;
        if (placed.TryGetValue(b.Id, out var lb))
        {
            placed[b.Id] = lb with { Building = b };
            changedFiles.Add(lb.Placement.File);
            return;
        }
        int i = unplaced.FindIndex(u => Names.Same(u.Building.Id, b.Id));
        unplaced[i] = unplaced[i] with { Building = b };
        changedFiles.Add(unplaced[i].File);
    }

    /// <summary>新しい建物を、未配置の建物として足す。ファイルの名前は表示名から決める</summary>
    public void Create(Building b)
    {
        project = null;
        var file = NewFile(b);
        unplaced.Add(new UnplacedBuilding(file, b));
        deletedFiles.Remove(file);
        changedFiles.Add(file);
    }

    public string NewBuildingId() => Uids.New(Uids.Building, AllBuildings.Select(b => b.Id));

    string NewFile(Building b)
    {
        var stem = string.Concat((b.Name ?? "").Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '_')).Trim('_');
        if (stem.Length == 0) stem = b.Id;
        var used = placed.Values.Select(p => p.Placement.File).Concat(unplaced.Select(u => u.File)).Concat(map.Buildings.Select(x => x.File)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Taken(string f) => used.Contains(f) || original.Files.Exists(f) && !deletedFiles.Contains(f);
        var file = $"{ProjectFiles.BuildingDir}/{stem}.json";
        for (int i = 2; Taken(file); i++) file = $"{ProjectFiles.BuildingDir}/{stem}_{i}.json";
        return file;
    }

    /// <summary>未配置の建物をマップに置く（buildings[] の部屋の建物の最後。通路は一番最後）</summary>
    public void Place(string id, WorldPoint? at, DoorAttach? attach = null)
    {
        int k = unplaced.FindIndex(u => Names.Same(u.Building.Id, id));
        var u = unplaced[k];
        var pl = new BuildingPlacement { Id = u.Building.Id, File = u.File, Position = at, Attach = attach };
        var list = map.Buildings.ToList();
        bool isRoom = u.Building.Outline.IsRoom;
        int last = isRoom ? list.FindLastIndex(b => placed.TryGetValue(b.Id, out var p) && p.Building.Outline.IsRoom) : list.Count - 1;
        list.Insert(last + 1, pl);
        unplaced.RemoveAt(k);
        placed[pl.Id] = new LoadedBuilding(pl, u.Building);
        Map = map with { Buildings = list };
    }

    /// <summary>配置を外す（未配置の建物になる）</summary>
    public void Unplace(string id)
    {
        var lb = placed[id];
        placed.Remove(id);
        unplaced.Add(new UnplacedBuilding(lb.Placement.File, lb.Building));
        Map = map with { Buildings = map.Buildings.Where(b => !Names.Same(b.Id, id)).ToList() };
    }

    /// <summary>未配置の建物を、ファイルごと消す</summary>
    public void Delete(string id)
    {
        int k = unplaced.FindIndex(u => Names.Same(u.Building.Id, id));
        changedFiles.Remove(unplaced[k].File);
        deletedFiles.Add(unplaced[k].File);
        unplaced.RemoveAt(k);
        project = null;
    }

    public void SetPlacement(string id, Func<BuildingPlacement, BuildingPlacement> f) =>
        Map = map with { Buildings = map.Buildings.Select(b => Names.Same(b.Id, id) ? f(b) : b).ToList() };

    /// <summary>マップに置いた通路と、その端の組</summary>
    public IEnumerable<(Building Corridor, OutlineEnd End)> CorridorEnds() => placed.Values.Select(p => p.Building).SelectMany(b => b.Outline.LinkedTo.Select(e => (b, e)));

    // ---------------------------------------------------------------- 建物の中の物

    /// <summary>頂点: UID・表示名・"#番号"（輪郭の並びの番号。0 から）</summary>
    public Vertex Vertex(Building b, string selector)
    {
        var vs = Outline(b).Vertices;
        if (selector.StartsWith('#'))
            return int.TryParse(selector[1..], out var i) && i >= 0 && i < vs.Count ? vs[i] : throw new OperationException("op.error.unknownVertex", new { name = selector, building = b.DisplayName });
        return Pick(vs, selector, v => v.Id, v => v.Name, "op.error.unknownVertex", b.DisplayName);
    }

    /// <summary>辺（始点の頂点で指す）: 頂点の指し方のどれかか、外を向く向き（south・north・east・west。その向きの辺が 1 本のときだけ）</summary>
    public Vertex Edge(Building b, string selector)
    {
        if (!EdgeSides.All.Contains(selector)) return Vertex(b, selector);
        var vs = Outline(b).Vertices;
        var hits = Enumerable.Range(0, vs.Count).Where(i => EdgeSides.Of(vs, i) == selector).ToList();
        return hits.Count == 1 ? vs[hits[0]] : throw new OperationException("op.error.edgeSide",
            new { side = selector, building = b.DisplayName, edges = hits.Count == 0 ? "-" : string.Join(", ", hits.Select(i => "#" + i)) });
    }

    public Door Door(Building b, string selector) => Pick(b.Doors ?? new(), selector, d => d.Id, d => d.Name, "op.error.unknownDoor", b.DisplayName);

    /// <summary>オブジェクトを置く所: 部屋の建物か、null なら屋外</summary>
    public ObjectHost Host(string? building) => building == null ? ObjectHost.Outdoor(Project) : ObjectHost.Find(Project, RoomBuilding(building).Id)!;

    public PlacedObject Object(ObjectHost host, string selector) => Pick(host.Objects, selector, o => o.Id, o => o.Name, "op.error.unknownObject", host.Name);

    public void SetObjects(ObjectHost host, IEnumerable<PlacedObject> objects)
    {
        var list = ListEdits.OrNull(objects);
        if (host.Building == null) Map = map with { Objects = list }; else Set(Building(host.Building) with { Objects = list });
    }

    public RegionItem Region(Building b, string selector) => Pick(b.Interior?.Regions?.Items ?? new(), selector, r => r.Id, _ => null, "op.error.unknownRegion", b.DisplayName);

    // ---------------------------------------------------------------- マスク画像

    public Mask Mask(Building b, string selector) => Pick(b.Masks ?? new(), selector, m => m.Id, _ => null, "op.error.unknownMask", b.DisplayName);

    /// <summary>マスク画像の今の中身（PSD だけ）</summary>
    public MaskImage MaskImage(Mask mask) => MaskImage(mask.Image);

    public MaskImage MaskImage(string file)
    {
        if (!Imaging.MaskImage.CanEdit(file)) throw new OperationException("op.error.maskFormat", new { image = file });
        if (Files.Draft<MaskImage>(file) is { } open) return open;
        return Open(Files.Read(file) ?? throw new OperationException("op.error.maskMissing", new { image = file }), file);
    }

    internal static MaskImage Open(byte[] bytes, string name)
    {
        try { return Imaging.MaskImage.Open(bytes, name); }
        catch (Exception e) when (Unreadable(e)) { throw new OperationException("op.error.imageFile", new { file = name, message = e.Message }); }
    }

    /// <summary>PSD の中身が正しくないときの例外（読む側のライブラリが、いろいろな例外を出す）</summary>
    internal static bool Unreadable(Exception e) => e is not (OperationException or OutOfMemoryException);

    public void SetImage(string file, IFileDraft image)
    {
        images[ProjectFiles.Normalize(file)] = image;
        deletedFiles.Remove(ProjectFiles.Normalize(file));
        project = null;
    }

    /// <summary>画像のファイルを消す（続く操作からは、まだ読める）</summary>
    public void RemoveImage(string file)
    {
        images.Remove(ProjectFiles.Normalize(file));
        deletedFiles.Add(ProjectFiles.Normalize(file));
        project = null;
    }

    /// <summary>建物の新しい画像のファイル（dir/建物の UID/表示名 ＋ 拡張子。もうあれば番号を付ける）</summary>
    public string NewImageFile(string dir, Building b, string extension = ".psd") => NewImageFile(dir, b.Id, b.DisplayName, extension);

    /// <summary>新しい画像のファイル（dir/folder/名前 ＋ 拡張子）</summary>
    public string NewImageFile(string dir, string folder, string name, string extension)
    {
        var stem = $"{dir}/{folder}/{string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '_'))}";
        var file = stem + extension;
        for (int i = 2; Files.Exists(file); i++) file = $"{stem}_{i}{extension}";
        return file;
    }

    public static VertexOutline Outline(Building b) => b.Outline.NeedVertices();

    // ---------------------------------------------------------------- マップの物

    /// <summary>ゲームの部屋: UID・表示名・部屋の種類</summary>
    public MapRoom Room(string selector)
    {
        var rooms = map.Rooms ?? new();
        return rooms.FirstOrDefault(r => r.SystemType == selector && !rooms.Any(x => Names.Same(x.Id, selector) || x.Name != null && Names.Same(x.Name, selector)))
            ?? Pick(rooms, selector, r => r.Id, r => r.Name, "op.error.unknownRoom");
    }

    public BackgroundSpec Background(string selector) => Pick(map.Backgrounds ?? new(), selector, b => b.Id, _ => null, "op.error.unknownBackground");

    /// <summary>アセットの参照（"パック/UID"）: 参照そのものか、UID（追加した物の別名も）か、"パック/名前" か、名前</summary>
    public string Asset(string section, string selector)
    {
        if (Project.Asset(section, selector) != null) return selector;
        var name = selector;
        var packs = Project.Packs.AsEnumerable();
        if (Names.SplitAssetRef(selector) is { } parts && packs.Any(p => Names.Same(p.Id, parts.Pack)))
        {
            packs = packs.Where(p => Names.Same(p.Id, parts.Pack));
            name = parts.Name;
        }
        var found = packs.SelectMany(p => p.Items.Where(i => i.Section == section && (i.Uid == name || Names.Same(i.Name, name))).Select(i => $"{p.Id}/{i.Uid}")).ToList();
        return One(found, selector, x => x, "op.error.unknownAsset");
    }

    // ---------------------------------------------------------------- 探す

    internal static T Pick<T>(IEnumerable<T> items, string selector, Func<T, string> id, Func<T, string?> name, string unknownKey, string building = "")
    {
        var list = items.ToList();
        var byId = list.Where(x => Names.Same(id(x), selector)).ToList();
        return byId.Count == 1 ? byId[0] : One(list.Where(x => name(x) is { } n && Names.Same(n, selector)).ToList(), selector, id, unknownKey, building);
    }

    internal static T One<T>(List<T> found, string selector, Func<T, string> id, string unknownKey, string building = "") => found.Count switch
    {
        1 => found[0],
        0 => throw new OperationException(unknownKey, new { name = selector, building }),
        _ => throw new OperationException("op.error.ambiguous", new { name = selector, ids = string.Join(", ", found.Select(id)) }),
    };

    // ---------------------------------------------------------------- 書く物

    /// <summary>書くファイルの中身（相対パス → 中身。null は削除）</summary>
    public Dictionary<string, byte[]?> Changes()
    {
        var outp = Documents();
        foreach (var (file, image) in images) outp[file] = image.ToBytes();
        return outp;
    }

    /// <summary>書くファイルのうち、.aumap・建物・アセット</summary>
    public Dictionary<string, byte[]?> Documents()
    {
        var outp = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
        static byte[] Bytes(string s) => System.Text.Encoding.UTF8.GetBytes(s);
        if (!ReferenceEquals(map, original.Map)) outp[original.AumapFile] = Bytes(ModelJson.Write(map));
        foreach (var (file, b) in placed.Values.Select(p => (p.Placement.File, p.Building)).Concat(unplaced.Select(u => (u.File, u.Building))))
            if (changedFiles.Contains(file)) outp[ProjectFiles.Normalize(file)] = Bytes(ModelJson.Write(b));
        foreach (var f in deletedFiles) outp[ProjectFiles.Normalize(f)] = null;
        if (assets != null) foreach (var (file, bytes) in assets.Changes) outp[file] = bytes;
        return outp;
    }
}

/// <summary>辺の向き（輪郭の外を向く向き）</summary>
public static class EdgeSides
{
    public static readonly string[] All = { "south", "north", "east", "west" };

    /// <summary>辺 i の向き。斜めの辺は null</summary>
    public static string? Of(IReadOnlyList<Vertex> vs, int i)
    {
        var (a, c) = (vs[i].At, vs[(i + 1) % vs.Count].At);
        double dx = c.X - a.X, dy = c.Y - a.Y;
        bool ccw = Curves.IsCcw(vs.Select(v => v.At).ToList());
        if (Math.Abs(dy) < 1e-6 && Math.Abs(dx) > 1e-6) return dx > 0 == ccw ? "south" : "north";
        if (Math.Abs(dx) < 1e-6 && Math.Abs(dy) > 1e-6) return dy > 0 == ccw ? "east" : "west";
        return null;
    }
}
