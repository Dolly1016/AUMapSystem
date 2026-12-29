using System.Text.Json;
using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>線の点 1 つと、次の点までの曲線</summary>
public sealed record LinePoint
{
    /// <summary>位置</summary>
    public RoomPoint At { get; init; }
    /// <summary>次の点までの曲線（bezier か arc。座標は at と同じ）。書かなければまっすぐ</summary>
    public Curve? Curve { get; init; }
}

/// <summary>
/// アセットを使う所に描いた線か点（スクリプトのプロパティの type: "curve" と "points" の値）。
/// 座標は、描く所の左下を (0, 0)、右上を (1, 1) とする割合。外にはみ出してもよい
/// </summary>
public sealed record DrawnCurve
{
    public List<LinePoint> Points { get; init; } = new();
    /// <summary>最後の点から最初の点へもつないで、閉じた線にする</summary>
    public bool? Closed { get; init; }

    /// <summary>点が 1 つも無い値。アセットの既定の線を、使う所で無しにするときに書く</summary>
    public static JsonObject None => new() { ["points"] = new JsonArray() };

    /// <summary>値として正しければ、その線。dots は、点だけの値（type: "points"）</summary>
    public static DrawnCurve? Read(JsonNode? value, bool dots = false)
    {
        if (value is not JsonObject o || o["points"] is not JsonArray) return null;
        DrawnCurve c;
        try { c = ModelJson.Read<DrawnCurve>(o.ToJsonString()); }
        catch (Exception e) when (Faults.IsJson(e) || e is DiagnosticException) { return null; }
        if (c.Points.Any(p => p == null || !Finite(p.At) || dots && p.Curve != null)) return null;
        if (dots) return c.Closed == true ? null : c;
        if (c.Points.Count == 1 || c.Closed == true && c.Points.Count == 2 && c.Points.All(p => p.Curve == null)) return null;
        return c.Points.All(p => p.Curve is not { } k || k.Circle == null && (k.Bezier is { Count: 1 or 2 } z && z.All(Finite)) != (k.Arc is { } a && Finite(a)) && (k.Bezier == null || k.Arc == null)) ? c : null;
        static bool Finite(RoomPoint p) => Math.Abs(p.X) <= 100 && Math.Abs(p.Y) <= 100;
    }

    /// <summary>使う所の向きを変えた値。線と点でなければ、そのまま</summary>
    public static JsonNode? Turned(JsonNode? value, RoomTurn turn)
    {
        if (turn == RoomTurn.None || Read(value) is null && Read(value, true) is null) return value;
        var c = ModelJson.Read<DrawnCurve>(value!.ToJsonString());
        RoomPoint T(RoomPoint p) => turn.Apply(new(p.X - 0.5, p.Y - 0.5)) is var q ? new(Math.Round(q.X + 0.5, 6), Math.Round(q.Y + 0.5, 6)) : default;
        Curve? K(Curve? k, bool back) => k == null ? null : k with { Bezier = k.Bezier == null ? null : (back ? k.Bezier.AsEnumerable().Reverse() : k.Bezier).Select(T).ToList(), Arc = k.Arc is { } a ? T(a) : null };
        int n = c.Points.Count;
        // 裏返すと、進む向きの右側が左側になる。点の順を逆にして、同じ側を塗る
        bool mirrored = turn.XX * turn.YY - turn.XY * turn.YX < 0;
        var points = !mirrored ? c.Points.Select(p => new LinePoint { At = T(p.At), Curve = K(p.Curve, false) })
            : Enumerable.Range(0, n).Select(j => n - 1 - j).Select(i => new LinePoint { At = T(c.Points[i].At), Curve = i > 0 || c.Closed == true ? K(c.Points[(i - 1 + n) % n].Curve, true) : null });
        return JsonNode.Parse(ModelJson.Write(c with { Points = points.ToList() }));
    }

    /// <summary>初めの形</summary>
    public static DrawnCurve Usual(bool closed) => closed
        ? new() { Closed = true, Points = [new() { At = new(0.25, 0.5), Curve = new() { Arc = new(0.5, 0.75) } }, new() { At = new(0.75, 0.5), Curve = new() { Arc = new(0.5, 0.25) } }] }
        : new() { Points = [new() { At = new(0, 0.2), Curve = new() { Arc = new(0.5, 0.7) } }, new() { At = new(1, 0.2) }] };
}
