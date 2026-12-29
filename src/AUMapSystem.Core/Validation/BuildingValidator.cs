namespace AUMapSystem.Core;

/// <summary>建物 1 つの検査。診断は、マップの配置の誤りだけマップのファイルに、ほかは建物のファイルに書く</summary>
sealed class BuildingValidator(FileCheck map, LoadedBuilding loaded)
{
    readonly MapProject p = map.Project;
    readonly Building b = loaded.Building;
    readonly FileCheck c = map.For(loaded.Placement.File);
    readonly HashSet<string> vertexIds = new(), doorIds = new(), regionIds = new();

    string Placement => $"/buildings/{p.Map.Buildings.IndexOf(loaded.Placement)}";

    public void Validate()
    {
        if (b.Outline.AsVertices() is { } outline) Outline(outline);
        if (!b.Outline.IsRoom) Corridor();
        if (b.Outline.AsLink()?.Frames is { } frames)
        {
            if (string.IsNullOrEmpty(frames.Type)) c.Add(DiagnosticCode.CorridorFrameTypeMissing, "/outline/frames");
            else c.Scripted(FrameStyle.Section, frames.Type, frames.Values, "/outline/frames");
        }
        c.Asset(b.Theme, AssetThemes.Section, "/theme");
        if (b.Walls is { } walls) WallFields(walls);
        foreach (var (i, door) in (b.Doors ?? new()).Index()) OutlineDoor(door, $"/doors/{i}");
        foreach (var (i, window) in (b.Windows ?? new()).Index())
        {
            Window(window, $"/windows/{i}");
            Vertex(window.Edge ?? "", $"/windows/{i}/edge");
        }
        foreach (var (i, ceiling) in (b.Ceilings ?? new()).Index()) Ceiling(ceiling, $"/ceilings/{i}");
        Interior();
        foreach (var (i, mask) in (b.Masks ?? new()).Index()) Mask(mask, $"/masks/{i}");
        if (b.Artwork is { } art) Artwork(art);
        new ObjectValidator(c, outdoor: false).Validate(b.Objects);
    }

    /// <summary>頂点の参照。辺で囲んだ建物でなければ、頂点は指せない</summary>
    void Vertex(string? id, string pointer)
    {
        if (id == null) return;
        if (!b.Outline.IsRoom) c.Add(DiagnosticCode.RefVertexNoOutline, pointer);
        else if (!vertexIds.Contains(Names.Normalize(id))) c.Add(DiagnosticCode.RefVertexUnknown, pointer, new { id });
    }

    // ---------------------------------------------------------------- 輪郭

    void Outline(VertexOutline outline)
    {
        // 部屋の建物の置く座標は、マップ全体の配置で決める（建物のファイルは座標を持たない）。接続した建物はドアから決まる
        if (loaded.Placement is { Position: null, Attach: null }) map.Add(DiagnosticCode.PlacementPositionMissing, Placement + "/position", new { id = loaded.Placement.Id });
        if (outline.Vertices.Count < 3) c.Add(DiagnosticCode.OutlineTooFewVertices, "/outline/vertices");
        foreach (var (k, over) in (outline.WallOverrides ?? new()).Index()) WallOverride(outline, over, $"/outline/wallOverrides/{k}");
        if (!WallKinds.Known(b.Walls?.Kind)) c.Add(DiagnosticCode.WallKindUnknown, "/walls/kind", new { kind = b.Walls!.Kind });
        foreach (var (i, v) in outline.Vertices.Index())
        {
            string ptr = $"/outline/vertices/{i}";
            if (v.Transient && v.Name != null) c.Add(DiagnosticCode.VertexIdMissing, ptr, new { name = v.Name });
            if (!vertexIds.Add(Names.Normalize(v.Id))) c.Add(DiagnosticCode.VertexIdDuplicate, ptr + "/id", new { id = v.Id });
            else if (!v.Transient) c.UidFormat(v.Id, Uids.Vertex, "ProjectValidator.Validate.7", ptr + "/id");
            if (v.Edge is { } edge) Edge(edge, Named.VertexLabel(outline, v), ptr + "/edge");
        }
    }

