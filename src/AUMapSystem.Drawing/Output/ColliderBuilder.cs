using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>
/// ゲーム用の当たり判定と影の線（Colliders.json）。建物・屋外・背景の線をマップ全体で集め、人に関係のある線だけを、少ない本数にまとめる:
///   捨てる（人が入れる区画の縁だけを残す）→ つなぐ → 点を減らす → 区切る
/// 見る人で変わる影（oneWay・ignoreImpostors）は、まとめずにそのまま書く。建物などの出力の線（エディタとミニマップが使う）は変えない
///   {"walls": [{"points"}], "shadows": [{"points", "oneWay"?, "ignoreImpostors"?}]}
/// </summary>
sealed class ColliderBuilder(MapProject project, IReadOnlyList<JsonObject> outputs, IReadOnlyList<G> floors)
{
    public const string File = "Colliders.json";

    /// <summary>プレイヤーの半径（ゲームでは約 0.223）より少し小さい値。人の中心が入れる所を、広めに見る</summary>
    const double PlayerRadius = 0.2;
    /// <summary>点を抜くときに許すずれ。影は、まっすぐな線の途中の点だけを抜く</summary>
    const double WallTolerance = 0.02, ShadowTolerance = 0.001;
    /// <summary>1 本の線の広がりの上限</summary>
    const double Size = 8;
    /// <summary>人のいる所と区画が重なっていると見なす面積</summary>
    const double MinArea = 1e-4;

    readonly Envelope extent = Shapes.Union(floors).EnvelopeInternal;

    public JsonObject Output()
    {
        var walls = new ColliderNetwork(Lines("walls").Select(Points), extent);
        var standing = walls.Faces.Select(f => f.Buffer(-PlayerRadius)).ToList();
        var open = Reached(standing);
        var people = Shapes.Union([.. open.Select(i => standing[i]), .. Routes()]);
        var shadows = new ColliderNetwork(Lines("shadows").Where(l => !DependsOnViewer(l)).Select(Points), extent);
        var seen = Enumerable.Range(0, shadows.Faces.Count).Where(i => Overlap(shadows.Faces[i], people) > MinArea).ToHashSet();
        return new JsonObject
        {
            ["walls"] = new JsonArray(Joined(walls, open, WallTolerance).ToArray()),
            ["shadows"] = new JsonArray([.. Joined(shadows, seen, ShadowTolerance), .. Lines("shadows").Where(DependsOnViewer).Select(l => l.DeepClone())]),
        };
    }

    /// <summary>
    /// 人が入れる区画: スポーン地点・ベント・移動装置の端のある区画と、部屋ごとに、床のいちばん広い区画。
    /// スポーン地点から届くかは見ない（つながっていない部屋の壁を、作りかけのマップで消さない）
    /// </summary>
    /// <param name="standing">区画ごとの、人の中心が入れる所</param>
    HashSet<int> Reached(List<G> standing)
    {
        var points = Shapes.Union([.. Places().Select(p => Shapes.Circle(p.X, p.Y, PlayerRadius))]);
        var reached = Enumerable.Range(0, standing.Count).Where(i => Overlap(standing[i], points) > MinArea).ToHashSet();
        foreach (var floor in floors)
        {
            var (area, face) = standing.Select((s, i) => (Area: Overlap(s, floor), Face: i)).MaxBy(x => x.Area);
            if (area > MinArea) reached.Add(face);
        }
        return reached;
    }

    IEnumerable<WorldPoint> Places() =>
    [
        Spawns.Initial(project.Map), Spawns.Meeting(project.Map),
        .. PlacedTransport.Usable(project).SelectMany(t => new[] { t.From, t.To }),
        .. Devices.Vents(project).Select(v => v.At),
    ];

    /// <summary>移動装置で通る所（壁や穴の上も通るので、影では人のいる所に数える）</summary>
    IEnumerable<G> Routes() => PlacedTransport.Usable(project)
        .Select(t => Shapes.F.CreateLineString([new(t.From.X, t.From.Y), new(t.To.X, t.To.Y)]).Buffer(0.01));

    static double Overlap(G a, G b) => !a.IsEmpty && !b.IsEmpty && a.EnvelopeInternal.Intersects(b.EnvelopeInternal) ? a.Intersection(b).Area : 0;

    static IEnumerable<JsonNode> Joined(ColliderNetwork network, HashSet<int> keep, double tolerance) =>
        network.Borders(keep).SelectMany(l => ColliderNetwork.Split(ColliderNetwork.Simplify(l, tolerance), Size)).Select(Line);

    static JsonNode Line(List<Coordinate> points) => new JsonObject
    {
        ["points"] = new JsonArray(points.Select(c => (JsonNode)new JsonArray(Math.Round(c.X, 4), Math.Round(c.Y, 4))).ToArray()),
    };

    IEnumerable<JsonObject> Lines(string key) => outputs.SelectMany(o => o[key]?.AsArray() ?? []).Select(l => l!.AsObject());
    static bool DependsOnViewer(JsonObject line) => line["oneWay"] != null || line["ignoreImpostors"] != null;
    static List<Coordinate> Points(JsonObject line) => line["points"]!.AsArray().Select(p => new Coordinate(p![0]!.GetValue<double>(), p[1]!.GetValue<double>())).ToList();
}
