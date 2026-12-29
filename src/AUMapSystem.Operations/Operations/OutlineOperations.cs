using AUMapSystem.Core;

namespace AUMapSystem.Operations;

static class VertexRules
{
    /// <summary>輪郭の頂点の最少の数（これより少なくすると、面にならない）</summary>
    public const int MinCount = 3;

    public static Building With(Building b, IEnumerable<Vertex> vertices) => b with { Outline = MapDraft.Outline(b) with { Vertices = vertices.ToList() } };

    public static Building Replace(Building b, string id, Func<Vertex, Vertex> f) => With(b, MapDraft.Outline(b).Vertices.Select(v => Names.Same(v.Id, id) ? f(v) : v));
}

/// <summary>頂点の設定（vertex.set で変える所）</summary>
public sealed record VertexSettings
{
    /// <inheritdoc cref="Vertex.At"/>
    public RoomPoint? At { get; init; }
    /// <inheritdoc cref="Vertex.Name"/>
    public string? Name { get; init; }
}

[Operation("vertex.add", "op.label.addVertex")]
public sealed record AddVertex : BuildingOperation
{
    public required string Edge { get; init; }
    public required RoomPoint At { get; init; }
    public string? Name { get; init; }

    /// <summary>辺の途中に頂点を足す。新しい頂点からの辺は、分けた辺の壁の設定を引き継ぐ。曲線の辺には足せない</summary>
    public override string? Apply(MapDraft draft)
    {
        var b = draft.RoomBuilding(Building);
        var from = draft.Edge(b, Edge);
        if (from.Edge?.Curve != null) throw new OperationException(DiagnosticCode.EditInsertOnCurve, new { vertex = Named.VertexLabel(b, from.Id) });
        var vs = MapDraft.Outline(b).Vertices.ToList();
        var v = new Vertex
        {
            Id = Uids.New(Uids.Vertex, vs.Select(x => x.Id)), Name = Texts.Clean(Name), At = Texts.Round(At), Transient = true,
            Edge = from.Edge is { } e ? e with { Railing = e.Railing == null ? null : e.Railing with { Images = null } } : null,
        };
        var end = vs[(vs.IndexOf(from) + 1) % vs.Count].At;
        double next = Math.Sqrt(Math.Pow(end.X - from.At.X, 2) + Math.Pow(end.Y - from.At.Y, 2));
        vs.Insert(vs.IndexOf(from) + 1, v);
        draft.Set(Windows.Divide(Pillars.Divide(VertexRules.With(b, vs), from, v), from, v, next));
        return v.Id;
    }
}

[Operation("vertex.set", "op.label.setVertex")]
public sealed record SetVertex : BuildingOperation
{
    public required string Vertex { get; init; }
    public required Patch<VertexSettings> Set { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var b = draft.RoomBuilding(Building);
        var v = draft.Vertex(b, Vertex);
        var s = Set.Apply(new VertexSettings { At = v.At, Name = v.Name });
        draft.Set(VertexRules.Replace(b, v.Id, x => x with { At = Texts.Round(s.At ?? v.At), Name = Texts.Clean(s.Name) }));
        return null;
    }
}

[Operation("vertex.remove", "BuildingCanvas.DeleteSelected.1")]
public sealed record RemoveVertex : BuildingOperation
{
    public required string Vertex { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var b = draft.RoomBuilding(Building);
        var v = draft.Vertex(b, Vertex);
        var vs = MapDraft.Outline(b).Vertices;
        if (vs.Count <= VertexRules.MinCount) throw new OperationException(DiagnosticCode.EditTooFewVertices);
        var refs = VertexReferences.All(b).Where(r => Names.Same(r.Id, v.Id)).Select(r => r.Pointer).ToList();
        if (refs.Count > 0) throw new OperationException(DiagnosticCode.EditVertexReferenced, new { vertex = Named.VertexLabel(b, v.Id), refs = string.Join("、", refs) });
        draft.Set(VertexRules.With(b, vs.Where(x => x != v)));
        return null;
    }
}

[Operation("edge.set", "op.label.setEdge")]
public sealed record SetEdge : BuildingOperation
{
    public required List<string> Edges { get; init; }
    public required Patch<EdgeProps> Set { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var b = draft.RoomBuilding(Building);
        foreach (var id in Edges.Select(e => draft.Edge(b, e).Id).ToList())
            b = VertexRules.Replace(b, id, v => v with { Edge = Clean(Named(Set.Apply(v.Edge ?? new EdgeProps()))) });
        draft.Set(b);
        return null;

        EdgeProps Named(EdgeProps e)
        {
            if (Set.Has("railing") && e.Railing is { } r) e = e with { Railing = r with { Type = draft.Asset("railings", r.Type) } };
            if (Set.Has("floorRim") && e.FloorRim is { Type: { } type } rim) e = e with { FloorRim = rim with { Type = draft.Asset(FloorRimStyle.Section, type) } };
            return e;
        }
    }

