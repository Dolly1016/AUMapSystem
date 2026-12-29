using System.Text.RegularExpressions;
using AUMapSystem.Core;

namespace AUMapSystem.Operations;

/// <summary>ゲームの部屋の設定（room.set で変える所）</summary>
public sealed record RoomSettings
{
    /// <inheritdoc cref="MapRoom.Name"/>
    public string? Name { get; init; }
    /// <inheritdoc cref="MapRoom.SystemType"/>
    public string? SystemType { get; init; }
    /// <inheritdoc cref="MapRoom.Minimap"/>
    public RoomMinimap? Minimap { get; init; }
    /// <inheritdoc cref="MapRoom.DoorOpening"/>
    [Choices("auto", "minigame")]
    public string? DoorOpening { get; init; }
    /// <inheritdoc cref="MapRoom.DoorCloseSeconds"/>
    public double? DoorCloseSeconds { get; init; }
}

[Operation("room.add", "MapRoomsSession.AddRoom.1")]
public sealed record AddRoom : Operation
{
    public string? Name { get; init; }
    public string? SystemType { get; init; }
    public Patch<RoomSettings>? Set { get; init; }

    public override string Apply(MapDraft draft)
    {
        var rooms = draft.Map.Rooms ?? new();
        var room = new MapRoom { Id = Uids.New(Uids.Room, rooms.Select(r => r.Id)), Name = Texts.Clean(Name), SystemType = SystemType };
        if (Set != null) room = SetRoom.Change(room, Set);
        SetRoom.CheckType(draft, room);
        draft.Map = draft.Map with { Rooms = [.. rooms, room] };
        return room.Id;
    }
}

[Operation("room.set", "op.label.set")]
public sealed record SetRoom : Operation
{
    public required string Room { get; init; }
    public required Patch<RoomSettings> Set { get; init; }
    string changed = "";

    public override string? Apply(MapDraft draft)
    {
        var room = draft.Room(Room);
        var next = Change(room, Set);
        CheckType(draft, next);
        draft.Map = draft.Map with { Rooms = draft.Map.Rooms!.Select(r => r == room ? next : r).ToList() };
        changed = next.DisplayName;
        return null;
    }

    protected override string LabelName(MapDraft draft) => changed;

    internal static MapRoom Change(MapRoom r, Patch<RoomSettings> set)
    {
        var s = set.Apply(new RoomSettings { Name = r.Name, SystemType = r.SystemType, Minimap = r.Minimap, DoorOpening = r.DoorOpening, DoorCloseSeconds = r.DoorCloseSeconds });
        return r with { Name = Texts.Clean(s.Name), SystemType = s.SystemType, Minimap = RoomMinimap.OrNull(s.Minimap), DoorOpening = s.DoorOpening, DoorCloseSeconds = s.DoorCloseSeconds };
    }

    /// <summary>部屋の種類は、ゲームにある物かマップ定義で足した物で、1 つの部屋にだけ使える</summary>
    internal static void CheckType(MapDraft draft, MapRoom room)
    {
        if (room.SystemType is not { } type) return;
        if (!GameTypes.SystemTypes.Contains(type) && draft.Map.Definition?.SystemTypes?.Any(t => t.Name == type) != true)
            throw new OperationException(DiagnosticCode.MapSystemTypeUnknown, new { room = room.DisplayName, systemType = type });
        if (draft.Map.Rooms?.FirstOrDefault(r => r.SystemType == type && r.Id != room.Id) is { } other)
            throw new OperationException(DiagnosticCode.MapRoomTypeDuplicate, new { room = room.DisplayName, systemType = type, other = other.DisplayName });
    }
}

[Operation("room.remove", "MapRoomsSession.DeleteRoom.1")]
public sealed record RemoveRoom : Operation
{
    public required string Room { get; init; }

    /// <summary>部屋を消す。指していた所（領域・ドア・コンソール）は、部屋の指定を外す</summary>
    public override string? Apply(MapDraft draft)
    {
        var id = draft.Room(Room).Id;
        draft.Map = draft.Map with { Rooms = ListEdits.OrNull(draft.Map.Rooms!.Where(r => !Names.Same(r.Id, id))) };
        RoomUse.Clear(draft, r => Names.Same(r, id));
        return null;
    }
}

