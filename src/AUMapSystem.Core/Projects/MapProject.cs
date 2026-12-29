using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>
/// 1 つのマッププロジェクト。&lt;名前&gt;.aumap と、そこから辿れる建物のファイル。
/// アセットプロジェクト（&lt;名前&gt;.auasset と assets/）も、マップの中身が空の同じ型で読む（PackInfo があれば、アセットプロジェクト）。
/// 読むだけの物で、変えるときは操作（AUMapSystem.Operations）を使う
/// </summary>
public sealed class MapProject
{
    public const string Extension = ".aumap";

    /// <summary>.aumap のパス（アセットプロジェクトなら .auasset のパス）</summary>
    public required string AumapPath { get; init; }
    /// <summary>アセットプロジェクトの、パックの情報（マッププロジェクトなら null）</summary>
    public AssetPackInfo? PackInfo { get; init; }
    public bool IsAssetProject => PackInfo != null;
    public string Root => Files.Root;
    /// <summary>.aumap のファイルの名前</summary>
    public string AumapFile => Path.GetFileName(AumapPath);
    /// <summary>読んだ入力のファイル</summary>
    public required ProjectFiles Files { get; init; }
    public required MapDocument Map { get; init; }
    /// <summary>建物の UID → 建物（読めなかった物は入らない）</summary>
    public required IReadOnlyDictionary<string, LoadedBuilding> Buildings { get; init; }
    /// <summary>
    /// 未配置の建物: map/buildings/ の部屋の建物のファイルのうち、.aumap の buildings[] に無い物（ファイル・UID のどちらでも合わない物）。
    /// 通路はしまえないので、入れない
    /// </summary>
    public IReadOnlyList<UnplacedBuilding> Unplaced { get; init; } = [];
    /// <summary>使うアセットパック（見つかった物。最後はローカルアセット）</summary>
    public required IReadOnlyList<AssetPack> Packs { get; init; }
    /// <summary>assets/ のパック（マップのローカルアセットか、アセットプロジェクトの中身）</summary>
    public AssetPack OwnAssets => Packs[^1];
    /// <summary>建物の接続・ヒエラルキー・描く順</summary>
    public MapLayout Layout { get; private init; } = MapLayout.Empty;

    /// <summary>種類の参照（"パック id/アセットの UID"）の定義。見つからない・UID で指していなければ null</summary>
    public (AssetPack Pack, JsonObject Def)? AssetType(string section, string? reference) =>
        Asset(section, reference) is { } a ? (a.Pack, a.Item.Def) : null;

    /// <summary>種類の参照（"パック id/アセットの UID"）のアセット。見つからない・UID で指していなければ null</summary>
    public (AssetPack Pack, AssetItem Item)? Asset(string section, string? reference)
    {
        if (reference == null || Names.SplitAssetRef(reference) is not { } parts || !Uids.IsUid(parts.Name, Uids.Asset)) return null;
        var pack = Packs.FirstOrDefault(p => Names.Same(p.Id, parts.Pack));
        return pack?.Find(section, parts.Name) is { } item ? (pack, item) : null;
    }

    /// <summary>部屋の建物（配置済み・未配置）。未配置の建物は、原点に置いた物とみなす</summary>
    public LoadedBuilding? RoomBuilding(string id) =>
        Buildings.TryGetValue(id, out var lb) ? lb.Building.Outline.IsRoom ? lb : null
        : Unplaced.FirstOrDefault(u => Names.Same(u.Building.Id, id)) is { } u ? new LoadedBuilding(new BuildingPlacement { Id = u.Building.Id, File = u.File }, u.Building) : null;

    public string Relative(string path) => Files.Relative(path);

