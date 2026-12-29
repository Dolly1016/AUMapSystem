using AUMapSystem.Core;
using AUMapSystem.Geometry;

namespace AUMapSystem.Editor;

/// <summary>概形の辺にかかる装飾の種類</summary>
public enum FeatureKind
{
    /// <summary>辺の曲線（頂点の edge.curve）。番号は頂点の番号</summary>
    Curve,
    /// <summary>辺の壁の高さ（edge.wallHeight）。番号は頂点の番号</summary>
    WallHeight,
    /// <summary>辺の壁の作り（edge.wallKind）。番号は頂点の番号</summary>
    WallKind,
    /// <summary>辺の壁の厚さ（edge.wallThickness）。番号は頂点の番号</summary>
    WallThickness,
    /// <summary>辺の壁を内壁・外壁のどちらとして描くか（edge.wallFace）。番号は頂点の番号</summary>
    WallFace,
    /// <summary>壁なしの辺の柵（edge.railing）。番号は頂点の番号</summary>
    Railing,
    /// <summary>壁なしの辺の床の縁（edge.floorRim）。番号は頂点の番号</summary>
    FloorRim,
    /// <summary>外壁の作りの上書き（outline.wallOverrides）。番号はその並びの番号</summary>
    WallOverride,
    /// <summary>柱（interior.pillars）。独立した柱は、かかる辺が無い</summary>
    Pillar,
    /// <summary>壁の影（walls.shading）。番号はその並びの番号</summary>
    Shading,
    /// <summary>ドア（doors）。番号はその並びの番号</summary>
    Door,
    /// <summary>窓（windows）。番号はその並びの番号</summary>
    Window,
    /// <summary>曲線の天井（ceilings）。番号はその並びの番号</summary>
    Ceiling,
}

/// <summary>概形の辺にかかる装飾 1 つ。Edges はかかる辺（辺の始点の頂点の ID。輪郭の向きに並ぶ）</summary>
public sealed record ShapeFeature(FeatureKind Kind, int Index, string Label, IReadOnlyList<string> Edges)
{
    /// <summary>辺の装飾（曲線・壁の設定・柵・床の縁）か。これらは辺を選んで変える</summary>
    public bool IsEdgeProperty => Kind is FeatureKind.Curve or FeatureKind.WallHeight or FeatureKind.WallKind or FeatureKind.WallThickness or FeatureKind.WallFace or FeatureKind.Railing or FeatureKind.FloorRim;
}

/// <summary>
/// 概形の辺にかかる装飾の一覧と、ドアを置ける範囲・新しい曲線。装飾は種類ごとに、データに書いた順に並べる。
/// 辺の装飾（曲線・壁の高さ・壁の作り）は 1 本の辺に、上書き・ドアは 1 本の辺に、壁沿いの柱・壁の影は頂点 from から to までの続いた辺にかかる
/// </summary>
public static class ShapeFeatures
{
    public static string KindName(FeatureKind k) => k switch
    {
        FeatureKind.Curve => UiText.T("ShapeFeatures.KindName.1"),
        FeatureKind.WallHeight => UiText.T("ShapeFeatures.KindName.2"),
        FeatureKind.WallKind => UiText.T("ShapeFeatures.KindName.3"),
        FeatureKind.WallThickness => UiText.T("edge.wallThickness"),
        FeatureKind.WallFace => UiText.T("edge.wallFace"),
        FeatureKind.Railing => UiText.T("edge.railing"),
        FeatureKind.FloorRim => UiText.T("edge.floorRim"),
        FeatureKind.WallOverride => UiText.T("ShapeFeatures.KindName.4"),
        FeatureKind.Pillar => UiText.T("ShapeFeatures.KindName.5"),
        FeatureKind.Shading => UiText.T("ShapeFeatures.KindName.6"),
        FeatureKind.Door => UiText.T("ShapeFeatures.KindName.7"),
        FeatureKind.Window => UiText.T("asset.kind.window"),
        FeatureKind.Ceiling => UiText.T("ceiling"),
        _ => k.ToString(),
    };

    /// <summary>壁の見た目の名前</summary>
    public static string WallKindName(string? kind) => UiText.T(kind switch
    {
        WallKinds.Embedded => "BuildingEditPanel.ShowEdges.38",
        WallKinds.Line => "wallKind.line",
        WallKinds.Open => "wallKind.open",
        _ => "BuildingEditPanel.ShowEdges.37",
    });

