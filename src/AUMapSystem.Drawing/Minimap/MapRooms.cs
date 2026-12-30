using System.Text.Json.Nodes;
using AUMapSystem.Core;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>
/// 部屋を割り当てる領域 1 つ（ワールド座標）。部屋の建物か通路の領域。
/// Index は建物の領域の番号（RoomBuildResult.Regions の番号）。RoomId は割り当てた部屋（無ければ null）
/// </summary>
public sealed record RoomPiece(string BuildingId, int Index, G Shape, string? RoomId, RegionItem? Item, bool Corridor);

/// <summary>ゲームの部屋 1 つの形と、ミニマップでの部屋名・人数の位置（ワールド座標。Default は書いていない＝既定の位置）</summary>
public sealed record RoomShape(MapRoom Room, int Index, G Shape, WorldPoint Centroid, WorldPoint LabelAt, WorldPoint CountAt, bool LabelDefault, bool CountDefault,
    WorldPoint DoorAt = default, bool DoorDefault = true);

/// <summary>
/// ゲームの部屋（マップ全体）の形と位置。
///   形     その部屋を割り当てた領域（部屋の建物の領域・通路）を合わせた物。割り当てない領域は、どの部屋にも入らない（アドミンに映らない）
///   部屋名 書かなければ形の重心（重心が形の外なら、形の中の点）
///   人数   書かなければ部屋名の少し下（ゲームの今の位置: ミニマップの単位で 0.28 下 = ワールドで 0.28 × mapScale）
/// </summary>
public static class MapRooms
{
    public const string File = "Rooms.json";

    /// <summary>領域 item の部屋（書いていなければ建物の既定）</summary>
    public static string? RoomOf(Building b, RegionItem? item) =>
        item != null && item.Room.IsSet ? item.Room.Value : b.Interior?.Regions?.Default?.Room.Value;

    /// <summary>すべての建物の、部屋を割り当てる領域</summary>
    public static List<RoomPiece> Pieces(MapProject p, IReadOnlyDictionary<string, RoomBuildResult> rooms, IReadOnlySet<string> corridors)
    {
        var outp = new List<RoomPiece>();
        foreach (var pl in p.Map.Buildings)
        {
            if (!p.Buildings.TryGetValue(pl.Id, out var lb)) continue;
            if (rooms.TryGetValue(pl.Id, out var r))
                for (int i = 0; i < r.Regions.Count; i++)
                    if (!r.Regions[i].Shape.IsEmpty)
                        outp.Add(new RoomPiece(pl.Id, i, r.Regions[i].Shape, RoomOf(lb.Building, r.Regions[i].Item), r.Regions[i].Item, corridors.Contains(pl.Id)));
        }
        return outp;
    }

    /// <summary>屋外のコンソールの部屋として使っているか。屋外には領域が無いので、領域が無くても間違いではない</summary>
    static bool UsedOutdoors(MapProject p, string room) => p.Map.Objects?.Any(o => o.Console?.Room is { } r && Names.Same(r, room)) == true;

    /// <summary>部屋ごとの形と位置。mapScale はミニマップの縮尺（人数の既定の位置に使う）。割り当てた領域の無い部屋は警告</summary>
    public static List<RoomShape> Shapes(MapProject p, IReadOnlyList<RoomPiece> pieces, double mapScale, DiagnosticLog? diags)
    {
        var outp = new List<RoomShape>();
        var aumap = p.Relative(p.AumapPath);
        var list = p.Map.Rooms ?? new();
        // 部屋の種類は 1 つの部屋にだけ（ゲームは部屋を種類で見分ける）
        for (int i = 0; i < list.Count; i++)
            if (list[i].SystemType is { } st && list.FindIndex(r => r.SystemType == st) is int first && first < i)
                diags?.Add(DiagnosticCode.MapRoomTypeDuplicate, aumap, $"/rooms/{i}/systemType", new { room = list[i].Id, systemType = st, other = list[first].Id });
        for (int i = 0; i < list.Count; i++)
        {
            var room = list[i];
            var parts = pieces.Where(x => x.RoomId != null && Names.Same(x.RoomId, room.Id)).Select(x => x.Shape).ToList();
            var g = AUMapSystem.Geometry.Shapes.Union(parts);
            if (g.IsEmpty)
            {
                if (!UsedOutdoors(p, room.Id)) diags?.Add(DiagnosticCode.RoomNoRegions, aumap, $"/rooms/{i}", new { id = room.Id });
                continue;
            }
            var c = g.Centroid.Within(g) ? g.Centroid.Coordinate : g.InteriorPoint.Coordinate;
            var centroid = new WorldPoint(Math.Round(c.X, 4), Math.Round(c.Y, 4));
            var at = MinimapPlaces.Of(room.Minimap, centroid, mapScale);
            outp.Add(new RoomShape(room, i, g, centroid, at.Label, at.Count, room.Minimap?.LabelAt == null, room.Minimap?.CountAt == null, at.Door, room.Minimap?.DoorAt == null));
        }
        return outp;
    }

    /// <summary>
    /// ゲーム用の出力（Rooms.json）: 部屋ごとに名前（UID）・表示・種類・アドミンの範囲（PolygonCollider2D の経路）・部屋名と人数の位置・
    /// 部屋ごとのミニマップ（minimap）。部屋の外（outside）のミニマップも。並びは部屋の一覧の順（種類のある部屋だけ）
    /// </summary>
    public static IEnumerable<RoomShape> Typed(IEnumerable<RoomShape> shapes) => shapes.Where(s => s.Room.SystemType != null);

    public static JsonObject Output(IEnumerable<RoomShape> shapes, MinimapRooms.Result? minimap = null)
    {
        static double R4(double v) => Math.Round(v, 4);
        JsonArray Pt(WorldPoint w) => new(R4(w.X), R4(w.Y));
        static JsonObject NoNulls(JsonObject o)
        {
            foreach (var k in o.Where(kv => kv.Value == null).Select(kv => kv.Key).ToList()) o.Remove(k);
            return o;
        }
        return NoNulls(new JsonObject
        {
            ["rooms"] = new JsonArray(Typed(shapes).Select(s => (JsonNode)NoNulls(new JsonObject
            {
                ["name"] = s.Room.Id, ["systemType"] = s.Room.SystemType,
                ["admin"] = new JsonArray(RoomBuilder.ShapePaths(s.Shape).Select(pp => (JsonNode)new JsonArray(pp.Select(c => (JsonNode)new JsonArray(R4(c.X), R4(c.Y))).ToArray())).ToArray()),
                ["labelAt"] = Pt(s.LabelAt), ["countAt"] = Pt(s.CountAt),
                // 部屋ごとのミニマップ
                ["minimap"] = minimap?.Rooms.FirstOrDefault(p => p.Key == s.Room.Id) is { } mp ? MinimapRooms.Output(mp) : null,
            })).ToArray()),
            ["outside"] = minimap == null ? null : NoNulls(new JsonObject { ["minimap"] = MinimapRooms.Output(minimap.Outside) }),
        });
    }
}
