using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>はしご・ジップライン・移動足場を、ゲーム用の出力（目録の transports）にする。位置はすべてワールド座標</summary>
public static class TransportBuilder
{
    static JsonArray Pt(WorldPoint p) => new(Math.Round(p.X, 4), Math.Round(p.Y, 4));

    /// <param name="floors">歩ける所（建物・通路の床と、建物を除いた屋外）</param>
    public static JsonObject? Output(MapProject project, IReadOnlyList<G> floors, DiagnosticLog diags)
    {
        var (ladders, ziplines, platforms) = (new JsonArray(), new JsonArray(), new JsonArray());
        var areas = floors.Select(f => f.Buffer(1e-3)).ToList();
        foreach (var t in PlacedTransport.Usable(project))
        {
            CheckEnds(project, t, areas, diags);
            var o = new JsonObject { ["id"] = t.Spec.Id, ["name"] = Named.TransportLabel(t.Spec), ["style"] = t.Kind.StyleOf(t.Spec) };
            switch (t.Kind.Id)
            {
                case TransportKinds.Ladder: Ladder(o, t); ladders.Add(o); break;
                case TransportKinds.Zipline: Zipline(o, t); ziplines.Add(o); break;
                default: Platform(o, t); platforms.Add(o); break;
            }
        }
        var outp = new JsonObject();
        foreach (var (key, items) in new[] { ("ladders", ladders), ("ziplines", ziplines), ("platforms", platforms) })
            if (items.Count > 0) outp[key] = items;
        return outp.Count > 0 ? outp : null;
    }

    static void CheckEnds(MapProject project, PlacedTransport t, List<G> areas, DiagnosticLog diags)
    {
        int index = project.Map.Transports!.IndexOf(t.Spec);
        foreach (var (at, key) in new[] { (t.From, "from"), (t.To, "to") })
            if (!areas.Any(a => a.Contains(Shapes.F.CreatePoint(new Coordinate(at.X, at.Y)))))
                diags.Add(DiagnosticCode.TransportEndOutsideFloor, project.AumapFile, $"/transports/{index}/{key}", new { name = Named.TransportLabel(t.Spec), end = t.EndName(key == "from") });
    }

    /// <summary>画像は、ゲームのはしごの画像の行（rows。上から [始め, 数]）をつないだ物。at は画像の下の中央</summary>
    static void Ladder(JsonObject o, PlacedTransport t)
    {
        var picture = TransportShapes.Pieces(t)[0];
        (o["top"], o["bottom"], o["z"]) = (Pt(t.Top), Pt(t.Bottom), picture.Z);
        o["picture"] = new JsonObject
        {
            ["at"] = Pt(picture.At), ["scaleY"] = Math.Round(picture.ScaleY, 5), ["rows"] = new JsonArray(picture.Rows!.Select(r => (JsonNode)new JsonArray(r.From, r.Count)).ToArray()),
        };
    }

    /// <summary>side は、上の端が右なら 1、左なら -1（柱の画像を反転する）</summary>
    static void Zipline(JsonObject o, PlacedTransport t)
    {
        var z = new ZiplineShape(t);
        (o["side"], o["upSeconds"], o["downSeconds"], o["cableZ"]) = (z.Side, z.Up, z.Down, TransportShapes.Z);
        foreach (var (key, landing, post, handle, drop, hand, cable, console, sprite) in new[]
        {
            ("top", t.Top, z.PostTop, z.HandleTop, z.DropTop, z.HandTop, z.CableTop, z.ConsoleTop, TransportSprite.PostTop),
            ("bottom", t.Bottom, z.PostBottom, z.HandleBottom, z.DropBottom, z.HandBottom, z.CableBottom, z.ConsoleBottom, TransportSprite.PostBottom),
        })
            o[key] = new JsonObject
            {
                ["landing"] = Pt(landing), ["post"] = Pt(post), ["postZ"] = Math.Round(TransportShapes.Pieces(t).First(p => p.Sprite == sprite).Z, 6),
                ["handle"] = Pt(handle), ["drop"] = Pt(drop), ["hand"] = Pt(hand), ["cable"] = Pt(cable), ["console"] = Pt(console),
            };
    }

    static void Platform(JsonObject o, PlacedTransport t)
    {
        o["z"] = TransportShapes.Z;
        o["from"] = new JsonObject { ["at"] = Pt(t.From), ["stop"] = Pt(TransportShapes.StopAt(t, t.From, t.To)) };
        o["to"] = new JsonObject { ["at"] = Pt(t.To), ["stop"] = Pt(TransportShapes.StopAt(t, t.To, t.From)) };
    }
}