/// <summary>部屋を指している所（領域・ドア・コンソール）</summary>
static class RoomUse
{
    /// <summary>gone の部屋の指定を外す。領域は未割り当てにする</summary>
    public static void Clear(MapDraft draft, Func<string, bool> gone)
    {
        bool Gone(string? r) => r != null && gone(r);
        Change(draft, b => b.Id, (_, room) => Gone(room) ? null : room, (_, room) => Gone(room.Value) ? Maybe<string>.Of(null) : room);
        Outdoor(draft, (_, room) => Gone(room) ? null : room);
    }

    /// <summary>屋外のコンソールの、部屋の指定を変える（オブジェクトの UID と今の部屋 → 新しい部屋）</summary>
    public static void Outdoor(MapDraft draft, Func<string, string?, string?> place)
    {
        if (draft.Map.Objects is not { } objects) return;
        var next = objects.Select(o => o.Console is { } c && place(o.Id, c.Room) is var room && room != c.Room ? o with { Console = c with { Room = room } } : o).ToList();
        if (!next.SequenceEqual(objects)) draft.Map = draft.Map with { Objects = next };
    }

    /// <summary>
    /// すべての建物の、部屋の指定を変える。at は建物の情報（null ならその建物はそのまま）、place は既定・ドア・コンソール（ID と今の部屋 → 新しい部屋）、region は領域の設定
    /// </summary>
    public static void Change<T>(MapDraft draft, Func<Building, T?> at, Func<(T At, string Kind, string Id), string?, string?> place, Func<(T At, string Id), Maybe<string>, Maybe<string>> region) where T : class
    {
        var project = draft.Project;
        foreach (var b in project.Buildings.Values.Select(x => x.Building).Concat(project.Unplaced.Select(u => u.Building)).ToList())
        {
            if (at(b) is not { } t) continue;
            string? Room(string kind, string id, string? now) => place((t, kind, id), now);
            var next = b;
            if (b.Interior?.Regions is { } regions)
            {
                var room = Room(Default, "", regions.Default?.Room.Value);
                next = Interiors.Regions(next, r => r with
                {
                    Default = SetDefault(r.Default, room),
                    Items = r.Items?.Select(i => i with { Room = region((t, i.Id), i.Room) }).ToList(),
                });
            }
            else if (Room(Default, "", null) is { } room) next = Interiors.Regions(next, r => r with { Default = SetDefault(null, room) });
            if (next.Doors != null) next = next with { Doors = next.Doors.Select(d => d with { Room = Room(Door, d.Id, d.Room) }).ToList() };
            if (next.Interior?.Partitions?.Any(p => p.Doors != null) == true)
                next = Interiors.Partitions(next, next.Interior.Partitions.Select(p => p with { Doors = p.Doors?.Select(d => d with { Room = Room(Door, d.Id, d.Room) }).ToList() }));
            if (next.Objects?.Any(o => o.Console != null) == true)
                next = next with { Objects = next.Objects.Select(o => o.Console == null ? o : o with { Console = o.Console with { Room = Room(Console, o.Id, o.Console.Room) } }).ToList() };
            if (ModelJson.Write(next) != ModelJson.Write(b)) draft.Set(next);
        }
    }

    public const string Default = "default", Door = "door", Console = "console";

    static RegionSettings? SetDefault(RegionSettings? d, string? room) =>
        (d ?? new RegionSettings()) with { Room = default } == new RegionSettings() && room == null ? null : (d ?? new RegionSettings()) with { Room = room == null ? Maybe<string>.Unset : Maybe<string>.Of(room) };
}

// ---------------------------------------------------------------- このマップで追加した部屋の種類

/// <summary>部屋の種類の設定（roomType.set で変える所）</summary>
public sealed record RoomTypeSettings
{
    /// <inheritdoc cref="TypeDef.Name"/>
    public string? Name { get; init; }
    /// <inheritdoc cref="TypeDef.Text"/>
    public Dictionary<string, string>? Text { get; init; }
}

