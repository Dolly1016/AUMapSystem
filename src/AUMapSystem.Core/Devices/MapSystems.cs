namespace AUMapSystem.Core;

/// <summary>生成したドア 1 枚の位置（ワールド座標）と、閉める部屋、入っている除染室（Region は領域の UID。既定の領域なら null）</summary>
public sealed record BuiltDoor(string Building, string Door, WorldPoint At, string? Room, bool Decontaminates, string? Region);

public enum SystemPartKind { Door, Object, Region, Partition, TransportEnd }

/// <summary>システムの構成要素 1 つ。Building は建物の UID（屋外なら null）、Id はドア・オブジェクト・領域の UID か、境界の番号（既定の領域と移動装置の端は null）</summary>
public sealed record SystemPart(SystemPartKind Kind, string Label, string? Building, string? Id, WorldPoint? At);

/// <summary>マップの中のシステム 1 つ。Kind は MapSystems の種類、Id はその中で指す物（サボタージュの種類、移動装置の UID など）</summary>
public sealed record MapSystem(string Kind, string Id, string Name, string? Building, IReadOnlyList<SystemPart> Parts)
{
    public string Key => $"{Kind}:{Id}";
}

/// <summary>マップの中のシステムの一覧: ドアの仕組み・サボタージュ・ベント・移動装置・調べる装置・タスク。何が、どの建物の何でできているか</summary>
public static class MapSystems
{
    public const string Decontamination = "decontamination", Maze = "maze", Sensor = "sensor", Sight = "sight", Sabotage = "sabotage", DoorSabotage = "doorSabotage",
        Vents = "vents", Transport = "transport", Device = "device", Task = "task";
    /// <summary>一覧に出す順</summary>
    public static readonly string[] Kinds = [Decontamination, Maze, Sensor, Sight, Sabotage, DoorSabotage, Vents, Transport, Device, Task];
    public static string KindName(string kind) => UiText.T("system." + kind);

    /// <summary>doors は、生成したドア（無ければ、除染室のドアと、境界のドアの位置・ドアサボタージュの部屋は分からない）</summary>
    public static IReadOnlyList<MapSystem> Of(MapProject p, IReadOnlyList<BuiltDoor>? doors = null)
    {
        var made = doors ?? [];
        return [.. DoorSystems(p, made), .. Sights(p), .. Sabotages(p), .. DoorSabotages(p, made), .. VentGroups(p), .. Transports(p), .. DevicesOf(p), .. Tasks(p)];
    }

    static IEnumerable<LoadedBuilding> Rooms(MapProject p) =>
        p.Map.Buildings.Select(b => p.Buildings.GetValueOrDefault(b.Id)).OfType<LoadedBuilding>().Where(b => b.Building.Outline.IsRoom);

    // ---------------------------------------------------------------- ドア

    static SystemPart Door(MapProject p, LoadedBuilding lb, string id, IReadOnlyList<BuiltDoor> made)
    {
        var at = made.FirstOrDefault(d => Names.Same(d.Building, lb.Placement.Id) && Names.Same(d.Door, id))?.At;
        if (at == null && Named.Door(lb.Building, id) is { } door && MapLayout.Anchor(p, lb.Building, door) is { } a) at = new WorldPoint(a.X + lb.Origin.X, a.Y + lb.Origin.Y);
        return new(SystemPartKind.Door, Named.DoorLabel(lb.Building, id), lb.Placement.Id, id, at);
    }

