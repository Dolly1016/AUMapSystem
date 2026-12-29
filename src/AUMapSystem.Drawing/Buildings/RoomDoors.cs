using System.Text.Json.Nodes;
using AUMapSystem.Geometry;
using AUMapSystem.Core;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>輪郭の辺のドアと通行口。Openings は壁から抜く形、Shadows は影から抜く形</summary>
sealed record OutlineDoors(List<DoorInfo> Doors, G Openings, List<G> Shadows);

/// <summary>ドアと通行口の形。Shape・Rail などは、領域の境界のドア（PartitionWalls）でも使う</summary>
static class RoomDoors
{
    /// <summary>通行口の敷居の幅（通る向きの長さ）</summary>
    const double ThresholdHeight = 0.2;

    /// <summary>floor は、輪郭の中の全部の形</summary>
    public static OutlineDoors Build(MapProject project, Building b, RoomOutline outline, G floor, bool floorMode, double patPpu, string file, DiagnosticLog diags)
    {
        var doors = new List<DoorInfo>();
        var wallBoxes = new List<G>(); var shadowBoxes = new List<G>();
        foreach (var (k, door) in (b.Doors ?? new()).Index())
        {
            string ptr = $"/doors/{k}";
            var t = new JsonObject();
            var def = project.AssetType("doors", door.Type);
            if (def != null) foreach (var (key, v) in def.Value.Def) t[key] = v?.DeepClone();
            if (door.Override != null) foreach (var (key, v) in door.Override) t[key] = v?.DeepClone();
            int i = outline.IndexOf(door.Edge);
            if (i < 0) continue;   // 参照の検査で知らせている
            if (outline.Edge(i)?.Curve != null)
            {
                diags.Add(DiagnosticCode.DoorOnCurve, file, ptr + "/edge", new { edge = door.Edge });
                continue;
            }
            var (a, c2) = (outline.Vertices[i], outline.Next(i));
            double dx = c2.X - a.X, dy = c2.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
            bool horizontal = Math.Abs(dy) < 1e-6, vertical = Math.Abs(dx) < 1e-6;
            if (!horizontal && !vertical)
            {
                diags.Add(DiagnosticCode.DoorEdgeNotAxis, file, ptr + "/edge", new { from = a.ToString(), to = c2.ToString() });
                continue;
            }
            if (outline.IsOpen(i))
            {
                diags.Add(DiagnosticCode.DoorOnOpenEdge, file, ptr + "/edge", new { edge = door.Edge });
                continue;
            }
            double width = MapLayout.DoorWidth(project, door, horizontal);
            if (door.At - width / 2 < -1e-6 || door.At + width / 2 > len + 1e-6)
            {
                diags.Add(DiagnosticCode.DoorOverflow, file, ptr + "/at", new { length = len, at = door.At, width });
                continue;
            }
            double thickness = outline.ThicknessOf(i), height = outline.HeightOf(i);
            double ux = dx / len, uy = dy / len;
            double cx = a.X + ux * door.At, cy = a.Y + uy * door.At;
            double nx = uy, ny = -ux;
            if (floor.Contains(Shapes.F.CreatePoint(new Coordinate(cx + nx * 0.01, cy + ny * 0.01)))) { nx = -nx; ny = -ny; }
            double through = thickness + 0.05 + (!floorMode && ny < -0.5 ? height : 0);
            var outside = new Coordinate(cx + nx * through, cy + ny * through);
            var inside = new Coordinate(cx - nx * 0.05, cy - ny * 0.05);   // ドアの内側（このドアを閉める部屋を、ここの領域から決める）
            if (floorMode && ny < -0.5) cy += height;           // floor モード: 南の壁の見える上端は、足元から壁の高さだけ上
            var (hasRail, railTh) = Rail(t, def, patPpu, width, file, ptr, diags);
            if (door.Doorless == true && door.Threshold != null) (hasRail, railTh) = (true, ThresholdHeight);
            string side = horizontal ? (ny < 0 ? "south" : "north") : (nx > 0 ? "east" : "west");
            var (rect, floorRect, opening, jamb, railRect, shadowRect) = Shape(side, cx, cy, width, thickness, height, hasRail ? railTh : null);
            if (side == "south" && door.Reach is { } reach) floorRect = [floorRect[0], cy - Math.Clamp(reach, thickness, thickness + height), floorRect[2], floorRect[3]];
            var typeName = TypeName(project, door.Type);
            doors.Add(new DoorInfo(horizontal ? "front" : "side", side, i, new Coordinate(cx, cy), width, typeName,
                t["template"].Text() ?? "", t["scaleX"].Number(), t["zOffset"].Number(),
                opening, floorRect, railRect, jamb, def?.Pack, t["wallPattern"].Text(), hasRail && door.Doorless != true ? t["rail"].Text() : null, door.Id, door.Functional != false,
                Inside: inside, OpeningOverride: door.Opening, RoomOverride: door.Room, CloseOverride: door.CloseSeconds) { Def = def?.Def, Thickness = thickness, Height = height, Doorless = door.Doorless == true, Threshold = door.Threshold, Mechanism = door.Mechanism, Distance = door.Distance, Outside = outside });
            wallBoxes.Add(Shapes.Box(rect[0], rect[1], rect[2], rect[3]));
            shadowBoxes.Add(Shapes.Box(shadowRect[0], shadowRect[1], shadowRect[2], shadowRect[3]));
            if (door.Doorless != true) CheckKind(def?.Def, horizontal, typeName, file, ptr, diags);
        }
        return new(doors, Shapes.Union(wallBoxes), shadowBoxes);
    }

