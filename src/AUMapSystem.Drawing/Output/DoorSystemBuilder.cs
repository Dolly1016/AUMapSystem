using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>
/// 除染室と迷路（目録の doorSystems）。形が全部できてから、接続したドアを外す前に作り、外した後に Output を呼ぶ。
///   除染室  領域の設定。領域に面したドアと、その内と外のボタンの位置、除染中だけ表示するオブジェクトを決める
///   迷路    建物の中の迷路のドアから、小部屋どうしのつながりを計算する
/// 接続したドアは、ゲームに渡す方（手前の建物）のドアに書く。どちらも、ゲームの仕組みの番号（SystemTypes）を 1 つずつ使う
/// </summary>
public sealed class DoorSystemBuilder
{
    /// <summary>使う番号。ほかの仕組みが使わない物だけを、除染室の番号から順に使う</summary>
    static readonly string[] Systems =
    [
        "Decontamination", "Decontamination2", "Decontamination3", "Showers", "Records", "Lounge", "MainHall", "Medical",
        "MiningPit", "FishingDock", "RecRoom", "Lookout", "Beach", "Highlands", "SleepingQuarters", "Kitchen",
    ];
    const int MaxMazeDoors = 32;
    /// <summary>ドアのすぐ前から、ボタンの位置まで</summary>
    const double ButtonAway = 0.25;
    /// <summary>閉じたドアの当たり判定から離す量</summary>
    const double DoorClearance = 0.05;
    /// <summary>煙を出す所の間隔（Polus の除染室は 2.6 × 1.7 に 1 つ）</summary>
    const double SprayStep = 2.4;

    readonly MapProject project;
    readonly IReadOnlyDictionary<string, RoomBuildResult> rooms;
    readonly DiagnosticLog diags;
    readonly IEnumerable<LoadedBuilding> buildings;
    readonly Dictionary<(string Building, string Door), JsonObject> outputs = new();
    readonly HashSet<JsonObject> used = new();
    readonly List<(JsonObject Object, JsonObject Room)> shown = new();

    public DoorSystemBuilder(MapProject project, IReadOnlyDictionary<string, RoomBuildResult> rooms, DiagnosticLog diags, IEnumerable<LoadedBuilding>? buildings = null)
    {
        (this.project, this.rooms, this.diags, this.buildings) = (project, rooms, diags, buildings ?? project.Buildings.Values);
        foreach (var (id, shape) in rooms)
            for (int i = 0; i < shape.Doors.Count; i++)
                if (shape.Doors[i].DoorId is { } door) outputs[Key(id, door)] = shape.Output["doors"]![i]!.AsObject();
    }

    static (string, string) Key(string building, string door) => (Names.Normalize(building), Names.Normalize(door));

    public JsonObject? Output()
    {
        var washing = new JsonArray();
        var mazes = new JsonArray();
        foreach (var lb in buildings.OrderBy(b => b.Placement.Id, StringComparer.Ordinal))
        {
            if (!rooms.TryGetValue(lb.Placement.Id, out var shape)) continue;
            var places = new List<(G Shape, JsonObject Made)>();
            foreach (var room in shape.Regions)
                if (Settings(lb.Building, room.Item) is { } settings && Decontaminate(lb, shape, room.Shape, room.Item, settings) is { } made) { washing.Add(made); places.Add((room.Shape, made)); }
            CollectObjects(lb, shape, places);
            if (Maze(lb, shape) is { } maze) mazes.Add(maze);
        }
        int count = washing.Count + mazes.Count;
        if (count == 0) return null;
        if (count > Systems.Length) { diags.Add(DiagnosticCode.DoorSystemLimit, project.AumapFile, "", new { max = Systems.Length, count }); return null; }
        int k = 0;
        foreach (var o in washing.Concat(mazes)) o!["system"] = Systems[k++];
        foreach (var (o, room) in shown) o["decontaminating"] = room["system"]!.GetValue<string>();
        return new JsonObject { ["decontaminations"] = washing, ["mazes"] = mazes };
    }

