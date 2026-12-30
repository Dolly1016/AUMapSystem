using System.Diagnostics;
using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>
/// マップ全体の生成（1 回の生成に 1 つ作る）。Run の順に進める:
///   1. 部屋の建物の形 → 画像。前後関係（z）は、ヒエラルキーの描く順（上ほど手前。MapLayout.DrawOrder）
///   2. 通路（部屋のドアの位置から。z は両端の部屋から）
///   3. 接続したドアは、手前の建物だけが出す（奥の建物は通行口だけ。ゲームのドアは 1 つ）
///   4. 背景と、屋外のオブジェクト
///   5. ミニマップと、ゲームの部屋
///   6. ゲーム用の当たり判定と影の線（ColliderBuilder）
///   7. タスク・音・マップ定義・目録（MapManifest.json）
/// ファイルに書くのは OutputFiles
/// </summary>
public sealed class MapBuilder
{
    public const double ZBase = MapLayout.ZBase, ZStep = MapLayout.ZStep;
    /// <summary>屋外のオブジェクトの出力の名前</summary>
    public const string OutdoorId = "Outdoor";

    readonly MapProject project;
    readonly DiagnosticLog diags;
    readonly bool images;
    readonly BuildCache? cache;
    readonly PatternLibrary patterns;

    readonly List<BuiltObject> objects = new();
    readonly List<BuiltObject> overlays = new();                 // 壁の重ね描き（outline.wallTopOverlay）
    readonly Dictionary<string, RoomBuildResult> rooms = new();
    /// <summary>通路の建物（生成では部屋の建物になる）</summary>
    HashSet<string> corridorIds = new();
    readonly Dictionary<string, ObjectImage> objectImages = new();
    readonly List<BuiltConsole> consoles = new();

    MapBuilder(MapProject project, DiagnosticLog diags, bool images, BuildCache? cache)
    {
        this.project = project;
        this.diags = diags;
        this.images = images;
        this.cache = cache;
        patterns = new PatternLibrary(project);
    }

    /// <summary>生成する。images が false なら画像を描かない。cache を渡すと、入力の変わっていない建物の画像はキャッシュから使う</summary>
    public static MapBuildResult Run(MapProject project, DiagnosticLog diags, bool images = true, BuildCache? cache = null) =>
        new MapBuilder(LinkCorridors.Expand(project, diags), diags, images, cache) { corridorIds = project.Buildings.Values.Where(b => !b.Building.Outline.IsRoom).Select(b => b.Placement.Id).ToHashSet() }.Run();

