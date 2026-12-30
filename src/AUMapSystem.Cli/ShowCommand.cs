using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using AUMapSystem.Imaging;
using AUMapSystem.Operations;

namespace AUMapSystem.Cli;

/// <summary>
/// マップのあらまし。--building なら、その建物の頂点・辺（向き・長さ・ワールド座標）と、調整レイヤー（下から）と適用先ごとに選べるバリエーション、建物のデータそのもの
/// </summary>
static class ShowCommand
{
    public static int Run(string[] args)
    {
        var line = new CommandLine(args, ["--building"], []);
        line.AtMost(1);
        var project = MapProject.Load(line.Map(), new DiagnosticLog());
        var o = new JsonObject { ["ok"] = true, ["revision"] = project.Files.Revision(project.AumapFile) };
        if (line.Value("--building") is { } selector)
        {
            var draft = new MapDraft(project);
            var b = draft.Building(selector);
            var file = project.Buildings.TryGetValue(b.Id, out var lb) ? lb.Placement.File : project.Unplaced.First(u => u.Building.Id == b.Id).File;
            o["building"] = Building(project, b, file, lb?.Origin);
            o["edges"] = b.Outline.IsRoom ? Edges(b, lb?.Origin) : null;
            if (b.Outline.IsRoom)
            {
                o["maskLayers"] = Array((b.Masks ?? new()).Where(m => MaskImage.CanEdit(m.Image) && project.Files.Exists(m.Image)),
                    m => new JsonObject { ["mask"] = m.Id, ["layers"] = ProjectCommands.Strings(draft.MaskImage(m).Layers.Where(l => l.Adjusts).Select(l => l.Name)) });
                o["variants"] = new JsonObject(MaskTargets.All.Select(t => KeyValuePair.Create(t, (JsonNode?)new JsonObject(
                    MaskVariants.List(project, b, [t]).Select(v => KeyValuePair.Create(v.Dimension, (JsonNode?)ProjectCommands.Strings(v.Values)))))));
            }
            o["data"] = ModelJson.ToNode(b);
        }
        else Overview(project, o);
        CommandOutput.Print(o);
        return ExitCodes.Ok;
    }

    static void Overview(MapProject p, JsonObject o)
    {
        var m = p.Map;
        o["id"] = m.Id;
        o["path"] = p.AumapPath;
        o["packs"] = ProjectCommands.Strings(p.Packs.Where(x => !x.IsLocal || x.Items.Count > 0).Select(x => $"{x.Id} {x.Version}".Trim()));
        o["themes"] = m.Style?.Themes == null ? null : ModelJson.ToNode(m.Style.Themes);
        o["ground"] = m.Ground == null ? null : ModelJson.ToNode(m.Ground);
        o["spawn"] = m.Spawn == null ? null : ModelJson.ToNode(m.Spawn);
        o["rooms"] = Array(m.Rooms ?? new(), r => new JsonObject { ["id"] = r.Id, ["name"] = r.Name, ["systemType"] = r.SystemType, ["buildings"] = ProjectCommands.Strings(BuildingsOf(p, r.Id)) });
        o["buildings"] = Array(m.Buildings.Where(b => p.Buildings.ContainsKey(b.Id)), pl => Building(p, p.Buildings[pl.Id].Building, pl.File, p.Buildings[pl.Id].Origin));
        o["unplaced"] = Array(p.Unplaced, u => Building(p, u.Building, u.File, null));
        o["objects"] = Array(m.Objects ?? new(), x => PlacedObject(p, x));
        o["vents"] = new JsonObject { ["style"] = VentStyles.Of(m), ["links"] = Array(m.Vents?.Links ?? new(), l => new JsonObject { ["from"] = Named.ObjectLabel(p, l.From), ["to"] = Named.ObjectLabel(p, l.To) }) };
        o["scenery"] = Array(m.Scenery ?? new(), s => new JsonObject { ["id"] = s.Id, ["name"] = Named.SceneryLabel(s), ["kind"] = s.Kind, ["place"] = SceneryInfo.Of(s)?.Place });
        o["transports"] = Array(m.Transports ?? new(), t => new JsonObject
        {
            ["id"] = t.Id, ["name"] = t.Name, ["kind"] = t.Kind, ["style"] = TransportKinds.Of(t.Kind)?.StyleOf(t) ?? t.Style, ["from"] = TransportEnd(p, t.From), ["to"] = TransportEnd(p, t.To),
        });
        o["sabotages"] = m.Sabotages == null ? new JsonArray() : ModelJson.ToNode(m.Sabotages);
        // 除染室のドアは、生成して決まるので出ない（aumap-render image の doors）
        o["systems"] = Array(MapSystems.Of(p), s => new JsonObject
        {
            ["kind"] = s.Kind, ["id"] = s.Id, ["name"] = s.Name,
            ["parts"] = Array(s.Parts, x => new JsonObject { ["name"] = x.Label, ["building"] = x.Building == null ? null : Named.BuildingLabel(p, x.Building), ["position"] = x.At is { } at ? Point(at.X, at.Y) : null }),
        });
        o["backgrounds"] = Array(m.Backgrounds ?? new(), b => new JsonObject { ["id"] = b.Id, ["outdoor"] = b.Outdoor != null, ["paint"] = b.Paint?.Count ?? 0 });
    }

