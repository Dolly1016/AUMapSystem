using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using static AUMapSystem.Editor.Ops;

namespace AUMapSystem.Editor;

// 領域・境界・アセットの欄と、オブジェクト
public sealed partial class BuildingPanel
{
    // ---------------------------------------------------------------- 領域

    void ShowRegion()
    {
        var parts = B.Interior?.Partitions ?? new();
        var items = B.Interior?.Regions?.Items ?? new();
        if (canvas.SelectedPartition is { } pi && pi < parts.Count) { ShowPartition(pi, parts[pi]); return; }
        if (canvas.SelectedRegionAt is { } at)
        {
            // 基準点で選んだか、生成した領域の形から探す
            var region = canvas.RegionAt(at);
            var item = items.Find(it => Polyline.Distance(it.Seed, at) < 1e-9) ?? items.Find(it => region?.Id is { } id && Names.Same(it.Id, id));
            if (item != null) { ShowRegionItem(item); return; }
            if (region == null) { sheet.Title(T("BuildingEditPanel.ShowRegionAt.1"), T("BuildingEditPanel.ShowRegionAt.2")); return; }
            sheet.Title(T("BuildingEditPanel.ShowRegionAt.3"));
            sheet.Button(T("BuildingEditPanel.ShowRegionAt.5"), () => Apply("BuildingEditPanel.ShowRegionAt.6", Op("region.add", ("seed", Value(at)))));
        }
        else
        {
            sheet.Title(T("BuildingEditPanel.ShowRegion.1"), UiText.T("BuildingEditPanel.ShowRegion.2", new { partsCount = parts.Count, itemsCount = items.Count }));
            sheet.Button(T("BuildingEditPanel.ShowRegion.5"), canvas.AddPartition);
        }
        ShowRegionDefault();
    }

    void ShowRegionItem(RegionItem it)
    {
        var def = B.Interior?.Regions?.Default;
        JsonObject Set(string key, JsonNode? value) => BuildingCanvas.SetRegion(it.Id, (key, value));
        sheet.Title(UiText.T("BuildingEditPanel.ShowRegionItem.1", new { id = it.Id }), T("BuildingEditPanel.ShowRegionItem.2"));
        sheet.Section(T("BuildingEditPanel.ShowRegionAt.1"));
        sheet.TextField("ID", it.Id, null, id => { if (string.IsNullOrWhiteSpace(id)) Refresh(); else Apply("BuildingEditPanel.ShowRegionItem.3", Set("id", id)); });
        PointFields(T("BuildingEditPanel.ShowRegionItem.4"), T("BuildingEditPanel.ShowRegionItem.6"), it.Seed, "BuildingEditPanel.ShowRegionItem.5", p => { canvas.SelectRegion(p); return Set("seed", Value(p)); });

        // 部屋: 既定に従う（書かない）/ なし（null。アドミンに映らない）/ マップの部屋
        sheet.Section(T("BuildingEditPanel.ShowRegionItem.7"));
        var first = new List<ChoiceItem> { ChoiceItem.Default(UiText.T("BuildingEditPanel.ShowRegionItem.9", new { defRoom = def?.Room.Value is { } dr ? RoomLabel(dr) : T("BuildingEditPanel.ShowRegionItem.8") })), new(T("BuildingEditPanel.ShowRegionItem.10")) };
        int k = Rooms.FindIndex(r => it.Room.Value is { } room && Names.Same(r.Id, room));
        sheet.Choice(T("BuildingEditPanel.ShowRegionItem.11"), first.Concat(Rooms.Select(r => new ChoiceItem(r.DisplayName))).ToList(), !it.Room.IsSet ? 0 : it.Room.Value == null ? 1 : k < 0 ? -1 : k + 2, i =>
        {
            var op = i == 0 ? BuildingCanvas.SetRegion(it.Id) : Set("room", i == 1 ? null : Rooms[i - 2].Id);
            if (i == 0) op["clear"] = List(["room"]);
            Apply("BuildingEditPanel.ShowRegionItem.12", op);
        });
        FloorField(it.Id, it.Floor, def?.Floor?.Pattern, "BuildingEditPanel.ShowRegionItem.14");
        DecontaminationFields(it.Id, it.Decontamination, v => Set("decontamination", v));
        LightFields(it.Light, v => Set("light", v));
        FloorLevelFields(it.NoFloor == true, it.Depth, it.Side, def?.Side, true, Set);
        SoundFields.Area(sheet, Project, it.Sounds, UsualFootstep(it with { Sounds = null }), def?.Sounds?.Ambients ?? [], v => Apply("sound.label", Set("sounds", v)));

        // 内壁はこの領域の中から見える壁面（輪郭の辺と境界の壁）、外壁はこの領域を囲む辺の外側の壁面
        sheet.Section(T("BuildingEditPanel.ShowEdges.30"));
        JsonObject Walls(string? pattern, string? exterior) => Set("walls", pattern == null && exterior == null ? null : Of(("pattern", pattern), ("exterior", exterior)));
        sheet.AssetField(T("BuildingEditPanel.ShowRegionItem.15"), it.Walls?.Pattern, UiText.T("BuildingEditPanel.ShowRegionItem.16", new { innerWallName = InnerWallName }), AssetPurpose.InnerWallPattern, Project,
            r => Apply("BuildingEditPanel.ShowRegionItem.17", Walls(r, it.Walls?.Exterior)));
        sheet.AssetField(T("BuildingEditPanel.ShowRegionItem.18"), it.Walls?.Exterior, UiText.T("BuildingEditPanel.ShowRegionItem.19", new { outerWallName = OuterWallName }), AssetPurpose.OuterWallPattern, Project,
            r => Apply("BuildingEditPanel.ShowRegionItem.20", Walls(it.Walls?.Pattern, r)));
        sheet.Button(T("BuildingEditPanel.ShowRegionItem.22"), () => Apply("BuildingEditPanel.ShowRegionItem.23", Op("region.remove", ("region", it.Id))));
    }

