namespace AUMapSystem.Core;

/// <summary>ドアの中心（建物の座標系。ゲームのドアオブジェクトを置く、開口の中心）。Side はドアの向き（輪郭の外を向く向き。south / north / east / west）</summary>
public sealed record DoorAnchor(double X, double Y, string Side, double Width)
{
    /// <summary>ドアの付く壁の高さ</summary>
    public double WallHeight { get; init; }
}

/// <summary>建物の接続 1 つ: 依存する側（Child）のドア ChildDoor を、依存される側（Parent）のドア ParentDoor につなぐ</summary>
public sealed record Connection(string Child, string ChildDoor, string Parent, string ParentDoor);

/// <summary>
/// 建物の接続（.aumap の buildings[].attach）から決まる物:
///   ヒエラルキー   接続していない建物が根。依存する側は、依存される側の子（並びは buildings[] の順）
///   置く位置       根は position。子は、つないだドアの中心が親のドアの中心と同じ点になる位置（列車の連結のように、ドアを共有する。下の Place）
///   描く順         ヒエラルキーを上から（親 → 子 → 次の兄弟）たどった順。上ほど手前（部屋の建物だけ。通路の前後は両端の部屋から決まる）
/// </summary>
public sealed class MapLayout
{
    public static readonly MapLayout Empty = new();

    /// <summary>部屋の z: 一番手前の建物が ZBase、奥へ 1 つごとに ZStep 足す（z が大きいほど奥。プレイヤーの z は y / 1000 なので、部屋はいつもプレイヤーより奥）</summary>
    public const double ZBase = 0.95, ZStep = 1e-3;

