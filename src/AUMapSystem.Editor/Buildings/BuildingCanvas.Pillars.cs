using System.Text.Json.Nodes;
using Avalonia;
using Point = Avalonia.Point;
using Avalonia.Input;
using Avalonia.Media;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using AUMapSystem.Operations;
using static AUMapSystem.Editor.Ops;

namespace AUMapSystem.Editor;

/// <summary>概形のモードの、柱の表示・選択・ドラッグ・追加・削除</summary>
public sealed partial class BuildingCanvas
{
    List<Pillar> PillarItems => B.Interior?.Pillars ?? new();

    /// <summary>選んでいる柱の、positions の番号（位置を決めた柱だけ）</summary>
    public int? SelectedPosition { get; private set; }

    /// <summary>柱の点。Position は、位置を決めた柱の positions の番号（自動で並べた柱・独立した柱は null）</summary>
    List<(int Index, int? Position, RoomPoint At)> PillarPoints() => PillarItems.SelectMany((p, k) => p switch
    {
        { At: { } at } => [(k, (int?)null, at)],
        { OnWall: true } => PillarSpots.Of(edit.Project, B, p).Select(s => (k, p.Edge == null ? null : (int?)p.Positions!.IndexOf(s.At), s.Point)),
        _ => Enumerable.Empty<(int, int?, RoomPoint)>(),
    }).ToList();

    (int Index, int? Position)? HitPillar(Point screen)
    {
        foreach (var (k, position, p) in PillarPoints().OrderBy(x => SelectedFeature == (FeatureKind.Pillar, x.Index) ? 0 : 1))
            if (EditHandles.Dist(ToScreen(p), screen) <= EditHandles.HitRadius) return (k, position);
        return null;
    }

    void DrawPillars(DrawingContext ctx)
    {
        foreach (var (k, position, p) in PillarPoints())
        {
            bool selected = SelectedFeature == (FeatureKind.Pillar, k);
            EditHandles.Square(ctx, ToScreen(p), selected ? 6 : 4, selected ? FeatureRange : FeatureBrush, selected && (SelectedPosition == null || SelectedPosition == position) ? Brushes.White : Knob);
        }
    }

    public void SelectPillar(int index, int? position) => Select(() => (SelectedFeature, SelectedPosition) = ((FeatureKind.Pillar, index), position));

    JsonObject SetPillar(int index, params (string, JsonNode?)[] set) => Op("pillar.set", ("index", index), ("set", Of(set)));

    void PressPillar(int index, int? position)
    {
        SelectPillar(index, position);
        var p = PillarItems[index];
        var label = UiText.T("pillar.move");
        if (p.At != null) drag = new DragAction { Label = label, Move = Snapped(at => SetPillar(index, ("at", Value(at)))) };
        else if (position is { } k)
        {
            var others = p.Positions!.Where((_, i) => i != k).ToList();
            int edge = IndexOf(p.Edge!);
            double moved = p.Positions![k];
            drag = new DragAction
            {
                Label = label,
                Move = (at, mods) =>
                {
                    moved = PillarAt(edge, at, mods.HasFlag(KeyModifiers.Alt), PillarItems[index].Outside);
                    SnapInfo?.Invoke(UiText.T("door.dragAt", new { at = PropertySheet.N(moved) }));
                    return SetPositions(index, others.Append(moved));
                },
                Shown = () => SelectedPosition = PillarItems[index].Positions!.IndexOf(moved),
            };
        }
    }

