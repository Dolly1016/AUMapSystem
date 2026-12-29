using System.Text.Json.Nodes;
using AUMapSystem.Audio;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>
/// 目録の sounds を作る。音の割り当てが無いマップでは、何も出さない。
///   clips      使う音: {"name", "game": {"clip", "length"}}（ゲームの音。中身は入れない）か {"name", "file"}（WAV）
///   footsteps  {"name", "clips": 音の番号, "priority", "area"}。priority の大きい物から、足元を含む最初の範囲の足音が鳴る
///   ambients   {"name", "clip", "volume", "fade", "muffled", "at", "distance", "walls", "area"}
///   replaceBase（土台の船の環境音を止める）、alarm、ventEnter、ventExit、ventMove
/// area は輪の並び（中に入っている輪は穴）。ドアの音は、建物の出力の doors の openSound・closeSound に、音の番号で書く
/// </summary>
public sealed class SoundBuilder
{
    /// <summary>領域を広げる幅。通行口とドアの下（壁の中）でも、近い方の領域の音にする</summary>
    const double Reach = 0.3;
    const int RoomPriority = 0, BackgroundPriority = -1, OutdoorPriority = -1000;

    readonly MapProject project;
    readonly IReadOnlyDictionary<string, RoomBuildResult> rooms;
    readonly DiagnosticLog diags;
    readonly G ground;
    readonly G buildings;
    readonly List<string> names = new();   // 使う音の参照。番号は並びの順
    readonly JsonArray clips = new();
    readonly Dictionary<string, byte[]> files = new();

    SoundBuilder(MapProject project, IReadOnlyDictionary<string, RoomBuildResult> rooms, double[] ground, DiagnosticLog diags)
    {
        (this.project, this.rooms, this.diags) = (project, rooms, diags);
        this.ground = Shapes.F.ToGeometry(new Envelope(ground[0], ground[2], ground[1], ground[3]));
        buildings = Shapes.Union(rooms.Values.Select(r => r.B));
    }

    public static (JsonObject? Output, IReadOnlyDictionary<string, byte[]> Files) Build(MapProject project, IReadOnlyDictionary<string, RoomBuildResult> rooms, double[] ground, DiagnosticLog diags)
    {
        var b = new SoundBuilder(project, rooms, ground, diags);
        return (b.Run(), b.files);
    }

    JsonObject? Run()
    {
        var map = project.Map.Sounds;
        var o = new JsonObject();
        void One(string key, string? reference) { if (Clip(reference) is { } i) o[key] = i; }

        var steps = new JsonArray();
        foreach (var area in FootstepAreas())
        {
            if (project.Asset(SoundAssets.Footsteps, area.Reference) is not { } a) continue;
            var list = SoundAssets.Footstep(project.Packs, a.Pack, a.Item).Sounds.Select(s => Clip(s.Ref)).OfType<int>().Distinct().ToList();
            if (list.Count > 0) steps.Add(new JsonObject { ["name"] = a.Item.Name, ["clips"] = Numbers(list), ["priority"] = area.Priority, ["area"] = Rings(area.Area) });
        }
        if (steps.Count > 0) o["footsteps"] = steps;

        var ambients = new JsonArray();
        foreach (var n in Ambients()) ambients.Add(n);
        if (map?.Ambients != null) o["replaceBase"] = true;
        if (ambients.Count > 0) o["ambients"] = ambients;

        One("alarm", map?.Alarm);
        One("ventEnter", map?.VentEnter);
        One("ventExit", map?.VentExit);
        var move = (map?.VentMove ?? []).Select(Clip).OfType<int>().ToList();
        if (move.Count > 0) o["ventMove"] = Numbers(move);
        Doors();
        if (clips.Count > 0) o["clips"] = clips;
        return o.Count == 0 ? null : o;
    }

    // ---------------------------------------------------------------- 使う音