    MapBuildResult Run()
    {
        BuildRooms();
        if (images) RepaintFrontRooms();
        CheckCorridorOverlaps();
        var doorSystems = new DoorSystemBuilder(project, rooms, diags);
        RemoveSharedDoors();
        var mechanisms = doorSystems.Output();
        var buildingArea = AUMapSystem.Geometry.Shapes.Union(rooms.Values.Select(r => r.B));
        double zMax = objects.Select(Z).DefaultIfEmpty(ZBase).Max(), outdoorZ = zMax + ZStep / 2;   // 屋外の背面の物は、背景より手前、建物より奥
        var meshes = MeshBuilder.Backgrounds(project, zMax + ZStep, ZStep, diags, buildingArea, AUMapSystem.Geometry.Shapes.Union(rooms.Values.SelectMany(r => r.Windows.Where(w => w.Partition == null).Select(w => w.Area).Concat(r.Ceilings.Where(c => c.Ceiling.Window != null).Select(c => c.Area.Difference(c.Ledge(c.Ceiling.Ledge ?? 0)))))));
        var outdoor = BuildOutdoor(outdoorZ);
        var ground = MapExtent.Of(project, Of(BuiltObject.Room), meshes, outdoor);
        var passages = Of(BuiltObject.Room).OrderBy(o => corridorIds.Contains(o.Id) ? 0 : 1).ToList();   // ミニマップは通路を先に、部屋を後に塗る（部屋が上）
        var minimap = BuildMinimap(passages, meshes, ground);
        var pieces = MapRooms.Pieces(project, rooms, corridorIds);
        var roomShapes = MapRooms.Shapes(project, pieces, minimap.Scale, diags);
        var doorRooms = RoomsWithDoors();
        MinimapBuilder.SetLabels(minimap, roomShapes, doorRooms);
        var outdoorArea = AUMapSystem.Geometry.Shapes.Union(MeshBuilder.OutdoorAreas(project)).Difference(buildingArea);
        var vents = DeviceBuilder.Vents(project, rooms, outdoorZ, outdoorArea, consoles, diags);
        DeviceBuilder.CheckInvestigation(project, diags);
        var transports = TransportBuilder.Output(project, [.. rooms.Values.Select(r => r.F), outdoorArea], diags);
        var sabotages = DeviceBuilder.Sabotages(project, consoles, diags, objectImages);
        var buttons = DeviceBuilder.Buttons(project, consoles, roomShapes, doorRooms, minimap.Scale);
        if (buttons.Count > 0) minimap.Output["sabotageButtons"] = DeviceBuilder.ButtonOutput(buttons);
        var minimapRooms = MinimapRooms.Split(minimap, MapRooms.Typed(roomShapes).ToList(), pieces,
            passages.Select(o => (o.Id, o.Output)).ToList(), project.Map.Minimap?.LineWidthPx ?? 3);
        var tasks = ObjectsBuilder.Tasks(project, consoles, diags, objectImages);
        var (sounds, soundFiles) = SoundBuilder.Build(project, rooms, ground, diags);
        var sceneryImages = new SceneryImageSet();
        var scenery = SceneryBuilder.Build(project, zMax + ZStep * 0.75, ZStep / 5, buildingArea, sceneryImages);
        CheckSystemTypes();
        var definition = Definition();

        objects.AddRange(meshes);
        objects.AddRange(overlays);
        if (outdoor != null) objects.Add(outdoor);
        var colliders = new Lazy<JsonObject>(new ColliderBuilder(project, objects.Select(o => o.Output).ToList(), [.. rooms.Values.Select(r => r.F), outdoorArea]).Output);
        return new MapBuildResult(objects, minimap, minimapRooms, definition, Manifest(minimap, minimapRooms, ground, vents, transports, mechanisms, sabotages, tasks, sounds, scenery, sceneryImages.Game, soundFiles.Keys.Concat(sceneryImages.Files.Keys), definition),
            MapRooms.Output(roomShapes, minimapRooms), rooms, pieces, roomShapes, objectImages, soundFiles, sceneryImages.Shown, sceneryImages.Files, buttons, doorSystems.Doors(), colliders);
    }

    IEnumerable<BuiltObject> Of(string kind) => objects.Where(o => o.Kind == kind);

    static double Z(BuiltObject o) => Z(o.Output);
    static double Z(JsonObject output) => output["z"]?.GetValue<double>() ?? ZBase;

    // ---------------------------------------------------------------- 部屋