    /// <summary>壁を描く側の名前（内壁・外壁）</summary>
    public static string WallFaceName(string face) => UiText.T(face == WallFaces.Outer ? "edge.wallFace.outer" : "edge.wallFace.inner");

    static VertexOutline Outline(Building b) => b.Outline.AsVertices() ?? throw new InvalidOperationException(UiText.T("ShapeFeatures.Outline.1"));

    static string N(double v) => Math.Round(v, 4).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>今の装飾をすべて、種類の順に並べる</summary>
    /// <remarks>project を渡すと、柱の種類を表示名で書く（参照「パック/UID」のままにしない）</remarks>
    public static List<ShapeFeature> List(Building b, MapProject? project = null)
    {
        var vo = Outline(b);
        var vs = vo.Vertices;
        int n = vs.Count;
        string L(int i) => Named.VertexLabel(vo, vs[i]);
        string LId(string id) => Named.VertexLabel(b, id);
        string Next(int i) => L((i + 1) % n);
        var outp = new List<ShapeFeature>();
        for (int i = 0; i < n; i++)
            if (vs[i].Edge?.Curve is { } c)
                outp.Add(new(FeatureKind.Curve, i, $"{L(i)} → {Next(i)}　{CurveName(c)}", new[] { vs[i].Id }));
        for (int i = 0; i < n; i++)
            if (vs[i].Edge?.WallHeight is { } h)
                outp.Add(new(FeatureKind.WallHeight, i, UiText.T("ShapeFeatures.List.1", new { i = L(i), i2 = Next(i), h = N(h) }), new[] { vs[i].Id }));
        for (int i = 0; i < n; i++)
            if (vs[i].Edge?.WallKind is { } k)
                outp.Add(new(FeatureKind.WallKind, i, $"{L(i)} → {Next(i)}　{WallKindName(k)}", new[] { vs[i].Id }));
        for (int i = 0; i < n; i++)
            if (vs[i].Edge?.WallThickness is { } t)
                outp.Add(new(FeatureKind.WallThickness, i, UiText.T("ShapeFeatures.List.thickness", new { i = L(i), i2 = Next(i), value = N(t) }), new[] { vs[i].Id }));
        for (int i = 0; i < n; i++)
            if (vs[i].Edge?.WallFace is { } face)
                outp.Add(new(FeatureKind.WallFace, i, $"{L(i)} → {Next(i)}　{WallFaceName(face)}", new[] { vs[i].Id }));
        for (int i = 0; i < n; i++)
            if (vs[i].Edge?.Railing is { } rail)
                outp.Add(new(FeatureKind.Railing, i, $"{L(i)} → {Next(i)}　{(project != null ? AssetCatalog.Label(project, rail.Type) : rail.Type)}", new[] { vs[i].Id }));
        for (int i = 0; i < n; i++)
            if (vs[i].Edge?.FloorRim is { } written)
            {
                var rim = project != null ? FloorRimStyle.Of(project, written) : new FloorRimStyle(written.Width ?? 0, written.Height ?? 0, written.Color);
                outp.Add(new(FeatureKind.FloorRim, i, UiText.T("ShapeFeatures.List.floorRim", new { i = L(i), i2 = Next(i), width = N(rim.Width), height = N(rim.Height) }), new[] { vs[i].Id }));
            }
        var ovs = vo.WallOverrides ?? new();
        for (int k = 0; k < ovs.Count; k++)
            outp.Add(new(FeatureKind.WallOverride, k, UiText.T("ShapeFeatures.List.2", new { edge = LId(ovs[k].Edge), toString = string.Join(", ", ovs[k].Range.Select(r => r.Door != null ? Named.DoorLabel(b, r.Door) : r.ToString())), kind = WallKindName(ovs[k].Kind) }),
                vs.Any(v => Names.Same(v.Id, ovs[k].Edge)) ? new[] { ovs[k].Edge } : Array.Empty<string>()));
        var pillars = b.Interior?.Pillars ?? new();
        string PillarName(Pillar p) => p.Type is { } type ? project != null ? AssetCatalog.Label(project, type) : type : UiText.T("BuildingEditPanel.ShowPillar.8");
        for (int k = 0; k < pillars.Count; k++)
            if (pillars[k].Edge is { } on)
                outp.Add(new(FeatureKind.Pillar, k, vs.FindIndex(v => Names.Same(v.Id, on)) is >= 0 and var i ? $"{L(i)} → {Next(i)}　{PillarName(pillars[k])} × {pillars[k].Positions?.Count ?? 0}" : LId(on), vs.Any(v => Names.Same(v.Id, on)) ? [on] : []));
            else if (pillars[k].At is { } at)
                outp.Add(new(FeatureKind.Pillar, k, $"({N(at.X)}, {N(at.Y)})　{PillarName(pillars[k])}", []));
            else if (pillars[k].Along is { } al)
                outp.Add(new(FeatureKind.Pillar, k, UiText.T("ShapeFeatures.List.4", new { from = LId(al.From), to = LId(al.To), type = pillars[k].Type is { } pt ? (project != null ? AssetCatalog.Label(project, pt) : pt) : UiText.T("ShapeFeatures.List.3"), kCount = pillars[k].Count ?? 1 }), SpanEdges(b, al.From, al.To)));
        var shading = b.Walls?.Shading ?? new();
        for (int k = 0; k < shading.Count; k++)
            outp.Add(new(FeatureKind.Shading, k, $"{LId(shading[k].Along.From)} → {LId(shading[k].Along.To)}　{string.Join("、", shading[k].Set.Select(kv => $"{kv.Key}={kv.Value}"))}",
                SpanEdges(b, shading[k].Along.From, shading[k].Along.To)));
        var doors = b.Doors ?? new();
        for (int k = 0; k < doors.Count; k++)
            outp.Add(new(FeatureKind.Door, k, UiText.T(doors[k].Doorless == true ? "opening.label" : "ShapeFeatures.List.6", new { displayName = doors[k].DisplayName, edge = LId(doors[k].Edge), at = N(doors[k].At) }),
                vs.Any(v => Names.Same(v.Id, doors[k].Edge)) ? new[] { doors[k].Edge } : Array.Empty<string>()));
        var windows = b.Windows ?? new();
        for (int k = 0; k < windows.Count; k++)
        {
            int i = vs.FindIndex(v => Names.Same(v.Id, windows[k].Edge ?? ""));
            var name = windows[k].Type is { } type ? project != null ? AssetCatalog.Label(project, type) : type : "";
            outp.Add(new(FeatureKind.Window, k, i < 0 ? LId(windows[k].Edge ?? "") : $"{L(i)} → {Next(i)}　{(windows[k].At is { } at && !windows[k].Spread ? N(at) + "　" : "")}{name}{((windows[k].Positions?.Count ?? windows[k].Count ?? 1) is > 1 and var many ? $" × {many}" : "")}", i < 0 ? [] : [vs[i].Id]));
        }
        var ceilings = b.Ceilings ?? new();
        for (int k = 0; k < ceilings.Count; k++)
        {
            var c = ceilings[k];
            var face = (c.Window ?? c.Pattern) is { } used ? project != null ? AssetCatalog.Label(project, used) : used : UiText.T("ceiling.face.whole");
            outp.Add(new(FeatureKind.Ceiling, k, $"{LId(c.Along.From)} → {LId(c.Along.To)}　{face}", SpanEdges(b, c.Along.From, c.Along.To)));
        }
        return outp;
    }

