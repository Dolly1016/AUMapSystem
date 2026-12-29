using System.Text.Json.Nodes;
using AUMapSystem.Geometry;
using AUMapSystem.Core;
using NetTopologySuite.Geometries;
using NetTopologySuite.LinearReferencing;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>領域の境界の壁の端: 途中で終わる、外周の壁に付く、別の境界の途中に付く</summary>
public enum WallEnd { Free, Outer, Attached }

/// <summary>
/// 領域の境界の壁。通行口（passages）とドア（doors）で壁を抜き、残りを部分に分ける。
/// 壁の厚さは、薄い壁なら thickness（既定 0.1）、厚い壁（wall.kind = thick）なら建物の壁の厚さ T。ドアは厚い壁にだけ置ける。
/// ドアは、水平な区間なら北の壁のドア（足元は壁の南の面 = 線 − T/2）、垂直な区間なら東の壁のドア（壁の西の面 = 線 − T/2）と同じに置く。
/// 垂直なドアは、垂直な通行口と同じく南へさらに H 抜き、閉じたドアの当たり判定をそこまで伸ばす（colliderFrom）
/// </summary>
sealed class PartitionWalls
{
    /// <summary>通行口とドアで分けた、壁の 1 続き</summary>
    sealed class Piece
    {
        public required PartitionWall? Wall { get; init; }
        public required PartitionGlass? Glass { get; init; }
        public required double T { get; init; }
        public required List<Coordinate> Points { get; set; }
        public required WallEnd[] Ends { get; set; }
        /// <summary>別の境界の途中に付く端の、相手の番号</summary>
        public int?[] Attached { get; } = new int?[2];
        /// <summary>角で、ふつうの壁と半透明な壁がつながる端の、相手の向き。2 つの壁は、角の二等分線で分ける</summary>
        public Coordinate?[] Meets { get; } = new Coordinate?[2];

        public LineString Line => PartitionWalls.Line(Points);
        /// <summary>端 k（0 = 始まり、1 = 終わり）と、その隣の点</summary>
        public Coordinate End(int k) => k == 0 ? Points[0] : Points[^1];
        public Coordinate Inner(int k) => k == 0 ? Points[1] : Points[^2];
    }

    readonly MapProject project;
    readonly Func<RoomPoint, RoomPoint> place;
    readonly Func<Coordinate, double> thicknessAt;
    readonly double H, T, patternPpu;
    readonly string file;
    readonly DiagnosticLog diags;

    public List<ThinWall> Walls { get; private set; } = [];
    public List<(LineString Line, double T, string? Pattern)> Passages { get; } = [];
    /// <summary>領域を分ける線</summary>
    public List<G> Dividers { get; } = [];
    public List<DoorInfo> Doors { get; } = [];

    public PartitionWalls(MapProject project, Building b, G F, double H, double T, Func<Coordinate, double> thicknessAt, double patternPpu, Func<RoomPoint, RoomPoint> place, string file, DiagnosticLog diags)
    {
        (this.project, this.H, this.T, this.thicknessAt, this.patternPpu, this.place, this.file, this.diags) = (project, H, T, thicknessAt, patternPpu, place, file, diags);
        var partitions = b.Interior?.Partitions ?? new();
        var pieces = new List<Piece>();
        var glassRuns = partitions.Any(p => p.Windows?.Any(w => w.Full == true) == true) ? GlassRuns.Of(project, b) : [];
        foreach (var (i, partition) in partitions.Index())
            if (HasWall(partition)) pieces.AddRange(Divide(partition, $"/interior/partitions/{i}", F.Boundary, Glass(partition, i, glassRuns)));
        Join(pieces);
        Meet(pieces);
        Attach(pieces);
        var corners = new List<LineString>();
        Walls = pieces.Select(p => Shape(p, pieces, corners)).ToList();
        ShareFaces(corners);
        Dividers.AddRange(Passages.Select(p => p.Line));
        Dividers.AddRange(partitions.Where(p => !HasWall(p)).Select(p => Line(Placed(p))));
    }

