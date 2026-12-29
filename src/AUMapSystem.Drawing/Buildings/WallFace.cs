using AUMapSystem.Core;
using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>外周の壁の、見える壁面 1 枚</summary>
/// <param name="South">南を向く壁面（部屋の外の側）。そうでなければ、部屋の中に見える北の壁面</param>
/// <param name="Outer">外壁として描くか。辺の設定（edge.wallFace）が無ければ South と同じ</param>
/// <param name="Region">壁のパターンを決める領域の設定（内側の、一番近い領域）</param>
/// <param name="Pattern">使うパターンの参照。同じなら、同じ見た目の壁</param>
public sealed record WallFace(Shapes.Face Shape, bool South, bool Outer, double Height, RegionItem? Region, string Pattern)
{
    /// <summary>曲線の天井まで伸ばした壁面（ほかの建物の壁面とは続けない）</summary>
    public bool Raised { get; init; }
    double Slope => (Shape.B.Y - Shape.A.Y) / (Shape.B.X - Shape.A.X);
    /// <summary>x での足元の y（端の外は、延長した所）</summary>
    double Foot(double x) => Shape.A.Y + (x - Shape.A.X) * Slope - (South ? Height : 0);
    double MinX => Math.Min(Shape.A.X, Shape.B.X);
    double MaxX => Math.Max(Shape.A.X, Shape.B.X);

    /// <summary>外壁のパターンが無いときに、内壁のパターンを暗くして使う印（後ろに、内壁のパターンの参照が続く）</summary>
    internal const string Dark = "dark:";
    /// <summary>Dark の壁の明るさ</summary>
    internal const float DarkLight = 0.7f;

    /// <summary>壁のパターンの参照: 領域の設定 → 建物・テーマ → 外壁は、内壁を暗くした物（Dark）。無ければ空</summary>
    internal static string PatternOf(MapProject project, Building b, RegionItem? region, bool outer)
    {
        var inner = AssetThemes.InnerWallOf(project, b);
        if (!outer) return region?.Walls?.Pattern ?? inner ?? "";
        return region?.Walls?.Exterior ?? (b.Walls?.Exterior is { IsSet: true } own ? own.Value : AssetThemes.OuterWallOf(project, b)) ?? Dark + inner;
    }

    public static List<WallFace> Of(MapProject project, Building b, RoomBuildResult r)
    {
        WallFace Make(Shapes.Face f, bool south)
        {
            bool isOuter = r.ChangedFaces.Contains(f) ? !south : south;
            double y = (f.A.Y + f.B.Y) / 2 + (south ? r.EdgeThickness(f.A, f.B) + 0.1 : -0.1);
            var region = r.RegionNear((f.A.X + f.B.X) / 2, y);
            return new(f, south, isOuter, r.EdgeHeight(f.A, f.B), region, PatternOf(project, b, region, isOuter)) { Raised = !south && r.Ceilings.Any(c => c.Ceiling.Whole && c.Covers(f)) };
        }
        return [.. r.ExteriorFaces.Select(f => Make(f, true)), .. r.InnerFaces.Select(f => Make(f, false))];
    }

    /// <summary>辺の設定が途中で変わる壁面を、変わる頂点で分ける</summary>
    /// <param name="change">辺の線分の壁面を、もとと逆の側として描くか</param>
    internal static (List<Shapes.Face> Faces, List<Shapes.Face> Changed) Split(List<Shapes.Face> faces, bool south, IReadOnlyList<EdgeSegment> edges, Func<EdgeSegment, bool> change)
    {
        var facing = edges.Where(e => !e.Open && (south ? e.Ny < -0.02 : e.Ny > 0.02)).ToList();
        if (!facing.Any(change)) return (faces, []);
        bool Changed(Coordinate a, Coordinate b)
        {
            var mid = Shapes.F.CreatePoint(new Coordinate((a.X + b.X) / 2, (a.Y + b.Y) / 2));
            return change(facing.MinBy(e => e.Base.Distance(mid))!);
        }
        var cuts = facing.SelectMany(e => facing.Where(n => n.A.Distance(e.B) < 1e-6 && change(n) != change(e)).Select(n => n.A.X)).ToList();
        var (all, changed) = (new List<Shapes.Face>(), new List<Shapes.Face>());
        foreach (var f in faces)
        {
            double dx = f.B.X - f.A.X, dy = f.B.Y - f.A.Y, off = south ? f.Quad.EnvelopeInternal.MinY - Math.Min(f.A.Y, f.B.Y) : f.Quad.EnvelopeInternal.MaxY - Math.Max(f.A.Y, f.B.Y);
            var at = cuts.Select(x => (x - f.A.X) / dx).Where(t => t > 1e-6 && t < 1 - 1e-6).Order().Prepend(0).Append(1).ToList();
            Coordinate P(double t) => t == 0 ? f.A : t == 1 ? f.B : new(f.A.X + dx * t, f.A.Y + dy * t);
            for (int i = 0; i + 1 < at.Count; i++)
            {
                var (a, b) = (P(at[i]), P(at[i + 1]));
                var part = at.Count == 2 ? f : new Shapes.Face(Shapes.Quad(a, b, new(b.X, b.Y + off), new(a.X, a.Y + off)), a, b);
                all.Add(part);
                if (Changed(a, b)) changed.Add(part);
            }
        }
        return (all, changed);
    }