    /// <summary>スクリプトのプロパティの値のうち、書く物（既定に戻した物は除く。無ければ null）</summary>
    internal static Dictionary<string, System.Text.Json.Nodes.JsonNode?>? Written(Dictionary<string, System.Text.Json.Nodes.JsonNode?>? values) =>
        values?.Where(v => v.Value != null).ToDictionary(v => v.Key, v => v.Value) is { Count: > 0 } kept ? kept : null;

    /// <summary>何も書いていない辺の性質は書かない。曲線の種類は 1 つだけ</summary>
    static EdgeProps? Clean(EdgeProps e)
    {
        if (e.Curve is { } c && new object?[] { c.Bezier, c.Arc, c.Circle }.Count(x => x != null) != 1) throw new OperationException("op.error.curve");
        if (e.Railing != null) e = e with { Railing = e.Railing with { Values = Written(e.Railing.Values) } };
        if (e.FloorRim != null) e = e with { FloorRim = e.FloorRim with { Values = Written(e.FloorRim.Values) } };
        if (e.FloorRim is { Type: null, Width: null, Height: null, Color: null, Values: null }) e = e with { FloorRim = null };
        return e is { Curve: null, WallHeight: null, WallKind: null, WallThickness: null, WallFace: null, Railing: null, FloorRim: null } && (e.Extra?.Count ?? 0) == 0 ? null : e;
    }
}

[Operation("wallOverride.add", "BuildingEditPanel.ShowEdges.12")]
public sealed record AddWallOverride : BuildingOperation
{
    public required Patch<WallOverride> Set { get; init; }
    public override string? Apply(MapDraft draft) { WallOverrides.Edit(draft, Building, null, Set); return null; }
}

[Operation("wallOverride.set", "op.label.setWallOverride")]
public sealed record SetWallOverride : BuildingOperation
{
    public required int Index { get; init; }
    public required Patch<WallOverride> Set { get; init; }
    public override string? Apply(MapDraft draft) { WallOverrides.Edit(draft, Building, Index, Set); return null; }
}

[Operation("wallOverride.remove", "BuildingEditPanel.ShowOverride.15")]
public sealed record RemoveWallOverride : BuildingOperation
{
    public required int Index { get; init; }
    public override string? Apply(MapDraft draft) { WallOverrides.Edit(draft, Building, Index, null); return null; }
}

/// <summary>外壁設定（outline.wallOverrides）</summary>
static class WallOverrides
{
    public static void Edit(MapDraft draft, string building, int? index, Patch<WallOverride>? set)
    {
        var b = draft.RoomBuilding(building);
        var o = MapDraft.Outline(b);
        var list = Indexed.Edit(o.WallOverrides, index, set, () => new WallOverride(), w => w with
        {
            Edge = draft.Edge(b, w.Edge).Id,
            Range = w.Range.Select(r => r.Door == null ? r : RangePoint.OfDoor(draft.Door(b, r.Door).Id)).ToArray(),
        });
        draft.Set(b with { Outline = o with { WallOverrides = list } });
    }
}

/// <summary>番号で指す並び（UID の無い物: 外壁設定・壁の影・柱・領域の境界）の追加・変更・削除</summary>
static class Indexed
{
    /// <summary>index が null なら最後に足す。set が null なら消す。空になったら null（書かない）</summary>
    public static List<T>? Edit<T>(List<T>? items, int? index, Patch<T>? set, Func<T> create, Func<T, T> resolve, IEnumerable<string>? clear = null) where T : class
    {
        var list = items?.ToList() ?? new();
        if (index is { } i) Check(list, i);
        if (set == null) list.RemoveAt(index!.Value);
        else if (index is { } k) list[k] = resolve(set.Apply(list[k], clear));
        else list.Add(resolve(set.Apply(create())));
        return ListEdits.OrNull(list);
    }

    public static T At<T>(List<T>? items, int index) { Check(items ?? new(), index); return items![index]; }

    static void Check<T>(List<T> list, int i)
    {
        if (i < 0 || i >= list.Count) throw new OperationException("op.error.index", new { index = i, count = list.Count });
    }
}