    /// <summary>部屋の建物。画像は、ほかの部屋の建物と重なる外壁を切って描くので、形をすべて作ってから</summary>
    void BuildRooms()
    {
        var shapes = new List<(LoadedBuilding Building, RoomBuildResult Shape, double Seconds)>();
        foreach (var lb in Placed())
        {
            if (lb.Building.Outline.AsVertices() is null) continue;
            var sw = Stopwatch.StartNew();
            if (RoomBuilder.Build(project, lb, diags) is { } shape) shapes.Add((lb, shape, sw.Elapsed.TotalSeconds));
        }
        foreach (var (lb, shape, seconds) in shapes)
        {
            var id = lb.Placement.Id;
            var sw = Stopwatch.StartNew();
            var env = shape.B.EnvelopeInternal;
            var others = Neighbors.Of(shape, shapes.Where(x => x.Shape != shape && x.Shape.Bfull.EnvelopeInternal.Intersects(env)).Select(x => x.Shape).ToList());
            // 曲線の天井が、ほかの部屋を隠している
            foreach (var c in shape.Ceilings)
                if (shapes.FirstOrDefault(x => x.Shape != shape && x.Shape.R.EnvelopeInternal.Intersects(c.Area.EnvelopeInternal) && x.Shape.R.Intersection(c.Area).Area > 0.01).Building is { } hidden)
                    diags.Add(DiagnosticCode.CeilingOverRoom, lb.Placement.File, $"/ceilings/{c.Index}/line", new { building = hidden.Building.DisplayName });
            var picture = images ? DrawRoom(lb, shape, others) : null;
            rooms[id] = shape;
            if (project.Layout.Rank(id) is >= 0 and var rank) shape.Output["z"] = Math.Round(ZBase + rank * ZStep, 6);
            var placed = ObjectsBuilder.Build(project, ObjectHost.Of(lb), shape, Z(shape.Output) - ObjectsBuilder.BackOffset, diags, objectImages, consoles);
            if (placed.Count > 0) shape.Output["objects"] = placed;
            Add(id, BuiltObject.Room, shape.Output, picture, lb.Building.Outline.NeedVertices().WallTopOverlay, seconds + sw.Elapsed.TotalSeconds);
            if (shape.Railings.Count + shape.Stands.Count == 0) continue;
            var solids = shapes.Where(x => x.Shape != shape && x.Shape.B.EnvelopeInternal.Intersects(shape.B.Buffer(1).EnvelopeInternal)).SelectMany(x => x.Shape.Solids()).ToList();
            overlays.AddRange(RailingLayers.Build(project, lb, shape, images, diags, solids));
            overlays.AddRange(PillarLayers.Build(project, lb, shape, images, diags, solids));
        }
    }

    CachedImage? DrawRoom(LoadedBuilding lb, RoomBuildResult shape, Neighbors? others)
    {
        if (cache != null) return cache.Room(project, lb, shape, patterns, diags, others);
        var img = RoomRenderer.Render(project, lb, shape, patterns, diags, out var top, others: others);
        return img == null ? null : new CachedImage(img, null, top, null);
    }

    /// <summary>
    /// 手前の建物を塗り直す: 奥の順（z の大きい物）から、自分より奥の建物のうち、自分の外壁より手前の外壁を持つ物の見た目を描き込む
    /// </summary>
    void RepaintFrontRooms()
    {
        var backToFront = objects.Select((o, i) => (Object: o, Index: i)).Where(t => t.Object is { Kind: BuiltObject.Room, Image: not null })
            .OrderByDescending(t => Z(t.Object)).ToList();
        foreach (var (front, index) in backToFront)
        {
            var shape = rooms[front.Id];
            bool changed = false;
            foreach (var (back, _) in backToFront.Where(t => Z(t.Object) > Z(front) && rooms[t.Object.Id].Bfull.EnvelopeInternal.Intersects(shape.B.EnvelopeInternal)))
                changed |= RoomRenderer.Repaint(front.Image!, front.Output, shape, back.Image!, back.Output, rooms[back.Id], RoomRenderer.HalfLine(project, shape.Ppu));
            if (changed) objects[index] = objects[index] with { Png = null };   // PNG は書くときに作り直す
        }
    }

    // ---------------------------------------------------------------- 通路・ドア

    /// <summary>通路どうしの重なり: 片方の床に、もう片方の壁か床が掛かると、壁の当たり判定が道をふさぐ</summary>
    void CheckCorridorOverlaps()
    {
        var shapes = corridorIds.Where(rooms.ContainsKey).Select(id => (Id: id, Floor: rooms[id].F, Body: rooms[id].B)).ToList();
        for (int i = 0; i < shapes.Count; i++)
            for (int j = i + 1; j < shapes.Count; j++)
            {
                var (a, b) = (shapes[i], shapes[j]);
                if (!a.Body.EnvelopeInternal.Intersects(b.Body.EnvelopeInternal)) continue;
                if (a.Floor.Intersection(b.Body).Area < 1e-3 && b.Floor.Intersection(a.Body).Area < 1e-3) continue;
                diags.Add(DiagnosticCode.CorridorOverlap, project.Buildings[a.Id].Placement.File, "/outline", new { corridor = a.Id, other = b.Id });
            }
    }

