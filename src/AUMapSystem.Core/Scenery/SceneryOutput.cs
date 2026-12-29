using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>画像の中の、粒の画像 1 つ。範囲は画像の中の割合（左上から）、W・H は粒の Size に対する幅と高さ</summary>
public readonly record struct SceneryCell(double X0, double Y0, double X1, double Y1, double W, double H);

/// <summary>
/// 出力の景色 1 つ（目録の scenery.items）。プラグイン（SceneryLoader）とエディタが読む。
///   {"id", "name", "place", "z", "image", "cells": [[x0, y0, x1, y1, w, h], …], "colors", "seed", "amount", "size", "speed", "variation", "bySize", "sway",
///    "twinkle", "opacity", "flip", "parallax", "area", "hideIndoors"}
/// </summary>
public sealed record SceneryOutput(string Id, string Place, double Z, string Image, IReadOnlyList<SceneryCell> Cells, IReadOnlyList<string> Colors, bool HideIndoors, SceneryField Field)
{
    public static JsonObject Write(SceneryInfo info, double z, string image, IReadOnlyList<SceneryCell> cells)
    {
        var f = info.Field(cells.Count);
        static JsonArray List(params double[] v) => new(v.Select(x => (JsonNode)Math.Round(x, 6)).ToArray());
        var o = new JsonObject
        {
            ["id"] = info.Spec.Id, ["name"] = Named.SceneryLabel(info.Spec), ["place"] = info.Place, ["z"] = Math.Round(z, 6), ["image"] = image,
            ["cells"] = new JsonArray(cells.Select(c => (JsonNode)List(c.X0, c.Y0, c.X1, c.Y1, c.W, c.H)).ToArray()),
            ["colors"] = new JsonArray(info.Colors.Select(c => (JsonNode)c).ToArray()), ["seed"] = (double)f.Seed, ["amount"] = f.Amount, ["size"] = List(f.SizeMin, f.SizeMax),
            ["speed"] = List(f.SpeedX, f.SpeedY), ["variation"] = f.Variation, ["sway"] = f.Sway, ["twinkle"] = f.Twinkle, ["opacity"] = f.Opacity, ["parallax"] = List(f.ParallaxX, f.ParallaxY),
        };
        if (f.BySize) o["bySize"] = true;
        if (f.Flip) o["flip"] = true;
        if (f.Area != null) o["area"] = List(f.Area);
        if (info.HideIndoors) o["hideIndoors"] = true;
        return o;
    }

    public static SceneryOutput Read(JsonObject o)
    {
        double[] List(string key) => o[key] is JsonArray a ? a.Select(v => v!.GetValue<double>()).ToArray() : [];
        var (size, speed, parallax) = (List("size"), List("speed"), List("parallax"));
        var cells = o["cells"]!.AsArray().Select(c => c!.AsArray().Select(v => v!.GetValue<double>()).ToArray()).Select(c => new SceneryCell(c[0], c[1], c[2], c[3], c[4], c[5])).ToList();
        var colors = o["colors"]!.AsArray().Select(c => (string)c!).ToList();
        double Number(string key) => o[key]!.GetValue<double>();
        return new((string)o["id"]!, (string)o["place"]!, Number("z"), (string)o["image"]!, cells, colors, o["hideIndoors"] != null, new SceneryField
        {
            Seed = (int)Number("seed"), Amount = Number("amount"), SizeMin = size[0], SizeMax = size[1], SpeedX = speed[0], SpeedY = speed[1], Variation = Number("variation"),
            BySize = o["bySize"] != null, Sway = Number("sway"), Twinkle = Number("twinkle"), Opacity = Number("opacity"), Flip = o["flip"] != null,
            Images = cells.Count, Colors = colors.Count, ParallaxX = parallax[0], ParallaxY = parallax[1], Area = o["area"] == null ? null : List("area"),
        });
    }
}