    /// <summary>
    /// マッププロジェクトを読む。読めない・参照が合わないなどの問題は diagnostics に入れ、読める所までは読む。
    /// files を渡すと、まだ書いていない変更を重ねた物を読む
    /// </summary>
    public static MapProject Load(string aumapPath, DiagnosticLog diagnostics, AssetStore? store = null, ProjectFiles? files = null)
    {
        aumapPath = Path.GetFullPath(aumapPath);
        files ??= new ProjectFiles(Path.GetDirectoryName(aumapPath)!);
        if (IsAssetFile(aumapPath)) return LoadAssets(aumapPath, files, diagnostics);
        var aumap = Path.GetFileName(aumapPath);
        CheckOtherMaps(aumapPath, files.Root, diagnostics);
        var map = ModelJson.Read<MapDocument>(files.ReadText(aumap));
        if (map.Format != MapDocument.FormatName)
            diagnostics.Add(DiagnosticCode.FormatOld, aumap, "/format", new { path = aumap, format = map.Format, expected = MapDocument.FormatName });
        var project = new MapProject
        {
            AumapPath = aumapPath, Files = files, Map = map, Buildings = ReadBuildings(map, aumap, files, diagnostics),
            Packs = ReadPacks(map, aumap, files, store ?? new AssetStore(), diagnostics),
            Unplaced = ReadUnplaced(map, files),
        }.PlaceBuildings(diagnostics);
        ProjectValidator.Validate(project, diagnostics);
        return project;
    }

    /// <summary>アセットプロジェクトのファイルか</summary>
    public static bool IsAssetFile(string path) => path.EndsWith(AssetProject.Extension, StringComparison.OrdinalIgnoreCase);

    static MapProject LoadAssets(string path, ProjectFiles files, DiagnosticLog diagnostics)
    {
        var name = Path.GetFileName(path);
        var info = AssetPackInfo.FromJson(JsonNode.Parse(files.ReadText(name)) as JsonObject ?? throw new System.Text.Json.JsonException(UiText.T("AssetProject.Load.1", new { path })));
        info.Validate(diagnostics, name);
        var project = new MapProject { AumapPath = path, Files = files, Map = new MapDocument(), Buildings = new Dictionary<string, LoadedBuilding>(), PackInfo = info, Packs = [ReadOwn(files, info)] };
        PackValidator.Validate(project.OwnAssets, diagnostics, ProjectFiles.AssetManifest);
        return project;
    }

    /// <summary>assets/ のパック（id をまだ決めていなければ、ローカルアセットと同じ id）</summary>
    static AssetPack ReadOwn(ProjectFiles files, AssetPackInfo? info) => AssetStore.ReadLocal(files, info is { Id.Length: > 0 } ? info.Id : AssetPack.LocalId, info?.Version ?? "");

    /// <summary>中身を差し替えた写し（パックは同じ物を使う。検査はしない）。操作を続けて適用する途中の状態を見るときに使う</summary>
    public MapProject With(MapDocument map, IReadOnlyDictionary<string, LoadedBuilding> buildings, IReadOnlyList<UnplacedBuilding> unplaced, ProjectFiles? files = null) =>
        new MapProject { AumapPath = AumapPath, Files = files ?? Files, Map = map, Buildings = buildings, Packs = Packs, Unplaced = unplaced, PackInfo = PackInfo }.PlaceBuildings(new DiagnosticLog());

    /// <summary>使うアセットパックを差し替えた写し（ローカルアセットは同じ物）</summary>
    public MapProject WithPacks(IEnumerable<AssetPack> packs) =>
        new() { AumapPath = AumapPath, Files = Files, Map = Map, Buildings = Buildings, Packs = [.. packs, OwnAssets], Unplaced = Unplaced, PackInfo = PackInfo, Layout = Layout };

    /// <summary>assets/ を読み直した写し（files に、変えたアセットを重ねておく）</summary>
    public MapProject WithAssets(ProjectFiles files, AssetPackInfo? info) =>
        new() { AumapPath = AumapPath, Files = files, Map = Map, Buildings = Buildings, Packs = [.. Packs.SkipLast(1), ReadOwn(files, info)], Unplaced = Unplaced, PackInfo = info, Layout = Layout };

    /// <summary>建物の接続から、ヒエラルキーと置く位置を決める（接続した建物の位置は、つないだドアから）</summary>
    MapProject PlaceBuildings(DiagnosticLog diagnostics)
    {
        var layout = MapLayout.Resolve(this, diagnostics);
        return new MapProject
        {
            AumapPath = AumapPath, Files = Files, Map = Map, Packs = Packs, Unplaced = Unplaced, PackInfo = PackInfo, Layout = layout,
            Buildings = Buildings.ToDictionary(kv => kv.Key, kv => layout.Positions.TryGetValue(kv.Key, out var at) ? kv.Value with { Origin = at } : kv.Value),
        };
    }