    /// <summary>壁の無い境界は、領域を分けるだけ</summary>
    static bool HasWall(Partition partition) => partition.Wall is not { IsSet: true, Value: null };
    List<Coordinate> Placed(Partition partition) => partition.Points.Select(place).Select(p => new Coordinate(p.X, p.Y)).ToList();
    static LineString Line(IEnumerable<Coordinate> points) => Shapes.F.CreateLineString(points.ToArray());
    static List<Coordinate> Part(LineString line, double from, double to) => new LengthIndexedLine(line).ExtractLine(from, to).Coordinates.ToList();
    static bool Outside(LineString line, double from, double to) => from < -1e-6 || to > line.Length + 1e-6;

    // ---------------------------------------------------------------- 1. 通行口とドアで部分に分ける

    PartitionGlass? Glass(Partition partition, int index, List<GlassRun> runs)
    {
        int full = partition.Windows?.FindIndex(x => x.Full == true && project.AssetType(WindowStyle.Section, x.Type) != null) ?? -1;
        return full < 0 ? null : new PartitionGlass($"/interior/partitions/{index}/windows/{full}", partition.Windows![full], GlassEdges.Run(runs, index, full), p => place(GlassRuns.Find(runs, index, full)!.Place(p)));
    }

    IEnumerable<Piece> Divide(Partition partition, string pointer, G edge, PartitionGlass? glass)
    {
        var wall = partition.Wall.Value;
        bool thick = wall?.Kind == PartitionWallKinds.Thick;
        double t = thick ? T : wall?.Thickness ?? 0.1;
        var line = Line(Placed(partition));
        bool Touches(Coordinate end) => edge.Distance(Shapes.F.CreatePoint(end)) < 1e-3;
        bool[] outer = wall?.Connect is JsonArray { Count: 2 } ends ? [ends[0].Flag() == true, ends[1].Flag() == true] : [Touches(line.Coordinates[0]), Touches(line.Coordinates[^1])];

        var cuts = new List<(double From, double To)>();
        foreach (var (k, passage) in (partition.Passages ?? new()).Index())
            if (Cut(line, passage, $"{pointer}/passages/{k}") is { } cut)
            {
                Passages.Add((Line(Part(line, cut.From, cut.To)), t, passage.Pattern));
                cuts.Add(cut);
            }
        foreach (var (k, door) in (partition.Doors ?? new()).Index())
        {
            if (!thick) { diags.Add(DiagnosticCode.PartitionDoorNotThick, file, $"{pointer}/doors/{k}"); continue; }
            if (Cut(line, door, $"{pointer}/doors/{k}") is not { } cut) continue;
            Passages.Add((Line(Part(line, cut.From, cut.To)), t, null));
            cuts.Add(cut);
        }
        cuts.Sort();

        double[] starts = [0, .. cuts.Select(c => c.To)], stops = [.. cuts.Select(c => c.From), line.Length];
        for (int i = 0; i < starts.Length; i++)
        {
            if (stops[i] - starts[i] < 1e-6) continue;
            yield return new Piece
            {
                Wall = wall, Glass = glass, T = t, Points = Part(line, starts[i], stops[i]),
                Ends = [i == 0 && outer[0] ? WallEnd.Outer : WallEnd.Free, i == starts.Length - 1 && outer[1] ? WallEnd.Outer : WallEnd.Free],
            };
        }
    }

    /// <summary>垂直な線の範囲を、南へ H 伸ばす（下の壁の上面が、通れる所の下端で終わる）</summary>
    (double From, double To) Southward(List<Coordinate> part, double from, double to) => part[1].Y > part[0].Y ? (from - H, to) : (from, to + H);

    /// <summary>通行口で抜く範囲（置けなければ、知らせて null）</summary>
    (double From, double To)? Cut(LineString line, Passage passage, string pointer)
    {
        double from = passage.At - passage.Width / 2, to = passage.At + passage.Width / 2;
        var part = Part(line, Math.Max(0, from), Math.Min(line.Length, to));
        bool vertical = part.Count == 2 && Math.Abs(part[0].X - part[1].X) < 1e-6, horizontal = part.Count == 2 && Math.Abs(part[0].Y - part[1].Y) < 1e-6;
        if (!vertical && !horizontal)
        {
            diags.Add(DiagnosticCode.PartitionPassageNotStraight, file, pointer);
            return null;
        }
        if (vertical) (from, to) = Southward(part, from, to);
        if (!Outside(line, from, to)) return (from, to);
        diags.Add(DiagnosticCode.PartitionPassageOverflow, file, pointer, new { length = line.Length, at = passage.At, width = passage.Width });
        return null;
    }

