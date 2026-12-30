using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>部屋の画像の範囲。Bounds は描く範囲（minx, miny, maxx, maxy）、Min と Size は出力に書く値（小数 4 桁）</summary>
public sealed record RoomCanvas(double Ppu, double[] Bounds, (double X, double Y) Min, (double X, double Y) Size)
{
    /// <summary>形のまわりの余白</summary>
    const double Margin = 0.1;
    /// <summary>2 倍で描いて縮める（画像の範囲の決め方に効く）</summary>
    const int Supersampling = 2;
    /// <summary>建物の画像の z: 画像の中心の y で決まる</summary>
    const double ZBase = 0.95, ZPerY = 1e-3;

    public double Z => Math.Round(ZBase + (Min.Y + Size.Y / 2) * ZPerY, 6);

    public static RoomCanvas Of(Envelope shape, double ppu)
    {
        double left = shape.MinX - Margin, top = shape.MaxY + Margin, right = shape.MaxX + Margin, bottom = shape.MinY - Margin;
        int width = (int)Math.Ceiling((right - left) * ppu * Supersampling) / Supersampling, height = (int)Math.Ceiling((top - bottom) * ppu * Supersampling) / Supersampling;
        return new(ppu, [left, bottom, right, top], (R4(left), R4(top - height / ppu)), (R4(width / ppu), R4(height / ppu)));
    }
    static double R4(double v) => Math.Round(v, 4);
}

/// <summary>部屋 1 つの、ゲーム用の出力（JSON）。座標は小数 4 桁に丸める</summary>
sealed class RoomOutput(MapProject project, Building building, List<(G Shape, RegionItem? Item)> regions, double height, double thickness)
{
    public required string Id { get; init; }
    public required RoomCanvas Canvas { get; init; }
    public required MinimapShape Minimap { get; init; }
    public required List<DoorInfo> Doors { get; init; }
    public required List<(string Side, List<Coordinate> Line)> Walls { get; init; }
    public required List<(string Side, List<Coordinate> Line)> Shadows { get; init; }
    /// <summary>見る人のいる所で変わる影（床の段の縁と、境界の見通し。ゲームの OneWayShadows）</summary>
    public required List<SightLine> Sights { get; init; }

    static double R4(double v) => Math.Round(v, 4);
    static JsonArray Point(Coordinate c) => new(R4(c.X), R4(c.Y));
    static JsonArray Points(IEnumerable<Coordinate> cs) => new(cs.Select(c => (JsonNode)Point(c)).ToArray());
    static JsonArray Array<T>(IEnumerable<T> items, Func<T, JsonNode> write) => new(items.Select(write).ToArray());
    static JsonObject Line((string Side, List<Coordinate> Line) l) => new() { ["side"] = l.Side, ["points"] = Points(l.Line) };

    public JsonObject ToJson()
    {
        var output = new JsonObject
        {
            ["name"] = Id,
            ["ppu"] = Canvas.Ppu,
            ["image"] = Id + ".png",
            ["min"] = new JsonArray(Canvas.Min.X, Canvas.Min.Y),
            ["size"] = new JsonArray(Canvas.Size.X, Canvas.Size.Y),
            ["wallHeight"] = height,
            ["wallThickness"] = thickness,
            ["colliders"] = "both",
            ["minimap"] = MinimapJson(),
            ["doors"] = Array(Doors, DoorJson),
            ["walls"] = Array(Walls, Line),
            ["shadows"] = new JsonArray([.. Shadows.Select(Line), .. Sights.Select(s => s.Output(Points))]),
        };
        var lights = regions.Select(r => (r.Shape, Light: r.Item != null ? r.Item.Light : building.Interior?.Regions?.Default?.Light)).Where(r => r.Light != null).ToList();
        if (lights.Count > 0) output["lights"] = Array(lights, l => LightJson(l.Shape, l.Light!));
        output["z"] = Canvas.Z;
        return output;
    }

    JsonObject MinimapJson()
    {
        var rings = Shapes.Polys(Minimap.Fill).Select(Shapes.OrientPolygon).SelectMany(p => p.Holes.Select(h => (Ring: h, Hole: true)).Prepend((Ring: p.Shell, Hole: false))).ToList();
        return new()
        {
            ["kind"] = building.Minimap?.Kind ?? "room",
            ["extendEnds"] = building.Minimap?.ExtendEnds ?? false,
            ["center"] = Point(Minimap.Center),
            ["fill"] = Array(rings, r => Points(r.Ring.Coordinates)),
            ["fillHoles"] = Array(rings, r => r.Hole),
            ["lines"] = Array(Minimap.Lines, Points),
        };
    }

    /// <summary>見える範囲を変える領域</summary>
    static JsonObject LightJson(G shape, RegionLight light) => new()
    {
        ["area"] = SightLine.Rings(shape, Points), ["view"] = R4(light.View ?? RegionLight.DefaultView), ["ignoreImpostors"] = light.IgnoreImpostors == true,
    };

    JsonObject DoorJson(DoorInfo d)
    {
        var o = new JsonObject { ["kind"] = d.Kind, ["side"] = d.Side, ["edge"] = d.Edge, ["type"] = d.Type, ["template"] = d.Template };
        if (d.ScaleX != null) o["scaleX"] = d.ScaleX;
        if (d.ZOffset != null) o["zOffset"] = d.ZOffset;
        o["center"] = Point(d.Center); o["width"] = R4(d.Width);
        if (!d.Functional) o["functional"] = false;   // 機能的でないドア: 開いたドアの画像だけを置く
        if (Math.Abs(d.Thickness - thickness) > 1e-9) o["thickness"] = R4(d.Thickness);   // 辺の壁の厚さが、建物の厚さと違うドア
        if (Math.Abs(d.Height - height) > 1e-9) o["height"] = R4(d.Height);            // 高さも同じ
        if (d.ColliderFrom is { } cf) o["colliderFrom"] = R4(cf);   // 閉じたドアの当たり判定・影の下端（領域の境界の垂直なドア）
        if (d.Def?["shadow"]?.GetValue<bool>() == false) o["shadow"] = false;     // 閉まっていても影を作らない（ガラスのドア）
        if (d.Functional && d.Mechanism != null)
        {
            o["mechanism"] = d.Mechanism;
            if (d.Mechanism == DoorMechanisms.Sensor)
            {
                o["distance"] = R4(d.Distance ?? DoorMechanisms.DefaultDistance);
                o["at"] = Point(new Coordinate((d.Inside!.X + d.Outside!.X) / 2, (d.Inside.Y + d.Outside.Y) / 2));
            }
            o["opening"] = new JsonArray(d.Opening.Select(v => (JsonNode)R4(v)).ToArray());
            return o;
        }
        // ドアのサボタージュ: 閉める部屋（ゲームの部屋の種類）と、閉めた後の開け方
        var room = RoomDoors.ClosingRoom(project, building, regions, d);
        if (room?.SystemType is { } rst) o["room"] = rst;
        var opening = d.OpeningOverride ?? room?.DoorOpening ?? project.Map.DoorOpening ?? DoorOpenings.Usual;
        o["doorOpening"] = opening;
        // 指定時間だけ封鎖のドアの封鎖時間（秒。ドア → 部屋 → マップ → 10）
        if (opening == DoorOpenings.Auto) o["closeSeconds"] = d.CloseOverride ?? room?.DoorCloseSeconds ?? project.Map.DoorCloseSeconds ?? DoorOpenings.DefaultCloseSeconds;
        o["opening"] = new JsonArray(d.Opening.Select(v => (JsonNode)R4(v)).ToArray());
        return o;
    }
}
