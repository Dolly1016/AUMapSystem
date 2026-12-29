using AUMapSystem.Core;
using AUMapSystem.Geometry;

namespace AUMapSystem.Operations;

/// <summary>窓の操作。partition を書くと、その領域の境界の壁の窓。書かなければ、建物の輪郭の辺の窓</summary>
public abstract record WindowOperation : BuildingOperation
{
    public int? Partition { get; init; }
}

[Operation("window.add", "window.add")]
public sealed record AddWindow : WindowOperation
{
    public required Patch<WallWindow> Set { get; init; }
    public override string? Apply(MapDraft draft) { Windows.Edit(draft, Building, Partition, null, Set); return null; }
}

[Operation("window.set", "op.label.setWindow")]
public sealed record SetWindow : WindowOperation
{
    public required int Index { get; init; }
    public required Patch<WallWindow> Set { get; init; }
    public override string? Apply(MapDraft draft) { Windows.Edit(draft, Building, Partition, Index, Set); return null; }
}

[Operation("window.remove", "window.remove")]
public sealed record RemoveWindow : WindowOperation
{
    public required int Index { get; init; }
    public override string? Apply(MapDraft draft) { Windows.Edit(draft, Building, Partition, Index, null); return null; }
}

[Operation("window.place", "window.place")]
public sealed record PlaceWindow : WindowOperation
{
    public required int Index { get; init; }
    public override string? Apply(MapDraft draft) { Windows.Place(draft, Building, Partition, Index); return null; }
}

/// <summary>同じ見た目で続いた半透明な壁の、すべての窓のプロパティの値を変える（つながりを保ったまま、塗り分けの線などを変える）</summary>
[Operation("glass.values", "op.label.setWindow")]
public sealed record SetGlassValues : WindowOperation
{
    /// <summary>続いた壁のどれか 1 つの窓の番号</summary>
    public required int Index { get; init; }
    public required Dictionary<string, System.Text.Json.Nodes.JsonNode?> Values { get; init; }
    public override string? Apply(MapDraft draft)
    {
        var run = GlassRuns.Find(GlassRuns.Of(draft.Project, draft.RoomBuilding(Building)), Partition, Index) ?? throw new OperationException("op.error.windowGlass");
        foreach (var (partition, index) in run.Windows) Windows.Values(draft, Building, partition, index, Values);
        return null;
    }
}

static class Windows
{
    public static void Values(MapDraft draft, string building, int? partition, int index, Dictionary<string, System.Text.Json.Nodes.JsonNode?> values)
    {
        var b = draft.RoomBuilding(building);
        draft.Set(With(b, partition, List(b, partition)!.Select((w, i) =>
        {
            if (i != index) return w;
            var all = new Dictionary<string, System.Text.Json.Nodes.JsonNode?>(w.Values ?? new());
            foreach (var (k, v) in values) all[k] = v?.DeepClone();
            return w with { Values = SetEdge.Written(all) };
        }).ToList()));
    }

    /// <summary>建物の向きを変えたときの、描いた線の向き。半透明な壁の線は建物と一緒に回り、大きさのある窓の線は左右だけが入れ替わる</summary>
    public static WallWindow Turned(WallWindow w, RoomTurn turn) => w.Values == null ? w : w with { Values = TurnedValues(w.Values, w.Full == true ? turn : turn.FlipsX ? RoomTurn.Flip(RoomTurn.Horizontal)!.Value : RoomTurn.None) };
    internal static Dictionary<string, System.Text.Json.Nodes.JsonNode?> TurnedValues(Dictionary<string, System.Text.Json.Nodes.JsonNode?> values, RoomTurn turn) => values.ToDictionary(v => v.Key, v => DrawnCurve.Turned(v.Value, turn));

    static List<WallWindow>? List(Building b, int? partition) => partition is { } p ? Indexed.At(b.Interior?.Partitions, p).Windows : b.Windows;

    static Building With(Building b, int? partition, List<WallWindow>? windows) => partition is { } p
        ? Interiors.Partitions(b, b.Interior!.Partitions!.Select((x, i) => i == p ? x with { Windows = windows } : x)) : b with { Windows = windows };

