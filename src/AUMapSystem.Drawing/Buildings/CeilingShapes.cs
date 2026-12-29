using AUMapSystem.Core;
using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>曲線の天井 1 つの形</summary>
/// <param name="Top">天井の線（左から右。x が戻らない折れ線）</param>
/// <param name="Faces">壁面の下の端（足元か、いまの壁の上端）から、天井の線まで</param>
/// <param name="Lifts">面ごとの、足元から下の端までの高さ</param>
/// <param name="Height">壁面の一番高い所の高さ。壁のパターンは、この高さに合わせる</param>
/// <param name="Ends">左端と右端: 面の下の端と、その外に続く壁</param>
sealed record CeilingShape(int Index, WallCeiling Ceiling, IReadOnlyList<int> Edges, List<Coordinate> Top, List<Shapes.Face> Faces, List<double> Lifts, double Height, double Thickness, (Coordinate At, EdgeSegment? Next)[] Ends)
{
    const double Far = 1000;

    public G Area { get; } = Shapes.Union(Faces.Select(f => (G)f.Quad));
    public bool Cap => Ceiling.Cap != false;

    static double At(IReadOnlyList<Coordinate> line, double x, bool fromLeft)
    {
        if (x < line[0].X - 1e-9) return line[0].Y;
        if (x > line[^1].X + 1e-9) return line[^1].Y;
        // 縦に切り替わる所では、面のある側の高さを使う
        int i = fromLeft ? line.ToList().FindIndex(p => p.X >= x - 1e-9) : line.ToList().FindLastIndex(p => p.X <= x + 1e-9);
        if (Math.Abs(line[i].X - x) <= 1e-9) return line[i].Y;
        var (a, b) = fromLeft ? (line[i - 1], line[i]) : (line[i], line[i + 1]);
        return a.Y + (b.Y - a.Y) * (x - a.X) / (b.X - a.X);
    }

    /// <summary>天井の線の、x0 から x1 まで</summary>
    static List<Coordinate> Part(IReadOnlyList<Coordinate> top, double x0, double x1) =>
        [new(x0, At(top, x0, false)), .. top.Where(p => p.X > x0 + 1e-9 && p.X < x1 - 1e-9), new(x1, At(top, x1, true))];

    /// <summary>天井の線の、足元の点 p の上の高さと、傾き</summary>
    public double HeightAt(Coordinate p) => At(Top, p.X, true) - p.Y;

    /// <summary>足元の点 p の上の、天井の線の外向きの法線</summary>
    public Coordinate NormalAt(Coordinate p)
    {
        const double Step = 0.02;
        double x0 = Math.Max(Top[0].X, p.X - Step), x1 = Math.Min(Top[^1].X, p.X + Step), dx = Math.Max(1e-6, x1 - x0), dy = At(Top, x1, true) - At(Top, x0, false), l = Math.Sqrt(dx * dx + dy * dy);
        return new(-dy / l, dx / l);
    }

    /// <summary>足元の線 a → b の上の、天井の線までの一番低い高さ</summary>
    public double Lowest(Coordinate a, Coordinate b)
    {
        if (a.X > b.X) (a, b) = (b, a);
        double Foot(double x) => b.X - a.X < 1e-9 ? a.Y : a.Y + (b.Y - a.Y) * (x - a.X) / (b.X - a.X);
        return Part(Top, a.X, b.X).Min(p => p.Y - Foot(p.X));
    }

    /// <summary>下の端が a → b の壁面。高さが無ければ null</summary>
    static Shapes.Face? Column(IReadOnlyList<Coordinate> top, Coordinate a, Coordinate b, double lift)
    {
        var (l, r) = a.X < b.X ? (a, b) : (b, a);
        Coordinate p = new(l.X, l.Y + lift), q = new(r.X, r.Y + lift);
        var ring = new List<(double, double)>();
        foreach (var c in new[] { p, q }.Concat(Part(top, l.X, r.X).AsEnumerable().Reverse()))
            if (ring.Count == 0 || Math.Abs(ring[^1].Item1 - c.X) + Math.Abs(ring[^1].Item2 - c.Y) > 1e-9) ring.Add((c.X, c.Y));
        if (ring.Count < 3) return null;
        var shape = Shapes.Polygon(ring);
        return shape.Area > Shapes.Eps ? new(shape, a.X < b.X ? p : q, a.X < b.X ? q : p) : null;
    }

    /// <summary>壁面 f が、この天井の下の壁か</summary>
    public bool Covers(Shapes.Face f) => Faces.Any(g => Math.Min(f.A.X, f.B.X) > Math.Min(g.A.X, g.B.X) - 1e-6 && Math.Max(f.A.X, f.B.X) < Math.Max(g.A.X, g.B.X) + 1e-6 && OnFoot(g, f.A) && OnFoot(g, f.B));
    static bool OnFoot(Shapes.Face g, Coordinate c) => Math.Abs(g.A.Y + (g.B.Y - g.A.Y) * (c.X - g.A.X) / (g.B.X - g.A.X) - c.Y) < 1e-6;