[Operation("roomType.add", "MapRoomsSession.NewTypeFor.1")]
public sealed record AddRoomType : Operation
{
    public required string Name { get; init; }
    public Dictionary<string, string>? Text { get; init; }

    public override string Apply(MapDraft draft)
    {
        var name = RoomTypes.Checked(draft.Map, Name, null);
        RoomTypes.Set(draft, [.. RoomTypes.Of(draft.Map), new TypeDef { Name = name, Text = Text }]);
        return name;
    }
}

[Operation("roomType.set", "op.label.set")]
public sealed record SetRoomType : Operation
{
    public required string Type { get; init; }
    public required Patch<RoomTypeSettings> Set { get; init; }
    string changed = "";

    /// <summary>部屋の種類を変える。名前を変えたら、その種類の部屋と、タスクの一覧に出す部屋（startAt）も付け替える</summary>
    public override string? Apply(MapDraft draft)
    {
        var type = RoomTypes.Find(draft.Map, Type);
        var s = Set.Apply(new RoomTypeSettings { Name = type.Name, Text = type.Text });
        var name = changed = RoomTypes.Checked(draft.Map, s.Name ?? "", type.Name);
        RoomTypes.Set(draft, RoomTypes.Of(draft.Map).Select(t => t == type ? t with { Name = name, Text = s.Text is { Count: > 0 } ? s.Text : null } : t));
        RoomTypes.Rename(draft, type.Name, name);
        return null;
    }

    protected override string LabelName(MapDraft draft) => changed;
}

[Operation("roomType.remove", "MapRoomsSession.DeleteCustomType.1")]
public sealed record RemoveRoomType : Operation
{
    public required string Type { get; init; }

    /// <summary>部屋の種類を消す。その種類の部屋は、種類なしになる</summary>
    public override string? Apply(MapDraft draft)
    {
        var type = RoomTypes.Find(draft.Map, Type);
        RoomTypes.Set(draft, RoomTypes.Of(draft.Map).Where(t => t != type));
        RoomTypes.Rename(draft, type.Name, null);
        return null;
    }
}

/// <summary>このマップで追加した部屋の種類（マップ定義の systemTypes）</summary>
public static partial class RoomTypes
{
    public static IReadOnlyList<TypeDef> Of(MapDocument map) => map.Definition?.SystemTypes ?? new();

    /// <summary>
    /// 部屋の名前から、新しい種類の名前を作る（英数字の語をつないだ PascalCase。英数字が無ければ CustomRoom）。ゲームの種類・追加した種類と重ならないよう番号を付ける
    /// </summary>
    public static string NewName(MapDocument map, string room)
    {
        var words = Word().Matches(room).Select(m => char.ToUpperInvariant(m.Value[0]) + m.Value[1..]).ToList();
        var stem = words.Count > 0 ? string.Concat(words) : "CustomRoom";
        if (char.IsDigit(stem[0])) stem = "Room" + stem;
        return Enumerable.Range(1, int.MaxValue).Select(n => n == 1 ? stem : stem + n).First(n => !Taken(map, n, null));
    }

    /// <summary>新しい種類の、ゲームの中の名前: 日本語は部屋の名前、英語は部屋の名前が英字ならそれ、そうでなければ種類の名前</summary>
    public static Dictionary<string, string> NewText(string type, string room) =>
        new() { ["English"] = room.All(char.IsAscii) && Word().IsMatch(room) ? room : type, ["Japanese"] = room };

    internal static TypeDef Find(MapDocument map, string name) =>
        Of(map).FirstOrDefault(t => t.Name == name) ?? throw new OperationException("op.error.unknownRoomType", new { name });

    /// <summary>種類の名前として使えるか確かめる（current は、変える前の名前）</summary>
    internal static string Checked(MapDocument map, string name, string? current)
    {
        name = name.Trim();
        if (!Whole().IsMatch(name)) throw new OperationException("op.error.roomTypeName", new { name });
        return Taken(map, name, current) ? throw new OperationException("op.error.roomTypeExists", new { name }) : name;
    }