    static IEnumerable<MapSystem> DoorSystems(MapProject p, IReadOnlyList<BuiltDoor> made)
    {
        var (rooms, mazes, sensors) = (new List<MapSystem>(), new List<MapSystem>(), new List<MapSystem>());
        foreach (var lb in Rooms(p))
        {
            var (b, id, name) = (lb.Building, lb.Placement.Id, lb.Building.DisplayName);
            var regions = b.Interior?.Regions;
            var washing = new List<(string? Region, string Name, WorldPoint? At, List<SystemPart> Parts)>();
            void Add(string? region, string label, WorldPoint? at) => washing.Add((region, region == null ? name : $"{name} {label}", at,
                [new(SystemPartKind.Region, label, id, region, at),
                 .. made.Where(d => d.Decontaminates && Names.Same(d.Building, id) && (d.Region == null ? region == null : region != null && Names.Same(d.Region, region))).Select(d => Door(p, lb, d.Door, made))]));
            if (regions?.Default?.Decontamination != null) Add(null, UiText.T("system.region.default"), null);
            foreach (var r in regions?.Items ?? []) if (r.Decontamination != null) Add(r.Id, r.Id, r.Seed.Place(lb.Origin));
            foreach (var o in b.Objects ?? [])
            {
                if (o.Decontaminating != true || washing.Count == 0) continue;
                var at = o.At.Place(lb.Origin);
                washing.MinBy(w => w.At is { } c ? Distance(c, at) : double.MaxValue).Parts.Add(new(SystemPartKind.Object, Named.ObjectLabel(p, o), id, o.Id, at));
            }
            rooms.AddRange(washing.Select(w => new MapSystem(Decontamination, w.Region == null ? id : $"{id}/{w.Region}", w.Name, id, w.Parts)));

            var all = (b.Doors ?? []).Select(d => (d.Id, d.Mechanism)).Concat((b.Interior?.Partitions ?? []).SelectMany(x => x.Doors ?? []).Select(d => (d.Id, d.Mechanism))).ToList();
            List<SystemPart> Of(params string[] kinds) => all.Where(d => kinds.Contains(d.Mechanism)).Select(d => Door(p, lb, d.Id, made)).ToList();
            if (Of(DoorMechanisms.Maze, DoorMechanisms.MazeExit) is { Count: > 0 } maze) mazes.Add(new(Maze, id, name, id, maze));
            if (Of(DoorMechanisms.Sensor) is { Count: > 0 } sensor) sensors.Add(new(Sensor, id, name, id, sensor));
        }
        return [.. rooms, .. mazes, .. sensors];
    }

    /// <summary>見え方: 見える範囲を変える領域と、見通しを決めた境界（建物ごと）</summary>
    static IEnumerable<MapSystem> Sights(MapProject p)
    {
        foreach (var lb in Rooms(p))
        {
            var (b, id) = (lb.Building, lb.Placement.Id);
            var parts = new List<SystemPart>();
            if (b.Interior?.Regions?.Default?.Light != null) parts.Add(new(SystemPartKind.Region, UiText.T("system.region.default"), id, null, null));
            parts.AddRange((b.Interior?.Regions?.Items ?? []).Where(r => r.Light != null).Select(r => new SystemPart(SystemPartKind.Region, r.Id, id, r.Id, r.Seed.Place(lb.Origin))));
            parts.AddRange((b.Interior?.Partitions ?? []).Select((x, i) => (x, i)).Where(x => x.x.Sight != null).Select(x =>
                new SystemPart(SystemPartKind.Partition, UiText.T("BuildingEditPanel.ShowPartition.1", new { pi = x.i }), id, x.i.ToString(System.Globalization.CultureInfo.InvariantCulture), Middle(x.x.Points).Place(lb.Origin))));
            if (parts.Count > 0) yield return new(Sight, id, b.DisplayName, id, parts);
        }
    }

    /// <summary>折れ線の、真ん中の線分の中点</summary>
    static RoomPoint Middle(IReadOnlyList<RoomPoint> line) => line.Count / 2 is var i ? new((line[i - 1].X + line[i].X) / 2, (line[i - 1].Y + line[i].Y) / 2) : default;

    /// <summary>ドアサボタージュ: 部屋と、その部屋で閉まるドア</summary>
    static IEnumerable<MapSystem> DoorSabotages(MapProject p, IReadOnlyList<BuiltDoor> made) =>
        made.Where(d => d.Room != null && p.Buildings.ContainsKey(d.Building)).GroupBy(d => d.Room!).Select(g =>
            new MapSystem(DoorSabotage, g.Key, Named.SystemType(p.Map, g.Key), null, g.Select(d => Door(p, p.Buildings[d.Building], d.Door, made)).ToList()));

    static double Distance(WorldPoint a, WorldPoint b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);