    public static string CurveName(Curve? c) =>
        c == null ? UiText.T("ShapeFeatures.CurveName.1") : c.Bezier != null ? UiText.T("ShapeFeatures.CurveName.2", new { bezierCount = c.Bezier.Count }) : c.Arc != null ? UiText.T("ShapeFeatures.CurveName.3") : c.Circle != null ? UiText.T("ShapeFeatures.CurveName.4") : UiText.T("ShapeFeatures.KindName.1");

    /// <summary>
    /// 頂点 from から、輪郭の向きに頂点 to までの辺（壁沿いの柱・壁の影の区間と同じ数え方）。from と to が同じなら、輪郭の全周。
    /// 頂点が無ければ空
    /// </summary>
    public static List<string> SpanEdges(Building b, string from, string to)
    {
        var vs = Outline(b).Vertices;
        int n = vs.Count;
        int i = vs.FindIndex(v => Names.Same(v.Id, from)), j = vs.FindIndex(v => Names.Same(v.Id, to));
        if (i < 0 || j < 0) return new();
        int count = ((j - i) % n + n) % n;
        if (count == 0) count = n;
        return Enumerable.Range(0, count).Select(k => vs[(i + k) % n].Id).ToList();
    }

    /// <summary>範囲の端を読む: 数なら割合、そうでなければドアの名前</summary>
    public static RangePoint ParseRangePoint(string text) =>
        double.TryParse(text.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f)
            ? RangePoint.Of(f) : RangePoint.OfDoor(text.Trim());