    /// <summary>
    /// ドアを Doors に足し、抜く範囲を返す（置けなければ、知らせて null）。
    /// 水平な区間は北の辺のドア、垂直な区間は東の辺のドアと同じ形（床の縁は壁の南・西の面 = 線 − T/2）。レール・壁の端の面も輪郭のドアと同じ
    /// </summary>
    (double From, double To)? Cut(LineString line, PartitionDoor door, string pointer)
    {
        var def = project.AssetType("doors", door.Type);
        // 区間の向き（ドアの中心の所の区間）
        var along = new LengthIndexedLine(line);
        var (before, after) = (along.ExtractPoint(Math.Clamp(door.At - 0.01, 0, line.Length)), along.ExtractPoint(Math.Clamp(door.At + 0.01, 0, line.Length)));
        bool horizontal = Math.Abs(after.Y - before.Y) < 1e-6, vertical = Math.Abs(after.X - before.X) < 1e-6;
        double width = def?.Def["width"].Number() ?? (horizontal ? 1.3 : 1.0);
        double from = door.At - width / 2, to = door.At + width / 2;
        bool Overflows()
        {
            if (!Outside(line, from, to)) return false;
            diags.Add(DiagnosticCode.PartitionDoorOverflow, file, pointer + "/at", new { length = line.Length, at = door.At, width });
            return true;
        }
        if (Overflows()) return null;
        var part = Part(line, from, to);
        if (part.Count != 2 || !(horizontal || vertical)) { diags.Add(DiagnosticCode.PartitionDoorNotAxis, file, pointer); return null; }

        var c = along.ExtractPoint(door.At);
        string side = horizontal ? "north" : "east";
        var center = horizontal ? new Coordinate(c.X, c.Y - T / 2) : new Coordinate(c.X - T / 2, c.Y);
        var (hasRail, railThickness) = RoomDoors.Rail(def?.Def ?? new(), def, patternPpu, width, file, pointer, diags);
        var (_, floor, opening, jamb, rail, _) = RoomDoors.Shape(side, center.X, center.Y, width, T, H, hasRail ? railThickness : null);
        // 垂直な区間は、垂直な通行口と同じく南へさらに H 抜く（輪郭の東の辺のドアと同じ見た目になる）。
        // 実際に通れる所はドアより H 長くなるので、閉じたドアの当たり判定・影をそこまで伸ばす（出力の colliderFrom）
        if (vertical)
        {
            (from, to) = Southward(part, from, to);
            if (Overflows()) return null;
        }
        var typeName = RoomDoors.TypeName(project, door.Type);
        RoomDoors.CheckKind(def?.Def, horizontal, typeName, file, pointer, diags);
        Coordinate Beside(double sign) => horizontal ? new(c.X, c.Y + sign * (T / 2 + 0.05)) : new(c.X + sign * (T / 2 + 0.05), c.Y);
        Doors.Add(new DoorInfo(horizontal ? "front" : "side", side, -1, center, width, typeName, def?.Def["template"].Text() ?? "",
            def?.Def["scaleX"].Number(), def?.Def["zOffset"].Number(), opening, floor, rail, jamb, def?.Pack, def?.Def["wallPattern"].Text(),
            hasRail ? def?.Def["rail"].Text() : null, door.Id, door.Functional != false, vertical ? opening[0] - H : null,
            Inside: Beside(-1), OpeningOverride: door.Opening, RoomOverride: door.Room, CloseOverride: door.CloseSeconds)
        {
            Def = def?.Def, Thickness = T, Height = H, Mechanism = door.Mechanism, Distance = door.Distance, Outside = Beside(1),
        });
        return (from, to);
    }