    /// <summary>ほかの建物の壁面と、同じ高さの同じ面の上で、同じ見た目のまま続いているか。続いていれば、重なる区間（端で接するだけなら幅 0）</summary>
    internal (double From, double To)? Meets(WallFace o)
    {
        const double near = 1e-4;
        if (Raised || o.Raised || South == o.South || Outer != o.Outer || Pattern != o.Pattern || Math.Abs(Height - o.Height) > near) return null;
        double lo = Math.Max(MinX, o.MinX), hi = Math.Min(MaxX, o.MaxX);
        if (hi - lo < -near || Math.Abs(Slope - o.Slope) > near || Math.Abs(Foot(lo) - o.Foot(lo)) > near || Math.Abs(Foot(hi) - o.Foot(hi)) > near) return null;
        return (lo, Math.Max(lo, hi));
    }

    internal G Strip(double from, double to) => Shapes.Quad(new(from, Foot(from)), new(to, Foot(to)), new(to, Foot(to) + Height), new(from, Foot(from) + Height));

    /// <summary>2 枚の壁面の端のうち、もう 1 枚の壁面へ続く所（縁の線を引かない所）</summary>
    internal IEnumerable<G> Seams(WallFace o)
    {
        const double near = 1e-4;
        double min = Math.Min(MinX, o.MinX), max = Math.Max(MaxX, o.MaxX);
        foreach (var x in new[] { MinX, MaxX, o.MinX, o.MaxX })
            if (x > min + near && x < max - near) yield return Shapes.Box(x - near, Foot(x), x + near, Foot(x) + Height);
    }
}

/// <summary>
/// ほかの建物の壁面と続く所。既定では内壁と外壁は続かないので、辺の設定で描く側をそろえた所にだけできる。
/// 重なる所は、部屋の中に見える壁面の建物が、相手の壁面の続きとして描く
/// </summary>
public sealed class WallJoins
{
    /// <summary>部屋の中に見える壁面 Mine のうち、相手の外の壁面 Other の続きとして描く所</summary>
    public sealed record Part(WallFace Mine, WallFace Other, RoomBuildResult Room, G Area);

    public List<Part> Parts { get; } = new();
    /// <summary>この建物の外の壁面のうち、相手が続きを描く所。From〜To は区間</summary>
    public List<(G Area, G Inside)> Covered { get; } = new();
    /// <summary>縁の線を引かない、つなぎ目</summary>
    public G Seams { get; private set; } = Shapes.Empty;
    /// <summary>相手の壁面からはみ出した所の、パターンの始まりを合わせる相手</summary>
    public Dictionary<Shapes.Face, (WallFace Other, RoomBuildResult Room)> Follow { get; } = new();

    public static WallJoins? Of(RoomBuildResult r, IReadOnlyList<RoomBuildResult> others)
    {
        if (r.ChangedFaces.Count == 0 && others.All(o => o.ChangedFaces.Count == 0)) return null;
        var joins = new WallJoins();
        var seams = new List<G>();
        double margin = 2 / r.Ppu;   // 画素の途中で切れる所に隙間ができないように、相手の下まで描く幅
        foreach (var room in others)
            foreach (var mine in r.WallFaces)
                foreach (var other in room.WallFaces)
                {
                    if (r.GlassFaces.Contains(mine.Shape) || room.GlassFaces.Contains(other.Shape) || mine.Meets(other) is not var (from, to)) continue;
                    seams.AddRange(mine.Seams(other));
                    if (!mine.South) joins.Follow.TryAdd(mine.Shape, (other, room));
                    if (to - from < 1e-4) continue;
                    var (inside, outside) = mine.South ? (room, r) : (r, room);
                    var area = mine.Strip(from, to).Difference(Shapes.Union([inside.O, outside.O, outside.Bfull, outside.HiddenFaces, .. inside.Pillars.Select(p => p.V), .. inside.ThinWalls.Select(w => w.V)]));
                    if (area.IsEmpty) continue;
                    if (!mine.South) joins.Parts.Add(new(mine, other, room, area));
                    else joins.Covered.Add((area, to - from > 2 * margin ? mine.Strip(from + margin, to - margin) : Shapes.Empty));
                }
        if (seams.Count > 0) joins.Seams = Shapes.Union(seams);
        return seams.Count == 0 && joins.Parts.Count == 0 && joins.Covered.Count == 0 ? null : joins;
    }

    /// <summary>キャッシュの鍵</summary>
    public string Key => Seams.ToText() + "|" + string.Join(";", Covered.Select(c => c.Area.ToText())) + "|" + string.Join(";", Parts.Select(p => p.Area.ToText()))
        + "|" + string.Join(";", Follow.Values.Select(f => f.Room).Distinct().Select(r => string.Join(",", r.WallFaces.Select(w => $"{w.South}{w.Outer}{w.Pattern}{w.Shape.Quad.ToText()}")) + r.O.ToText() + r.Levels.Lower.ToText()));
}