    /// <summary>建物の id → 置く位置（ワールド座標）</summary>
    public Dictionary<string, WorldPoint> Positions { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>建物の id → 依存される側（親）の id。根は入らない</summary>
    public Dictionary<string, string> Parent { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>建物の id → 子（buildings[] の順）</summary>
    public Dictionary<string, List<string>> Children { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>根（buildings[] の順）</summary>
    public List<string> Roots { get; } = new();
    /// <summary>部屋の建物を、手前から奥へ</summary>
    public List<string> DrawOrder { get; } = new();
    public List<Connection> Connections { get; } = new();

    /// <summary>描く順の番号（0 が一番手前）。部屋の建物でなければ -1</summary>
    public int Rank(string id) => DrawOrder.FindIndex(x => Names.Same(x, id));

    /// <summary>ドア (建物, ドア) がつながっている接続（無ければ null）</summary>
    public Connection? ConnectionOf(string building, string door) => Connections.FirstOrDefault(c =>
        Names.Same(c.Child, building) && Names.Same(c.ChildDoor, door) || Names.Same(c.Parent, building) && Names.Same(c.ParentDoor, door));

    /// <summary>接続の 2 つの建物のうち、手前に描く方（ドアはこの建物が出す）</summary>
    public string FrontOf(Connection c)
    {
        int rc = Rank(c.Child), rp = Rank(c.Parent);
        return rc >= 0 && (rp < 0 || rc < rp) ? c.Child : c.Parent;
    }

    /// <summary>id が anc の子孫（か anc そのもの）か</summary>
    public bool IsDescendant(string id, string anc)
    {
        for (string? x = id; x != null; x = Parent.GetValueOrDefault(x))
            if (Names.Same(x, anc)) return true;
        return false;
    }

    public static MapLayout Resolve(MapProject p, DiagnosticLog d)
    {
        var L = new MapLayout();
        var aumap = Path.GetFileName(p.AumapPath);
        var map = p.Map;
        string Ptr(BuildingPlacement pl, string rest) => $"/buildings/{map.Buildings.IndexOf(pl)}{rest}";
        string? Key(string id) => p.Buildings.Keys.FirstOrDefault(k => Names.Same(k, id));
        var anchors = new Dictionary<string, DoorAnchor?>(StringComparer.OrdinalIgnoreCase);
        DoorAnchor? AnchorOf(string building, string door)
        {
            var k = building + "\n" + Names.Normalize(door);
            if (anchors.TryGetValue(k, out var a)) return a;
            var lb = p.Buildings[building];
            var dr = lb.Building.Doors?.FirstOrDefault(x => Names.Same(x.Id, door));
            return anchors[k] = dr == null ? null : Anchor(p, lb.Building, dr);
        }

        // ---- 1. 親を決める（つなげない接続は、その建物を根にする）
        var used = new Dictionary<string, string>();   // "建物\nドア" → どの接続で使ったか
        var pending = new List<(BuildingPlacement Pl, string Child, string Parent)>();
        foreach (var pl in map.Buildings)
        {
            if (pl.Attach is not { } at || Key(pl.Id) is not { } child) continue;
            if (pl.Position != null) d.Add(DiagnosticCode.AttachPositionIgnored, aumap, Ptr(pl, "/position"), new { id = pl.Id });
            var parent = Key(at.To.Building);
            if (parent == null) { d.Add(DiagnosticCode.AttachBuildingUnknown, aumap, Ptr(pl, "/attach/to/building"), new { building = at.To.Building }); continue; }
            if (!p.Buildings[child].Building.Outline.IsRoom || !p.Buildings[parent].Building.Outline.IsRoom)
            {
                d.Add(DiagnosticCode.AttachNotRoom, aumap, Ptr(pl, "/attach"), new { child = pl.Id, parent = at.To.Building });
                continue;
            }
            bool ok = true;
            foreach (var (b, door, ptr) in new[] { (child, at.Door, "/attach/door"), (parent, at.To.Door, "/attach/to/door") })
            {
                if (p.Buildings[b].Building.Doors?.Any(x => Names.Same(x.Id, door)) != true)
                {
                    d.Add(DiagnosticCode.AttachDoorUnknown, aumap, Ptr(pl, ptr), new { building = b, door });
                    ok = false;
                }
                else if (!used.TryAdd(b + "\n" + Names.Normalize(door), pl.Id))
                {
                    d.Add(DiagnosticCode.AttachDoorUsedTwice, aumap, Ptr(pl, ptr), new { building = b, door, other = used[b + "\n" + Names.Normalize(door)] });
                    ok = false;
                }
            }
            if (ok) pending.Add((pl, child, parent));
        }
        foreach (var (pl, child, parent) in pending)
        {
            // 自分の子孫にはつなげない（輪になる）
            bool cycle = false;
            for (string? x = parent; x != null; x = L.Parent.GetValueOrDefault(x))
                if (Names.Same(x, child)) { cycle = true; break; }
            if (cycle || Names.Same(child, parent)) { d.Add(DiagnosticCode.AttachCycle, aumap, Ptr(pl, "/attach"), new { id = pl.Id }); continue; }
            L.Parent[child] = parent;
            L.Connections.Add(new Connection(child, pl.Attach!.Door, parent, pl.Attach.To.Door));
        }

        // ---- 2. ヒエラルキー
        foreach (var pl in map.Buildings)
        {
            if (Key(pl.Id) is not { } id) continue;
            if (L.Parent.TryGetValue(id, out var par)) (L.Children.TryGetValue(par, out var cs) ? cs : L.Children[par] = new()).Add(id);
            else L.Roots.Add(id);
        }

        // ---- 3. 位置と描く順（上からたどる）
        void Walk(string id, WorldPoint origin)
        {
            L.Positions[id] = origin;
            if (p.Buildings[id].Building.Outline.IsRoom) L.DrawOrder.Add(id);
            foreach (var c in L.Children.GetValueOrDefault(id) ?? new())
            {
                var con = L.Connections.First(x => Names.Same(x.Child, c));
                var pl = p.Buildings[c].Placement;
                var pa = AnchorOf(id, con.ParentDoor);
                var ca = AnchorOf(c, con.ChildDoor);
                WorldPoint at = pl.Position ?? new WorldPoint(0, 0);
                if (pa != null && ca != null)
                {
                    if (Place(pa, ca) is { } off)
                    {
                        at = new WorldPoint(Math.Round(origin.X + off.X, 9), Math.Round(origin.Y + off.Y, 9));
                        if (Math.Abs(pa.Width - ca.Width) > 1e-6)
                            d.Add(DiagnosticCode.AttachDoorWidthMismatch, aumap, Ptr(pl, "/attach"), new { id = c, parentWidth = pa.Width, childWidth = ca.Width });
                        if (pa.Side is "north" or "south" && Math.Abs(pa.WallHeight - ca.WallHeight) > 1e-6)
                            d.Add(DiagnosticCode.AttachWallHeightMismatch, aumap, Ptr(pl, "/attach"), new { id = p.Buildings[c].Building.DisplayName, parentHeight = pa.WallHeight, childHeight = ca.WallHeight });
                    }
                    else d.Add(DiagnosticCode.AttachSideMismatch, aumap, Ptr(pl, "/attach"),
                        new { id = c, door = con.ChildDoor, side = ca.Side, parent = id, parentDoor = con.ParentDoor, parentSide = pa.Side, need = Opposite(pa.Side) });
                }
                Walk(c, at);
            }
        }
        foreach (var r in L.Roots) Walk(r, p.Buildings[r].Placement.Position ?? new WorldPoint(0, 0));

        // ---- 4. ドアの使われ方: 接続したドアに通路はつなげない
        foreach (var (id, lb) in p.Buildings)
            foreach (var end in lb.Building.Outline.LinkedTo)
                if (end.Door != null && Key(end.Building) is { } room && L.ConnectionOf(room, end.Door) != null)
                    d.Add(DiagnosticCode.AttachDoorUsedByCorridor, lb.Placement.File, end.Pointer, new { building = room, door = end.Door, corridor = id });
        return L;
    }

    /// <summary>
    /// 子を置く位置（親の座標系での、子の建物の原点）。子のドアの中心が親のドアの中心と同じ点になる: 原点 = 親のドア − 子のドア。
    /// ドアの向きが対（南と北、東と西）でなければ null
    /// </summary>
    public static (double X, double Y)? Place(DoorAnchor parent, DoorAnchor child) =>
        child.Side == Opposite(parent.Side) ? (parent.X - child.X, parent.Y - child.Y) : null;

    public static string Opposite(string side) => side switch { "south" => "north", "north" => "south", "east" => "west", _ => "east" };

    /// <summary>
    /// ドアの中心（建物の座標系）。生成（RoomBuilder）が作る開口の中心と同じ:
    ///   辺の始点から at の点を、開口の奥行きの半分だけ外へ（南北は (壁の高さ + 厚さ) / 2、東西は 厚さ / 2）。floor モードの南のドアは、その前に壁の高さだけ上げる。
    /// 向きは輪郭の外を向く法線。曲線の辺・斜めの辺のドアは null（生成で知らせる）
    /// </summary>
    public static DoorAnchor? Anchor(MapProject p, Building b, Door door)
    {
        if (b.Outline.AsVertices() is not { } vo) return null;
        int i = vo.Vertices.FindIndex(v => Names.Same(v.Id, door.Edge));
        if (i < 0 || vo.Vertices[i].Edge?.Curve != null) return null;
        int n = vo.Vertices.Count;
        var a = vo.Vertices[i].At; var c = vo.Vertices[(i + 1) % n].At;
        double dx = c.X - a.X, dy = c.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
        bool horizontal = Math.Abs(dy) < 1e-6, vertical = Math.Abs(dx) < 1e-6;
        if (len < 1e-9 || !horizontal && !vertical) return null;
        double ux = dx / len, uy = dy / len;
        double area = 0;
        for (int k = 0; k < n; k++) { var q = vo.Vertices[k].At; var r = vo.Vertices[(k + 1) % n].At; area += q.X * r.Y - r.X * q.Y; }
        double nx = uy, ny = -ux;                 // 左回りの輪郭なら外向き
        if (area < 0) { nx = -nx; ny = -ny; }
        double cx = a.X + ux * door.At, cy = a.Y + uy * door.At;
        var (H, T) = WallOf(p, b, vo.Vertices[i].Edge);
        if (vo.Mode == "floor" && ny < -0.5) cy += H;
        if (horizontal) cy += (ny < 0 ? -1 : 1) * (H + T) / 2;   // 南の開口は辺から下へ、北の開口は上へ
        else cx += (nx > 0 ? 1 : -1) * T / 2;                     // 東の開口は辺から右へ、西は左へ
        string side = horizontal ? (ny < 0 ? "south" : "north") : (nx > 0 ? "east" : "west");
        return new DoorAnchor(Math.Round(cx, 9), Math.Round(cy, 9), side, DoorWidth(p, door, horizontal)) { WallHeight = H };
    }

    /// <summary>壁の高さと厚さ: 辺の値、建物の値、マップの値の順に使う</summary>
    public static (double Height, double Thickness) WallOf(MapProject p, Building b, EdgeProps? edge = null)
    {
        var s = p.Map.Style?.Wall;
        return (edge?.WallHeight ?? b.Walls?.Height ?? s?.Height ?? 0.7, edge?.WallThickness ?? b.Walls?.Thickness ?? s?.Thickness ?? 0.3);
    }

    /// <summary>ドア・通行口の幅: 通行口の width、ドアの上書きの width、ドアの種類の width。無ければ、横の辺なら 1.3、縦なら 1.0</summary>
    public static double DoorWidth(MapProject p, Door door, bool horizontal)
    {
        double usual = horizontal ? 1.3 : 1.0;
        return door.Doorless == true ? door.Width ?? usual : door.Override?["width"].Number() ?? p.AssetType("doors", door.Type)?.Def["width"].Number() ?? usual;
    }

    /// <summary>まっすぐな辺から、ドアか通行口がはみ出していれば、辺の長さと幅</summary>
    public static (double Length, double Width)? DoorOverflow(MapProject p, Building b, Door door)
    {
        if (b.Outline.AsVertices() is not { } outline || outline.Vertices.FindIndex(v => Names.Same(v.Id, door.Edge)) is not (>= 0 and var i) || outline.Vertices[i].Edge?.Curve != null) return null;
        var (a, c) = (outline.Vertices[i].At, outline.Vertices[(i + 1) % outline.Vertices.Count].At);
        double length = Math.Sqrt((c.X - a.X) * (c.X - a.X) + (c.Y - a.Y) * (c.Y - a.Y)), width = DoorWidth(p, door, Math.Abs(c.Y - a.Y) < 1e-6);
        return door.At - width / 2 < -1e-6 || door.At + width / 2 > length + 1e-6 ? (length, width) : null;
    }

    /// <summary>ドアの高さ。同じ高さの壁にだけ置ける。書いていなければ、ゲームのドアの高さ</summary>
    public static double DoorHeight(System.Text.Json.Nodes.JsonObject? def, System.Text.Json.Nodes.JsonObject? over = null) => over?["wallHeight"].Number() ?? def?["wallHeight"].Number() ?? 0.7;

}