    // ---------------------------------------------------------------- 2. 部分どうしをつなぐ

    /// <summary>T 字: 途中で終わる端が、別の部分の足元の帯の上にあれば、そこに付ける</summary>
    static void Attach(List<Piece> pieces)
    {
        foreach (var piece in pieces)
            for (int k = 0; k < 2; k++)
            {
                if (piece.Ends[k] != WallEnd.Free) continue;
                var end = Shapes.F.CreatePoint(piece.End(k));
                int host = pieces.FindIndex(p => p != piece && p.Line.Distance(end) <= p.T / 2 + 1e-3);
                if (host >= 0) (piece.Ends[k], piece.Attached[k]) = (WallEnd.Attached, host);
            }
    }

    // ---------------------------------------------------------------- 3. 形を作る（壁面の前後は、外周の壁面と合わせて Occlude で決める）

    ThinWall Shape(Piece piece, List<Piece> pieces, List<LineString> corners)
    {
        var line = piece.Points.Select(c => c.Copy()).ToList();
        var lowered = new List<G>();
        for (int k = 0; k < 2; k++)
        {
            if (piece.Ends[k] == WallEnd.Free || piece.Meets[k] != null) continue;
            var (end, inner) = (piece.End(k), piece.Inner(k));
            double length = end.Distance(inner), dx = (end.X - inner.X) / length, dy = (end.Y - inner.Y) / length;
            // 相手の壁の中まで伸ばす
            double into = piece.Attached[k] is { } host ? pieces[host].Line.Distance(Shapes.F.CreatePoint(end)) + pieces[host].T / 2 : thicknessAt(end);
            if (into < 1e-9)   // 壁なしの辺まで来た境界: 領域は分けるが、壁はそこで終わる
            {
                Dividers.Add(Line([end, new(end.X + dx * 0.05, end.Y + dy * 0.05)]));
                continue;
            }
            var extended = new Coordinate(end.X + dx * into, end.Y + dy * into);
            line[k == 0 ? 0 : ^1] = extended;
            if (piece.Ends[k] == WallEnd.Outer && dy < -0.5)   // 南の壁へ: 端の面を見せず、上面を南の壁の上面まで下ろす
                lowered.Add(Shapes.SweepUp(Shapes.BufferLineFlat(Line([end, extended]), piece.T / 2), H).V);
        }
        Dividers.Add(Line(line));

        var foot = Shapes.Orient(Foot(piece, line, pieces, corners));
        var (body, faces) = Shapes.SweepUp(foot, H);
        var cap = Shapes.Union([Shapes.Translate(foot, 0, H), .. lowered]);
        return new ThinWall(Shapes.Union([body, cap]), cap, faces, piece.Wall, piece.Wall?.Minimap ?? true, piece.Ends,
            piece.Attached.Select(a => a != null ? pieces[a.Value].Points : null).ToArray(), piece.Points, foot) { Thickness = piece.T, Glass = piece.Glass };
    }

    /// <summary>足元の形。半透明な壁と会う角は二等分線で、別の境界の途中に付く端は相手の中心の線で切る。corners に、角の切り口を足す</summary>
    static G Foot(Piece piece, List<Coordinate> line, List<Piece> pieces, List<LineString> corners)
    {
        List<Coordinate> through = [.. new[] { piece.Meets[0] }.OfType<Coordinate>(), .. line, .. new[] { piece.Meets[1] }.OfType<Coordinate>()];
        G foot = Shapes.BufferLineFlat(Line(through), piece.T / 2);
        for (int k = 0; k < 2; k++)
        {
            if (piece.Meets[k] is not { } to) continue;
            var (cut, gone) = Bisect(piece.End(k), piece.Inner(k), to, 4 * piece.T);
            foot = Shapes.SolidDifference(foot, gone);
            corners.Add(cut);
        }
        // 相手の厚みに収まるので、突き当たりの先に端の面が出ない
        for (int k = 0; k < 2; k++)
            if (piece.Meets[k] == null && piece.Attached[k] is { } host && Beyond(pieces[host], piece.End(k), piece.Inner(k), piece.T) is { } beyond) foot = Shapes.SolidDifference(foot, beyond);
        return foot;
    }

