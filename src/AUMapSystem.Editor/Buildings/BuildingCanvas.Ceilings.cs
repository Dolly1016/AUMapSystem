using System.Text.Json.Nodes;
using Point = Avalonia.Point;
using Avalonia.Input;
using Avalonia.Media;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using static AUMapSystem.Editor.Ops;

namespace AUMapSystem.Editor;

/// <summary>概形のモードの、曲線の天井の表示・選択・追加と、天井の線の編集</summary>
public sealed partial class BuildingCanvas
{
    static readonly IBrush CeilingBrush = Color(190, 160, 255, 230);

    List<WallCeiling> CeilingItems => B.Ceilings ?? new();
    CeilingLines? FrameOf(int index) => CeilingLines.Of(edit.Outline, CeilingItems[index].Along) is { } frame && CeilingItems[index].Line.Count > 1 ? frame : null;

    /// <summary>選んだ天井の、選んだ点</summary>
    public int? SelectedCeilingPoint { get; private set; }

    int? SelectedCeiling => SelectedFeature is (FeatureKind.Ceiling, var k) ? k : null;

    public void SelectCeiling(int index, int? point = null) => Select(() => (SelectedFeature, SelectedCeilingPoint) = ((FeatureKind.Ceiling, index), point));

    void DrawCeilings(DrawingContext ctx)
    {
        for (int k = 0; k < CeilingItems.Count; k++)
        {
            if (FrameOf(k) is not { } frame) continue;
            var c = CeilingItems[k];
            bool selected = SelectedCeiling == k;
            Draw(ctx, new Pen(selected ? Sel : CeilingBrush, selected ? 3 : 2), frame.Line(c, Tolerance));
            if (!selected) continue;
            foreach (var (from, to) in new[] { (frame.Left, frame.End(c, 0)), (frame.Right, frame.End(c, c.Line.Count - 1)) }) Draw(ctx, new Pen(Sel, 1, DashStyle.Dash), [from, to]);
            for (int i = 0; i + 1 < c.Line.Count; i++)
            {
                var hs = Handles(frame, c, i);
                if (hs.Count > 0) Draw(ctx, new Pen(Sel, 1, DashStyle.Dash), [frame.End(c, i), .. hs, frame.End(c, i + 1)]);
                foreach (var h in hs) ctx.DrawEllipse(Knob, new Pen(Sel, 2), ToScreen(h), 5, 5);
                EditHandles.Midpoint(ctx, ToScreen(CeilingMiddle(frame, c, i)));
            }
            for (int i = 0; i < c.Line.Count; i++) EditHandles.Vertex(ctx, ToScreen(frame.End(c, i)), SelectedCeilingPoint == i);
        }
    }

    static List<RoomPoint> Handles(CeilingLines frame, WallCeiling c, int i) => frame.CurveAt(c, i) switch { { Bezier: { } z } => z, { Arc: { } a } => [a], _ => [] };

    RoomPoint CeilingMiddle(CeilingLines frame, WallCeiling c, int i) => frame.Part(c, i, Tolerance) is var line && Polyline.PointAt(line, Polyline.Length(line) / 2) is { } p ? p : default;

    bool Near(RoomPoint p, Point screen) => EditHandles.Dist(ToScreen(p), screen) <= EditHandles.HitRadius;

    /// <summary>天井の線を押した: 選んだ天井の点・制御点・真ん中の印、または、ほかの天井の線</summary>
    bool PressCeiling(Point screen)
    {
        if (SelectedCeiling is { } k && FrameOf(k) is { } frame)
        {
            var c = CeilingItems[k];
            for (int i = 0; i < c.Line.Count; i++)
                if (Near(frame.End(c, i), screen)) { SelectCeiling(k, i); DragCeiling(k, c, i, at => c.Line[i] with { At = at }); return true; }
            for (int i = 0; i + 1 < c.Line.Count; i++)
            {
                var hs = Handles(frame, c, i);
                for (int h = 0; h < hs.Count; h++)
                {
                    if (!Near(hs[h], screen)) continue;
                    var curve = c.Line[i].Curve!;
                    int handle = h;
                    SelectCeiling(k);
                    DragCeiling(k, c, i, at => c.Line[i] with { Curve = curve.Bezier is { } z ? curve with { Bezier = z.Select((q, j) => j == handle ? at : q).ToList() } : curve with { Arc = at } });
                    return true;
                }
                if (!Near(CeilingMiddle(frame, c, i), screen)) continue;
                SelectCeiling(k);
                var split = c with { Line = frame.Split(c, i, Tolerance) };
                DragCeiling(k, split, i + 1, at => split.Line[i + 1] with { At = at });
                drag!.Label = UiText.T("ceiling.point.add");
                return true;
            }
        }
        if (HitCeiling(screen) is not { } hit) return false;
        SelectCeiling(hit);
        return true;
    }

