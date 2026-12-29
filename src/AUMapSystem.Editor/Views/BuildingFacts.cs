using AUMapSystem.Core;

namespace AUMapSystem.Editor;

/// <summary>インスペクタに出す、建物・通路の詳しい情報（見るだけ。変えるのは建物エディタ）。値は選んでコピーできる</summary>
sealed class BuildingFacts(PropertySheet sheet, MapProject p, string id, LoadedBuilding lb, bool placed)
{
    readonly Building b = lb.Building;

    static string N(double v) => PropertySheet.N(v);
    static string P(double x, double y) => PropertySheet.P(x, y);
    static string P(WorldPoint at) => P(at.X, at.Y);
    static string Between => UiText.T("InspectorPanel.Outline.6");

    string BuildingName(string uid) => Named.BuildingLabel(p, uid);
    string DoorName(string building, string door) => Named.Building(p, building) is { } x ? Named.DoorLabel(x.Building, door) : door;
    string VertexName(string uid) => Named.VertexLabel(b, uid);
    string AssetName(string? reference) => reference == null ? "" : AssetCatalog.Label(p, reference);
    string RoomName(Maybe<string> room, string none) => room.Value is { } r ? Named.RoomLabel(p, r) : UiText.T(none);

    void Section(string key) => sheet.Section(UiText.T(key));
    void Row(string key, string? value) => sheet.Row(UiText.T(key), value);
    void Usual(string key, string? own, string usual) => sheet.RowOrDefault(UiText.T(key), own, usual);

    public void Show()
    {
        Placement();
        if (b.Outline.AsVertices() is { } o) { Outline(o); Walls(); }
        else Corridor(b.Outline);
        Doors();
        if (b.Interior?.Regions is { } regions) Regions(regions);
        Contents();
    }

    void Placement()
    {
        bool room = b.Outline.IsRoom;
        Section("InspectorPanel.Building.6");
        Row("InspectorPanel.Building.7", lb.Placement.File);
        if (!placed) return;
        if (room) Row("InspectorPanel.Building.8", P(lb.Origin));
        if (lb.Placement.Attach is { } at)
        {
            Row("InspectorPanel.Building.9", UiText.T("InspectorPanel.Building.10"));
            Row("InspectorPanel.Building.11", BuildingName(at.To.Building));
            Row("InspectorPanel.Building.12", UiText.T("InspectorPanel.Building.13", new { door = DoorName(id, at.Door), building = BuildingName(at.To.Building), door2 = DoorName(at.To.Building, at.To.Door) }));
        }
        if (p.Layout.Children.GetValueOrDefault(id) is { Count: > 0 } children) Row("InspectorPanel.Building.15", string.Join("、", children.Select(BuildingName)));
        int rank = p.Layout.Rank(id);
        Row("InspectorPanel.Building.16", rank >= 0 ? UiText.T("InspectorPanel.Building.17", new { rank = rank + 1, zStep = N(MapLayout.ZBase + rank * MapLayout.ZStep) }) : UiText.T("InspectorPanel.Building.18"));
    }

