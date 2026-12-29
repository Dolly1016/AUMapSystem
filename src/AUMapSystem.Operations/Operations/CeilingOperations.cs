using AUMapSystem.Core;
using AUMapSystem.Geometry;

namespace AUMapSystem.Operations;

/// <summary>曲線の天井を付ける。line を書かなければ、中央の高い、なだらかな天井</summary>
[Operation("ceiling.add", "ceiling.add")]
public sealed record AddCeiling : BuildingOperation
{
    public required Patch<WallCeiling> Set { get; init; }
    public override string? Apply(MapDraft draft) { Ceilings.Edit(draft, Building, null, Set); return null; }
}

[Operation("ceiling.set", "op.label.setCeiling")]
public sealed record SetCeiling : BuildingOperation
{
    public required int Index { get; init; }
    public required Patch<WallCeiling> Set { get; init; }
    public override string? Apply(MapDraft draft) { Ceilings.Edit(draft, Building, Index, Set); return null; }
}

[Operation("ceiling.remove", "ceiling.remove")]
public sealed record RemoveCeiling : BuildingOperation
{
    public required int Index { get; init; }
    public override string? Apply(MapDraft draft) { Ceilings.Edit(draft, Building, Index, null); return null; }
}

static class Ceilings
{
    public static void Edit(MapDraft draft, string building, int? index, Patch<WallCeiling>? set)
    {
        var b = draft.RoomBuilding(building);
        var vo = MapDraft.Outline(b);
        draft.Set(b with
        {
            Ceilings = Indexed.Edit(b.Ceilings, index, set, () => new WallCeiling(), c =>
            {
                var along = new VertexSpan { From = draft.Vertex(b, c.Along.From).Id, To = draft.Vertex(b, c.Along.To).Id };
                if (CeilingLines.Of(vo, along) is not { } frame) throw new OperationException("op.error.ceilingRange");
                bool given = set!.Has("line");
                if (given && c.Line.Any(p => p.Curve is { } v && (v.Circle != null || (v.Bezier == null) == (v.Arc == null)))) throw new OperationException("op.error.ceilingCurve");
                // 載せる面は、壁のパターンか窓のどちらか。片方を選んだら、もう片方は消す
                string? pattern = c.Pattern, window = c.Window;
                if (pattern != null && set.Has("pattern")) (pattern, window) = (draft.Asset("patterns", pattern), null);
                else if (window != null && set.Has("window")) (pattern, window) = (null, draft.Asset(WindowStyle.Section, window));
                double wall = frame.Edges.Max(i => MapLayout.WallOf(draft.Project, b, vo.Vertices[i].Edge).Height);
                return c with
                {
                    Along = along, Line = Rounded(c.Line.Count == 0 ? frame.Usual(wall) : c.Line), Pattern = pattern, Window = window,
                    Values = window == null ? null : SetEdge.Written(c.Values), Cap = c.Cap == true ? null : c.Cap, Ledge = pattern == null && window == null || c.Ledge is not > 0 ? null : Texts.Round(c.Ledge.Value),
                };
            }),
        });
    }

    /// <summary>左右の割合は 4 桁では粗いので、6 桁で書く</summary>
    static RoomPoint Rounded(RoomPoint p) => new(Math.Round(p.X, 6), Texts.Round(p.Y));

    static List<LinePoint> Rounded(List<LinePoint> line) => line.Select((p, i) => new LinePoint
    {
        At = Rounded(i == 0 ? new(0, p.At.Y) : i == line.Count - 1 ? new(1, p.At.Y) : p.At),
        Curve = i == line.Count - 1 || p.Curve is not { } c ? null : c with { Bezier = c.Bezier?.Select(Rounded).ToList(), Arc = c.Arc is { } a ? Rounded(a) : null },
    }).ToList();

    /// <summary>向きを変えた建物の天井。左右が入れ替わったら、線も入れ替える（見えない向きになった天井も、線は残す）</summary>
    public static List<WallCeiling>? Turned(Building before, Building after)
    {
        static bool FromLeft(Building b, VertexSpan along)
        {
            var vs = MapDraft.Outline(b).Vertices;
            RoomPoint At(string id) => vs.Find(v => Names.Same(v.Id, id))?.At ?? default;
            var (p, q) = (At(along.From), At(along.To));
            return Math.Abs(p.X - q.X) > 1e-6 ? p.X < q.X : p.Y < q.Y;
        }
        return before.Ceilings?.Select(c => FromLeft(before, c.Along) == FromLeft(after, c.Along) ? c : c with { Line = CeilingLines.Mirror(c.Line), Values = c.Values == null ? null : Windows.TurnedValues(c.Values, RoomTurn.Flip(RoomTurn.Horizontal)!.Value) }).ToList();
    }
}