    /// <summary>点 at に近い、辺の上の位置（柱を置ける範囲の中）</summary>
    double PillarAt(int edge, RoomPoint at, bool free = false, bool outside = false)
    {
        var line = EdgePoints(edge);
        var (min, max) = PillarSpots.Range(edit.Project, B, edge, outside);
        double along = Polyline.Along(line, at), length = Polyline.Length(line);
        // まっすぐな辺では、輪郭の線の端より先にも置ける所がある
        double Past(RoomPoint from, RoomPoint to) => Math.Max(0, ((at.X - to.X) * (to.X - from.X) + (at.Y - to.Y) * (to.Y - from.Y)) / Math.Max(1e-9, Polyline.Distance(from, to)));
        if (max > length && along >= length - 1e-9) along = length + Past(line[^2], line[^1]);
        else if (min < 0 && along <= 1e-9) along = -Past(line[1], line[0]);
        if (!free) along = Math.Round(along / PointSnap.Grid) * PointSnap.Grid;
        return Math.Round(Math.Clamp(along, min, max), 4);
    }

    internal JsonObject SetPositions(int index, IEnumerable<double> positions) => SetPillar(index, ("positions", Value(positions.Order().ToList())));

    /// <summary>新しい柱の種類: ほかの壁に付く柱と同じ物。無ければ名前が pilaster の柱、それも無ければ最初の柱</summary>
    public string? NewPillarType
    {
        get
        {
            if (PillarItems.FirstOrDefault(p => p.OnWall && p.Type != null)?.Type is { } like) return like;
            var assets = AssetCatalog.List(edit.Project).Where(e => e.Kind == AssetKind.Pillar).ToList();
            return (assets.FirstOrDefault(e => Names.Same(e.Name, "pilaster")) ?? assets.FirstOrDefault())?.Ref;
        }
    }

    /// <summary>辺の、点 at に近い所に柱を追加して選ぶ。その辺に位置を決めた柱があれば、それに足す</summary>
    public void AddPillarOnEdge(string edge, RoomPoint at)
    {
        double position = PillarAt(IndexOf(edge), at);
        int k = PillarItems.FindIndex(p => p.Edge != null && Names.Same(p.Edge, edge));
        if (k >= 0) { AddPosition(k, position); return; }
        if (edit.Apply(UiText.T("op.label.addPillar"), Op("pillar.add", ("set", Of(("type", NewPillarType), ("edge", edit.V(edge)), ("positions", new JsonArray(position)))))) != null) SelectPillar(PillarItems.Count - 1, 0);
    }

    /// <summary>位置を決めた柱に、位置を足す。at を書かなければ、いちばん広く空いている所の真ん中</summary>
    public void AddPosition(int index, double? at = null)
    {
        var p = PillarItems[index];
        if (at == null)
        {
            var marks = p.Positions!.Append(0).Append(Polyline.Length(EdgePoints(IndexOf(p.Edge!)))).Order().ToList();
            at = Math.Round(marks.Zip(marks.Skip(1)).MaxBy(m => m.Second - m.First) is var (a, b) ? (a + b) / 2 : 0, 2);
        }
        if (p.Positions!.Contains(at.Value)) return;
        if (edit.Apply(UiText.T("op.label.addPillar"), SetPositions(index, p.Positions!.Append(at.Value))) != null) SelectPillar(index, PillarItems[index].Positions!.IndexOf(at.Value));
    }

    /// <summary>独立した柱を、点 at に追加して選ぶ</summary>
    public void AddPillar(RoomPoint at)
    {
        at = new(Math.Round(at.X / PointSnap.Grid) * PointSnap.Grid, Math.Round(at.Y / PointSnap.Grid) * PointSnap.Grid);
        if (edit.Apply(UiText.T("op.label.addPillar"), Op("pillar.add", ("set", Of(("type", NewPillarType), ("at", Value(at)))))) != null) SelectPillar(PillarItems.Count - 1, null);
    }

    /// <summary>選んだ柱を削除する操作。位置を選んでいて、ほかの位置が残るなら、その位置だけ</summary>
    internal JsonObject RemovePillar(int index, int? position) => position is { } k && PillarItems[index].Positions is { Count: > 1 } positions
        ? SetPositions(index, positions.Where((_, i) => i != k)) : Op("pillar.remove", ("index", index));
}