    static bool Taken(MapDocument map, string name, string? current) => GameTypes.SystemTypes.Contains(name)
        || Of(map).Any(t => t.Name != current && string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));

    internal static void Set(MapDraft draft, IEnumerable<TypeDef> types) =>
        draft.Map = draft.Map with { Definition = (draft.Map.Definition ?? new MapDefinitionSpec()) with { SystemTypes = ListEdits.OrNull(types) } };

    /// <summary>種類 from を指している所を to にする（null なら外す）</summary>
    internal static void Rename(MapDraft draft, string from, string? to)
    {
        if (from == to) return;
        List<TaskRef>? Tasks(List<TaskRef>? list) => list?.Select(t => t.StartAt == from ? t with { StartAt = to } : t).ToList();
        var m = draft.Map;
        draft.Map = m with
        {
            Rooms = m.Rooms?.Select(r => r.SystemType == from ? r with { SystemType = to } : r).ToList(),
            Tasks = m.Tasks is { } t ? new MapTasks { Common = Tasks(t.Common), Long = Tasks(t.Long), Short = Tasks(t.Short) } : null,
        };
    }

    [GeneratedRegex("[A-Za-z0-9]+")]
    private static partial Regex Word();
    [GeneratedRegex("^[A-Za-z][A-Za-z0-9]*$")]
    private static partial Regex Whole();
}

// ---------------------------------------------------------------- 部屋割りの全体

/// <summary>
/// 部屋割りの全体: ゲームの部屋・このマップで追加した部屋の種類・建物ごとの部屋の指定。
/// 部屋割りのウィンドウが編集する範囲で、外部の変更と重なったかを、これで比べる
/// </summary>
public sealed record RoomLayout
{
    /// <summary>ゲームの部屋</summary>
    public required List<MapRoom> Rooms { get; init; }
    /// <summary>このマップで追加した部屋の種類</summary>
    public required List<TypeDef> SystemTypes { get; init; }
    /// <summary>建物・通路の UID → 部屋の指定</summary>
    public required Dictionary<string, BuildingRooms> Buildings { get; init; }
    /// <summary>サボタージュの種類 → ミニマップのボタンの位置（ミニマップのウィンドウで動かす。書いた物だけ）</summary>
    public Dictionary<string, WorldPoint>? SabotageButtons { get; init; }
    /// <summary>屋外のオブジェクトの UID → コンソールの部屋（書いた物だけ）</summary>
    public Dictionary<string, string>? OutdoorConsoles { get; init; }

    public static RoomLayout Of(MapProject project) => new()
    {
        Rooms = project.Map.Rooms ?? new(),
        SystemTypes = RoomTypes.Of(project.Map).ToList(),
        Buildings = project.Buildings.Values.Select(b => b.Building).Concat(project.Unplaced.Select(u => u.Building)).ToDictionary(b => b.Id, BuildingRooms.Of),
        SabotageButtons = (project.Map.Sabotages ?? new()).Where(s => s.ButtonAt != null).DistinctBy(s => s.Kind).ToDictionary(s => s.Kind, s => s.ButtonAt!.Value) is { Count: > 0 } buttons ? buttons : null,
        OutdoorConsoles = (project.Map.Objects ?? new()).Where(o => o.Console?.Room != null).ToDictionary(o => o.Id, o => o.Console!.Room!) is { Count: > 0 } consoles ? consoles : null,
    };
}

/// <summary>建物 1 つの、部屋の指定</summary>
public sealed record BuildingRooms
{
    /// <summary>既定の部屋（通路は、その通路の部屋）</summary>
    public string? Default { get; init; }
    /// <summary>領域の設定の ID → 部屋（部屋を指定した領域だけ）</summary>
    public Dictionary<string, RegionRoom>? Regions { get; init; }
    /// <summary>ドアの UID → 閉める部屋</summary>
    public Dictionary<string, string>? Doors { get; init; }
    /// <summary>オブジェクトの UID → コンソールの部屋</summary>
    public Dictionary<string, string>? Consoles { get; init; }