    void Outline(VertexOutline o)
    {
        sheet.Section(UiText.T("InspectorPanel.Outline.1", new { mode = o.Mode, verticesCount = o.Vertices.Count }));
        for (int i = 0; i < o.Vertices.Count; i++)
        {
            var (v, next) = (o.Vertices[i], o.Vertices[(i + 1) % o.Vertices.Count]);
            var props = new List<string>();
            if (v.Edge?.WallKind is { } kind) props.Add(ShapeFeatures.WallKindName(kind));
            if (v.Edge?.WallHeight is { } height) props.Add(UiText.T("InspectorPanel.Outline.2", new { valueValue = N(height) }));
            if (v.Edge?.WallThickness is { } thickness) props.Add($"{UiText.T("edge.wallThickness")} {N(thickness)}");
            if (v.Edge?.WallFace is { } face) props.Add(ShapeFeatures.WallFaceName(face));
            if (v.Edge?.Railing is { } rail) props.Add($"{UiText.T("edge.railing")} {AssetName(rail.Type)}");
            if (v.Edge?.FloorRim is { } rim) props.Add(UiText.T("edge.floorRim") + (rim.Type != null ? " " + AssetName(rim.Type) : ""));
            if (v.Edge?.Curve is { } c) props.Add(UiText.T(c.Bezier != null ? "InspectorPanel.Outline.3" : c.Arc != null ? "InspectorPanel.Outline.4" : "InspectorPanel.Outline.5"));
            double length = Math.Sqrt(Math.Pow(next.At.X - v.At.X, 2) + Math.Pow(next.At.Y - v.At.Y, 2));
            sheet.Note(UiText.T("InspectorPanel.Outline.7", new { id = VertexName(v.Id), y = P(v.At.X, v.At.Y), id2 = VertexName(next.Id), len = N(length), props = props.Count > 0 ? "　" + string.Join(Between, props) : "" }));
        }
        if (o.WallOverrides is { Count: > 0 } overrides)
        {
            Section("InspectorPanel.Outline.8");
            foreach (var w in overrides)
            {
                var at = WallOverrideRanges.Resolve(o, b.Doors, w);
                sheet.Note(UiText.T("InspectorPanel.Outline.11", new
                {
                    edge = VertexName(w.Edge), range = $"[{string.Join(", ", w.Range.Select(x => x.Door != null ? Named.DoorLabel(b, x.Door) : x.ToString()))}]", kind = w.Kind,
                    nullValue = at.Error == null ? UiText.T("InspectorPanel.Outline.9", new { t0 = N(at.T0), t1 = N(at.T1) }) : UiText.T("InspectorPanel.Outline.10"),
                }));
            }
        }
        if (o.DoorSideLines != true && o.WallTopOverlay == null) return;
        Section("InspectorPanel.Outline.12");
        if (o.DoorSideLines == true) Row("InspectorPanel.Outline.13", UiText.T("InspectorPanel.Outline.14"));
        if (o.WallTopOverlay is { } top) Row("InspectorPanel.Outline.15", $"z {N(top.Z ?? WallTopOverlay.DefaultZ)}");
    }

    void Walls()
    {
        var wall = p.Map.Style?.Wall ?? new WallStyle();
        Section("InspectorPanel.Building.19");
        Usual("InspectorPanel.Building.20", b.Walls?.Height is { } h ? N(h) : null, UiText.T("InspectorPanel.Building.21", new { height = N(wall.Height) }));
        Usual("InspectorPanel.Building.22", b.Walls?.Thickness is { } t ? N(t) : null, UiText.T("InspectorPanel.Building.23", new { thickness = N(wall.Thickness) }));
        Usual("InspectorPanel.Building.24", b.Walls?.Kind is { } k ? ShapeFeatures.WallKindName(k) : null, UiText.T("InspectorPanel.Building.25", new { shell = ShapeFeatures.WallKindName(wall.Kind) }));
        Usual("InspectorPanel.Building.26", b.Walls?.Pattern is { } inner ? AssetName(inner) : null, UiText.T("InspectorPanel.Building.27", new { wall = AssetName(AssetThemes.InnerWallOf(p, b)) }));
        Usual("InspectorPanel.Building.28", b.Walls?.Exterior is { IsSet: true } outer ? outer.Value is { } e ? AssetName(e) : UiText.T("InspectorPanel.Building.29") : null,
            UiText.T("InspectorPanel.Building.30", new { exterior = AssetName(AssetThemes.OuterWallOf(p, b)) }));
    }

    void Corridor(Outline o)
    {
        Section("InspectorPanel.Path.1");
        foreach (var e in o.LinkedTo)
            Row("inspector.corridor.end", e.Door != null ? UiText.T("InspectorPanel.Path.2", new { building = BuildingName(e.Building), door = DoorName(e.Building, e.Door) })
                : e.At is { } near ? $"{BuildingName(e.Building)} {P(near)}" : BuildingName(e.Building));
        if (o.Waypoints is { Count: > 0 } via) Row("InspectorPanel.Path.3", string.Join("、", via.Select(P)));
    }