    /// <summary>ドアの一覧（接続したドアを外した後に呼ぶ。閉める部屋は、ゲームに渡す方のドアだけに付く）</summary>
    public IReadOnlyList<BuiltDoor> Doors()
    {
        var made = new List<BuiltDoor>();
        foreach (var lb in buildings)
        {
            if (!rooms.TryGetValue(lb.Placement.Id, out var shape)) continue;
            var washing = Decontaminating(lb.Building, shape).ToLookup(d => Names.Normalize(d.Door), d => d.Region);
            foreach (var d in shape.Doors.Where(d => d.DoorId != null && !d.Doorless))
            {
                var region = washing[Names.Normalize(d.DoorId!)].ToList();
                var o = outputs.GetValueOrDefault(Key(lb.Placement.Id, d.DoorId!));
                var room = o?.Parent == null || o["mechanism"] != null ? null : (string?)o["room"];
                made.Add(new(lb.Placement.Id, d.DoorId!, new WorldPoint(Math.Round(d.Center.X, 4), Math.Round(d.Center.Y, 4)), room, region.Count > 0, region.FirstOrDefault()));
            }
        }
        return made;
    }

    static Decontamination? Settings(Building b, RegionItem? item) => item != null ? item.Decontamination : b.Interior?.Regions?.Default?.Decontamination;

    /// <summary>この領域に面したドア（輪郭のドアと、境界のドア）</summary>
    static List<DoorInfo> DoorsOf(RoomBuildResult shape, G region) =>
        shape.Doors.Where(d => !d.Doorless && d.DoorId != null && (On(region, d.Inside) || d.Edge < 0 && On(region, d.Outside))).ToList();

    /// <summary>除染室の領域の設定（既定なら null）と、面しているドアの UID</summary>
    public static IEnumerable<(string? Region, string Door)> Decontaminating(Building b, RoomBuildResult shape) =>
        shape.Regions.Where(r => Settings(b, r.Item) != null).SelectMany(r => DoorsOf(shape, r.Shape).Select(d => (r.Item?.Id, d.DoorId!))).Distinct();

    /// <summary>除染中だけ表示するオブジェクトを、いちばん近い除染室に入れる</summary>
    void CollectObjects(LoadedBuilding lb, RoomBuildResult shape, List<(G Shape, JsonObject Made)> places)
    {
        for (int i = 0; i < (lb.Building.Objects?.Count ?? 0); i++)
        {
            var o = lb.Building.Objects![i];
            if (o.Decontaminating != true || o.Console != null || o.Device != null) continue;
            if (places.Count == 0) { diags.Add(DiagnosticCode.DecontaminatingObjectAlone, lb.Placement.File, $"/objects/{i}/decontaminating", new { name = Named.ObjectLabel(project, o) }); continue; }
            var at = Shapes.F.CreatePoint(new Coordinate(o.At.X + lb.Origin.X, o.At.Y + lb.Origin.Y));
            var room = places.MinBy(p => p.Shape.Distance(at)).Made;
            foreach (var part in (shape.Output["objects"]?.AsArray() ?? []).OfType<JsonObject>().Where(x => (string)x["id"]! == o.Id || (string)x["id"]! == o.Id + "_front")) shown.Add((part, room));
        }
    }

    static bool On(G area, Coordinate? at) => at != null && area.Contains(Shapes.F.CreatePoint(at));

    // ---------------------------------------------------------------- 除染室

    /// <summary>
    /// 横の壁のドアの奥側の点を、閉じたドアの当たり判定（壁の厚み + 高さ）の外へ出す。
    /// 中にあると、ゲームは「間に物がある」と見て、ボタンを使えなくする
    /// </summary>
    static Coordinate ClearOfDoor(DoorInfo d, Coordinate at)
    {
        if (d.Kind != DoorKinds.Front || d.Side == "south" || at.Y <= d.Center.Y) return at;
        return new Coordinate(at.X, Math.Max(at.Y, d.Center.Y + d.Thickness + d.Height + DoorClearance));
    }

