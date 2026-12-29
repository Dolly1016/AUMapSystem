using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using AUMapSystem.Operations;
using NetTopologySuite.Geometries;
using static AUMapSystem.Editor.Ops;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Editor;

/// <summary>部屋を割り当てる領域 1 つ（部屋の建物の領域か、通路の全体）。Shape はワールド座標、Region はその領域の設定の ID（無ければ null）</summary>
public sealed record RoomArea(string Building, bool Corridor, int Index, G Shape, string? Region)
{
    /// <summary>aumap-render の結果の regions</summary>
    public static List<RoomArea> Read(JsonObject output) => output["regions"]!.AsArray().Select(a => new RoomArea((string)a!["building"]!, (bool)a["corridor"]!, (int)a["index"]!,
        BuildingPicture.Shape(a["polygons"]!.AsArray()), (string?)a["region"])).ToList();
}

/// <summary>部屋割り（ゲームの部屋・このマップで追加した部屋の種類・領域への割り当て・ミニマップでの位置）の、まだ保存していない編集。部屋割りとミニマップのウィンドウが使う</summary>
public sealed class RoomsEdit : PendingEdit
{
    /// <summary>領域 → その領域の設定（無ければ入れない）</summary>
    Dictionary<RoomArea, RegionItem> items = new();
    IReadOnlyList<MapRoom> before = [];
    /// <summary>items を求めたときの建物の中身</summary>
    List<Building> assigned = new();
    /// <summary>部屋の UID → 割り当てた領域を合わせた形と、その重心（重心が形の外なら、形の中の点）</summary>
    Dictionary<string, (G Shape, WorldPoint Center)> shapes = new(StringComparer.OrdinalIgnoreCase);
    readonly string name;

    /// <summary>name は、保留した編集に書く名前（ウィンドウの名前）</summary>
    public RoomsEdit(MapProject project, string name) : base("rooms", project) => (before, this.name) = (Rooms, name);

    MapDocument Map => Project.Map;
    public IReadOnlyList<MapRoom> Rooms => Map.Rooms ?? new();
    public IReadOnlyList<TypeDef> CustomTypes => RoomTypes.Of(Map);
    /// <summary>領域（aumap-render regions の結果。描けるまでは空）</summary>
    public IReadOnlyList<RoomArea> Areas { get; private set; } = [];

    /// <summary>読み直したマップに入れ替わった（前の部屋の UID → 新しい UID。無くなった部屋は null）。追加した部屋は、保存すると UID が変わる</summary>
    public event Action<Func<string, string?>>? Renewed;

    public MapRoom? Room(string? id) => id == null ? null : Rooms.FirstOrDefault(r => Names.Same(r.Id, id));

    protected override bool Adds(string op) => op == "room.add";

    protected override void Replaced()
    {
        var old = before;
        Renewed?.Invoke(id =>
        {
            if (Room(id) != null) return id;
            int i = old.ToList().FindIndex(r => Names.Same(r.Id, id));
            return i >= 0 && i < Rooms.Count && Rooms[i].Name == old[i].Name ? Rooms[i].Id : null;
        });
    }

    protected override void Updated()
    {
        before = Rooms;
        var now = Project.Buildings.Values.Select(b => b.Building).ToList();
        if (!now.SequenceEqual(assigned, ReferenceEqualityComparer.Instance)) FindItems();   // 位置をドラッグしている間は、割り当ては変わらない
    }

    // ---------------------------------------------------------------- 領域

    public void Show(IReadOnlyList<RoomArea> areas)
    {
        Areas = areas;
        FindItems();
    }

