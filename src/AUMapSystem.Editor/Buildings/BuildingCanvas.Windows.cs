using System.Text.Json.Nodes;
using Avalonia;
using Point = Avalonia.Point;
using Avalonia.Input;
using Avalonia.Media;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using static AUMapSystem.Editor.Ops;

namespace AUMapSystem.Editor;

/// <summary>概形のモードの、辺の窓と、領域のモードの、境界の壁の窓: 表示・選択・ドラッグ・追加・削除（partition が null なら辺の窓）</summary>
public sealed partial class BuildingCanvas
{
    static readonly IBrush WindowBrush = Color(120, 220, 255, 220);

    List<WallWindow> WindowItems => WindowsOf(null);

    internal List<WallWindow> WindowsOf(int? partition) => (partition is { } p ? Parts[p].Windows : B.Windows) ?? new();

    /// <summary>領域: 選んだ境界の、選んだ窓</summary>
    public int? SelectedPartitionWindow { get; private set; }

    /// <summary>窓の付いた線（辺か境界）</summary>
    List<RoomPoint> WindowLine(int? partition, WallWindow w) => WindowLines.Of(B, partition, w, 0.01);

    bool IsSelected(int? partition, int index) => partition == null ? SelectedFeature == (FeatureKind.Window, index) : SelectedPartition == partition && SelectedPartitionWindow == index;

    public void SelectWindow(int? partition, int index, int? position = null) => Select(() =>
    {
        if (partition == null) SelectedFeature = (FeatureKind.Window, index); else (SelectedPartition, SelectedPartitionWindow) = (partition, index);
        SelectedPosition = position;
    });

    /// <summary>窓の中心と、線の上で窓のある所。Spot は、並びの中の番号</summary>
    List<(int Index, int Spot, RoomPoint At, List<RoomPoint> Line)> WindowPoints(int? partition)
    {
        var points = new List<(int, int, RoomPoint, List<RoomPoint>)>();
        foreach (var (w, k) in WindowsOf(partition).Select((w, k) => (w, k)))
        {
            var line = WindowLine(partition, w);
            if (line.Count < 2) continue;
            double half = (w.Full == true ? Polyline.Length(line) : WindowStyle.Of(edit.Project, w).Width) / 2;
            foreach (var (spot, j) in w.Spots(Polyline.Length(line)).Select((s, j) => (s, j)))
                if (Polyline.PointAt(line, spot) is { } at) points.Add((k, j, at, Polyline.Part(line, spot - half, spot + half)));
        }
        return points;
    }

    (int Index, int Spot)? HitWindow(Point screen, int? partition = null)
    {
        foreach (var (k, spot, at, _) in WindowPoints(partition).OrderBy(x => IsSelected(partition, x.Index) ? 0 : 1))
            if (EditHandles.Dist(ToScreen(at), screen) <= EditHandles.HitRadius) return (k, spot);
        return null;
    }

    (int Part, int Index, int Spot)? HitPartitionWindow(Point screen) =>
        PartitionsInOrder.Select(pi => HitWindow(screen, pi) is { } hit ? ((int, int, int)?)(pi, hit.Index, hit.Spot) : null).FirstOrDefault(x => x != null);

    void DrawWindows(DrawingContext ctx, int? partition = null)
    {
        foreach (var (k, spot, at, line) in WindowPoints(partition))
        {
            bool selected = IsSelected(partition, k);
            if (line.Count > 1) Draw(ctx, new Pen(selected ? FeatureRange : WindowBrush, 5), line);
            Diamond(ctx, ToScreen(at), selected ? 7 : 5, selected ? FeatureRange : WindowBrush, selected && (SelectedPosition == null || SelectedPosition == spot) ? Brushes.White : Knob);
        }
    }

