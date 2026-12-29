using System.Text.Json.Nodes;
using AUMapSystem.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>
/// 光をさえぎる線（影のシミュレーションの土台）。部屋の出力（RoomBuilder の Output。ワールドの座標）から取り出す。
///   壁   出力の shadows（影の当たり判定の線。ゲームでは Shadow のレイヤーの EdgeCollider2D）
///   ドア   閉じたドアの影の線。開口の両端から ShadowMargin だけ外まで（プラグインの DoorPlacer と同じ）。両脇の壁の影の線の隙間をふさぐ所に引く:
///        横のドアは、両脇の内側の影の線の端の高さ（北の壁は壁の面の上端）、
///        縦のドアは中心の x で、開口の下端（colliderFrom があればそこ）から上端 + 壁の高さまで
/// 当たり判定（walls）は人の動きを止める線で、光はさえぎらない（壁越しの使用と同じく、影と当たり判定は分ける）
/// </summary>
public static class ShadowCasters
{
    /// <summary>ドアの影の線を開口の両端より外まで伸ばす長さ（DoorPlacer.ShadowMargin）</summary>
    public const double DoorShadowMargin = 0.1;

    /// <summary>壁の影の線（折れ線を線分に）。見る人のいる所で変わる線（oneWay）は、casts で選ぶ。省略すると入れない</summary>
    public static List<Visibility.Segment> Walls(JsonObject output, Func<JsonObject, bool>? casts = null)
    {
        var list = new List<Visibility.Segment>();
        foreach (var line in output["shadows"] as JsonArray ?? new JsonArray())
        {
            if (line?["points"] is not JsonArray pts || (casts != null ? !casts(line.AsObject()) : line["oneWay"] != null)) continue;
            for (int i = 1; i < pts.Count; i++)
                list.Add(new Visibility.Segment(X(pts[i - 1]), Y(pts[i - 1]), X(pts[i]), Y(pts[i])));
        }
        return list;
    }

    /// <summary>出力のドアの数</summary>
    public static int DoorCount(JsonObject output) => (output["doors"] as JsonArray)?.Count ?? 0;

    /// <summary>閉じたドア index の影の線（機能的でないドアは閉まらないので null）</summary>
    public static Visibility.Segment? ClosedDoor(JsonObject output, int index)
    {
        if (output["doors"] is not JsonArray doors || index < 0 || index >= doors.Count || doors[index] is not JsonObject d) return null;
        if (d["functional"]?.GetValue<bool>() == false) return null;
        double cx = X(d["center"]), cy = Y(d["center"]);
        double o0 = d["opening"]![0]!.GetValue<double>(), o1 = d["opening"]![1]!.GetValue<double>();
        if (d["kind"]?.GetValue<string>() == "front")
        {
            // 横のドアは、開口の両脇の壁の影の線の端（部屋の内側の線が開口で切れた所）をつなぐ高さ。
            // 北の壁なら壁の面の上端（開口 + 壁の高さ）、南の壁なら開口の高さ。開口の高さに引くと、両脇の壁の面がドアの陰になる
            double y = InsideEnds(output).Where(p => Math.Abs(p.X - o0) < 0.02 || Math.Abs(p.X - o1) < 0.02)
                .OrderBy(p => Math.Abs(p.Y - cy)).Select(p => (double?)p.Y).FirstOrDefault() ?? cy;
            return new Visibility.Segment(o0 - DoorShadowMargin, y, o1 + DoorShadowMargin, y);
        }
        double h = (d["height"] ?? output["wallHeight"])?.GetValue<double>() ?? 0;
        double from = d["colliderFrom"]?.GetValue<double>() ?? o0;
        return new Visibility.Segment(cx, from - DoorShadowMargin, cx, o1 + h + DoorShadowMargin);
    }

    /// <summary>壁と、閉じたドア（closed に入っている番号）の影の線</summary>
    public static List<Visibility.Segment> All(JsonObject output, IEnumerable<int> closed, Func<JsonObject, bool>? casts = null)
    {
        var list = Walls(output, casts);
        foreach (var i in closed)
            if (ClosedDoor(output, i) is { } s) list.Add(s);
        return list;
    }

    /// <summary>部屋の内側の影の線（side が inside）の両端</summary>
    static IEnumerable<(double X, double Y)> InsideEnds(JsonObject output)
    {
        foreach (var line in output["shadows"] as JsonArray ?? new JsonArray())
            if (line?["side"]?.GetValue<string>() == "inside" && line["points"] is JsonArray { Count: > 0 } pts)
            {
                yield return (X(pts[0]), Y(pts[0]));
                yield return (X(pts[^1]), Y(pts[^1]));
            }
    }

    static double X(JsonNode? p) => p![0]!.GetValue<double>();
    static double Y(JsonNode? p) => p![1]!.GetValue<double>();
}