    void Doors()
    {
        if (b.Doors is not { Count: > 0 } doors) return;
        sheet.Section(UiText.T("InspectorPanel.Doors.1", new { doorsCount = doors.Count }));
        foreach (var d in doors)
        {
            var where = MapLayout.Anchor(p, b, d) is { } a ? UiText.T("InspectorPanel.Doors.2", new { side = a.Side, y = P(a.X + lb.Origin.X, a.Y + lb.Origin.Y) }) : UiText.T("InspectorPanel.Doors.3");
            var link = p.Layout.ConnectionOf(id, d.Id) is { } c
                ? Names.Same(c.Child, id) ? UiText.T("InspectorPanel.Doors.4", new { parent = BuildingName(c.Parent), parentDoor = DoorName(c.Parent, c.ParentDoor) })
                    : UiText.T("InspectorPanel.Doors.5", new { child = BuildingName(c.Child), childDoor = DoorName(c.Child, c.ChildDoor) })
                : DoorLinks.UsedByCorridor(p, id, d.Id) ? UiText.T("InspectorPanel.Doors.6") : null;
            sheet.Note(UiText.T("InspectorPanel.Doors.8", new { displayName = d.DisplayName, edge = VertexName(d.Edge), at = N(d.At), type = d.Doorless == true ? UiText.T("opening") : AssetName(d.Type) }));
            sheet.Note($"　{where}{(link == null ? "" : "　" + link)}");
        }
    }

    void Regions(Regions regions)
    {
        Section("InspectorPanel.Building.32");
        Row("InspectorPanel.Building.33", RoomName(regions.Default?.Room ?? default, "InspectorPanel.Building.34"));
        Usual("InspectorPanel.Building.35", regions.Default?.Floor?.Pattern is { } floor ? AssetName(floor) : null, UiText.T("InspectorPanel.Building.36", new { floor = AssetName(AssetThemes.FloorOf(p, b)) }));
        foreach (var r in regions.Items ?? [])
            sheet.Note(UiText.T("InspectorPanel.Building.40", new
            {
                id = r.Id, y = P(r.Seed.X, r.Seed.Y), valueValue = r.Room.IsSet ? UiText.T("InspectorPanel.Building.37") + RoomName(r.Room, "InspectorPanel.Building.38") : "",
                pattern = r.Floor?.Pattern is { } f ? UiText.T("InspectorPanel.Building.39") + AssetName(f) : "",
            }));
    }

    void Contents()
    {
        int partitions = b.Interior?.Partitions?.Count ?? 0, pillars = b.Interior?.Pillars?.Count ?? 0;
        int windows = (b.Windows ?? new()).Concat((b.Interior?.Partitions ?? new()).SelectMany(p => p.Windows ?? new())).Sum(w => w.Positions?.Count ?? w.Count ?? 1);
        if (partitions + pillars + windows + (b.Ceilings?.Count ?? 0) + (b.Masks?.Count ?? 0) + (b.Objects?.Count ?? 0) == 0) return;
        Section("InspectorPanel.Building.41");
        if (partitions > 0) Row("InspectorPanel.Building.42", $"{partitions}");
        if (windows > 0) Row("asset.kind.window", $"{windows}");
        if (b.Ceilings is { Count: > 0 } ceilings) Row("ceiling", $"{ceilings.Count}");
        if (pillars > 0) Row("InspectorPanel.Building.43", $"{pillars}");
        if (b.Masks is { Count: > 0 } masks) Row("InspectorPanel.Building.44", string.Join("、", masks.Select(m => m.Id)));
        if (b.Objects is not { Count: > 0 } objects) return;
        Row("InspectorPanel.Building.45", UiText.T("InspectorPanel.Building.46", new { objs = objects.Count, nullValue = objects.Count(o => o.Console != null) }));
        foreach (var o in objects)
            sheet.Note(UiText.T("InspectorPanel.Building.48", new { id = o.Id, objectValue = AssetName(o.Object), y = P(o.At.X, o.At.Y), nullValue = o.Console != null ? UiText.T("InspectorPanel.Building.47") : "" }));
    }
}