    /// <summary>窓をドラッグする。位置を 1 つずつ決めた窓は、その 1 つを、並べた窓は、並びの全体を動かす。壁の全体に等間隔に並べた窓は動かない</summary>
    void PressWindow(int index, int spot, int? partition = null)
    {
        var w = WindowsOf(partition)[index];
        SelectWindow(partition, index, w.Positions == null ? null : spot);
        if (w.Spread || w.Full == true) return;
        var line = WindowLine(partition, w);
        double grab = w.Spots(Polyline.Length(line))[spot] - (w.Positions == null ? w.At ?? Polyline.Length(line) / 2 : w.Positions[spot]), moved = 0;
        var others = w.Positions?.Where((_, i) => i != spot).ToList();
        drag = new DragAction
        {
            Label = UiText.T("window.move"),
            Move = (at, mods) =>
            {
                moved = ClampWindowAt(w, Polyline.Along(line, at) - grab, mods.HasFlag(KeyModifiers.Alt) ? 0 : PointSnap.Grid, partition: partition);
                SnapInfo?.Invoke(UiText.T("door.dragAt", new { at = PropertySheet.N(moved) }));
                return others != null ? SetWindowPositions(partition, index, others.Append(moved)) : SetWindow(partition, index, ("at", moved));
            },
            Shown = () => { if (others != null) SelectedPosition = WindowsOf(partition)[index].Positions!.IndexOf(moved); },
        };
    }

    static JsonObject OnPartition(JsonObject op, int? partition)
    {
        if (partition != null) op["partition"] = partition;
        return op;
    }

    internal static JsonObject SetWindow(int? partition, int index, params (string, JsonNode?)[] set) => OnPartition(Op("window.set", ("index", index), ("set", Of(set))), partition);

    internal static JsonObject SetWindowPositions(int? partition, int index, IEnumerable<double> positions) => SetWindow(partition, index, ("positions", Value(positions.Order().ToList())));

    /// <summary>窓を削除する操作。position を書くと、ほかの位置が残るなら、その位置だけ</summary>
    internal JsonObject RemoveWindow(int? partition, int index, int? position) => position is { } k && WindowsOf(partition)[index].Positions is { Count: > 1 } positions
        ? SetWindowPositions(partition, index, positions.Where((_, i) => i != k)) : OnPartition(Op("window.remove", ("index", index)), partition);

    /// <summary>並べた窓を、1 つずつ動かせるようにする</summary>
    public void PlaceWindow(int? partition, int index)
    {
        if (edit.Apply(UiText.T("window.place"), OnPartition(Op("window.place", ("index", index)), partition)) != null) SelectWindow(partition, index);
    }

    /// <summary>位置を決めた窓に、いちばん広く空いている所の真ん中へ 1 つ足す</summary>
    public void AddWindowPosition(int? partition, int index)
    {
        var w = WindowsOf(partition)[index];
        var marks = w.Positions!.Append(0).Append(Polyline.Length(WindowLine(partition, w))).Order().ToList();
        double at = Math.Round(marks.Zip(marks.Skip(1)).MaxBy(m => m.Second - m.First) is var (a, b) ? (a + b) / 2 : 0, 2);
        if (w.Positions!.Contains(at)) return;
        if (edit.Apply(UiText.T("window.position.add"), SetWindowPositions(partition, index, w.Positions.Append(at))) != null) SelectWindow(partition, index, WindowsOf(partition)[index].Positions!.IndexOf(at));
    }

    /// <summary>窓（並べた窓は、並びの真ん中）を置ける位置の範囲。壁が短くて収まらなければ、真ん中だけ</summary>
    internal (double Min, double Max) WindowRange(WallWindow w, string? edge = null, int? partition = null)
    {
        double length = Polyline.Length(WindowLine(partition, edge == null ? w : w with { Edge = edge }));
        double row = w.Positions == null && !w.Spread ? (Math.Max(1, w.Count ?? 1) - 1) * (w.Spacing ?? 0) : 0, half = (WindowStyle.Of(edit.Project, w).Width + row) / 2;
        return length >= 2 * half ? (Math.Round(half, 4), Math.Floor((length - half) * 1e4) / 1e4) : (length / 2, length / 2);
    }

    internal double ClampWindowAt(WallWindow w, double at, double step = 0, string? edge = null, int? partition = null)
    {
        var (min, max) = WindowRange(w, edge, partition);
        if (step > 0) at = Math.Round(at / step) * step;
        return Math.Round(Math.Clamp(at, min, max), 4);
    }