    static JsonObject TransportEnd(MapProject p, TransportEnd e) => new()
    {
        ["building"] = e.Building == null ? null : Named.BuildingLabel(p, e.Building), ["at"] = Point(e.At.X, e.At.Y), ["position"] = PlacedTransport.At(p, e) is { } at ? Point(at.X, at.Y) : null,
    };

    static JsonArray Array<T>(IEnumerable<T> items, Func<T, JsonObject> f) => new(items.Select(x => (JsonNode)f(x)).ToArray());

    static IEnumerable<string> BuildingsOf(MapProject p, string room) =>
        p.Buildings.Values.Where(b => b.Building.Interior?.Regions is { } r && new[] { r.Default?.Room.Value }.Concat((r.Items ?? new()).Select(i => i.Room.Value)).Any(x => x != null && Names.Same(x, room)))
            .Select(b => b.Building.DisplayName);

    static JsonArray Point(double x, double y) => new(Math.Round(x, 4), Math.Round(y, 4));

    static JsonObject Building(MapProject p, Building b, string file, WorldPoint? origin)
    {
        var o = new JsonObject { ["id"] = b.Id, ["name"] = b.Name, ["file"] = file };
        if (b.Outline.AsVertices() is not { Vertices: var vs })
        {
            o["kind"] = "corridor";
            var link = b.Outline.AsLink();
            o["width"] = link?.Width;
            o["frames"] = link?.Frames == null ? null : ModelJson.ToNode(link.Frames);
            o["ends"] = Array(b.Outline.LinkedTo.Zip(link?.Ends ?? []).ToList(), pair => pair is var (e, own) ? new JsonObject
            {
                ["building"] = Named.BuildingLabel(p, e.Building), ["door"] = e.Door == null ? null : Named.Building(p, e.Building) is { } x ? Named.DoorLabel(x.Building, e.Door) : e.Door,
                ["at"] = e.At is { } near ? Point(near.X, near.Y) : null, ["width"] = own.Width, ["reach"] = own.Reach,
            } : null);
            return o;
        }
        o["kind"] = "room";
        var at = origin ?? new WorldPoint(0, 0);
        if (origin != null) o["position"] = Point(at.X, at.Y);
        // 頂点の範囲（曲線のふくらみは入れない）。配置済みならワールド座標
        o["bounds"] = new JsonArray(Math.Round(vs.Min(v => v.At.X) + at.X, 4), Math.Round(vs.Min(v => v.At.Y) + at.Y, 4), Math.Round(vs.Max(v => v.At.X) + at.X, 4), Math.Round(vs.Max(v => v.At.Y) + at.Y, 4));
        if (p.Layout.Parent.TryGetValue(b.Id, out var parent)) o["attachedTo"] = Named.BuildingLabel(p, parent);
        o["doors"] = Array(b.Doors ?? new(), d => Door(p, b, d, origin));
        var inner = (b.Interior?.Partitions ?? new()).SelectMany((x, i) => (x.Windows ?? new()).Select(w => (Window: w, Partition: (int?)i)));
        var runs = GlassRuns.Of(p, b);
        o["windows"] = Array((b.Windows ?? new()).Select(w => (Window: w, Partition: (int?)null)).Concat(inner).ToList(), x =>
        {
            var w = x.Window;
            var s = WindowStyle.Of(p, w);
            var at = x.Partition is { } i ? new JsonObject { ["partition"] = i } : new JsonObject { ["edge"] = Named.VertexLabel(b, w.Edge ?? "") };
            foreach (var (key, value) in new JsonObject { ["at"] = w.At, ["count"] = w.Count, ["spacing"] = w.Spacing, ["positions"] = ModelJson.ToNode(w.Positions) }) if (value != null) at[key] = value.DeepClone();
            if (w.Full == true) { at["full"] = true; at["type"] = AssetCatalog.Label(p, w.Type); at["shadow"] = s.Shadow; at["innerLines"] = s.InnerLines; if (x.Partition == null) at["floor"] = s.Floor;
                // 描いた線の割合の座標の、もとになる範囲（続いた半透明な壁の全体。建物の座標）
                if (GlassRuns.Find(runs, x.Partition, x.Partition is { } pi ? b.Interior!.Partitions![pi].Windows!.IndexOf(w) : b.Windows!.IndexOf(w)) is { } run) at["range"] = new JsonArray(new[] { run.Min.X, run.Min.Y, run.Max.X, run.Max.Y }.Select(v => (JsonNode)Math.Round(v, 4)).ToArray());
                return at;
            }
            foreach (var (key, value) in new JsonObject { ["type"] = AssetCatalog.Label(p, w.Type), ["width"] = s.Width, ["height"] = s.Height, ["bottom"] = s.Bottom, ["shadow"] = s.Shadow }) at[key] = value?.DeepClone();
            return at;
        });
        o["ceilings"] = Array(b.Ceilings ?? new(), c => new JsonObject
        {
            ["from"] = Named.VertexLabel(b, c.Along.From), ["to"] = Named.VertexLabel(b, c.Along.To), ["line"] = ModelJson.ToNode(c.Line),
            ["pattern"] = c.Pattern == null ? null : AssetCatalog.Label(p, c.Pattern), ["window"] = c.Window == null ? null : AssetCatalog.Label(p, c.Window), ["cap"] = c.Cap != false,
        });
        o["objects"] = Array(b.Objects ?? new(), x => PlacedObject(p, x));
        return o;
    }