    /// <summary>外壁の作りの上書き: ある辺、その辺の上のドア、0 ≤ 始め &lt; 終わり ≤ 1、知っている作り</summary>
    void WallOverride(VertexOutline outline, WallOverride over, string ptr)
    {
        string range = "[" + string.Join(", ", over.Range.Select(x => x.ToString())) + "]";
        switch (WallOverrideRanges.Resolve(outline, b.Doors, over).Error)
        {
            case "edge": c.Add(DiagnosticCode.WallOverrideEdge, ptr + "/edge", new { edge = over.Edge }); break;
            case "door": c.Add(DiagnosticCode.WallOverrideDoor, ptr + "/range", new { range, edge = over.Edge }); break;
            case "range": c.Add(DiagnosticCode.WallOverrideRange, ptr + "/range", new { range }); break;
        }
        if (!WallKinds.KnownOverride(over.Kind)) c.Add(DiagnosticCode.WallKindUnknown, ptr + "/kind", new { kind = over.Kind });
    }

    void Edge(EdgeProps edge, string vertex, string ptr)
    {
        var curve = edge.Curve;
        if (curve != null && (curve.Bezier != null ? 1 : 0) + (curve.Arc != null ? 1 : 0) + (curve.Circle != null ? 1 : 0) != 1) c.Add(DiagnosticCode.CurveKind, ptr + "/curve");
        if (!WallKinds.Known(edge.WallKind)) c.Add(DiagnosticCode.WallKindUnknown, ptr + "/wallKind", new { kind = edge.WallKind });
        if (!WallFaces.Known(edge.WallFace)) c.Add(DiagnosticCode.WallFaceUnknown, ptr + "/wallFace", new { face = edge.WallFace });
        if (edge.WallThickness is < 0) c.Add(DiagnosticCode.WallThicknessRange, ptr + "/wallThickness", new { value = edge.WallThickness });
        if ((edge.Railing != null || edge.FloorRim != null) && (edge.WallKind ?? b.Walls?.Kind ?? p.Map.Style?.Wall?.Kind) != WallKinds.Open)
            c.Add(DiagnosticCode.EdgeNotOpen, $"{ptr}/{(edge.Railing != null ? "railing" : "floorRim")}", new { vertex });
        Railing(edge.Railing, ptr);
        if (edge.FloorRim is { } rim)
        {
            c.Scripted(FloorRimStyle.Section, rim.Type, rim.Values, ptr + "/floorRim");
            if (rim.Width is < 0 || rim.Height is < 0) c.Add(DiagnosticCode.FloorRimRange, ptr + "/floorRim", new { width = rim.Width, height = rim.Height });
            c.Color(rim.Color, ptr + "/floorRim/color");
        }
        if (curve?.Circle is { } circle && (circle.Fraction <= 0 || circle.Fraction >= 1)) c.Add(DiagnosticCode.CurveCircleFraction, ptr + "/curve/circle/fraction", new { fraction = circle.Fraction });
    }

    void Railing(Railing? railing, string ptr)
    {
        c.Scripted(AssetKind.Railing.Section, railing?.Type, railing?.Values, ptr + "/railing");
        c.FrontMask(railing?.FrontMask, ptr + "/railing");
    }

    /// <summary>通路: 置く位置を持たない。端は、マップにある部屋の建物を指す</summary>
    void Corridor()
    {
        if (loaded.Placement.Position != null) map.Add(DiagnosticCode.PlacementPositionIgnored, Placement + "/position");
        var ends = b.Outline.LinkedTo;
        if (ends.Count < 2) c.Add(DiagnosticCode.CorridorTooFewEnds, "/outline", new { count = ends.Count });
        void Positive(double? value, string pointer, string key) { if (value is <= 0) c.Add(DiagnosticCode.CorridorValueRange, pointer + "/" + key, new { key, value }); }
        if (b.Outline.AsLink() is { } link)
        {
            Positive(link.Width, "/outline", "width");
            Positive(link.Frames?.Spacing, "/outline/frames", "spacing");
            foreach (var (i, end) in link.Ends.Index())
                foreach (var (key, value) in new[] { ("width", end.Width), ("reach", end.Reach) })
                {
                    Positive(value, $"/outline/ends/{i}", key);
                    if (value != null && end.Door != null) c.Add(DiagnosticCode.CorridorEndValueUnused, $"/outline/ends/{i}/{key}", new { key });
                }
        }
        foreach (var end in ends)
        {
            if (p.Buildings.FirstOrDefault(kv => Names.Same(kv.Key, end.Building)).Value?.Building is not { } room) c.Add(DiagnosticCode.RefBuildingUnknown, end.Pointer + "/building", new { building = end.Building });
            else if (!room.Outline.IsRoom) c.Add(DiagnosticCode.CorridorEndNotRoom, end.Pointer + "/building", new { building = end.Building });
            else if (end.Door != null && room.Doors?.Any(x => Names.Same(x.Id, end.Door)) != true) c.Add(DiagnosticCode.RefDoorUnknown, end.Pointer + "/door", new { building = end.Building, door = end.Door });
        }
    }