    /// <summary>新しい窓の種類: この建物で最後に付けた窓、ほかの建物の窓、最初の窓のアセットの順</summary>
    public string? NewWindowType => WindowItems.LastOrDefault()?.Type ?? Parts.SelectMany(p => p.Windows ?? new()).LastOrDefault()?.Type
        ?? edit.Project.Buildings.Values.SelectMany(b => b.Building.Windows ?? new()).FirstOrDefault()?.Type
        ?? AssetCatalog.List(edit.Project).Where(e => e.Kind == AssetKind.Window).OrderBy(e => e.Pack.Id == BuiltinAssets.Id).FirstOrDefault()?.Ref;   // 組み込みのアセットは、壁の全体に広げる物

    /// <summary>窓を付けられる辺か（壁があり、使える窓のアセットがある）</summary>
    public bool CanAddWindow(string edge) =>
        NewWindowType != null && (Vertices[IndexOf(edge)].Edge?.WallKind ?? B.Walls?.Kind ?? edit.Project.Map.Style?.Wall?.Kind) != WallKinds.Open;

    public bool CanAddWindow(int partition) => NewWindowType != null && Parts[partition].Wall is not { IsSet: true, Value: null };

    /// <summary>半透明な壁にできる辺か（壁があり、まだ窓が無い）</summary>
    public bool CanFillWindow(string edge) => CanAddWindow(edge) && WindowItems.All(w => !Names.Same(w.Edge ?? "", edge));

    public bool CanFillWindow(int partition) => CanAddWindow(partition) && WindowsOf(partition).Count == 0;

    /// <summary>半透明な壁の窓の種類: この建物の半透明な壁と同じ物。無ければ、新しい窓と同じ</summary>
    string? FullWindowType => WindowItems.Concat(Parts.SelectMany(p => p.Windows ?? new())).LastOrDefault(w => w.Full == true)?.Type ?? NewWindowType;

    /// <summary>辺の壁の全体を、窓にする（半透明な壁）</summary>
    public void FillWindow(IEnumerable<string> edges)
    {
        var ops = edges.Where(CanFillWindow).Select(e => Op("window.add", ("set", Of(("type", FullWindowType), ("full", true), ("edge", edit.V(e)))))).ToArray();
        if (ops.Length > 0 && edit.Apply(UiText.T("window.full.add"), ops) != null) SelectWindow(null, WindowItems.Count - 1);
    }

    /// <summary>領域の境界の壁の全体を、窓にする</summary>
    public void FillWindow(int partition)
    {
        if (CanFillWindow(partition) && edit.Apply(UiText.T("window.full.add"), OnPartition(Op("window.add", ("set", Of(("type", FullWindowType), ("full", true)))), partition)) != null) SelectWindow(partition, 0);
    }

    /// <summary>辺の始点から at の所（null なら真ん中）に、窓を追加して選ぶ。辺からはみ出さない所に寄せる</summary>
    public void AddWindow(string edge, double? at = null)
    {
        if (CanAddWindow(edge)) AddWindow(null, new WallWindow { Edge = edge, Type = NewWindowType }, at);
    }

    /// <summary>領域の境界の壁に、窓を追加して選ぶ</summary>
    public void AddWindow(int partition, double? at = null)
    {
        if (CanAddWindow(partition)) AddWindow(partition, new WallWindow { Type = NewWindowType }, at);
    }

    void AddWindow(int? partition, WallWindow w, double? at)
    {
        double pos = ClampWindowAt(w, at ?? Polyline.Length(WindowLine(partition, w)) / 2, PointSnap.Grid, partition: partition);
        var set = Of(("type", w.Type), ("at", pos));
        if (w.Edge != null) set["edge"] = edit.V(w.Edge);
        if (edit.Apply(UiText.T("window.add"), OnPartition(Op("window.add", ("set", set)), partition)) != null) SelectWindow(partition, WindowsOf(partition).Count - 1);
    }
}