    static JsonObject PlacedObject(MapProject p, PlacedObject x) => new()
    {
        ["id"] = x.Id, ["name"] = x.Name, ["asset"] = x.Object == null ? null : AssetCatalog.Label(p, x.Object), ["model"] = x.Model == null ? null : ModelJson.ToNode(x.Model), ["device"] = x.Device,
        ["deviceSettings"] = x.DeviceSettings == null ? null : ModelJson.ToNode(x.DeviceSettings), ["at"] = Point(x.At.X, x.At.Y), ["console"] = x.Console != null,
    };

    static JsonObject Door(MapProject p, Building b, Door d, WorldPoint? origin)
    {
        var anchor = MapLayout.Anchor(p, b, d);
        var o = new JsonObject
        {
            ["id"] = d.Id, ["name"] = d.Name, ["edge"] = Named.VertexLabel(b, d.Edge), ["at"] = d.At, ["side"] = anchor?.Side, ["width"] = anchor?.Width, ["type"] = d.Doorless == true ? null : AssetCatalog.Label(p, d.Type),
        };
        if (d.Doorless == true) (o["doorless"], o["threshold"]) = (true, d.Threshold == null ? null : AssetCatalog.Label(p, d.Threshold));
        if (anchor != null && origin is { } at) o["position"] = Point(anchor.X + at.X, anchor.Y + at.Y);
        if (p.Layout.ConnectionOf(b.Id, d.Id) is { } c) o["connectedTo"] = Named.BuildingLabel(p, Names.Same(c.Child, b.Id) ? c.Parent : c.Child);
        else if (p.Buildings.Values.FirstOrDefault(x => x.Building.Outline.LinkedTo.Any(e => e.Uses(b.Id, d.Id))) is { } corridor)
            o["connectedTo"] = corridor.Building.DisplayName;
        return o;
    }

    static JsonArray Edges(Building b, WorldPoint? origin)
    {
        var vs = b.Outline.NeedVertices().Vertices;
        return Array(vs.Select((v, i) => (v, i)), x =>
        {
            var next = vs[(x.i + 1) % vs.Count].At;
            var o = new JsonObject
            {
                ["vertex"] = "#" + x.i, ["id"] = x.v.Transient ? null : x.v.Id, ["name"] = x.v.Name, ["at"] = Point(x.v.At.X, x.v.At.Y), ["side"] = EdgeSides.Of(vs, x.i),
                ["length"] = Math.Round(Math.Sqrt((next.X - x.v.At.X) * (next.X - x.v.At.X) + (next.Y - x.v.At.Y) * (next.Y - x.v.At.Y)), 4),
            };
            if (origin is { } at) o["position"] = Point(x.v.At.X + at.X, x.v.At.Y + at.Y);
            if (x.v.Edge != null) o["edge"] = ModelJson.ToNode(x.v.Edge);
            return o;
        });
    }
}