    /// <summary>音の番号（初めて使う音なら足す）。使えない音なら null</summary>
    int? Clip(string? reference)
    {
        if (project.Asset(SoundAssets.Sounds, reference) is not { } a) return null;
        var sound = SoundInfo.Of(a.Pack, a.Item);
        if (names.IndexOf(sound.Ref) is >= 0 and var known) return known;
        var o = new JsonObject { ["name"] = a.Item.Name };
        if (sound.Game is { } game) o["game"] = new JsonObject { ["clip"] = game.Clip, ["length"] = game.Length };
        else
        {
            if (sound.Read() is not { } bytes) return null;   // 無いファイルは、パックの検査で知らせる
            var file = $"Sound_{a.Item.Uid}.wav";
            if (files.ContainsKey(file)) file = $"Sound_{a.Pack.Id}_{a.Item.Uid}.wav";
            try { files[file] = SoundData.Read(bytes).ToWav(); }
            catch (InvalidDataException e)
            {
                diags.Add(DiagnosticCode.SoundReadFailed, $"pack {a.Pack.Id}", $"/{SoundAssets.Sounds}/{a.Item.Uid}/file", new { sound = a.Item.Name, file = sound.File, message = e.Message });
                return null;
            }
            o["file"] = file;
        }
        names.Add(sound.Ref);
        clips.Add(o);
        return names.Count - 1;
    }

    /// <summary>ドアの種類に音があれば、その種類のドアに書く</summary>
    void Doors()
    {
        // 出力からは、共有するドアの片方が抜けている。出力の type は表示名だけなので、中心の位置で元のドアを探す
        foreach (var (room, door) in rooms.Values.SelectMany(r => (r.Output["doors"]?.AsArray().OfType<JsonObject>() ?? []).Select(o => (r, o))))
        {
            double x = (double)door["center"]![0]!, y = (double)door["center"]![1]!;
            if (room.Doors.FirstOrDefault(d => Math.Abs(d.Center.X - x) < 0.001 && Math.Abs(d.Center.Y - y) < 0.001) is not { Pack: { } pack, Def: { } kind }) continue;
            foreach (var key in new[] { "openSound", "closeSound" })
                if (Clip(SoundAssets.DoorSound(project.Packs, pack, kind, key)?.Ref) is { } i) door[key] = i;
        }
    }

    // ---------------------------------------------------------------- 足音

    /// <summary>足音の鳴る範囲（優先する順）</summary>
    List<(string Reference, G Area, int Priority)> FootstepAreas()
    {
        var outp = new List<(string Reference, G Area, int Priority)>();
        // 同じ足音の領域は、1 つの範囲にまとめる
        var byKind = new Dictionary<string, List<G>>();
        foreach (var (building, item, area) in RegionAreas())
            if (AreaSounds.Footsteps(project, building, item) is { } step) (byKind.TryGetValue(step, out var l) ? l : byKind[step] = new()).Add(area);
        foreach (var (step, areas) in byKind) outp.Add((step, Shapes.Union(areas), RoomPriority));
        var outside = Outdoor(ground);
        foreach (var (bg, k) in (project.Map.Backgrounds ?? new()).Select((b, k) => (b, k)))
            if (bg.Sounds?.Footstep is { } step && BackgroundArea(bg) is { } area) outp.Add((step, area, BackgroundPriority - k));
        if ((project.Map.Sounds?.OutdoorFootstep ?? project.Map.Sounds?.Footstep) is { } usual) outp.Add((usual, outside, OutdoorPriority));
        return outp.Where(a => !a.Area.IsEmpty).ToList();
    }

    /// <summary>領域ごとの範囲。床から Reach だけ広げ（建物の中だけ）、ドアと通行口の床を足す。隣の領域には掛けない</summary>
    IEnumerable<(Building Building, RegionItem? Item, G Area)> RegionAreas()
    {
        foreach (var pl in project.Map.Buildings)
        {
            if (project.Buildings.GetValueOrDefault(pl.Id) is not { } lb || !rooms.TryGetValue(pl.Id, out var shape)) continue;
            foreach (var (area, item) in shape.Regions)
            {
                var others = Shapes.Union(shape.Regions.Where(r => !ReferenceEquals(r.Shape, area)).Select(r => r.Shape));
                // 南の壁の通行口の床は、Reach より遠くまで続く
                var doors = shape.Doors.Where(d => ReferenceEquals(shape.Regions.MinBy(r => r.Shape.Distance(Shapes.F.CreatePoint(d.Center))).Shape, area)).Select(d => (G)Shapes.Box(d.Floor[0], d.Floor[1], d.Floor[2], d.Floor[3]));
                yield return (lb.Building, item, area.Buffer(Math.Max(Reach, shape.T)).Intersection(shape.B).Union(Shapes.Union(doors)).Difference(others));
            }
        }
    }