    int? HitCeiling(Point screen)
    {
        for (int k = 0; k < CeilingItems.Count; k++)
            if (FrameOf(k) is { } frame && Distance(screen, frame.Line(CeilingItems[k], Tolerance)) <= EditHandles.HitRadius) return k;
        return null;
    }

    /// <summary>線の点 i をドラッグする。端の点は、上下だけ。続く点の x を越えない</summary>
    void DragCeiling(int index, WallCeiling c, int i, Func<RoomPoint, LinePoint> moved)
    {
        var frame = FrameOf(index)!;
        bool point = moved(new(0.123, 0)).At.X == 0.123;
        drag = new DragAction
        {
            Label = UiText.T("ceiling.point.move"),
            Move = Snapped(at =>
            {
                var q = frame.Local(at);
                double lo = i == 0 ? 0 : c.Line[i - 1].At.X, hi = i + 1 < c.Line.Count ? c.Line[i + 1].At.X : 1;
                q = point ? new(i == 0 ? 0 : i == c.Line.Count - 1 ? 1 : Math.Clamp(q.X, lo, hi), Math.Max(0, q.Y)) : new(Math.Clamp(q.X, c.Line[i].At.X, c.Line[i + 1].At.X), Math.Max(0, q.Y));
                return SetLine(index, c.Line.Select((p, j) => j == i ? moved(q) : p));
            }, () => new()),
            Shown = () => { if (point) SelectedCeilingPoint = i; },
        };
    }

    internal static JsonObject SetCeiling(int index, params (string, JsonNode?)[] set) => Op("ceiling.set", ("index", index), ("set", Of(set)));
    internal static JsonObject SetLine(int index, IEnumerable<LinePoint> line) => SetCeiling(index, ("line", Value(line.ToList())));

    /// <summary>選んだ点の次の線の形を変える（kind: line・bezier・arc）</summary>
    internal void CurveCeiling(int index, int i, string kind)
    {
        var c = CeilingItems[index];
        var (a, b) = (c.Line[i].At, c.Line[i + 1].At);
        RoomPoint At(double t, double up) => new(a.X + (b.X - a.X) * t, Math.Round(a.Y + (b.Y - a.Y) * t + up, 4));
        double rise = Math.Round((b.X - a.X) * FrameOf(index)!.Width * 0.2, 2);
        Curve? curve = kind switch { "bezier" => new() { Bezier = [At(0.3, rise), At(0.7, rise)] }, "arc" => new() { Arc = At(0.5, rise) }, _ => null };
        edit.Apply(UiText.T("op.label.setCeiling"), SetLine(index, c.Line.Select((p, j) => j == i ? p with { Curve = curve } : p)));
    }

    /// <summary>選んだ点を消す。端の点と、2 点だけの線の点は消せない</summary>
    internal bool CanRemoveCeilingPoint => SelectedCeiling is { } k && SelectedCeilingPoint is > 0 and var i && i < CeilingItems[k].Line.Count - 1;

    internal static List<LinePoint> Without(WallCeiling c, int point) => c.Line.Where((_, j) => j != point).Select((p, j) => j == point - 1 ? p with { Curve = null } : p).ToList();

    /// <summary>曲線の天井を付けられる範囲か: 部屋の中に正面が見える、壁のある続いた辺で、ドアも、ほかの曲線の天井も無い</summary>
    public bool CanAddCeiling(IReadOnlyList<int> range)
    {
        if (range.Count == 0 || range.Count >= Vertices.Count || range.Zip(range.Skip(1)).Any(p => p.Second != (p.First + 1) % Vertices.Count)) return false;
        if (CeilingLines.Of(edit.Outline, Span(range)) == null) return false;
        var taken = CeilingItems.SelectMany(c => CeilingLines.Of(edit.Outline, c.Along)?.Edges ?? []).ToHashSet();
        return range.Any(i => UsualWallFace(i) is WallFaces.Inner or null)
            && range.All(i => !taken.Contains(i) && (Vertices[i].Edge?.WallKind ?? B.Walls?.Kind ?? edit.Project.Map.Style?.Wall?.Kind) != WallKinds.Open && (B.Doors ?? new()).All(d => !Names.Same(d.Edge, Vertices[i].Id)));
    }

    VertexSpan Span(IReadOnlyList<int> range) => new() { From = Vertices[range[0]].Id, To = Vertices[(range[^1] + 1) % Vertices.Count].Id };

    public void AddCeiling(IReadOnlyList<int> range)
    {
        if (!CanAddCeiling(range)) return;
        if (edit.Apply(UiText.T("ceiling.add"), Op("ceiling.add", ("set", Of(("along", Of(("from", $"#{range[0]}"), ("to", $"#{(range[^1] + 1) % Vertices.Count}"))))))) != null) SelectCeiling(CeilingItems.Count - 1);
    }
}
