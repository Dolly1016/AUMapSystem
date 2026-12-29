using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;

namespace AUMapSystem.Drawing;

/// <summary>
/// 柵を、部屋の画像とは別のレイヤーにする（試作）。柵の絵は、アセット（railings）のスクリプトが 1 本ずつ描く。
///   1. 境界の線（通行口の所は空ける）と、両端が壁か空きかを、スクリプトに渡す
///   2. 低い床が北にある所（プレイヤーは手前を通る）と、南にある所（プレイヤーは奥を通る）で、レイヤーを分け、z を決める
///   3. railing.images に画像があれば、生成した画像の代わりに使う
///   4. 前面マスク（railing.frontMask）を塗った所は、決めた z のレイヤーに分ける
/// </summary>
/// <summary>柵を立てる線 1 本（ワールド）</summary>
/// <param name="Start">始点の側の端（"wall" か "open"）</param>
/// <param name="Outer">建物の縁の柵なら、進む向きの右が外（1）か左が外（-1）。部屋の中の柵は null</param>
/// <param name="Pointer">診断に書く場所</param>
public sealed record RailingLine(Coordinate[] Line, Railing Railing, List<Passage> Gaps, string Start, string End, int? Outer, string Pointer)
{
    internal static IEnumerable<RailingLine> OnPartitions(Building b, NetTopologySuite.Geometries.Geometry floor, Func<RoomPoint, RoomPoint> place)
    {
        var list = b.Interior?.Partitions ?? new();
        string End(Coordinate c) => floor.Boundary.Distance(Shapes.F.CreatePoint(c)) < 0.02 ? "wall" : "open";
        for (int i = 0; i < list.Count; i++)
            if (list[i] is { Railing: { } rail } p)
            {
                var line = p.Points.Select(place).Select(q => new Coordinate(q.X, q.Y)).ToArray();
                yield return new(line, rail, p.Passages ?? new(), End(line[0]), End(line[^1]), null, $"/interior/partitions/{i}/railing");
            }
    }

    /// <summary>壁なしの辺の柵。同じ設定の辺が続く所は 1 本につなぐ。床の縁があれば、その幅の真ん中に立てる。壁の脇（beside）には立てない</summary>
    internal static IEnumerable<RailingLine> OnEdges(MapProject project, VertexOutline outline, List<EdgeSegment> segments, NetTopologySuite.Geometries.Geometry beside)
    {
        double Rim(EdgeSegment s) => outline.Vertices[s.Index].Edge?.FloorRim is { } rim ? FloorRimStyle.Of(project, rim).Width : 0;
        foreach (var run in EdgeWalls.Runs(segments, s => outline.Vertices[s.Index].Edge?.Railing is { } r ? ModelJson.Write(r with { Images = null }) + Rim(s) : null))
        {
            var (first, start, end) = (run.Edges[0], run.Start, run.End);
            var railing = outline.Vertices[first.Index].Edge!.Railing!;
            var all = EdgeWalls.Offset(run.Line, Rim(first) / 2);
            string pointer = $"/outline/vertices/{first.Index}/edge/railing";
            var full = Shapes.F.CreateLineString(all);
            var parts = FloorLevels.Lines(full.Difference(beside.Buffer(1e-3))).Where(l => l.Length > 0.02).ToList();
            if (parts.Sum(l => l.Length) > full.Length - 0.01) parts = [full];
            foreach (var p in parts)
                yield return new(p.Coordinates, railing, new(), p.StartPoint.Distance(full.StartPoint) < 0.01 ? start : "wall", p.EndPoint.Distance(full.EndPoint) < 0.01 ? end : "wall", 1, pointer);
        }
    }
}

public static class RailingLayers
{
    const int SuperSample = 2;

    /// <summary>通行口を除いた区間（線の始めからの距離）</summary>
    public static IEnumerable<(double From, double To)> Spans(double length, IEnumerable<Passage>? gaps)
    {
        double at = 0;
        foreach (var g in (gaps ?? []).OrderBy(g => g.At))
        {
            if (g.At - g.Width / 2 > at + 1e-6) yield return (at, g.At - g.Width / 2);
            at = Math.Max(at, g.At + g.Width / 2);
        }
        if (at < length - 1e-6) yield return (at, length);
    }