    G Outdoor(G area) => area.Difference(buildings);
    G? BackgroundArea(BackgroundSpec bg) => MeshBuilder.Fill(bg.Shape, bg.Holes) is { IsEmpty: false } g ? Outdoor(g) : null;

    // ---------------------------------------------------------------- 環境音

    IEnumerable<JsonObject> Ambients()
    {
        var map = project.Map.Sounds;
        var all = (map?.Ambients ?? []).Select(use => Ambient(use, ground, null));
        all = all.Concat((map?.OutdoorAmbients ?? []).Select(use => Ambient(use, Outdoor(ground), null)));
        foreach (var bg in project.Map.Backgrounds ?? new())
            if (bg.Sounds?.Ambients is { Count: > 0 } uses && BackgroundArea(bg) is { } area) all = all.Concat(uses.Select(use => Ambient(use, area, area.Centroid.Coordinate)));
        // 同じ音の領域は、建物ごとに 1 つにまとめる（同じ音が重なって大きくならないように）
        var regions = RegionAreas().SelectMany(r => AreaSounds.AmbientsOf(r.Building, r.Item).Select(use => (r.Building, Use: use, r.Area)))
            .GroupBy(x => (x.Building.Id, x.Use)).Select(g => (g.Key.Use, Area: Shapes.Union(g.Select(x => x.Area))));
        all = all.Concat(regions.Select(r => Ambient(r.Use, r.Area, r.Area.Centroid.Coordinate)));
        foreach (var host in ObjectHost.All(project))
            all = all.Concat(host.Objects.SelectMany(o => (o.Ambients ?? []).Select(use => Ambient(use, null, new Coordinate(host.Origin.X + o.At.X, host.Origin.Y + o.At.Y)))));
        return all.OfType<JsonObject>().ToList();
    }

    /// <summary>area があればその中でいつもの音量、at があればそこから離れるほど小さく</summary>
    JsonObject? Ambient(AmbientUse use, G? area, Coordinate? at)
    {
        if (project.Asset(SoundAssets.Ambients, use.Type) is not { } a || area is { IsEmpty: true }) return null;
        var info = SoundAssets.Ambient(project.Packs, a.Pack, a.Item);
        if (Clip(info.Sound?.Ref) is not { } clip) return null;
        var distance = at == null ? null : use.Distance ?? info.Distance ?? (area == null ? AmbientInfo.DefaultDistance : null);
        var o = new JsonObject { ["name"] = a.Item.Name, ["clip"] = clip, ["volume"] = use.Volume ?? info.Volume, ["fade"] = info.Fade };
        if (info.Muffled) o["muffled"] = true;
        if (distance is { } d) { o["at"] = Point(at!); o["distance"] = d; }
        if (area == null && info.Walls is { } walls) o["walls"] = walls;
        if (area != null) o["area"] = Rings(area);
        return o;
    }

    // ---------------------------------------------------------------- 書き方

    static JsonArray Numbers(IEnumerable<int> list) => new(list.Select(i => (JsonNode)i).ToArray());
    static JsonArray Point(Coordinate c) => new(Math.Round(c.X, 3), Math.Round(c.Y, 3));
    static JsonArray Rings(G area) => new(Shapes.Polys(area).SelectMany(p => p.InteriorRings.Prepend(p.ExteriorRing))
        .Select(ring => (JsonNode)new JsonArray(ring.Coordinates.SkipLast(1).Select(c => (JsonNode)Point(c)).ToArray())).ToArray());
}
