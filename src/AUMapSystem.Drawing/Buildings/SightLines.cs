using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using NetTopologySuite.Geometries;
using NetTopologySuite.LinearReferencing;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>片側から見えなくする影の線 1 本</summary>
/// <param name="Seen">ここにいる人には、影を付けない。null なら、だれにも見えない</param>
public sealed record SightLine(string Side, Coordinate[] Line, G? Seen, bool IgnoreImpostors)
{
    /// <summary>影の線の出力（oneWay は輪の並び。中の輪は穴）</summary>
    public JsonObject Output(Func<IEnumerable<Coordinate>, JsonArray> points)
    {
        var o = new JsonObject { ["side"] = Side, ["points"] = points(Line) };
        if (Seen != null) o["oneWay"] = Rings(Seen, points);
        if (IgnoreImpostors) o["ignoreImpostors"] = true;
        return o;
    }

    public static JsonArray Rings(G area, Func<IEnumerable<Coordinate>, JsonArray> points) =>
        new(Shapes.Polys(area).SelectMany(p => p.Holes.Prepend(p.Shell)).Select(r => (JsonNode)points(r.Coordinates.SkipLast(1))).ToArray());
}

/// <summary>境界の見通し（Partition.Sight）と、床の段の縁から、影の線を作る。座標はワールド</summary>
/// <param name="b">境界の曲線は、折れ線にしてある</param>
/// <param name="solid">境界の端が付いたら、壁の面の上端まで線を延ばす所（床の輪郭のうち、壁のある所）</param>
sealed class SightLines(Building b, IReadOnlyList<(G Shape, RegionItem? Item)> regions, IReadOnlyList<DoorInfo> doors, double wallHeight, G solid, Func<RoomPoint, RoomPoint> place)
{
    const double Near = 0.02, Step = 0.2, Reach = 1;

    public IEnumerable<SightLine> Build(IEnumerable<Ledge> ledges)
    {
        var parts = (b.Interior?.Partitions ?? new()).Select(p => (Partition: p, Line: LineOf(p))).ToList();
        // 見通しを決めた境界では、段の縁の影を使わない
        var decided = Shapes.Union(parts.Where(p => p.Partition.Sight != null).Select(p => p.Line.Buffer(Near)));
        foreach (var ledge in ledges)
            foreach (var line in FloorLevels.Lines(decided.IsEmpty ? Shapes.F.CreateLineString(ledge.Line) : Shapes.F.CreateLineString(ledge.Line).Difference(decided)).Where(l => l.Length > Near))
                yield return new("ledge", line.Coordinates, ledge.Upper, false);

        var walls = Shapes.Union([solid, .. parts.Where(p => Walled(p.Partition)).Select(p => p.Line)]);
        foreach (var (p, line) in parts)
        {
            if (p.Sight is not { } sight || sight.From == SightSides.Both) continue;
            foreach (var (from, to) in Open(p, line.Length))
            {
                var open = new LengthIndexedLine(line).ExtractLine(from, to).Coordinates;
                var seen = sight.From == SightSides.None ? null : Beside(open, sight.From);
                yield return new("sight", Raised(open, p, sight.From, walls), seen, sight.IgnoreImpostors == true);
            }
        }
    }

    LineString LineOf(Partition p) => Shapes.F.CreateLineString(p.Points.Select(place).Select(q => new Coordinate(q.X, q.Y)).ToArray());
    static bool Walled(Partition p) => p.Wall is not { IsSet: true, Value: null };

    /// <summary>向こうが見える区間: 壁が無ければ全体、壁があれば通行口とドア</summary>
    IEnumerable<(double From, double To)> Open(Partition p, double length)
    {
        if (!Walled(p)) return [(0, length)];
        var gaps = (p.Passages ?? []).Select(g => (g.At, g.Width))
            .Concat((p.Doors ?? []).Select(d => (d.At, doors.FirstOrDefault(x => x.DoorId != null && Names.Same(x.DoorId, d.Id))?.Width ?? 0)));
        return gaps.Where(g => g.Item2 > 0).Select(g => (Math.Max(0, g.Item1 - g.Item2 / 2), Math.Min(length, g.Item1 + g.Item2 / 2)));
    }

    /// <summary>
    /// 壁の面が光らないようにする。壁は、足元から壁の高さだけ上まで見えるので、
    /// 横の通行口を下から見えなくするときは、線を面の上端に引く。縦の線が上の壁に付く所は、面の上端まで延ばす
    /// </summary>
    Coordinate[] Raised(Coordinate[] line, Partition p, string seenFrom, G walls)
    {
        var (a, z) = (line[0], line[^1]);
        bool walled = Walled(p);
        if (Math.Abs(z.X - a.X) >= Math.Abs(z.Y - a.Y))
        {
            var lower = z.X > a.X ? SightSides.Right : SightSides.Left;
            return walled && seenFrom != lower ? line.Select(c => new Coordinate(c.X, c.Y + wallHeight)).ToArray() : line;
        }
        var top = a.Y > z.Y ? a : z;
        if (!walled && walls.Distance(Shapes.F.CreatePoint(top)) > Near) return line;
        var above = new Coordinate(top.X, top.Y + wallHeight);
        return top == a ? [above, .. line] : [.. line, above];
    }

    /// <summary>線の side の側に接している領域</summary>
    G Beside(Coordinate[] line, string side)
    {
        var found = new HashSet<int>();
        for (int i = 1; i < line.Length; i++)
        {
            var (a, c) = (line[i - 1], line[i]);
            double length = a.Distance(c);
            if (length < 1e-9) continue;
            double sign = side == SightSides.Left ? 1 : -1, nx = -(c.Y - a.Y) / length * sign, ny = (c.X - a.X) / length * sign;
            int n = Math.Max(1, (int)Math.Ceiling(length / Step));
            for (int k = 0; k < n; k++)
            {
                double t = (k + 0.5) / n, x = a.X + (c.X - a.X) * t, y = a.Y + (c.Y - a.Y) * t;
                for (double away = 0.02; away <= Reach; away += 0.1)
                {
                    var at = Shapes.F.CreatePoint(new Coordinate(x + nx * away, y + ny * away));
                    int hit = Enumerable.Range(0, regions.Count).FirstOrDefault(r => regions[r].Shape.Contains(at), -1);
                    if (hit < 0) continue;
                    found.Add(hit);
                    break;
                }
            }
        }
        return Shapes.Union(found.Select(r => regions[r].Shape));
    }
}