    /// <param name="others">近くのほかの建物の、壁と柱</param>
    internal static IEnumerable<BuiltObject> Build(MapProject project, LoadedBuilding lb, RoomBuildResult r, bool images, DiagnosticLog diags, IEnumerable<WallSolid>? others = null)
    {
        var solids = r.Railings.Count == 0 ? [] : r.Solids().Concat(others ?? []).ToList();
        int number = 0;
        var assets = new ScriptAssets(project, AssetThemes.InnerWallOf(project, lb.Building));
        var lineColor = MapColor.Hex(MapColor.Parse(AssetThemes.LineColor(project), "#000000"));
        double lineWidth = project.Map.Style?.LineWidth ?? 0.03;
        foreach (var (all, rail, gaps, first, last, outer, pointer) in r.Railings)
        {
            if (project.Asset("railings", rail.Type) is not { } type || DrawingScript.Of(type.Pack, type.Item.Def, $"{type.Pack.Id}/{type.Item.Name}") is not { } script) continue;
            double Number(string key, double fallback) => type.Item.Def[key].Number() ?? fallback;
            double height = rail.Height ?? Number("height", 0.25), spacing = rail.Spacing ?? Number("spacing", 0.5);
            var mask = rail.FrontMask?.Custom is { } painted ? FrontMasks.Read(project, null, painted, diags, lb.Placement.File, pointer) : null;
            var indexed = new NetTopologySuite.LinearReferencing.LengthIndexedLine(Shapes.F.CreateLineString(all));
            int part = 0;
            foreach (var (from, to) in Spans(indexed.EndIndex, gaps))
            {
                var line = indexed.ExtractLine(from, to).Coordinates;
                string start = from > 1e-6 ? "open" : first, end = to < indexed.EndIndex - 1e-6 ? "open" : last;
                int? side = outer;
                if (line[^1].X < line[0].X)   // いつも左から右へ描く
                {
                    Array.Reverse(line);
                    (start, end, side) = (end, start, -outer);
                }
                var parts = Parts(line, r, side);
                double margin = Number("margin", 0.2);
                double x0 = line.Min(p => p.X) - margin, y0 = line.Min(p => p.Y) - margin, x1 = line.Max(p => p.X) + margin, y1 = line.Max(p => p.Y) + height + margin;
                Rgba8Image? big = null;
                if (images)
                    try
                    {
                        big = script.Draw(x0, y0, x1, y1, r.Ppu * SuperSample, new Dictionary<string, object?>
                        {
                            ["path"] = new ScriptLine(line.Select(c => (c.X, c.Y))), ["height"] = height, ["spacing"] = spacing, ["start"] = start, ["end"] = end,
                        }, rail.Values, lineColor, lineWidth, assets);
                    }
                    catch (DiagnosticException e) { diags.Add(e, lb.Placement.File, pointer); }
                if (big != null) RailingDepth.Hide(big, x0, y0, r.Ppu * SuperSample, line, height, (start == "wall", end == "wall"), solids, RoomRenderer.HalfLine(project, r.Ppu));
                int w = (int)Math.Ceiling((x1 - x0) * r.Ppu), h = (int)Math.Ceiling((y1 - y0) * r.Ppu);
                var pictures = big == null ? null : Split(Fit(big, w, h), line, parts, x0, y0, height, r.Ppu);
                for (int k = 0; k < parts.Count; k++)
                {
                    var piece = line[parts[k].First..(parts[k].Last + 1)];
                    double z = (parts[k].Front ? piece.Min(p => p.Y) : piece.Max(p => p.Y)) / 1000;
                    var layer = Layer(project, lb, rail, (++part).ToString(), $"{r.Id}_railing{++number}", x0, y0, w, h, r.Ppu, z, pictures?[k]);
                    double cut = FrontMasks.Z(rail.FrontMask, z, lb.Origin.Y);
                    if (mask == null || cut == z) yield return layer;
                    else
                        foreach (var divided in FrontMasks.Split(layer, mask, (rail.FrontMask!.At?.X ?? 0) + lb.Origin.X, (rail.FrontMask.At?.Y ?? 0) + lb.Origin.Y, rail.FrontMask.Ppu ?? project.Map.Style?.Ppu ?? 100, cut)) yield return divided;
                }
            }
        }
    }