    JsonObject? Decontaminate(LoadedBuilding lb, RoomBuildResult shape, G region, RegionItem? item, Decontamination settings)
    {
        string file = lb.Placement.File, name = item?.Id ?? lb.Building.DisplayName;
        int index = item == null ? -1 : lb.Building.Interior!.Regions!.Items!.IndexOf(item);
        string ptr = item == null ? "/interior/regions/default/decontamination" : $"/interior/regions/items/{index}/decontamination";
        var doors = DoorsOf(shape, region).OrderByDescending(d => d.Center.Y).ThenBy(d => d.Center.X).ToList();
        if (doors.Count is < Decontamination.MinDoors or > Decontamination.MaxDoors) { diags.Add(DiagnosticCode.DecontaminationDoors, file, ptr, new { region = name, count = doors.Count, min = Decontamination.MinDoors, max = Decontamination.MaxDoors }); return null; }
        var inside = region.InteriorPoint.Coordinate;
        bool leaves = shape.Doors.Any(d => d.Doorless && On(region, d.Inside)) || shape.OpenEdges.Any(e => region.Distance(e.Centroid) < 0.1)
            || Cells(shape, doors).FirstOrDefault(c => On(c, inside)) is { } cell && cell.Difference(region.Buffer(0.02)).Area > 0.05;
        if (leaves) { diags.Add(DiagnosticCode.DecontaminationOpen, file, ptr, new { region = name }); return null; }

        var ends = new JsonArray();   // 番号は、上から・左からの順
        for (int i = 0; i < doors.Count; i++)
        {
            var d = doors[i];
            var o = Emitted(lb.Placement.Id, d.DoorId!);
            if (o == null || !d.Functional || d.Mechanism != null || o["mechanism"] != null || o["functional"] != null || !ShipDoor.Supports(o["template"]?.GetValue<string>(), DoorMechanisms.Decontamination) || !used.Add(o))
            {
                diags.Add(DiagnosticCode.DoorMechanismConflict, file, ptr, new { door = Named.DoorLabel(lb.Building, d.DoorId!), region = name });
                return null;
            }
            Mark(o, DoorMechanisms.Decontamination, d.DoorId!);
            var (near, far) = On(region, d.Inside) ? (d.Inside!, d.Outside!) : (d.Outside!, d.Inside!);
            (near, far) = (ClearOfDoor(d, near), ClearOfDoor(d, far));
            double dx = near.X - far.X, dy = near.Y - far.Y, length = Math.Sqrt(dx * dx + dy * dy);
            (dx, dy) = (dx / length * ButtonAway, dy / length * ButtonAway);
            ends.Add(new JsonObject { ["door"] = d.DoorId, ["inside"] = Pt(near.X + dx, near.Y + dy), ["outside"] = Pt(far.X - dx, far.Y - dy) });
        }
        var shell = Shapes.Polys(region).MaxBy(p => p.Area)!.Shell;
        return new JsonObject
        {
            ["name"] = name, ["openSeconds"] = settings.OpenSeconds ?? Decontamination.DefaultSeconds, ["washSeconds"] = settings.WashSeconds ?? Decontamination.DefaultSeconds,
            ["area"] = new JsonArray([.. shell.Coordinates.SkipLast(1).Select(c => (JsonNode)Pt(c.X, c.Y))]),
            ["sprays"] = new JsonArray([.. (settings.Smoke == false ? [] : Sprays(region)).Select(c => (JsonNode)Pt(c.X, c.Y))]),
            ["doors"] = ends,
        };
    }

    /// <summary>煙を出す所。領域の範囲を等間隔に割り、領域の中の点を使う</summary>
    static IEnumerable<Coordinate> Sprays(G region)
    {
        var env = region.EnvelopeInternal;
        int nx = Math.Max(1, (int)Math.Round(env.Width / SprayStep)), ny = Math.Max(1, (int)Math.Round(env.Height / SprayStep));
        var points = Enumerable.Range(0, nx * ny).Select(k => new Coordinate(env.MinX + env.Width * (k % nx + 0.5) / nx, env.MinY + env.Height * (k / nx + 0.5) / ny)).Where(c => On(region, c)).ToList();
        return points.Count > 0 ? points : [region.InteriorPoint.Coordinate];
    }

    // ---------------------------------------------------------------- 迷路