    /// <summary>領域の設定を、基準点を含む領域に結び付ける（生成と同じ決め方。追加したばかりの設定も、描き直す前に結び付く）</summary>
    void FindItems()
    {
        items = new();
        assigned = Project.Buildings.Values.Select(b => b.Building).ToList();
        foreach (var group in Areas.Where(a => !a.Corridor).GroupBy(a => a.Building))
        {
            if (Project.RoomBuilding(group.Key) is not { } lb) continue;
            foreach (var item in lb.Building.Interior?.Regions?.Items ?? new())
            {
                var seed = item.Seed.Place(lb.Origin);
                var point = new Point(seed.X, seed.Y);
                if ((group.FirstOrDefault(a => a.Shape.Covers(point)) ?? group.FirstOrDefault(a => a.Region is { } r && Names.Same(r, item.Id))) is { } area) items[area] = item;
            }
        }
        shapes = Areas.Where(a => RoomOf(a) != null).GroupBy(a => RoomOf(a)!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g =>
        {
            var shape = Shapes.Union(g.Select(a => a.Shape).ToList());
            var c = shape.Centroid.Within(shape) ? shape.Centroid.Coordinate : shape.InteriorPoint.Coordinate;
            return (shape, new WorldPoint(Math.Round(c.X, 4), Math.Round(c.Y, 4)));
        }, StringComparer.OrdinalIgnoreCase);
    }

    Building? BuildingOf(RoomArea a) => Project.Buildings.GetValueOrDefault(a.Building)?.Building;

    /// <summary>領域に割り当てた部屋の UID（無ければ null）</summary>
    public string? RoomOf(RoomArea a) =>
        items.GetValueOrDefault(a) is { Room.IsSet: true } item ? item.Room.Value : BuildingOf(a)?.Interior?.Regions?.Default?.Room.Value;

    public IEnumerable<RoomArea> AreasOf(string room) => Areas.Where(a => RoomOf(a) is { } r && Names.Same(r, room));

    /// <summary>領域を割り当てた部屋の、形と重心</summary>
    public IEnumerable<(MapRoom Room, G Shape, WorldPoint Center)> Placed() =>
        Rooms.Where(r => shapes.ContainsKey(r.Id)).Select(r => (r, shapes[r.Id].Shape, shapes[r.Id].Center));

    // ---------------------------------------------------------------- ミニマップでの位置

    /// <summary>ミニマップの縮尺</summary>
    public double MapScale { get; private set; } = 1;
    /// <summary>機能的なドアのある部屋の種類</summary>
    HashSet<string> doorTypes = new();

    /// <summary>aumap-render minimap の結果: 縮尺と、ドアのボタンが出る部屋。前と変わったら true</summary>
    public bool ShowMinimap(double mapScale, IReadOnlySet<string> doorRooms)
    {
        var types = Rooms.Where(r => doorRooms.Contains(r.Id)).Select(r => r.SystemType).OfType<string>().ToHashSet();
        bool changed = mapScale != MapScale || !types.SetEquals(doorTypes);
        (MapScale, doorTypes) = (mapScale, types);
        return changed;
    }

    /// <summary>サボタージュの種類 → 書いていないときのボタンの位置（aumap-render minimap の結果）</summary>
    Dictionary<string, WorldPoint> usualButtons = new();

    public bool ShowButtons(IEnumerable<(string Kind, WorldPoint At)> usual)
    {
        var next = usual.ToDictionary(b => b.Kind, b => b.At);
        bool changed = next.Count != usualButtons.Count || next.Any(b => !usualButtons.TryGetValue(b.Key, out var at) || at != b.Value);
        usualButtons = next;
        return changed;
    }

    /// <summary>ミニマップに出るサボタージュのボタンと、その位置（復旧するコンソールも、書いた位置も無い物は出ない）</summary>
    public IEnumerable<(SabotageKind Kind, WorldPoint At)> SabotageButtons()
    {
        foreach (var s in Map.Sabotages ?? new())
            if (SabotageKind.Of(s.Kind) is { } kind && (s.ButtonAt ?? (usualButtons.TryGetValue(s.Kind, out var at) ? at : null)) is { } place) yield return (kind, place);
    }

    public static JsonObject ButtonOp(string kind, WorldPoint? at) =>
        Op("sabotage.set", ("kind", kind), ("set", Of(("buttonAt", at is { } p ? new JsonArray(Math.Round(p.X, 3), Math.Round(p.Y, 3)) : null))));

    /// <summary>ミニマップに、ドアサボタージュのボタンが出る部屋か</summary>
    public bool HasDoorButton(MapRoom room) => room.SystemType is { } type && doorTypes.Contains(type);