    public static void Edit(MapDraft draft, string building, int? partition, int? index, Patch<WallWindow>? set)
    {
        var b = draft.RoomBuilding(building);
        if (partition != null && set?.Has("edge") == true) throw new OperationException("op.error.oneOf", new { a = "edge", b = "partition" });
        // 並べ方（at・count・spacing）と、1 つずつの位置（positions）は、後から書いた方だけが残る
        bool placed = set?.Has("positions") == true, row = set != null && new[] { "at", "count", "spacing" }.Any(set.Has);
        if (placed && row) throw new OperationException("op.error.windowRow");
        // 壁の全体（full）と、位置・数・大きさも、後から書いた方だけが残る
        var sizes = new[] { "at", "count", "spacing", "positions", "width", "height", "bottom" };
        bool full = set?.Has("full") == true, sized = set != null && sizes.Any(set.Has);
        draft.Set(With(b, partition, Indexed.Edit(List(b, partition), index, set, () => new WallWindow(), x =>
        {
            if (x.Full == true && full && sized) throw new OperationException("op.error.windowFull");
            if (x.Full != true && (set!.Has("floor") && x.Floor != null || set.Has("innerLines") && x.InnerLines != null)) throw new OperationException("op.error.windowGlass");
            var w = x.Full != true || sized ? x with { Full = null, Floor = null, InnerLines = null } : x with { At = null, Count = null, Spacing = null, Positions = null, Width = null, Height = null, Bottom = null };
            return w with
            {
                Edge = partition != null ? null : draft.Edge(b, w.Edge ?? "").Id,
                At = placed && w.Positions != null || w.At is not { } at ? null : Texts.Round(at),
                Count = placed && w.Positions != null || w.Count == 1 ? null : w.Count,
                Floor = w.Floor is { } floor ? Texts.Round(floor) : null,
                Spacing = placed && w.Positions != null || w.Spacing is not { } spacing ? null : Texts.Round(spacing),
                Positions = row ? null : w.Positions?.Select(Texts.Round).Distinct().Order().ToList(),
                Type = w.Type != null && set!.Has("type") ? draft.Asset(WindowStyle.Section, w.Type) : w.Type, Values = SetEdge.Written(w.Values),
            };
        })));
    }

    public static void Place(MapDraft draft, string building, int? partition, int index)
    {
        var b = draft.RoomBuilding(building);
        var w = Indexed.At(List(b, partition), index);
        if (w.Full == true) throw new OperationException("op.error.windowFull");
        var line = WindowLines.Of(b, partition, w, 0.25 / (draft.Project.Map.Style?.Ppu ?? 100));
        draft.Set(With(b, partition, List(b, partition)!.Select((x, i) => i == index ? Placed(x, x.Spots(Polyline.Length(line))) : x).ToList()));
    }

    static WallWindow Placed(WallWindow w, IEnumerable<double> positions) => w with { At = null, Count = null, Spacing = null, Positions = positions.Select(Texts.Round).ToList() };

    /// <summary>辺を頂点 v で 2 つに分けたとき、中心がその先にある窓を、新しい辺に移す。両方にまたがる並びは、位置を決めた 2 つの並びに分ける</summary>
    public static Building Divide(Building b, Vertex from, Vertex v, double old)
    {
        if (b.Windows == null) return b;
        double length = Math.Sqrt(Math.Pow(v.At.X - from.At.X, 2) + Math.Pow(v.At.Y - from.At.Y, 2));
        return b with
        {
            Windows = b.Windows.SelectMany(w =>
            {
                if (!Names.Same(w.Edge ?? "", from.Id)) return [w];
                if (w.Full == true) return [w, w with { Edge = v.Id }];
                var spots = w.Spots(old);
                var (near, far) = (spots.Where(s => s <= length).ToList(), spots.Where(s => s > length).Select(s => s - length).ToList());
                bool single = spots.Count == 1 && w.Positions == null;
                if (single) return [near.Count > 0 ? w with { At = Texts.Round(near[0]) } : w with { Edge = v.Id, At = Texts.Round(far[0]) }];
                return new[] { near.Count > 0 ? Placed(w, near) : null, far.Count > 0 ? Placed(w, far) with { Edge = v.Id } : null }.OfType<WallWindow>();
            }).ToList(),
        };
    }
}