    /// <summary>設定を書いていない領域の設定（regions.default）</summary>
    void ShowRegionDefault()
    {
        var def = B.Interior?.Regions?.Default;
        sheet.Section(T("BuildingEditPanel.ShowRegionDefault.1"));
        RoomChoice(T("BuildingEditPanel.ShowRegionItem.11"), [new(T("BuildingEditPanel.ShowRegionItem.10"))], def?.Room.Value, r =>
        {
            var op = r == null ? BuildingCanvas.SetRegion(null) : BuildingCanvas.SetRegion(null, ("room", r));
            if (r == null) op["clear"] = List(["room"]);
            Apply("BuildingEditPanel.ShowRegionDefault.2", op);
        });
        FloorField(null, def?.Floor, null, "BuildingEditPanel.ShowRegionDefault.3");
        DecontaminationFields(null, def?.Decontamination, v => BuildingCanvas.SetRegion(null, ("decontamination", v)));
        LightFields(def?.Light, v => BuildingCanvas.SetRegion(null, ("light", v)));
        FloorLevelFields(def?.NoFloor == true, null, def?.Side, null, false, (key, value) => BuildingCanvas.SetRegion(null, (key, value)));
        SoundFields.Area(sheet, Project, def?.Sounds, UsualFootstep(null), null, v => Apply("sound.label", BuildingCanvas.SetRegion(null, ("sounds", v))));
        sheet.Section(T("BuildingEditPanel.ShowEdges.30"));
        BuildingWallFields();   // 領域の既定の壁は、建物の壁（概形の「建物全体のアセット」と同じ）
    }

    /// <summary>足音を書かなかったときの足音</summary>
    string? UsualFootstep(RegionItem? it)
    {
        // 既定の領域の欄では、既定の領域に書いた足音の代わりになる物
        var b = it != null || B.Interior?.Regions is not { Default: { } d } r ? B : B with { Interior = B.Interior with { Regions = r with { Default = d with { Sounds = null } } } };
        return AreaSounds.Footsteps(Project, b, it) is { } step ? UiText.T("sound.footstep.usual", new { value = AssetLabel(step) }) : null;
    }

    // ---- アセットの欄

    string AssetLabel(string? reference) => reference == null ? T("BuildingEditPanel.ShowRegionItem.8") : AssetCatalog.Label(Project, reference);
    string MapDefault(string? reference) => UiText.T("BuildingEditPanel.BuildingWallFields.1", new { wall = AssetLabel(reference) });
    string RoomLabel(string id) => Named.Room(Project, id)?.DisplayName ?? id;
    string InnerWallName => AssetLabel(AssetThemes.InnerWallOf(Project, B));
    string OuterWallName => B.Walls?.Exterior is { IsSet: true } ex ? ex.Value != null ? AssetLabel(ex.Value) : T("BuildingEditPanel.OuterWallName.1")
        : AssetThemes.OuterWallOf(Project, B) is { } e ? AssetLabel(e) : InnerWallName;

    /// <summary>書かなかった値の既定の文: 建物のアセットテーマの値か、マップの標準</summary>
    string Inherited(string key, string? fallback = null) =>
        AssetThemes.Slot(Project, B.Theme, key) is { } t ? UiText.T("theme.inherited", new { value = AssetLabel(t) }) : MapDefault(AssetThemes.Resolve(Project, null, key) ?? fallback);