    public static BuildingRooms Of(Building b)
    {
        static Dictionary<string, T>? Map<T>(IEnumerable<(string Id, T? Value)> items) where T : class =>
            items.Where(x => x.Value != null).ToDictionary(x => x.Id, x => x.Value!) is { Count: > 0 } d ? d : null;
        return new BuildingRooms
        {
            Default = b.Interior?.Regions?.Default?.Room.Value,
            Regions = Map((b.Interior?.Regions?.Items ?? new()).Where(i => i.Room.IsSet).DistinctBy(i => i.Id).Select(i => (i.Id, (RegionRoom?)new RegionRoom { Seed = i.Seed, Room = i.Room.Value }))),
            Doors = Map((b.Doors ?? new()).Select(d => (d.Id, d.Room)).Concat((b.Interior?.Partitions ?? new()).SelectMany(p => p.Doors ?? new()).Select(d => (d.Id, d.Room)))),
            Consoles = Map((b.Objects ?? new()).Select(o => (o.Id, o.Console?.Room))),
        };
    }
}

/// <summary>領域の部屋。領域は、中の点（seed）で指す</summary>
public sealed record RegionRoom
{
    /// <summary>領域の中の点</summary>
    public required RoomPoint Seed { get; init; }
    /// <summary>部屋。null なら、どの部屋にも割り当てない</summary>
    public string? Room { get; init; }
}

[Operation("rooms.replace", "op.label.replaceRooms")]
public sealed record ReplaceRooms : Operation
{
    public required RoomLayout Content { get; init; }

    /// <summary>部屋割りの全体を置き換える。Content に無い建物は、無くなった部屋の指定だけを外す</summary>
    public override string? Apply(MapDraft draft)
    {
        if (Content.Rooms.FirstOrDefault(r => !Uids.IsUid(r.Id, Uids.Room) || Content.Rooms.Count(x => Names.Same(x.Id, r.Id)) > 1) is { } bad)
            throw new OperationException("op.error.badValue", new { path = $"rooms.replace.content.rooms: {bad.Id}" });
        RoomTypes.Set(draft, []);
        foreach (var t in Content.SystemTypes) new AddRoomType { Name = t.Name, Text = t.Text }.Apply(draft);
        draft.Map = draft.Map with { Rooms = ListEdits.OrNull(Content.Rooms) };
        foreach (var r in Content.Rooms) SetRoom.CheckType(draft, r);
        if (draft.Map.Sabotages is { } sabotages)
            draft.Map = draft.Map with { Sabotages = sabotages.Select(s => s with { ButtonAt = Content.SabotageButtons?.TryGetValue(s.Kind, out var at) == true ? at : null }).ToList() };

        RoomUse.Clear(draft, room => !Content.Rooms.Any(r => Names.Same(r.Id, room)));
        RoomUse.Outdoor(draft, (id, _) => Content.OutdoorConsoles?.GetValueOrDefault(id));
        RoomUse.Change(draft, b => Content.Buildings.GetValueOrDefault(b.Id),
            (p, _) => p.Kind switch { RoomUse.Default => p.At.Default, RoomUse.Door => p.At.Doors?.GetValueOrDefault(p.Id), _ => p.At.Consoles?.GetValueOrDefault(p.Id) },
            (p, _) => p.At.Regions?.GetValueOrDefault(p.Id) is { } r ? Maybe<string>.Of(r.Room) : Maybe<string>.Unset);
        foreach (var (id, rooms) in Content.Buildings)
        {
            var project = draft.Project;
            if (project.Buildings.Values.Select(b => b.Building).Concat(project.Unplaced.Select(u => u.Building)).FirstOrDefault(b => Names.Same(b.Id, id)) is not { Outline.IsRoom: true } b) continue;
            var gone = (rooms.Regions ?? new()).Where(r => b.Interior?.Regions?.Items?.Any(i => Names.Same(i.Id, r.Key)) != true)
                .Select(r => new RegionItem { Id = r.Key, Seed = r.Value.Seed, Room = Maybe<string>.Of(r.Value.Room) }).ToList();
            if (gone.Count > 0) draft.Set(Interiors.Regions(b, r => r with { Items = [.. r.Items ?? [], .. gone] }));
        }
        return null;
    }
}