    /// <summary>接続したドア: 奥の建物のドアを出力から外す（通行口は残す）</summary>
    void RemoveSharedDoors()
    {
        var remove = new Dictionary<string, SortedSet<int>>();
        foreach (var con in project.Layout.Connections)
        {
            var front = project.Layout.FrontOf(con);
            var parent = (con.Parent, con.ParentDoor); var child = (con.Child, con.ChildDoor);
            bool Doorless((string Building, string Door) d) => rooms.TryGetValue(d.Building, out var s) && s.Doors.Any(x => x.Doorless && x.DoorId != null && Names.Same(x.DoorId, d.Door));
            var (near, far) = Names.Same(front, con.Parent) ? (parent, child) : (child, parent);
            var (back, door) = Doorless(near) ? near : far;   // 片方だけが通行口なら、もう片方のドアを残す
            if (!rooms.TryGetValue(back, out var shape)) continue;
            int i = shape.Doors.FindIndex(x => x.DoorId != null && Names.Same(x.DoorId, door));
            if (i >= 0) (remove.TryGetValue(back, out var set) ? set : remove[back] = new()).Add(i);
        }
        // 通行口には、ドアを出さない。通路の端のドアは、手前にある部屋の方が出す
        foreach (var (id, shape) in rooms)
            for (int i = 0; i < shape.Doors.Count; i++)
                if (shape.Doors[i].Doorless || corridorIds.Contains(id)) (remove.TryGetValue(id, out var set) ? set : remove[id] = new()).Add(i);
        foreach (var (id, indexes) in remove)   // 番号がずれないように、後ろから
            foreach (var i in indexes.Reverse()) rooms[id].Output["doors"]!.AsArray().RemoveAt(i);
    }

    /// <summary>ドアサボタージュのボタンを出す部屋: ゲームのドアを持つ部屋の種類</summary>
    HashSet<string> RoomsWithDoors() =>
        rooms.Values.SelectMany(r => r.Output["doors"] is JsonArray doors ? doors.OfType<JsonObject>() : [])
            .Where(d => d["functional"] == null && d["room"] != null).Select(d => d["room"]!.GetValue<string>()).ToHashSet();

    // ---------------------------------------------------------------- 背景・ミニマップ

    /// <summary>屋外のオブジェクト（ベントは目録に書く。DeviceBuilder）。当たり判定・影は、重なる物を合わせた輪郭</summary>
    BuiltObject? BuildOutdoor(double z)
    {
        var host = ObjectHost.Outdoor(project);
        if (host.Objects.All(o => o.Device == Devices.Vent)) return null;
        var sw = Stopwatch.StartNew();
        var placed = ObjectsBuilder.Build(project, host, null, z, diags, objectImages, consoles);
        var (colliders, shadows) = ObjectsBuilder.Solids(project, host, diags);
        static JsonArray Lines(List<NetTopologySuite.Geometries.Polygon> shapes) => new(AUMapSystem.Geometry.Shapes.Polys(AUMapSystem.Geometry.Shapes.Union(shapes)).SelectMany(p => p.InteriorRings.Prepend(p.ExteriorRing))
            .Select(ring => (JsonNode)new JsonObject { ["side"] = "outdoor", ["points"] = new JsonArray(ring.Coordinates.Select(c => (JsonNode)new JsonArray(Math.Round(c.X, 4), Math.Round(c.Y, 4))).ToArray()) }).ToArray());
        var o = new JsonObject { ["name"] = OutdoorId, ["outdoor"] = true, ["objects"] = placed, ["walls"] = Lines(colliders), ["shadows"] = Lines(shadows) };
        return new BuiltObject(OutdoorId, BuiltObject.Outdoor, o, null, sw.Elapsed.TotalSeconds);
    }

    MinimapBuilder.Result BuildMinimap(List<BuiltObject> passages, List<BuiltObject> meshes, double[] ground)
    {
        var outdoorWalls = meshes.SelectMany(m => m.Output["walls"] is JsonArray walls ? walls.OfType<JsonObject>() : [])
            .Select(w => w["points"]!.AsArray().Select(q => new[] { q![0]!.GetValue<double>(), q[1]!.GetValue<double>() }).ToList()).ToList();
        return MinimapBuilder.Build(passages.Select(o => o.Output).ToList(), project.Map.Minimap, ground, MeshBuilder.OutdoorAreas(project), outdoorWalls);
    }