    /// <summary>「次元=値、次元=値」を読む（区切りは 、 か ,）。読めない所は飛ばす</summary>
    public static Dictionary<string, string> ParseSet(string text) =>
        text.Split(new[] { ',', '、' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Split('=', 2, StringSplitOptions.TrimEntries)).Where(p => p.Length == 2 && p[0] != "" && p[1] != "")
            .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.Last()[1]);

    // ---------------------------------------------------------------- ドア

    /// <summary>ドアの幅（生成と同じ）</summary>
    public static double DoorWidth(MapProject p, Door d, bool horizontal) => MapLayout.DoorWidth(p, d, horizontal);

    /// <summary>
    /// ドア d を辺 edge に置ける位置（辺の始点からの、ドアの中心の距離）の範囲: ドアが辺からはみ出さない [幅/2, 辺の長さ − 幅/2]。
    /// 辺がドアより短ければ、真ん中だけ。辺が無い・曲線なら null
    /// </summary>
    public static (double Min, double Max, double Length)? DoorRange(MapProject p, Building b, Door d, string? edge = null)
    {
        var vs = Outline(b).Vertices;
        int i = vs.FindIndex(v => Names.Same(v.Id, edge ?? d.Edge));
        if (i < 0 || vs[i].Edge?.Curve != null) return null;
        var a = vs[i].At; var c = vs[(i + 1) % vs.Count].At;
        double len = Math.Sqrt((c.X - a.X) * (c.X - a.X) + (c.Y - a.Y) * (c.Y - a.Y));
        double half = DoorWidth(p, d, Math.Abs(c.X - a.X) >= Math.Abs(c.Y - a.Y)) / 2;
        return len >= 2 * half ? (Math.Round(half, 4), Math.Round(len - half, 4), len) : (len / 2, len / 2, len);
    }

    /// <summary>at をドア d の置ける範囲に収める（step があれば、その刻みに丸める。範囲の端はそのまま）</summary>
    public static double ClampDoorAt(MapProject p, Building b, Door d, double at, double step = 0, string? edge = null)
    {
        if (step > 0) at = Math.Round(at / step) * step;
        if (DoorRange(p, b, d, edge) is { } r) at = Math.Clamp(at, r.Min, r.Max);
        return Math.Round(at, 4);
    }

    // ---------------------------------------------------------------- 曲線

    /// <summary>辺 i を kind の形（"line" / "bezier" / "arc" / "circle"）にするときの、始めの曲線。辺の外側へ、辺の長さの 2 割ふくらませる</summary>
    public static Curve? NewCurve(VertexOutline outline, int i, string kind)
    {
        var vs = outline.Vertices;
        var a = vs[i].At; var c = vs[(i + 1) % vs.Count].At;
        // 外向きの法線（輪郭が左回りなら、辺の右側が外）
        bool ccw = Curves.IsCcw(vs.Select(v => v.At).ToList());
        double dx = c.X - a.X, dy = c.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
        double nx = ccw ? dy / len : -dy / len, ny = ccw ? -dx / len : dx / len;
        RoomPoint P(double t, double bulge) => new(Math.Round(a.X + dx * t + nx * len * bulge, 4), Math.Round(a.Y + dy * t + ny * len * bulge, 4));
        return kind switch
        {
            "bezier" => new Curve { Bezier = [P(1.0 / 3, 0.25), P(2.0 / 3, 0.25)] },
            "arc" => new Curve { Arc = P(0.5, 0.2) },
            "circle" => new Curve { Circle = new CircleCurve { Fraction = 0.5 } },
            _ => null,
        };
    }

    // ---------------------------------------------------------------- 続いた辺

    /// <summary>
    /// 頂点 from からの辺から、頂点 to からの辺までの、続いた辺（輪郭の向きに並べた、辺の始点の頂点の ID）。
    /// 輪郭は輪なので、2 つの回り方のうち、辺の少ない方を選ぶ（同じなら輪郭の向き）
    /// </summary>
    public static List<string> EdgeRange(Building b, string from, string to)
    {
        var vs = Outline(b).Vertices;
        int n = vs.Count;
        int i = vs.FindIndex(v => Names.Same(v.Id, from)), j = vs.FindIndex(v => Names.Same(v.Id, to));
        int fwd = ((j - i) % n + n) % n, back = ((i - j) % n + n) % n;
        var (start, count) = fwd <= back ? (i, fwd) : (j, back);
        return Enumerable.Range(0, count + 1).Select(k => vs[(start + k) % n].Id).ToList();
    }
}