    /// <summary>つながる境界は、足元の形をまとめて 1 つの立体として壁面を作る（境目に端の面と縦の線を出さない）。角で分けた切り口には、壁面が無い</summary>
    void ShareFaces(List<LineString> corners)
    {
        foreach (var same in Enumerable.Range(0, Walls.Count).GroupBy(i => (Walls[i].Wall?.Pattern, Walls[i].Glass?.Look)).Where(g => g.Count() > 1).ToList())
        {
            var faces = Shapes.SweepUp(Shapes.Orient(Shapes.WithoutStraightVertices(Shapes.Union(same.Select(i => Walls[i].Base)))), H).Faces;
            // 壁面は、同じ線の上に自分の面がいちばん長くある境界の物にする
            var own = faces.ToLookup(f => same.MaxBy(i => Walls[i].Faces.Sum(o => Shared(f, o))));
            foreach (int i in same) Walls[i] = Walls[i] with { Faces = own[i].ToList() };
        }
        bool IsCut(Shapes.Face f) => corners.Any(c => c.Distance(Shapes.F.CreatePoint(f.A)) < 1e-6 && c.Distance(Shapes.F.CreatePoint(f.B)) < 1e-6);
        if (corners.Count > 0) Walls = Walls.Select(w => w with { Faces = w.Faces.Where(f => !IsCut(f)).ToList() }).ToList();
    }

    /// <summary>壁面 f と o の足元の線が、同じ直線の上で重なる長さ</summary>
    static double Shared(Shapes.Face f, Shapes.Face o)
    {
        var line = new LineSegment(f.A, f.B);
        if (line.DistancePerpendicular(o.A) > 1e-6 || line.DistancePerpendicular(o.B) > 1e-6) return 0;
        return Math.Max(0, Math.Min(f.B.X, o.B.X) - Math.Max(f.A.X, o.A.X));   // 壁面の足元の線は、どれも x が増える向き
    }

    /// <summary>端と端が同じ点で会う 2 本の境界（厚さ・パターンなどが同じ）を、1 本の折れ線にする。角が留め継ぎになり、1 本で描いたときと同じ形になる</summary>
    static void Join(List<Piece> pieces)
    {
        const double near = 1e-3;
        bool Joined()
        {
            for (int i = 0; i < pieces.Count; i++)
                for (int j = i + 1; j < pieces.Count; j++)
                    for (int m = 0; m < 4; m++)
                    {
                        var (a, c, ka, kc) = (pieces[i], pieces[j], m / 2, m % 2);
                        var at = a.End(ka);
                        if (a.Ends[ka] != WallEnd.Free || c.Ends[kc] != WallEnd.Free || at.Distance(c.End(kc)) > near || a.End(1 - ka).Distance(c.End(1 - kc)) <= near) continue;
                        if (Math.Abs(a.T - c.T) > near || a.Wall?.Pattern != c.Wall?.Pattern || a.Glass?.Look != c.Glass?.Look || a.Wall?.Kind != c.Wall?.Kind || (a.Wall?.Minimap ?? true) != (c.Wall?.Minimap ?? true)) continue;
                        // 3 本以上が会う所は、まとめずに重ねる
                        var point = Shapes.F.CreatePoint(at);
                        if (pieces.Any(p => p != a && p != c && p.Line.Distance(point) <= p.T / 2 + near)) continue;
                        var first = ka == 1 ? a.Points : a.Points.AsEnumerable().Reverse();
                        var second = kc == 0 ? c.Points : c.Points.AsEnumerable().Reverse();
                        (a.Points, a.Ends) = (first.Concat(second.Skip(1)).ToList(), [a.Ends[1 - ka], c.Ends[1 - kc]]);
                        pieces.RemoveAt(j);
                        return true;
                    }
            return false;
        }
        while (Joined()) { }
    }