    /// <summary>建物全体の内壁（walls.pattern）と外壁（walls.exterior）</summary>
    void BuildingWallFields()
    {
        var exterior = B.Walls?.Exterior ?? default;
        sheet.AssetField(T("BuildingEditPanel.ShowRegionItem.15"), B.Walls?.Pattern, Inherited(AssetThemes.InnerWall), AssetPurpose.InnerWallPattern, Project,
            r => Apply("BuildingEditPanel.BuildingWallFields.2", SetBuilding(("walls", Of(("pattern", r))))));
        sheet.AssetField(T("BuildingEditPanel.ShowRegionItem.18"), exterior.Value,
            exterior is { IsSet: true, Value: null } ? T("BuildingEditPanel.OuterWallName.1") : Inherited(AssetThemes.OuterWall, AssetThemes.InnerWallOf(Project, B)), AssetPurpose.OuterWallPattern, Project, r =>
            {
                var op = r == null ? SetBuilding() : SetBuilding(("walls", Of(("exterior", r))));
                if (r == null) op["clear"] = List(["walls.exterior"]);   // null は「外壁を描かない」なので、書かないことにする
                Apply("BuildingEditPanel.BuildingWallFields.3", op);
            });
    }

    /// <summary>床のパターン（region が null なら既定の設定）。バリエーションは見るだけ</summary>
    void FloorField(string? region, FloorSpec? floor, string? inherited, string labelKey)
    {
        sheet.AssetField(T("BuildingEditPanel.FloorFields.3"), floor?.Pattern, inherited != null ? UiText.T("BuildingEditPanel.FloorFields.1", new { inherited = AssetLabel(inherited) }) : Inherited(AssetThemes.Floor),
            AssetPurpose.FloorPattern, Project, r => Apply(labelKey, BuildingCanvas.SetRegion(region, ("floor", r == null && floor?.Variant is not { Count: > 0 } ? null : Of(("pattern", r), ("values", null))))));
        if ((floor?.Pattern ?? inherited ?? AssetThemes.FloorOf(Project, B)) is { } used) ScriptFields.Used(sheet, Project, "patterns", used, [floor?.Values], v => Apply(labelKey, BuildingCanvas.SetRegion(region, ("floor", Of(("values", v))))));
        if (floor?.Variant is { Count: > 0 } variant) sheet.Row(T("BuildingEditPanel.FloorFields.4"), string.Join("、", variant.Select(kv => $"{kv.Key} = {kv.Value}")));
    }

    /// <summary>床の有無・低さと、床の側面（下に低い床か床の無い所がある縁に見える面）</summary>
    void FloorLevelFields(bool noFloor, double? depth, FloorSide? side, FloorSide? usual, bool canLower, Func<string, JsonNode?, JsonObject> set)
    {
        sheet.Section(T("floor.level"));
        sheet.Choice(T("floor.exists"), [T("floor.exists.yes"), T("floor.exists.no")], noFloor ? 1 : 0, i => Apply("floor.exists.label", set("noFloor", i == 1 ? true : null)));
        if (noFloor) return;
        void Positive(string key, double? value, string? hint, Func<double?, JsonObject> op) => sheet.NumberField(T(key), value, hint, v => { if (v is null or >= 0) Apply(key, op(v)); else Refresh(); });
        if (canLower) Positive("floor.depth", depth, "0", v => set("depth", v));
        Positive("floor.side.height", side?.Height, usual?.Height is { } h ? N(h) : T("floor.side.height.default"), v => set("side", Of(("height", v))));
        sheet.ColorField(T("floor.side.color"), side?.Color, usual?.Color ?? B.Walls?.Color ?? AssetThemes.CapColor(Project), c => Apply("floor.side.color", set("side", Of(("color", c)))));
    }

    /// <summary>除染室（領域に面したドアが、除染室のドアになる）</summary>
    void DecontaminationFields(string? region, Decontamination? room, Func<JsonNode?, JsonObject> set)
    {
        sheet.Check(T("decontamination"), room != null, null, v => Apply("decontamination.label", set(v ? new JsonObject() : null)));
        if (room == null) return;
        void Seconds(string label, string key, double? value) => sheet.NumberField(T(label), value, N(Decontamination.DefaultSeconds),
            v => { if (Decontamination.ValidSeconds(v)) Apply("decontamination.label", set(Of((key, v)))); else Refresh(); });
        Seconds("decontamination.open", "openSeconds", room.OpenSeconds);
        Seconds("decontamination.wash", "washSeconds", room.WashSeconds);
        sheet.Check(T("decontamination.smoke"), room.Smoke != false, null, v => Apply("decontamination.label", set(Of(("smoke", v ? null : false)))));
        foreach (var door in canvas.DecontaminationDoors(region)) sheet.Row(T("decontamination.doors"), Named.DoorLabel(B, door));
    }