    /// <summary>足元から天井の線まで 1 枚にする壁なら、壁面 f を天井の線まで伸ばす</summary>
    public Shapes.Face Raise(Shapes.Face f) => Column(Top, f.A, f.B, 0) ?? f;

    /// <summary>面の下の端から height までの、壁の上面が見える帯</summary>
    public G Ledge(double height) => height <= 0 ? Shapes.Empty
        : Shapes.Union(Faces.Select(f => (G)Shapes.Quad(f.A, f.B, new(f.B.X, f.B.Y + height), new(f.A.X, f.A.Y + height)).Buffer(0))).Intersection(Area);

    /// <summary>窓などのために、x0 から x1 までの、天井の線の上の壁の厚みの所（線の両側へ past だけはみ出す）</summary>
    public G Rim(double x0, double x1, double past)
    {
        if (x0 > x1) (x0, x1) = (x1, x0);
        var line = Shapes.F.CreateLineString([.. Part(Top, Math.Max(x0, Top[0].X), Math.Min(x1, Top[^1].X))]);
        return Shapes.BufferMitre(line, Thickness + past).Difference(Under(-past)).Intersection(Shapes.Box(x0, -Far, x1, Far));
    }

    /// <summary>壁の線の上の点 p が、この天井の下か</summary>
    public bool Over(Coordinate p) => Faces.Zip(Lifts).Any(x => x.First is var f && p.X >= Math.Min(f.A.X, f.B.X) - 1e-6 && p.X <= Math.Max(f.A.X, f.B.X) + 1e-6
        && Math.Abs(f.A.Y + (f.B.Y - f.A.Y) * (p.X - f.A.X) / (f.B.X - f.A.X) - x.Second - p.Y) < 1e-3);

    /// <summary>伸ばした壁。前後を決めるときに使う（高さの違う所で分ける）</summary>
    public IEnumerable<WallSolid> Solids()
    {
        foreach (var (f, lift) in Faces.Zip(Lifts))
        {
            var (l, r) = f.A.X < f.B.X ? (f.A, f.B) : (f.B, f.A);
            double Foot(double x) => l.Y + (r.Y - l.Y) * (x - l.X) / (r.X - l.X) - lift;
            var line = Part(Top, l.X, r.X);
            for (int i = 0; i + 1 < line.Count; i++)
            {
                double x0 = line[i].X, x1 = line[i + 1].X, h = Math.Min(line[i].Y - Foot(x0), line[i + 1].Y - Foot(x1));
                if (x1 - x0 > 1e-6 && h > 1e-6) yield return new(Shapes.Quad(new(x0, Foot(x0)), new(x1, Foot(x1)), new(x1, Foot(x1) + Thickness), new(x0, Foot(x0) + Thickness)), h);
            }
        }
    }

    /// <summary>天井の線を lift だけ上げた線の下</summary>
    G Under(double lift) => Shapes.F.CreatePolygon([new(Top[0].X, -Far), .. Top.Select(p => new Coordinate(p.X, p.Y + lift)), new(Top[^1].X, -Far), new(Top[0].X, -Far)]).Buffer(0);

    /// <summary>天井の下の壁の、もとの上面の帯を、天井の線に沿う帯に替える。scale は、壁の厚さに掛ける割合</summary>
    public G Lift(G band, double scale)
    {
        var gone = new List<G>(Faces.Select(f => (G)Shapes.Quad(f.A, f.B, new(f.B.X, f.B.Y + Far), new(f.A.X, f.A.Y + Far))));
        double wide = Thickness + 1;
        G Beyond(int side, double y0, double y1) => side == 0 ? Shapes.Box(Ends[0].At.X - wide, y0, Ends[0].At.X, y1) : Shapes.Box(Ends[1].At.X, y0, Ends[1].At.X + wide, y1);
        for (int side = 0; side < 2; side++)
            if (Ends[side].Next is not { North: true }) gone.Add(Beyond(side, Ends[side].At.Y, Ends[side].At.Y + Far));   // 端の外の、もとの角
        band = band.Difference(Shapes.Union(gone));
        if (!Cap) return band;
        var rim = Shapes.BufferMitre(Area, Thickness * scale);
        for (int side = 0; side < 2; side++)
        {
            if (Ends[side].Next is { North: true }) continue;
            // 端の外は、隣の壁の上にだけ付ける
            double width = Ends[side].Next is { Open: false } next ? next.Width * scale : 0;
            rim = rim.Difference(Beyond(side, Ends[side].At.Y - Far, Ends[side].At.Y)).Difference(side == 0
                ? Shapes.Box(Ends[0].At.X - wide - 1, -Far, Ends[0].At.X - width, Far) : Shapes.Box(Ends[1].At.X + width, -Far, Ends[1].At.X + wide + 1, Far));
        }
        return Shapes.Union([band, rim]);
    }