    /// <summary>ミニマップで実際に出す位置（領域の無い部屋は null）</summary>
    public MinimapPlaces? PlacesOf(MapRoom room) => shapes.TryGetValue(room.Id, out var s) ? MinimapPlaces.Of(room.Minimap, s.Center, MapScale) : null;

    /// <summary>位置（labelAt・countAt・doorAt）を変える操作。null なら既定に戻す</summary>
    public static JsonObject PlaceOp(string room, params (string Key, WorldPoint? At)[] places) => Op("room.set", ("room", room), ("set", Of(("minimap",
        Of(places.Select(p => (p.Key, p.At is { } at ? (JsonNode)new JsonArray(Math.Round(at.X, 3), Math.Round(at.Y, 3)) : null)).ToArray())))));

    /// <summary>すべての部屋を既定の位置に戻す</summary>
    public void ResetPlaces() => Apply(UiText.T("RoomSettingsPanel.Refresh.8"),
        Rooms.Where(r => r.Minimap != null).Select(r => Op("room.set", ("room", r.Id), ("set", Of(("minimap", null)))))
            .Concat((Map.Sabotages ?? new()).Where(s => s.ButtonAt != null).Select(s => ButtonOp(s.Kind, null))).ToArray());
    public bool HasPlaces => Rooms.Any(r => r.Minimap != null) || Map.Sabotages?.Any(s => s.ButtonAt != null) == true;

    // ---------------------------------------------------------------- 操作

    static bool Same(string? a, string? b) => a == null ? b == null : b != null && Names.Same(a, b);

    /// <summary>領域に部屋を割り当てる（room が null なら、どの部屋にも割り当てない）</summary>
    public void Assign(RoomArea a, string? room)
    {
        if (BuildingOf(a) is not { } b || Same(RoomOf(a), room)) return;
        Apply(UiText.T(room == null ? "MapRoomsSession.Assign.1" : "MapRoomsSession.Assign.2"), AssignOp(a, b, room));
    }

    JsonObject AssignOp(RoomArea a, Building b, string? room)
    {
        if (a.Corridor) return Op("corridor.set", ("corridor", b.Id), ("set", Of(("room", room))));
        var regions = b.Interior?.Regions;
        if (items.GetValueOrDefault(a) is { } item)
        {
            // 既定と同じ部屋なら、書かずに既定に従う
            var op = Op("region.set", ("building", b.Id), ("region", item.Id), ("set", new JsonObject()));
            if (room != null && Same(room, regions?.Default?.Room.Value)) op["clear"] = List(["room"]);
            else op["set"] = Of(("room", room));
            return op;
        }
        var used = (regions?.Items ?? new()).Select(r => Names.Normalize(r.Id)).ToHashSet();
        var id = Enumerable.Range(1, int.MaxValue).Select(n => $"region{n}").First(x => !used.Contains(x));
        var origin = Project.Buildings[a.Building].Origin;
        var inside = a.Shape.InteriorPoint;
        return Op("region.add", ("building", b.Id), ("seed", new JsonArray(Math.Round(inside.X - origin.X, 4), Math.Round(inside.Y - origin.Y, 4))), ("set", Of(("id", id), ("room", room))));
    }

    /// <summary>オリジナルの部屋（その部屋だけの種類も）を追加する。area を渡すと、割り当てるところまでを 1 つの編集にする。追加した部屋の UID（断ったら null）</summary>
    public string? AddRoom(RoomArea? area = null)
    {
        int n = Rooms.Count + 1;
        string Name(int i) => UiText.T("MapRoomsSession.NewName.1", new { n = i });
        while (Rooms.Any(r => r.Name == Name(n))) n++;
        var type = RoomTypes.NewName(Map, Name(n));
        var alias = NewAlias();
        List<JsonObject> ops = [AddType(type, Name(n)), Op("room.add", ("as", alias), ("name", Name(n)), ("systemType", type))];
        if (area != null && BuildingOf(area) is { } b) ops.Add(AssignOp(area, b, alias));
        return Apply(UiText.T("MapRoomsSession.AddRoom.1"), ops.ToArray())?.FirstOrDefault(id => Uids.IsUid(id, Uids.Room));
    }

    static JsonObject AddType(string type, string room) => Op("roomType.add", ("name", type), ("text", Value(RoomTypes.NewText(type, room))));