    /// <summary>中にいる人の見える範囲</summary>
    void LightFields(RegionLight? light, Func<JsonNode?, JsonObject> set)
    {
        void Change(JsonNode? v) => Apply("light.label", set(v));
        sheet.Check(T("light"), light != null, null, v => Change(v ? new JsonObject() : null));
        if (light == null) return;
        sheet.NumberField(T("light.view"), light.View, N(RegionLight.DefaultView), v => { if (RegionLight.ValidView(v)) Change(Of(("view", v))); else Refresh(); });
        sheet.Check(T("sight.ignoreImpostors"), light.IgnoreImpostors == true, null, v => Change(Of(("ignoreImpostors", v ? true : null))));
    }

    /// <summary>境界の向こうが見えるか</summary>
    void SightFields(int pi, Partition p)
    {
        void Change(string? from, bool ignore) => Apply("sight.label", canvas.SetPartition(pi, ("sight", from == null ? null : new JsonObject { ["from"] = from, ["ignoreImpostors"] = ignore ? true : null })));
        string Side(string side) => T("sight.from." + SightSides.Compass(p.Points, side));
        sheet.Section(T("sight"));
        sheet.Choice(T("sight.from"), [T("sight.auto"), T("sight.both"), Side(SightSides.Left), Side(SightSides.Right), T("sight.none")], p.Sight == null ? 0 : Array.IndexOf(SightSides.All, p.Sight.From) + 1,
            i => Change(i == 0 ? null : SightSides.All[i - 1], p.Sight?.IgnoreImpostors == true));
        if (p.Sight is { } s && s.From != SightSides.Both) sheet.Check(T("sight.ignoreImpostors"), s.IgnoreImpostors == true, null, v => Change(s.From, v));
    }

    // ---------------------------------------------------------------- 境界