    // ---------------------------------------------------------------- 壁・天井

    void WallFields(Walls walls)
    {
        c.Color(walls.Color, "/walls/color");
        c.Pattern(walls.Pattern, PatternPlace.InnerWall, "/walls/pattern");
        if (walls.Exterior.IsSet) c.Pattern(walls.Exterior.Value, PatternPlace.OuterWall, "/walls/exterior");
        foreach (var (i, layer) in (walls.Shading ?? new()).Index())
        {
            string ptr = $"/walls/shading/{i}";
            Vertex(layer.Along.From, ptr + "/along/from");
            Vertex(layer.Along.To, ptr + "/along/to");
            if (layer.Blend is < 0 or > 1) c.Add(DiagnosticCode.ShadingBlendRange, ptr + "/blend", new { blend = layer.Blend });
            if (layer.Profile.Points.Any(q => q.Length != 2 || q[0] is < 0 or > 1 || q[1] is < 0 or > 1)) c.Add(DiagnosticCode.ShadingPointsRange, ptr + "/profile/points");
        }
    }

    void Window(WallWindow window, string ptr)
    {
        if (string.IsNullOrEmpty(window.Type)) c.Add(DiagnosticCode.WindowTypeMissing, ptr);
        c.Scripted(WindowStyle.Section, window.Type, window.Values, ptr);
        if (window.Count is < 1 || window.Spacing is <= 0 || window.Positions is { Count: 0 }) c.Add(DiagnosticCode.WindowRowRange, ptr);
        if (window.Floor is < 0) c.Add(DiagnosticCode.WindowFloorRange, ptr + "/floor");
    }

    void Ceiling(WallCeiling ceiling, string ptr)
    {
        Vertex(ceiling.Along.From, ptr + "/along/from");
        Vertex(ceiling.Along.To, ptr + "/along/to");
        c.Asset(ceiling.Pattern, AssetKind.Pattern.Section, ptr + "/pattern");
        if (ceiling.Window != null) c.Scripted(WindowStyle.Section, ceiling.Window, ceiling.Values, ptr, "window");
    }

    // ---------------------------------------------------------------- ドア

    /// <summary>外壁のドアか、ドアの無い通行口</summary>
    void OutlineDoor(Door door, string ptr)
    {
        DoorUid(door, ptr);
        Vertex(door.Edge, ptr + "/edge");
        if (MapLayout.DoorOverflow(p, b, door) is var (length, width)) c.Add(DiagnosticCode.DoorOverflow, ptr + "/at", new { length, at = door.At, width });
        if (door.Doorless == true)
        {
            c.Asset(door.Threshold, AssetKind.Pattern.Section, ptr + "/threshold");
            if (door.Width is <= 0) c.Add(DiagnosticCode.OpeningWidthRange, ptr + "/width", new { value = door.Width });
        }
        else
        {
            c.Asset(door.Type, AssetKind.Door.Section, ptr + "/type");
            if (b.Outline.AsVertices()?.Vertices.Find(v => Names.Same(v.Id, door.Edge)) is { } start) DoorHeight(door, door.Override, start.Edge, ptr);
        }
        DoorWorkings(door, ptr);
    }

    /// <summary>領域の境界のドア</summary>
    void PartitionDoor(PartitionDoor door, string ptr)
    {
        DoorUid(door, ptr);
        c.Asset(door.Type, AssetKind.Door.Section, ptr + "/type");
        DoorHeight(door, null, null, ptr);
        DoorWorkings(door, ptr);
    }

