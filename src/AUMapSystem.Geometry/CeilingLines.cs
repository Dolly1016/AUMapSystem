using AUMapSystem.Core;

namespace AUMapSystem.Geometry;

/// <summary>天井の線の座標。線の点は、壁の左端（x = 0）と右端（x = 1）の足元からの高さで書くので、壁を動かしても伸ばしても付いてくる</summary>
/// <param name="Edges">かかる辺（始点の頂点の番号）</param>
/// <param name="Left">左端の足元（建物の座標）</param>
/// <param name="Right">右端の足元</param>
public sealed record CeilingLines(IReadOnlyList<int> Edges, RoomPoint Left, RoomPoint Right)
{
    /// <summary>頂点が見つからない・辺が 1 つも無い・左右に幅が無いなら null</summary>
    public static CeilingLines? Of(VertexOutline vo, VertexSpan along)
    {
        int Index(string id) => vo.Vertices.FindIndex(v => Names.Same(v.Id, id));
        int from = Index(along.From), to = Index(along.To), n = vo.Vertices.Count;
        if (from < 0 || to < 0 || from == to) return null;
        var (a, b) = (vo.Vertices[from].At, vo.Vertices[to].At);
        if (Math.Abs(a.X - b.X) < 1e-6) return null;
        var edges = Enumerable.Range(0, (to - from + n) % n).Select(k => (from + k) % n).ToList();
        return a.X < b.X ? new(edges, a, b) : new(edges, b, a);
    }

    public double Width => Right.X - Left.X;

    double Base(double t) => Left.Y + (Right.Y - Left.Y) * t;
    /// <summary>線の座標 → 建物の座標</summary>
    public RoomPoint Place(RoomPoint p) => new(Left.X + Width * p.X, Base(p.X) + p.Y);
    /// <summary>建物の座標 → 線の座標</summary>
    public RoomPoint Local(RoomPoint p) => (p.X - Left.X) / Width is var t ? new(t, p.Y - Base(t)) : default;

    /// <summary>点 i から次の点までの曲線を、建物の座標で</summary>
    public Curve? CurveAt(WallCeiling c, int i) => c.Line[i].Curve is { } curve ? curve with { Bezier = curve.Bezier?.Select(Place).ToList(), Arc = curve.Arc is { } a ? Place(a) : null } : null;

    /// <summary>点 i から次の点までの線（両端を含む。建物の座標）</summary>
    public List<RoomPoint> Part(WallCeiling c, int i, double tolerance)
    {
        return CurveLine.Of(End(c, i), CurveAt(c, i), End(c, i + 1), tolerance);
    }

    /// <summary>点 i（最初と最後の点は、x がどうでも、壁の端の真上）</summary>
    public RoomPoint End(WallCeiling c, int i) => Place(new(i == 0 ? 0 : i == c.Line.Count - 1 ? 1 : c.Line[i].At.X, c.Line[i].At.Y));

    /// <summary>天井の線全体（左から右。建物の座標）</summary>
    public List<RoomPoint> Line(WallCeiling c, double tolerance)
    {
        var all = new List<RoomPoint>();
        for (int i = 0; i + 1 < c.Line.Count; i++) all.AddRange(Part(c, i, tolerance).Skip(i == 0 ? 0 : 1));
        return all;
    }

    /// <summary>点 i と次の点の間に点を足した線。形は変わらない</summary>
    public List<LinePoint> Split(WallCeiling c, int i, double tolerance)
    {
        var made = CurveLine.Split(c.Line[i].At, c.Line[i].Curve, c.Line[i + 1].At, () => Part(c, i, tolerance), Local);
        return [.. c.Line.Take(i), c.Line[i] with { Curve = made.Before }, new LinePoint { At = made.At, Curve = made.After }, .. c.Line.Skip(i + 1)];
    }

    /// <summary>線が、左から右へだけ進むか（上に折り返す線からは、面を作れない）</summary>
    public static bool Forward(IReadOnlyList<RoomPoint> line) => line.Count > 1 && line.Zip(line.Skip(1), (a, b) => b.X - a.X).All(d => d > -1e-6);

    /// <summary>初めの形: 中央が高い、なだらかな天井。height は、いまの壁の高さ</summary>
    public List<LinePoint> Usual(double height)
    {
        double low = Math.Round(height + 0.3, 2), rise = Math.Round(Math.Clamp(Width * 0.25, 0.5, 2.5), 2);
        return
        [
            new() { At = new(0, low), Curve = new Curve { Bezier = [new(0.1, Math.Round(low + rise * 0.75, 2)), new(0.25, low + rise)] } },
            new() { At = new(0.5, low + rise), Curve = new Curve { Bezier = [new(0.75, low + rise), new(0.9, Math.Round(low + rise * 0.75, 2))] } },
            new() { At = new(1, low) },
        ];
    }

    /// <summary>左右を入れ替えた線</summary>
    public static List<LinePoint> Mirror(IReadOnlyList<LinePoint> line)
    {
        static RoomPoint M(RoomPoint p) => new(Math.Round(1 - p.X, 6), p.Y);
        return line.Select((_, k) => line.Count - 1 - k).Select(i => new LinePoint
        {
            At = M(line[i].At),
            Curve = i > 0 && line[i - 1].Curve is { } c ? c with { Bezier = c.Bezier == null ? null : c.Bezier.AsEnumerable().Reverse().Select(M).ToList(), Arc = c.Arc is { } a ? M(a) : null } : null,
        }).ToList();
    }
}