    /// <summary>端と端が同じ点で会う、ふつうの壁と半透明な壁に、角で分ける印を付ける</summary>
    static void Meet(List<Piece> pieces)
    {
        const double near = 1e-3;
        var ends = pieces.SelectMany(p => new[] { 0, 1 }.Where(k => p.Ends[k] == WallEnd.Free).Select(k => (Piece: p, K: k, At: p.End(k), From: p.Inner(k)))).ToList();
        foreach (var a in ends)
            foreach (var c in ends.Where(c => c.Piece != a.Piece && a.Piece.Glass != null && c.Piece.Glass == null && c.At.Distance(a.At) <= near))
            {
                if (Math.Abs(a.Piece.T - c.Piece.T) > near || pieces.Count(p => p.Line.Distance(Shapes.F.CreatePoint(a.At)) <= p.T / 2 + near) > 2) continue;
                Coordinate Toward(Coordinate to) => a.At.Distance(to) is var d && d < 1e-9 ? to : new(a.At.X + (to.X - a.At.X) / d * 3 * a.Piece.T, a.At.Y + (to.Y - a.At.Y) / d * 3 * a.Piece.T);
                // 鋭い角は、分けた先が長く尖るので、重ねる
                if (NetTopologySuite.Algorithm.AngleUtility.AngleBetween(a.From, a.At, c.From) < Math.PI / 6) continue;
                if (c.K == 0) c.Piece.Points[0] = a.At.Copy(); else c.Piece.Points[^1] = a.At.Copy();
                (a.Piece.Meets[a.K], c.Piece.Meets[c.K]) = (Toward(c.From), Toward(a.From));
            }
    }

    /// <summary>角 e を通る、from と to の間の二等分線と、その to の側の範囲</summary>
    static (LineString Cut, G Beyond) Bisect(Coordinate e, Coordinate from, Coordinate to, double reach)
    {
        (double X, double Y) Unit(Coordinate p) => ((p.X - e.X) / p.Distance(e), (p.Y - e.Y) / p.Distance(e));
        var (u, v) = (Unit(from), Unit(to));
        double nx = v.X - u.X, ny = v.Y - u.Y, l = Math.Sqrt(nx * nx + ny * ny);
        (nx, ny) = (nx / l * reach, ny / l * reach);
        var (p, q) = (new Coordinate(e.X - ny, e.Y + nx), new Coordinate(e.X + ny, e.Y - nx));
        return (Shapes.F.CreateLineString([p, q]), Shapes.Orient(Shapes.Polygon([(p.X, p.Y), (q.X, q.Y), (q.X + nx, q.Y + ny), (p.X + nx, p.Y + ny)])));
    }

    /// <summary>
    /// 端 e（隣の点 from から来た、厚さ t の境界の）が、境界 host の途中に付くとき、host の中心の線より先の範囲。
    /// host の端の近くに付く（角になる）なら null
    /// </summary>
    static G? Beyond(Piece host, Coordinate e, Coordinate from, double t)
    {
        var (a, c) = host.Points.Zip(host.Points.Skip(1)).MinBy(s => new LineSegment(s.First, s.Second).Distance(e));
        double length = a.Distance(c), ux = (c.X - a.X) / length, uy = (c.Y - a.Y) / length;
        double along = (e.X - a.X) * ux + (e.Y - a.Y) * uy;
        if (along < t / 2 || along > length - t / 2) return null;
        double side = Math.Sign((from.X - a.X) * -uy + (from.Y - a.Y) * ux);
        if (side == 0) return null;
        double nx = uy * side * 2 * (t + host.T), ny = -ux * side * 2 * (t + host.T), reach = 2 * t + host.T;
        var (p, q) = (new Coordinate(a.X + ux * (along - reach), a.Y + uy * (along - reach)), new Coordinate(a.X + ux * (along + reach), a.Y + uy * (along + reach)));
        return Shapes.Orient(Shapes.Polygon([(p.X, p.Y), (q.X, q.Y), (q.X + nx, q.Y + ny), (p.X + nx, p.Y + ny)]));
    }