    /// <summary>
    /// ドアを閉める部屋: ドアに書いた部屋、無ければドアの内側（Inside）の領域の部屋（領域の設定に無ければ既定の領域の部屋）。
    /// 領域が見つからない・部屋を割り当てていなければ null
    /// </summary>
    public static MapRoom? ClosingRoom(MapProject project, Building b, List<(G Shape, RegionItem? Item)> regions, DoorInfo d)
    {
        string? id = d.RoomOverride;
        if (id == null && d.Inside is { } at)
        {
            var pt = Shapes.F.CreatePoint(at);
            var hit = regions.Where(r => r.Shape.Contains(pt)).Select(r => ((G, RegionItem?)?)r).FirstOrDefault();
            if (hit is { } h)
                id = h.Item2 is { } item && item.Room.IsSet ? item.Room.Value : b.Interior?.Regions?.Default?.Room.Value;
        }
        return id == null ? null : project.Map.Rooms?.FirstOrDefault(r => Names.Same(r.Id, id));
    }

    /// <summary>出力に書くドアの種類の名前（種類の表示名）</summary>
    public static string TypeName(MapProject project, string type) =>
        project.Asset("doors", type)?.Item.Name ?? (type.Contains('/') ? type[(type.IndexOf('/') + 1)..] : type);

    /// <summary>ドアの種類に書いた種別（kind）が、置いた壁の向き（横の壁 = 横開き、縦の壁 = 縦開き）と合わなければ警告</summary>
    public static void CheckKind(JsonObject? def, bool horizontal, string typeName, string file, string ptr, DiagnosticLog diags)
    {
        if (DoorKinds.Written(def) is not (DoorKinds.Front or DoorKinds.Side) || (DoorKinds.Written(def) == DoorKinds.Front) == horizontal) return;
        diags.Add(DiagnosticCode.DoorKindMismatch, file, ptr, new
        {
            type = typeName,
            kind = DoorKinds.Written(def) == DoorKinds.Front ? UiText.T("door.kind.front") : UiText.T("door.kind.side"),
            wall = horizontal ? UiText.T("door.wall.horizontal") : UiText.T("door.wall.vertical"),
        });
    }

    /// <summary>ドアの種類のレール（rail。固定長の画像）: あるか、と厚さ（画像の高さ / patternPpu）。画像の長さがドアの幅と違えば警告</summary>
    public static (bool Has, double Thickness) Rail(JsonObject tj, (AssetPack Pack, JsonObject Def)? def, double patPpu, double width, string file, string ptr, DiagnosticLog diags)
    {
        if (tj["rail"].Text() is not { } rail || def == null || def.Value.Pack.ImageSize(rail) is not { } rs) return (false, 0);
        double nominal = rs.Width / patPpu;
        if (Math.Abs(nominal - width) > 0.02 * width)
            diags.Add(DiagnosticCode.DoorRailLength, file, ptr, new { railLength = nominal, width });
        return (true, rs.Height / patPpu);
    }

    /// <summary>
    /// ドアの形（輪郭の辺のドアと、領域の境界の厚い壁のドアで共通）。(cx, cy) はドアの中心の、床の縁（壁の内側の面）の点。
    ///   south / north（水平な辺）  外壁・壁面・上面を、壁の高さによらず上端まで貫いて抜く。レールは足元（南は外壁の下端、北は床の縁）に
    ///   east / west（垂直な辺）    上面を横に貫いて抜く。ドアの上に壁の端の面（jamb）。レールは壁の厚みの中央に縦に
    /// railThickness はドアの種類のレールの厚さ（レールが無ければ null）
    /// </summary>
    public static (double[] Rect, double[] Floor, double[] Opening, double[]? Jamb, (double[], bool)? Rail, double[] Shadow) Shape(
        string side, double cx, double cy, double width, double T, double H, double? railThickness)
    {
        const double eps = 0.05;
        if (side is "south" or "north")
        {
            double x0 = cx - width / 2, x1 = cx + width / 2;
            bool south = side == "south";
            double[] rect = south ? new[] { x0, cy - T - H - eps, x1, cy + eps } : new[] { x0, cy - eps, x1, cy + H + T + eps };
            double foot = south ? cy - T - H : cy;
            (double[], bool)? rail = railThickness is { } th ? (new[] { x0, foot, x1, foot + th }, false) : null;
            double[] floor = south ? new[] { x0, foot, x1, cy + eps } : new[] { x0, cy - eps, x1, cy };
            return (rect, floor, new[] { x0, x1 }, null, rail, rect);
        }
        else
        {
            double y0 = cy - width / 2, y1 = cy + width / 2;
            bool east = side == "east";
            double[] rect = east ? new[] { cx - eps, y0, cx + T + eps, y1 } : new[] { cx - T - eps, y0, cx + eps, y1 };
            double mid = east ? cx + T / 2 : cx - T / 2;
            double[] jamb = east ? new[] { cx, y1, cx + T, y1 + H } : new[] { cx - T, y1, cx, y1 + H };
            double[] floor = railThickness is { } th
                ? (east ? new[] { cx - eps, y0, mid + th / 2, y1 } : new[] { mid - th / 2, y0, cx + eps, y1 })
                : rect;
            (double[], bool)? rail = railThickness is { } th2 ? (new[] { mid - th2 / 2, y0, mid + th2 / 2, y1 }, true) : null;
            return (rect, floor, new[] { y0, y1 }, jamb, rail, new[] { rect[0], rect[1], rect[2], rect[3] + H });
        }
    }
}