    // ---------------------------------------------------------------- マップ定義・目録

    void CheckSystemTypes()
    {
        var file = project.AumapFile;
        var added = project.Map.Definition?.SystemTypes?.Select(t => t.Name).ToHashSet() ?? new();
        foreach (var name in added.Where(GameTypes.SystemTypes.Contains))
            diags.Add(DiagnosticCode.MapSystemTypeBuiltin, file, "/definition/systemTypes", new { name });
        foreach (var (room, i) in (project.Map.Rooms ?? new()).Select((r, i) => (r, i)))
            if (room.SystemType is { } st && !GameTypes.SystemTypes.Contains(st) && !added.Contains(st))
                diags.Add(DiagnosticCode.MapSystemTypeUnknown, file, $"/rooms/{i}/systemType", new { room = room.Id, systemType = st });
    }

    JsonObject? Definition()
    {
        if (project.Map.Definition is not { } def) return null;
        var o = new JsonObject { ["name"] = project.Map.Id };
        foreach (var (k, v) in ModelJson.ToNode(def).AsObject()) o[k] = v?.DeepClone();
        return o;
    }

    /// <summary>目録（ゲームのプラグインはこれに書かれた物だけを読む）。部屋の建物と通路 → 壁の重ね描き → 背景 → 屋外のオブジェクトの順</summary>
    JsonObject Manifest(MinimapBuilder.Result minimap, MinimapRooms.Result minimapRooms, double[] ground, JsonNode? vents, JsonNode? transports, JsonNode? doorSystems, JsonNode? sabotages, JsonNode? tasks, JsonNode? sounds, JsonObject? scenery, Dictionary<string, JsonObject> sceneryGame, IEnumerable<string> moreFiles, JsonObject? definition)
    {
        var ordered = new[] { BuiltObject.Room, BuiltObject.Overlay, BuiltObject.Mesh, BuiltObject.Outdoor }.SelectMany(Of).ToList();
        var files = new List<string>();
        foreach (var o in ordered)
        {
            files.Add(o.Id + ".json");
            if (o.ImageFile is { } img) files.Add(img);
        }
        files.AddRange([ColliderBuilder.File, minimap.Name + ".json", minimap.Name + ".png", MapRooms.File]);
        files.AddRange(minimapRooms.WithImage().Select(p => p.File));
        var gameImages = new SortedDictionary<string, JsonObject>(sceneryGame, StringComparer.Ordinal);
        foreach (var i in objectImages.Values.Where(i => i.IsGame))
        {
            if (GameImages.Of(i) is { } link) gameImages[i.File] = link;
            if (i.Part != null) files.Add(i.MaskFile);
        }
        files.AddRange(objectImages.Values.Where(i => !i.IsGame).Select(i => i.File).OrderBy(x => x, StringComparer.Ordinal));
        files.AddRange(moreFiles.Order(StringComparer.Ordinal));
        if (definition != null) files.Add(OutputFiles.DefinitionFile);
        var spawn = project.Map.Spawn;
        var meeting = Spawns.Meeting(project.Map);
        var manifest = new JsonObject
        {
            ["name"] = project.Map.Id,
            ["ground"] = GroundOutput(project.Map.Ground, ground, SceneryInfo.UsesSky(project.Map)),
            ["spawn"] = new JsonObject
            {
                ["center"] = new JsonArray(spawn?.Center.X ?? 0, spawn?.Center.Y ?? 0), ["radius"] = spawn?.Radius ?? Spawns.DefaultRadius,
                ["meeting"] = new JsonArray(meeting.X, meeting.Y),
            },
            ["objects"] = new JsonArray(ordered.Select(o => (JsonNode)new JsonObject { ["file"] = o.Id + ".json", ["kind"] = o.Kind }).ToArray()),
        };
        manifest["colliders"] = ColliderBuilder.File;
        if (vents != null) manifest["vents"] = vents;
        if (transports != null) manifest["transports"] = transports;
        if (doorSystems != null) manifest["doorSystems"] = doorSystems;
        if (sabotages != null) manifest["sabotages"] = sabotages;
        if (tasks != null) manifest["tasks"] = tasks;
        if (sounds != null) manifest["sounds"] = sounds;
        if (project.Map.BackgroundColor is { } color) manifest["backgroundColor"] = color;
        if (scenery != null) manifest["scenery"] = scenery;
        if (gameImages.Count > 0) manifest["gameImages"] = new JsonObject(gameImages.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value)));
        manifest["minimap"] = minimap.Name + ".json";
        manifest["rooms"] = MapRooms.File;
        manifest["definition"] = definition != null ? OutputFiles.DefinitionFile : null;
        manifest["files"] = new JsonArray(files.Select(f => (JsonNode)f).ToArray());
        return manifest;
    }

    /// <summary>
    /// 目録の ground: rect と、書いてあれば床（floor: {"colors", "tile"}）と周りの壁（wall: {"color", "thickness"}）。
    /// null を書いたら null（プラグインは描かない）。書かなければ、空の見えるマップ（sky）では null、ほかでは項目を出さない（プラグインの設定の色）。
    /// マップに ground が無ければ null（床も囲いも作らない）。ground の rect が無ければ open（床だけで、囲いを作らない）
    /// </summary>
    static JsonObject? GroundOutput(GroundSpec? g, double[] rect, bool sky)
    {
        if (g == null || g.Rect == null && g.Floor.Value == null) return null;
        var o = new JsonObject { ["rect"] = new JsonArray(rect.Select(x => (JsonNode)x).ToArray()) };
        if (g.Rect == null) o["open"] = true;
        if (g.Floor is { IsSet: true } f)
            o["floor"] = f.Value == null ? null : new JsonObject
            {
                ["colors"] = new JsonArray((f.Value.Colors ?? new()).Select(c => (JsonNode)c).ToArray()),
                ["tile"] = f.Value.Tile ?? 1.0,
            };
        else if (sky) o["floor"] = null;
        if (g.Wall is { IsSet: true } w)
            o["wall"] = w.Value == null ? null : new JsonObject { ["color"] = w.Value.Color, ["thickness"] = w.Value.Thickness ?? 0.5 };
        else if (sky) o["wall"] = null;
        return o;
    }

    // ---------------------------------------------------------------- 出力を足す

    IEnumerable<LoadedBuilding> Placed() =>
        project.Map.Buildings.Select(pl => project.Buildings.GetValueOrDefault(pl.Id)).OfType<LoadedBuilding>();

    void Add(string id, string kind, JsonObject output, CachedImage? picture, WallTopOverlay? overlay, double seconds)
    {
        objects.Add(new BuiltObject(id, kind, output, picture?.Image, seconds, picture?.Png, picture?.Hit == true));
        if (overlay != null) overlays.Add(Overlay(id + "_top", output, overlay, picture));
    }

    /// <summary>
    /// 壁の重ね描きの出力（&lt;建物の UID&gt;_top.json + .png）。建物の出力と同じ範囲・大きさの画像を、z に置く。
    /// 当たり判定・影は持たない（walls / shadows は空）
    /// </summary>
    static BuiltObject Overlay(string name, JsonObject building, WallTopOverlay spec, CachedImage? picture)
    {
        var o = new JsonObject
        {
            ["name"] = name,
            ["overlay"] = true,
            ["ppu"] = building["ppu"]?.DeepClone(),
            ["image"] = name + ".png",
            ["min"] = building["min"]?.DeepClone(),
            ["size"] = building["size"]?.DeepClone(),
            ["z"] = spec.Z ?? WallTopOverlay.DefaultZ,
            ["colliders"] = "none",
            ["walls"] = new JsonArray(),
            ["shadows"] = new JsonArray(),
        };
        return new BuiltObject(name, BuiltObject.Overlay, o, picture?.Top, 0, picture?.TopPng);
    }
}