    void ShowPartition(int pi, Partition p)
    {
        double length = Polyline.Length(p.Points);
        sheet.Title(UiText.T("BuildingEditPanel.ShowPartition.1", new { pi }), UiText.T("BuildingEditPanel.ShowPartition.2", new { pointsCount = p.Points.Count, points = N(length) }));
        if (canvas.SelectedPartitionWindow is { } wk && p.Windows?.ElementAtOrDefault(wk) is { } window) { ShowWindow(pi, wk, window); return; }
        if (canvas.SelectedPartitionPoint is { } k)
        {
            sheet.Section(UiText.T("BuildingEditPanel.ShowPartition.3", new { k }));
            PointFields("x", "y", p.Points[k], "BuildingEditPanel.ShowPartition.4", at => canvas.SetPoints(pi, p.Points.Select((q, i) => i == k ? at : q)));
            bool few = p.Points.Count <= 2;
            sheet.Button(T("BuildingEditPanel.ShowPartition.5"), canvas.DeleteSelected, !few, few ? T("BuildingEditPanel.ShowPartition.6") : null);
        }

        // 壁: なし・薄い壁・厚い壁（ドアは厚い壁にだけ置ける）
        bool none = p.Wall is { IsSet: true, Value: null }, thick = p.Wall.Value?.Kind == PartitionWallKinds.Thick;
        JsonObject Wall(params (string, JsonNode?)[] set) => canvas.SetPartition(pi, ("wall", Of(set)));
        bool plain = p.Wall.Value is not { } own || own is { Pattern: null, Minimap: null, Connect: null };
        JsonObject Thin()
        {
            if (!plain) return Wall(("kind", null), ("thickness", null));
            var op = canvas.SetPartition(pi);
            op["clear"] = List(["wall"]);   // 何も書かなければ、薄い壁
            return op;
        }
        sheet.Section(T("BuildingEditPanel.ShowEdges.30"));
        sheet.Choice(T("BuildingEditPanel.ShowEdges.30"), [T("partition.wall.none"), T("partition.wall.thin"), T("partition.wall.thick")], none ? 0 : thick ? 2 : 1, i =>
            Apply("partition.wall.label", i switch { 0 => canvas.SetPartition(pi, ("wall", null)), 1 => Thin(), _ => Wall(("kind", PartitionWallKinds.Thick), ("thickness", null)) }));
        if (!none)
        {
            sheet.AssetField(T("BuildingEditPanel.ShowPartition.12"), p.Wall.Value?.Pattern, T("BuildingEditPanel.ShowPartition.13"), AssetPurpose.InnerWallPattern, Project, r => Apply("BuildingEditPanel.ShowPartition.14", Wall(("pattern", r))));
            sheet.Check(T("BuildingEditPanel.ShowPartition.15"), p.Wall.Value?.Minimap ?? true, T("BuildingEditPanel.ShowPartition.16"), v => Apply("BuildingEditPanel.ShowPartition.17", Wall(("minimap", v ? null : false))));
            if (p.Wall.Value?.Connect is { } connect) sheet.Row(T("BuildingEditPanel.ShowPartition.18"), connect.ToJsonString());
        }

        SightFields(pi, p);
        RailingFields([p.Railing], v => canvas.SetPartition(pi, ("railing", v)), ("partition", pi));

        var passages = p.Passages ?? new();
        sheet.Section(UiText.T("BuildingEditPanel.ShowPartition.19", new { passagesCount = passages.Count }));
        foreach (var (ps, j) in passages.Select((x, j) => (x, j)))
        {
            var (min, max) = Polyline.PassageRange(p.Points, ps.Width);
            Slider(UiText.T("BuildingEditPanel.ShowPartition.21", new { j }), ps.At, min, max, "BuildingEditPanel.ShowPartition.22", v => canvas.SetPassage(pi, j, ps with { At = v }));
            sheet.NumberField(UiText.T("BuildingEditPanel.ShowPartition.23", new { j }), ps.Width, null, w => { if (w is > 0) Apply("BuildingEditPanel.ShowPartition.24", canvas.SetPassage(pi, j, ps with { Width = w.Value })); else Refresh(); });
            sheet.Button(UiText.T("BuildingEditPanel.ShowPartition.25", new { j }), () => Apply("BuildingEditPanel.ShowPartition.26", canvas.SetPassages(pi, passages.Where((_, i) => i != j))));
        }
        sheet.Button(T("BuildingEditPanel.ShowPartition.27"), () => canvas.AddPassage(pi));

        var windows = p.Windows ?? new();
        if (windows.Count > 0 || !none)
        {
            sheet.Section(UiText.T("partition.windows", new { n = windows.Count }));
            foreach (var (w, j) in windows.Select((w, j) => (w, j)))
                sheet.Button(UiText.T("partition.window", new { number = j + 1, name = w.Type is { } used ? AssetCatalog.Label(Project, used) : "" }), () => canvas.SelectWindow(pi, j));
            sheet.Button(T("window.add"), () => canvas.AddWindow(pi), canvas.CanAddWindow(pi), null);
            sheet.Button(T("window.full.add"), () => canvas.FillWindow(pi), canvas.CanFillWindow(pi), null);
        }

        // 厚い壁でなくなった境界のドアは、削除できるように出す
        var doors = p.Doors ?? new();
        if (thick || doors.Count > 0)
        {
            sheet.Section(UiText.T("partition.doors", new { n = doors.Count }));
            foreach (var (d, j) in doors.Select((d, j) => (d, j)))
            {
                sheet.NumberField(UiText.T("partition.door.at", new { j }), d.At, null, v => { if (v is { } at) Apply("door.atLabel", SetDoor(d.Id, ("at", at))); });
                DoorFields(d.Id, d.Type, d.Functional, d.Mechanism, d.Distance, d.Opening, d.CloseSeconds, d.Room);
                sheet.Button(UiText.T("partition.door.remove", new { j }), () => Apply("door.remove", Op("door.remove", ("door", d.Id))));
            }
            if (thick && canvas.PartitionDoorType(pi) is { } type) sheet.Button(T("door.add"), () => Apply("door.add", Op("door.add", ("partition", pi), ("type", type))));
        }

        sheet.Section(T("BuildingEditPanel.ShowPartition.28"));
        for (int i = 0; i < p.Points.Count; i++) sheet.Note($"{i}　{P(p.Points[i])}");
        sheet.Button(T("BuildingEditPanel.ShowPartition.29"), () => { canvas.SelectPartition(pi); canvas.DeleteSelected(); });
    }

    // ---------------------------------------------------------------- オブジェクト

    void ShowObject()
    {
        if (B.Objects?.Find(x => canvas.SelectedObject is { } id && Names.Same(x.Id, id)) is not { } o) { sheet.Title(T("object.title")); return; }
        new ObjectFields(sheet, Project, o, (label, op) => Apply(label, op), canvas.DeleteSelected, paintFront: () => PaintFrontRequested?.Invoke("object", o.Id), pickDepth: canvas.PickDepth).Show();
    }
}