    JsonObject? Maze(LoadedBuilding lb, RoomBuildResult shape)
    {
        string file = lb.Placement.File;
        List<DoorInfo> Of(string mechanism) => shape.Doors.Where(d => d.Mechanism == mechanism && d.Functional && !d.Doorless && d.DoorId != null).ToList();
        var (doors, exits) = (Of(DoorMechanisms.Maze), Of(DoorMechanisms.MazeExit));
        if (doors.Count + exits.Count == 0) return null;
        if (doors.Count + exits.Count > MaxMazeDoors) { diags.Add(DiagnosticCode.MazeDoorLimit, file, "/doors", new { max = MaxMazeDoors, count = doors.Count + exits.Count }); return null; }
        if (exits.Count == 1) { diags.Add(DiagnosticCode.MazeExitCount, file, "/doors"); return null; }

        var cells = Cells(shape, [.. doors, .. exits]);
        int CellOf(Coordinate? at) => at == null ? -1 : cells.FindIndex(c => c.Distance(Shapes.F.CreatePoint(at)) < 0.1);
        var sides = new Dictionary<int, List<string>>();
        var joined = Enumerable.Range(0, cells.Count).ToArray();
        int Root(int i) => joined[i] == i ? i : joined[i] = Root(joined[i]);
        foreach (var d in doors)
        {
            int a = CellOf(d.Inside), b = d.Edge < 0 ? CellOf(d.Outside) : -1;
            if (a < 0 || b < 0 || a == b) { diags.Add(DiagnosticCode.MazeDoorSides, file, "/doors", new { door = Named.DoorLabel(lb.Building, d.DoorId!) }); return null; }
            foreach (var side in new[] { a, b }) (sides.TryGetValue(side, out var list) ? list : sides[side] = []).Add(d.DoorId!);
            joined[Root(a)] = Root(b);
        }
        if (sides.Keys.Select(Root).Distinct().Count() > 1) { diags.Add(DiagnosticCode.MazeUnreachable, file, "/doors"); return null; }

        foreach (var d in doors.Concat(exits))
            if (Emitted(lb.Placement.Id, d.DoorId!) is { } o && used.Add(o)) Mark(o, d.Mechanism!, d.DoorId!);
        static JsonArray Ids(IEnumerable<string> ids) => new([.. ids.Select(x => (JsonNode)x)]);
        return new JsonObject
        {
            ["name"] = lb.Building.DisplayName, ["doors"] = Ids(doors.Select(d => d.DoorId!)), ["exits"] = Ids(exits.Select(d => d.DoorId!)),
            ["rooms"] = new JsonArray([.. sides.OrderBy(kv => kv.Key).Select(kv => (JsonNode)Ids(kv.Value))]),
        };
    }

    /// <summary>closed のドアを閉めたときの、行き来できる範囲ごとの床。ほかのドアと通行口は通れるとみなす</summary>
    static List<G> Cells(RoomBuildResult shape, List<DoorInfo> closed)
    {
        var walls = shape.ThinWalls.Select(w => w.Base).Concat(closed.Where(d => d.Edge < 0).Select(d => (G)Closed(d)));
        return Shapes.Polys(Shapes.SolidDifference(shape.F, Shapes.Union([.. walls]))).Where(p => p.Area > 0.05).Select(p => (G)p).ToList();
    }

    /// <summary>境界のドアが閉じたときにふさぐ範囲</summary>
    static Polygon Closed(DoorInfo d)
    {
        const double m = 0.05;
        var (a, b) = (d.Inside!, d.Outside!);
        return d.Kind == "front" ? Shapes.Box(d.Opening[0] - m, a.Y + m, d.Opening[1] + m, b.Y - m) : Shapes.Box(a.X + m, (d.ColliderFrom ?? d.Opening[0]) - m, b.X - m, d.Opening[1] + m);
    }

    // ---------------------------------------------------------------- 共通

    /// <summary>ゲームに渡すドア。接続して奥になったドアは、手前の建物のドア</summary>
    JsonObject? Emitted(string building, string door)
    {
        if (outputs.GetValueOrDefault(Key(building, door)) is { Parent: not null } own) return own;
        foreach (var c in project.Layout.Connections)
        {
            var (parent, child) = (Key(c.Parent, c.ParentDoor), Key(c.Child, c.ChildDoor));
            if (Key(building, door) is var key && key != parent && key != child) continue;
            if (outputs.GetValueOrDefault(key == parent ? child : parent) is { Parent: not null } other) return other;
        }
        return null;
    }

    /// <summary>ドアに仕組みと UID を書き、ドアサボタージュの設定を外す</summary>
    static void Mark(JsonObject door, string mechanism, string id)
    {
        door["mechanism"] = mechanism;
        door["id"] = id;
        foreach (var key in new[] { "room", "doorOpening", "closeSeconds", "distance", "at" }) door.Remove(key);
    }

    static JsonArray Pt(double x, double y) => new(Math.Round(x, 4), Math.Round(y, 4));
}