    /// <summary>1 / SuperSample に縮める。下の行の端数が出ないように、左下をそろえる</summary>
    static Rgba8Image Fit(Rgba8Image big, int w, int h)
    {
        var full = new Rgba8Image(w * SuperSample, h * SuperSample);
        int down = full.Height - big.Height;
        for (int y = 0; y < big.Height; y++) Array.Copy(big.Data, y * big.Width * 4, full.Data, (y + down) * full.Width * 4, Math.Min(big.Width, full.Width) * 4);
        return Raster.ResizeBilinear(full, w, h);
    }

    /// <summary>1 枚に描いた柵を、前後の部分に分ける。手前の部分の近くの画素は手前のレイヤーに入れ、奥のレイヤーは継ぎ目の下へ少しだけ重ねる（すき間を見せない）</summary>
    static List<Rgba8Image> Split(Rgba8Image image, Coordinate[] line, List<(int First, int Last, bool Front)> parts, double x0, double y0, double height, double ppu)
    {
        if (parts.Count == 1) return [image];
        var curtains = parts.Select(p =>
        {
            var c = line[p.First..(p.Last + 1)];
            return Shapes.Union(Enumerable.Range(0, c.Length - 1).Select(i => Shapes.F.CreateMultiPointFromCoords([c[i], c[i + 1], new(c[i].X, c[i].Y + height), new(c[i + 1].X, c[i + 1].Y + height)]).ConvexHull().Buffer(1e-4)));
        }).ToList();
        var order = Enumerable.Range(0, parts.Count).OrderBy(k => parts[k].Front ? 0 : 1).ToList();
        var result = parts.Select(_ => new Rgba8Image(image.Width, image.Height)).ToList();
        for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
            {
                int i = (y * image.Width + x) * 4;
                foreach (var l in result) Array.Copy(image.Data, i, l.Data, i, 3);   // 透明な画素にも色を入れておく（拡大したとき、継ぎ目に暗い線を出さない）
                if (image.Data[i + 3] == 0) continue;
                var at = Shapes.F.CreatePoint(new Coordinate(x0 + (x + 0.5) / ppu, y0 + (image.Height - y - 0.5) / ppu));
                var d = curtains.Select(c => c.Distance(at)).ToArray();
                int to = order.MinBy(k => d[k] + (parts[k].Front ? 0 : 1e-6));
                Array.Copy(image.Data, i, result[to].Data, i, 4);
                if (image.Data[i + 3] == 255)
                    foreach (var k in order.Where(k => k != to && !parts[k].Front && parts[to].Front && d[k] < d[to] + 3 / ppu)) Array.Copy(image.Data, i, result[k].Data, i, 4);
            }
        return result;
    }