    // ---------------------------------------------------------------- コンソールとオブジェクト

    static SystemPart Object(MapProject p, ObjectHost host, PlacedObject o) => new(SystemPartKind.Object, Named.ObjectLabel(p, o), host.Building, o.Id, o.At.Place(host.Origin));

    /// <summary>オブジェクトのコンソールが受け付けるタスクの種類（コンソールでなければ空）</summary>
    public static IReadOnlyList<string> TaskTypes(MapProject p, PlacedObject o)
    {
        if (o.Console is not { } c) return [];
        var usual = ObjectInfo.Of(p, o)?.Def["console"] as System.Text.Json.Nodes.JsonObject;
        var own = c.TaskTypes ?? (usual?["taskTypes"] as System.Text.Json.Nodes.JsonArray)?.Select(x => (string)x!) ?? [];
        var steps = c.ValidTasks?.Select(v => v.TaskType) ?? (usual?["validTasks"] as System.Text.Json.Nodes.JsonArray)?.Select(x => (string)x!["taskType"]!) ?? [];
        return own.Concat(steps).Distinct().ToList();
    }

    static List<SystemPart> Consoles(MapProject p, string? type) => type == null ? [] :
        ObjectHost.All(p).SelectMany(h => h.Objects.Where(o => TaskTypes(p, o).Contains(type)).Select(o => Object(p, h, o))).ToList();

    static IEnumerable<MapSystem> Sabotages(MapProject p) => (p.Map.Sabotages ?? []).Select(s =>
        SabotageKind.Of(s.Kind) is { } kind ? new MapSystem(Sabotage, s.Kind, kind.Name, null, Consoles(p, kind.TaskType)) : new MapSystem(Sabotage, s.Kind, s.Kind, null, []));

    static IEnumerable<MapSystem> Tasks(MapProject p) => new[] { ("common", p.Map.Tasks?.Common), ("long", p.Map.Tasks?.Long), ("short", p.Map.Tasks?.Short) }
        .SelectMany(x => (x.Item2 ?? []).Select((t, i) => new MapSystem(Task, $"{x.Item1}/{i}", AssetCatalog.Label(p, t.Task), null,
            Consoles(p, t.TaskType ?? (string?)p.AssetType("tasks", t.Task)?.Def["taskType"]))));

    /// <summary>つながったベントのまとまり（1 つだけのベントも）</summary>
    static IEnumerable<MapSystem> VentGroups(MapProject p)
    {
        var rest = Devices.Vents(p).ToList();
        for (int n = 1; rest.Count > 0; n++)
        {
            var group = new List<PlacedVent> { rest[0] };
            rest.RemoveAt(0);
            for (int i = 0; i < group.Count; i++)
                foreach (var next in rest.Where(v => p.Map.Vents?.Links?.Any(l => l.Joins(group[i].Ref, v.Ref)) == true).ToList()) { group.Add(next); rest.Remove(next); }
            yield return new(Vents, group[0].Object.Id, UiText.T("system.vents.group", new { n }), null, group.Select(v => Object(p, v.Host, v.Object)).ToList());
        }
    }

    static IEnumerable<MapSystem> DevicesOf(MapProject p) => Devices.Kinds.Select(k => new MapSystem(Device, k.Id, UiText.T("device." + k.Id), null,
        ObjectHost.All(p).SelectMany(h => h.Objects.Where(o => o.Device == k.Id).Select(o => Object(p, h, o))).ToList())).Where(s => s.Parts.Count > 0);

    // ---------------------------------------------------------------- 移動装置

    static IEnumerable<MapSystem> Transports(MapProject p) => (p.Map.Transports ?? []).Select(t =>
    {
        var placed = PlacedTransport.Of(p, t);
        SystemPart End(TransportEnd e, bool from) => new(SystemPartKind.TransportEnd, placed?.EndName(from) ?? (from ? "from" : "to"), e.Building, null, PlacedTransport.At(p, e));
        return new MapSystem(Transport, t.Id, Named.TransportLabel(t), null, [End(t.From, true), End(t.To, false)]);
    });
}