    public void RemoveRoom(string id) => Apply(UiText.T("MapRoomsSession.DeleteRoom.1"), Op("room.remove", ("room", id)));

    public bool SetRoom(string label, string id, params (string, JsonNode?)[] set) => Apply(label, Op("room.set", ("room", id), ("set", Of(set)))) != null;

    /// <summary>部屋に、その部屋だけの新しい種類を作って使う</summary>
    public void NewTypeFor(MapRoom room)
    {
        var type = RoomTypes.NewName(Map, room.DisplayName);
        Apply(UiText.T("MapRoomsSession.NewTypeFor.1"), AddType(type, room.DisplayName), Op("room.set", ("room", room.Id), ("set", Of(("systemType", type)))));
    }

    public bool RenameType(string type, string name) => Apply(UiText.T("RoomSettingsPanel.Refresh.25"), Op("roomType.set", ("type", type), ("set", Of(("name", name))))) != null;
    public void RemoveType(string type) => Apply(UiText.T("MapRoomsSession.DeleteCustomType.1"), Op("roomType.remove", ("type", type)));

    // ---------------------------------------------------------------- 外部の変更

    /// <summary>部屋割りを、部屋・ミニマップでの位置 1 つ・部屋の種類・建物ごとに分けた物（重なりは、この単位で見る）</summary>
    static Dictionary<string, string> Parts(MapProject project)
    {
        var layout = RoomLayout.Of(project);
        static IEnumerable<(string, string)> Of(MapRoom r) =>
            new (string Key, WorldPoint? At)[] { ("label", r.Minimap?.LabelAt), ("count", r.Minimap?.CountAt), ("door", r.Minimap?.DoorAt) }
                .Where(p => p.At != null).Select(p => ($"place/{r.Id}/{p.Key}", $"\"{r.Id}\" {p.At}")).Prepend(("room/" + r.Id, ModelJson.Write(r with { Minimap = null })));
        return layout.Rooms.SelectMany(Of).Concat(layout.SystemTypes.Select(t => ("type/" + t.Name, ModelJson.Write(t))))
            .Concat(layout.Buildings.Select(b => ("building/" + b.Key, ModelJson.Write(b.Value))))
            .Concat((layout.SabotageButtons ?? new()).Select(b => ("button/" + b.Key, b.Value.ToString()))).DistinctBy(p => p.Item1).ToDictionary(p => p.Item1, p => p.Item2);
    }

    public override bool Conflicts(MapProject next)
    {
        var (start, mine, theirs) = (Parts(Origin), Parts(Settled), Parts(next));
        static HashSet<string> Changed(Dictionary<string, string> from, Dictionary<string, string> to) =>
            from.Keys.Union(to.Keys).Where(k => from.GetValueOrDefault(k) != to.GetValueOrDefault(k)).ToHashSet();
        var external = Changed(start, theirs);
        if (external.Overlaps(Changed(start, mine))) return true;
        // 削除した部屋が、外部で新しく割り当てられた・ミニマップで動かされた
        var removed = start.Keys.Where(k => k.StartsWith("room/", StringComparison.Ordinal) && !mine.ContainsKey(k)).Select(k => k["room/".Length..]).ToList();
        return removed.Any(id => external.Any(k => theirs.GetValueOrDefault(k)?.Contains($"\"{id}\"", StringComparison.OrdinalIgnoreCase) == true));
    }

    protected override JsonArray Restore(MapProject next) => new(Op("rooms.replace", ("content", ModelJson.ToNode(RoomLayout.Of(Origin)))));

    /// <summary>.aumap と、割り当てを変えた建物のファイル</summary>
    public override IReadOnlyList<string> WrittenFiles => [Origin.AumapFile, .. Project.Buildings.Values.Select(b => b.Placement.File)];

    public override HeldEdit Held(MapProject external, IReadOnlyList<ChangeRecord> changes) => new("rooms", Map.Id, name, Origin.AumapFile, Edits,
        ModelJson.ToNode(RoomLayout.Of(Origin)), ModelJson.ToNode(RoomLayout.Of(Settled)), ModelJson.ToNode(RoomLayout.Of(external)), changes);
}