    /// <summary>UID は、外壁のドアと領域の境界のドアを通して重ならない</summary>
    void DoorUid(IDoor door, string ptr)
    {
        if (!doorIds.Add(Names.Normalize(door.Id))) c.Add(DiagnosticCode.DoorIdDuplicate, ptr + "/id", new { id = door.Id });
        else c.UidFormat(door.Id, Uids.Door, "ProjectValidator.Validate.8", ptr + "/id");
    }

    /// <summary>ドアは高さが決まっている。同じ高さの壁にだけ置ける</summary>
    void DoorHeight(IDoor door, System.Text.Json.Nodes.JsonObject? over, EdgeProps? edge, string ptr)
    {
        if (p.AssetType(AssetKind.Door.Section, door.Type) is not { } type) return;   // 参照の検査で知らせている
        double need = MapLayout.DoorHeight(type.Def, over), height = MapLayout.WallOf(p, b, edge).Height;
        if (Math.Abs(need - height) > 1e-6) c.Add(DiagnosticCode.DoorWallHeight, ptr, new { door = door.DisplayName, need, height });
    }

    /// <summary>ドアサボタージュ（開け方と、閉める部屋）と、仕組み</summary>
    void DoorWorkings(IDoor door, string ptr)
    {
        c.DoorOpening(door.Opening, door.CloseSeconds, ptr + "/opening", ptr + "/closeSeconds");
        c.Room(door.Room, ptr + "/room");
        if (!DoorMechanisms.Known(door.Mechanism)) { c.Add(DiagnosticCode.DoorMechanismUnknown, ptr + "/mechanism", new { value = door.Mechanism }); return; }
        if (!DoorMechanisms.ValidDistance(door.Distance)) c.Add(DiagnosticCode.DoorDistanceRange, ptr + "/distance", new { value = door.Distance, max = DoorMechanisms.MaxDistance });
        // 除染室のドアに使えない部品は、除染室の検査で知らせる
        if (door.Functional != false && p.AssetType(AssetKind.Door.Section, door.Type) is { } type && !ShipDoor.Supports(type.Def["template"]?.GetValue<string>(), door.Mechanism))
            c.Add(DiagnosticCode.DoorMechanismPart, ptr + "/type", new { door = door.DisplayName, mechanism = UiText.T("door.mechanism." + (door.Mechanism ?? "sabotage")) });
    }

    // ---------------------------------------------------------------- 内装

    void Interior()
    {
        var partitions = b.Interior?.Partitions ?? new();
        foreach (var (i, partition) in partitions.Index())
            foreach (var (k, window) in (partition.Windows ?? new()).Index())
            {
                Window(window, $"/interior/partitions/{i}/windows/{k}");
                if (partition.Wall is { IsSet: true, Value: null }) c.Add(DiagnosticCode.WindowOnNoWall, $"/interior/partitions/{i}/windows/{k}");
            }
        foreach (var (i, partition) in partitions.Index())
            foreach (var (k, door) in (partition.Doors ?? new()).Index()) PartitionDoor(door, $"/interior/partitions/{i}/doors/{k}");
        if (b.Interior?.Regions?.Default is { } usual) UsualRegion(usual, "/interior/regions/default");
        foreach (var (i, region) in (b.Interior?.Regions?.Items ?? new()).Index()) Region(region, $"/interior/regions/items/{i}");
        foreach (var (i, pillar) in (b.Interior?.Pillars ?? new()).Index()) Pillar(pillar, $"/interior/pillars/{i}");
        foreach (var (i, partition) in partitions.Index())
        {
            string ptr = $"/interior/partitions/{i}";
            Railing(partition.Railing, ptr);
            if (partition.Sight is { } sight && !SightSides.All.Contains(sight.From)) c.Add(DiagnosticCode.PartitionSightFrom, ptr + "/sight/from", new { value = sight.From, values = string.Join("・", SightSides.All) });
            c.Pattern(partition.Wall.Value?.Pattern, PatternPlace.Partition, ptr + "/wall/pattern");
        }
    }

    void UsualRegion(RegionSettings r, string ptr)
    {
        c.Room(r.Room.Value, ptr + "/room");
        Floor(r.Floor, ptr);
        Side(r.Side, ptr);
        c.AreaSounds(r.Sounds, ptr + "/sounds");
        Effects(r.Decontamination, r.Light, ptr);
    }