    /// <param name="faces">部屋の中に見える、もとの壁面</param>
    public static List<CeilingShape> Build(Building b, VertexOutline vo, Func<RoomPoint, RoomPoint> place, double tolerance, IReadOnlyList<Shapes.Face> faces, IReadOnlyList<EdgeSegment> segments, Func<int, bool> open, string file, DiagnosticLog diags)
    {
        var made = new List<CeilingShape>();
        var used = new HashSet<int>();
        for (int k = 0; k < (b.Ceilings?.Count ?? 0); k++)
        {
            var c = b.Ceilings![k];
            string ptr = $"/ceilings/{k}";
            void Bad(DiagnosticCode code, string at = "", object? args = null) => diags.Add(code, file, ptr + at, args);
            if (vo.Vertices.All(v => !Names.Same(v.Id, c.Along.From)) || vo.Vertices.All(v => !Names.Same(v.Id, c.Along.To))) continue;   // 参照の検査で知らせている
            if (CeilingLines.Of(vo, c.Along) is not { } frame) { Bad(DiagnosticCode.CeilingRange, "/along"); continue; }
            string Edge(int i) => Named.VertexLabel(vo, vo.Vertices[i]);
            if (frame.Edges.Where(open).Select(i => (int?)i).FirstOrDefault() is { } none) { Bad(DiagnosticCode.CeilingOnOpenEdge, "/along", new { edge = Edge(none) }); continue; }
            if ((b.Doors ?? new()).FirstOrDefault(d => frame.Edges.Any(i => Names.Same(vo.Vertices[i].Id, d.Edge))) is { } door) { Bad(DiagnosticCode.CeilingDoor, "/along", new { door = door.DisplayName }); continue; }
            if (frame.Edges.Any(i => !used.Add(i))) { Bad(DiagnosticCode.CeilingOverlap, "/along"); continue; }
            var line = c.Line.Count < 2 ? [] : frame.Line(c, tolerance);
            if (!CeilingLines.Forward(line)) { Bad(DiagnosticCode.CeilingLineBack, "/line"); continue; }

            var top = line.Select(place).Select(p => new Coordinate(p.X, p.Y)).ToList();
            for (int i = 1; i < top.Count; i++) top[i].X = Math.Max(top[i].X, top[i - 1].X);
            var mine = segments.Where(s => s.North && frame.Edges.Contains(s.Index)).ToList();
            var (raised, lifts) = (new List<Shapes.Face>(), new List<double>());
            double height = 0;
            (double Gap, double X)? low = null;
            foreach (var f in faces)
            {
                var mid = Shapes.F.CreatePoint(new Coordinate((f.A.X + f.B.X) / 2, (f.A.Y + f.B.Y) / 2));
                if (mine.FirstOrDefault(s => s.Base.Distance(mid) < 1e-6) is not { } own) continue;
                double lift = c.Whole ? 0 : own.Height;
                var (l, r) = f.A.X < f.B.X ? (f.A, f.B) : (f.B, f.A);
                foreach (var p in Part(top, l.X, r.X))
                {
                    double foot = l.Y + (r.Y - l.Y) * (p.X - l.X) / (r.X - l.X), gap = p.Y - foot - lift;
                    height = Math.Max(height, gap);
                    if (gap < -1e-6 && (low == null || gap < low.Value.Gap)) low = (gap, p.X);
                }
                if (Column(top, f.A, f.B, lift) is { } face) { raised.Add(face); lifts.Add(lift); }
            }
            if (mine.Count == 0) { Bad(DiagnosticCode.CeilingNoEffect, "/along"); continue; }
            if (low is { } under) { Bad(DiagnosticCode.CeilingBelowWall, "/line", new { gap = -under.Gap, at = (under.X - top[0].X) / (top[^1].X - top[0].X) }); continue; }
            if (raised.Count == 0) { Bad(DiagnosticCode.CeilingBelowWall, "/line", new { gap = 0.0, at = 0.0 }); continue; }

            (Coordinate, EdgeSegment?) End(bool left)
            {
                var s = left ? mine.MinBy(s => Math.Min(s.A.X, s.B.X))! : mine.MaxBy(s => Math.Max(s.A.X, s.B.X))!;
                var at = s.A.X < s.B.X == left ? s.A : s.B;
                var next = segments.FirstOrDefault(o => !mine.Contains(o) && (o.A.Distance(at) < 1e-6 || o.B.Distance(at) < 1e-6));
                return (new Coordinate(at.X, at.Y + (c.Whole ? 0 : s.Height)), next);
            }
            made.Add(new(k, c, frame.Edges, top, raised, lifts, height, mine.Max(s => s.Width), [End(true), End(false)]));
        }
        return made;
    }
}