    /// <summary>
    /// 前後の分け方: 南の方が低い（か床が無い）なら、プレイヤーは北（奥）を通るので柵は手前（Front）。北の方が低いなら、柵は奥。
    /// 建物の縁の柵（outer）は、外が南なら手前、北なら奥。縦の所と、両側が同じ高さの所は、前の所に続ける
    /// </summary>
    static List<(int First, int Last, bool Front)> Parts(Coordinate[] line, RoomBuildResult r, int? outer)
    {
        bool? Front(int i)
        {
            var (a, b) = (line[i], line[i + 1]);
            double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-9 || Math.Abs(dx) < 0.1 * len) return null;
            if (outer is { } right) return dx * right > 0;   // 右が外なら、東へ進む所の外は南
            double s = Math.Sign(dx) * 0.03 / len, mx = (a.X + b.X) / 2, my = (a.Y + b.Y) / 2;   // (-dy, dx) を北向きにそろえた法線
            double? Depth(double k) => r.Levels.DepthAt(mx - dy * s * k, my + dx * s * k);
            return Depth(1) is { } north && Depth(-1) is { } south && north != south ? south > north : null;
        }
        var sides = Enumerable.Range(0, line.Length - 1).Select(Front).ToArray();
        bool now = sides.FirstOrDefault(s => s != null) ?? true;
        var parts = new List<(int, int, bool)>();
        int first = 0;
        for (int i = 0; i < sides.Length; i++)
            if (sides[i] is { } side && side != now)
            {
                if (i > first) parts.Add((first, i, now));
                (first, now) = (i, side);
            }
        parts.Add((first, line.Length - 1, now));
        return parts;
    }

    /// <summary>部屋の画像に、柵とスクリプトの柱を奥から順に重ねる。画像の外へ出る物があれば、画像を広げる</summary>
    /// <param name="rect">画像の範囲（ワールド。左・下・右・上）</param>
    public static (Rgba8Image Image, double[] Rect) Over(MapProject project, LoadedBuilding lb, RoomBuildResult r, Rgba8Image room, double[] rect, DiagnosticLog diags)
    {
        var layers = Build(project, lb, r, true, diags).Concat(PillarLayers.Build(project, lb, r, true, diags)).Where(l => l.Image != null).OrderByDescending(l => l.Output["z"]!.GetValue<double>()).Select(l =>
        {
            double At(string key, int i) => l.Output[key]![i]!.GetValue<double>();
            return (Image: l.Image!, X: At("min", 0), Y: At("min", 1), W: At("size", 0), H: At("size", 1));
        }).ToList();
        if (layers.Count == 0) return (room, rect);
        int More(double v) => (int)Math.Ceiling(Math.Max(0, v) * r.Ppu);
        int left = More(rect[0] - layers.Min(l => l.X)), down = More(rect[1] - layers.Min(l => l.Y)), right = More(layers.Max(l => l.X + l.W) - rect[2]), up = More(layers.Max(l => l.Y + l.H) - rect[3]);
        var o = new Rgba8Image(room.Width + left + right, room.Height + up + down);
        double x0 = rect[0] - left / r.Ppu, y1 = rect[3] + up / r.Ppu;
        for (int y = 0; y < room.Height; y++) Array.Copy(room.Data, y * room.Width * 4, o.Data, ((y + up) * o.Width + left) * 4, room.Width * 4);
        foreach (var l in layers)
        {
            int ax = (int)Math.Round((l.X - x0) * r.Ppu), ay = (int)Math.Round((y1 - l.Y - l.H) * r.Ppu);
            var image = l.Image.Width == (int)Math.Round(l.W * r.Ppu) ? l.Image : Raster.ResizeBilinear(l.Image, (int)Math.Round(l.W * r.Ppu), (int)Math.Round(l.H * r.Ppu));
            for (int y = Math.Max(0, -ay); y < image.Height && y + ay < o.Height; y++)
                for (int x = Math.Max(0, -ax); x < image.Width && x + ax < o.Width; x++)
                {
                    int s = (y * image.Width + x) * 4, d = ((y + ay) * o.Width + x + ax) * 4;
                    double a = image.Data[s + 3] / 255.0, b = o.Data[d + 3] / 255.0 * (1 - a), all = a + b;
                    if (a == 0) continue;
                    for (int c = 0; c < 3; c++) o.Data[d + c] = (byte)Math.Round((image.Data[s + c] * a + o.Data[d + c] * b) / all);
                    o.Data[d + 3] = (byte)Math.Round(all * 255);
                }
        }
        return (o, [x0, rect[1] - down / r.Ppu, rect[2] + right / r.Ppu, y1]);
    }

    static BuiltObject Layer(MapProject project, LoadedBuilding lb, Railing rail, string part, string name, double x0, double y0, int w, int h, double ppu, double z, Rgba8Image? image)
    {
        if (rail.Images?.GetValueOrDefault(part) is { } own && File.Exists(Path.Combine(project.Root, own.Image)))
        {
            image = Png.Load(Path.Combine(project.Root, own.Image));
            ppu = own.Ppu ?? ppu;
            (x0, y0, w, h) = (own.At.X + lb.Origin.X, own.At.Y + lb.Origin.Y, image.Width, image.Height);
        }
        return Overlay(name, "railing", part, x0, y0, w, h, ppu, z, image);
    }

    /// <summary>部屋の画像とは別に重ねるレイヤー</summary>
    /// <param name="kind">レイヤーの種類（railing・pillar）。part は、その中の番号</param>
    internal static BuiltObject Overlay(string name, string kind, string part, double x0, double y0, int w, int h, double ppu, double z, Rgba8Image? image)
    {
        JsonArray Pair(double a, double b) => new(Math.Round(a, 4), Math.Round(b, 4));
        return new BuiltObject(name, BuiltObject.Overlay, new JsonObject
        {
            ["name"] = name, ["overlay"] = true, [kind] = part, ["ppu"] = ppu, ["image"] = name + ".png", ["min"] = Pair(x0, y0), ["size"] = Pair(w / ppu, h / ppu),
            ["z"] = Math.Round(z, 6), ["colliders"] = "none", ["walls"] = new JsonArray(), ["shadows"] = new JsonArray(),
        }, image, 0);
    }
}