    static void CheckOtherMaps(string aumapPath, string root, DiagnosticLog diagnostics)
    {
        var others = Directory.GetFiles(root, "*" + Extension).Where(p => !string.Equals(Path.GetFullPath(p), aumapPath, StringComparison.OrdinalIgnoreCase)).ToList();
        if (others.Count > 0)
            diagnostics.Add(DiagnosticCode.ProjectMultipleAumap, Path.GetFileName(aumapPath), null, new { others = string.Join(", ", others.Select(Path.GetFileName)) });
    }

    static Dictionary<string, LoadedBuilding> ReadBuildings(MapDocument map, string aumap, ProjectFiles files, DiagnosticLog diagnostics)
    {
        var buildings = new Dictionary<string, LoadedBuilding>();
        for (int i = 0; i < map.Buildings.Count; i++)
        {
            var pl = map.Buildings[i];
            if (!files.Exists(pl.File))
            {
                diagnostics.Add(DiagnosticCode.BuildingFileMissing, aumap, $"/buildings/{i}/file", new { path = pl.File });
                continue;
            }
            try
            {
                var b = ModelJson.Read<Building>(files.ReadText(pl.File));
                if (b.Format != Building.FormatName)
                    diagnostics.Add(DiagnosticCode.FormatOld, pl.File, "/format", new { path = pl.File, format = b.Format, expected = Building.FormatName });
                if (!Names.Same(b.Id, pl.Id))
                    diagnostics.Add(DiagnosticCode.BuildingIdMismatch, pl.File, "/id", new { fileId = b.Id, placementId = pl.Id });
                buildings[pl.Id] = new LoadedBuilding(pl, b);
            }
            catch (Exception e) when (Faults.IsUnreadable(e))
            {
                diagnostics.Add(DiagnosticCode.BuildingReadFailed, pl.File, null, new { error = e.Message });
            }
        }
        return buildings;
    }

    static List<AssetPack> ReadPacks(MapDocument map, string aumap, ProjectFiles files, AssetStore store, DiagnosticLog diagnostics)
    {
        var packs = new List<AssetPack>();
        foreach (var (pr, k) in (map.Assets?.Packs ?? new()).Select((p, k) => (p, k)))
        {
            var ptr = $"/assets/packs/{k}";
            if (store.Find(pr.Id, pr.Version, files.Root) is not { } found)
            {
                diagnostics.Add(DiagnosticCode.AssetPackMissing, aumap, ptr, new { pack = pr.Id, version = pr.Version, store = store.Root });
                continue;
            }
            if (pr.Sha256 != null && File.Exists(found.Path) && !string.Equals(AssetStore.Sha256(found.Path), pr.Sha256, StringComparison.OrdinalIgnoreCase))
                diagnostics.Add(DiagnosticCode.AssetPackHashMismatch, aumap, ptr, new { pack = pr.Id, version = pr.Version });
            if (found.Embedded)
                diagnostics.Add(DiagnosticCode.AssetPackEmbedded, aumap, ptr, new { pack = pr.Id, version = pr.Version });
            packs.Add(AssetStore.Read(found.Path, pr.Id, pr.Version));
        }
        packs.Add(ReadOwn(files, null));   // ローカルアセット（assets/。id は local）
        return packs;
    }

    /// <summary>未配置の建物（読めない物は、ここでは知らせない）</summary>
    static List<UnplacedBuilding> ReadUnplaced(MapDocument map, ProjectFiles files)
    {
        var unplaced = new List<UnplacedBuilding>();
        var placed = map.Buildings.Select(b => Path.GetFullPath(files.FullPath(b.File))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files.BuildingFiles())
        {
            if (placed.Contains(Path.GetFullPath(files.FullPath(f)))) continue;
            try
            {
                var b = ModelJson.Read<Building>(files.ReadText(f));
                if (!b.Outline.IsRoom || map.Buildings.Any(x => Names.Same(x.Id, b.Id))) continue;
                unplaced.Add(new UnplacedBuilding(f, b));
            }
            catch (Exception e) when (e is System.Text.Json.JsonException or IOException or InvalidOperationException) { }
        }
        return unplaced;
    }
}

/// <summary>未配置の建物（File はプロジェクトの中の相対パス）</summary>
public sealed record UnplacedBuilding(string File, Building Building);

/// <summary>読んだ建物。Origin は置いた位置（接続した建物はドアから決めた位置。MapLayout）</summary>
public sealed record LoadedBuilding(BuildingPlacement Placement, Building Building)
{
    public WorldPoint Origin { get; init; } = Placement.Position ?? new WorldPoint(0, 0);
}