    void Region(RegionItem r, string ptr)
    {
        if (!regionIds.Add(Names.Normalize(r.Id))) c.Add(DiagnosticCode.RegionIdDuplicate, ptr + "/id", new { id = r.Id });
        c.Room(r.Room.Value, ptr + "/room");
        if (r.Depth is < 0) c.Add(DiagnosticCode.FloorDepthRange, ptr + "/depth", new { value = r.Depth });
        Side(r.Side, ptr);
        c.AreaSounds(r.Sounds, ptr + "/sounds");
        Effects(r.Decontamination, r.Light, ptr);
        Floor(r.Floor, ptr);
        c.Pattern(r.Walls?.Pattern, PatternPlace.InnerWall, ptr + "/walls/pattern");
        c.Pattern(r.Walls?.Exterior, PatternPlace.OuterWall, ptr + "/walls/exterior");
    }

    void Floor(FloorSpec? floor, string ptr)
    {
        c.Scripted(AssetKind.Pattern.Section, floor?.Pattern, floor?.Values, ptr + "/floor", "pattern");
        c.PatternRole(floor?.Pattern, PatternPlace.Floor, ptr + "/floor/pattern");
    }

    void Side(FloorSide? side, string ptr)
    {
        if (side?.Height is < 0) c.Add(DiagnosticCode.FloorDepthRange, ptr + "/side/height", new { value = side.Height });
        c.Color(side?.Color, ptr + "/side/color");
    }

    /// <summary>除染室の秒数と、見える範囲</summary>
    void Effects(Decontamination? washing, RegionLight? light, string ptr)
    {
        foreach (var (key, value) in new[] { ("openSeconds", washing?.OpenSeconds), ("washSeconds", washing?.WashSeconds) })
            if (!Decontamination.ValidSeconds(value)) c.Add(DiagnosticCode.DecontaminationSeconds, $"{ptr}/decontamination/{key}", new { value, max = Decontamination.MaxSeconds });
        if (!RegionLight.ValidView(light?.View)) c.Add(DiagnosticCode.RegionViewRange, ptr + "/light/view", new { value = light!.View, max = RegionLight.MaxView });
    }

    void Pillar(Pillar pillar, string ptr)
    {
        if ((pillar.Type == null) == (pillar.Shape == null)) c.Add(DiagnosticCode.PillarTypeOrShape, ptr);
        // 置き方は、位置・辺に沿った並び・辺の上の位置の、どれか 1 つ
        bool spots = pillar.Edge != null && pillar.Positions != null, partly = spots != (pillar.Edge != null || pillar.Positions != null);
        int ways = (pillar.At != null ? 1 : 0) + (pillar.Along != null ? 1 : 0) + (spots ? 1 : 0);
        if (ways != 1 && pillar.Type != null || partly) c.Add(DiagnosticCode.PillarPlacement, ptr);
        if (!PillarSides.Known(pillar.Side)) c.Add(DiagnosticCode.PillarSideUnknown, ptr + "/side", new { side = pillar.Side });
        c.Scripted(AssetKind.Pillar.Section, pillar.Type, pillar.Values, ptr);
        Vertex(pillar.Edge, ptr + "/edge");
        Vertex(pillar.Along?.From, ptr + "/along/from");
        Vertex(pillar.Along?.To, ptr + "/along/to");
    }

    // ---------------------------------------------------------------- マスク・カスタムレイヤー

    void Mask(Mask mask, string ptr)
    {
        Vertex(mask.Anchor.Vertex, ptr + "/anchor/vertex");
        if (!p.Files.Exists(mask.Image)) c.Add(DiagnosticCode.MaskImageMissing, ptr + "/image", new { image = mask.Image });
        foreach (var region in mask.Regions ?? new())
            if (!regionIds.Contains(Names.Normalize(region)) && !c.KnownRoom(region)) c.Add(DiagnosticCode.RefRegionUnknown, ptr + "/regions", new { region });
    }

    void Artwork(Artwork art)
    {
        Vertex(art.Anchor?.Vertex, "/artwork/anchor/vertex");
        if (!p.Files.Exists(art.Image)) c.Add(DiagnosticCode.ArtworkImageMissing, "/artwork/image", new { image = art.Image });
    }
}