    /// <summary>
    /// 境界の壁の壁面の見える所。画像の同じ列（x）では、足元の y が小さい方が手前に立つ。壁面の各点を、手前にある物で隠す:
    ///   境界の壁（自分も含む。折れ曲がった壁は自分の別の部分に隠れる）と柱: 相手の足元を、壁面の足元の線より手前（y が小さい側）の半平面で切り、
    ///     相手の高さだけ上へ掃いた形（足元・壁面・上面）で隠す。柱の足元は、上面を高さだけ下ろした形。
    ///   外周の内壁: その足元が、壁面の足元より手前にある列で、その壁面の四角形で隠す。
    /// 見える所が奥の物の上に重なるので、描くときは奥の物（床・外周の壁面とその縁の線）を先に描く
    /// </summary>
    internal static List<ThinWall> Occlude(List<ThinWall> walls, List<PillarPart> pillars, List<Shapes.Face> innerFaces, double h)
    {
        const double eps = 1e-6;
        var solids = walls.Where(w => w.Glass == null).Select(w => (Base: w.Base, H: h))   // 半透明な壁は、後ろの壁を隠さない
            .Concat(pillars.Select(p => (Base: Shapes.Translate(p.Cap, 0, -p.Height), H: p.Height))).ToList();
        var outp = new List<ThinWall>();
        foreach (var w in walls)
        {
            var faces = new List<Shapes.Face>();
            foreach (var f in w.Faces)
            {
                double fx0 = Math.Min(f.A.X, f.B.X), fx1 = Math.Max(f.A.X, f.B.X);
                if (fx1 - fx0 < eps) { faces.Add(f); continue; }
                double Yf(double x) => f.A.Y + (f.B.Y - f.A.Y) * (x - f.A.X) / (f.B.X - f.A.X);
                var hide = new List<G>();
                // 境界の壁と柱
                foreach (var (ob, oh) in solids)
                {
                    var oe = ob.EnvelopeInternal;
                    if (oe.MaxX < fx0 || oe.MinX > fx1 || oe.MinY > f.Quad.EnvelopeInternal.MaxY) continue;
                    double yb = Math.Min(oe.MinY, f.Quad.EnvelopeInternal.MinY) - 1;
                    var half = Shapes.Quad(new Coordinate(fx0, yb), new Coordinate(fx1, yb), new Coordinate(fx1, Yf(fx1)), new Coordinate(fx0, Yf(fx0)));
                    var front = Shapes.SolidIntersection(ob, half);
                    if (front.Area > eps) hide.Add(Shapes.SweepUp(front, oh).V);
                }
                // 外周の内壁: 両方の足元の線が重なる x の範囲のうち、その壁面の足元が手前の所
                foreach (var g in innerFaces)
                {
                    double x0 = Math.Max(fx0, Math.Min(g.A.X, g.B.X)), x1 = Math.Min(fx1, Math.Max(g.A.X, g.B.X));
                    if (x1 - x0 < eps || Math.Abs(g.B.X - g.A.X) < eps || !f.Quad.EnvelopeInternal.Intersects(g.Quad.EnvelopeInternal)) continue;
                    double D(double x) => g.A.Y + (g.B.Y - g.A.Y) * (x - g.A.X) / (g.B.X - g.A.X) - Yf(x);   // 負なら外周の壁面が手前
                    double d0 = D(x0), d1 = D(x1);
                    if (d0 >= 0 && d1 >= 0) continue;
                    double s0 = x0, s1 = x1;
                    if (d0 >= 0) s0 = x0 + (x1 - x0) * d0 / (d0 - d1);
                    else if (d1 >= 0) s1 = x0 + (x1 - x0) * d0 / (d0 - d1);
                    var env = g.Quad.EnvelopeInternal;
                    hide.Add(Shapes.SolidIntersection(g.Quad, Shapes.Box(s0, env.MinY - 1, s1, env.MaxY + 1)));
                }
                if (hide.Count == 0) { faces.Add(f); continue; }
                var vis = Shapes.SolidDifference(f.Quad, Shapes.Union(hide));
                faces.AddRange(Shapes.Polys(vis).Where(q => q.Area > eps).Select(q => new Shapes.Face(q, f.A, f.B)));
            }
            outp.Add(w with { Faces = faces });
        }
        return outp;
    }
}
