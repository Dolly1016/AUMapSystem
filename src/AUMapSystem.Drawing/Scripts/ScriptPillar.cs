using AUMapSystem.Geometry;
using Jint;
using Jint.Native;
using Jint.Native.Object;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>
/// 柱の標準の描き方（スクリプトの input.pillar）。壁の素材を巻いた面、壁と同じ輪郭線、壁の上面とつながる頭。
/// スクリプトの無い柱は draw() だけで描く。スクリプトは、部分ごとに呼んで、間に自分の絵や画像を足せる
/// </summary>
public sealed class ScriptPillar
{
    readonly G foot;
    readonly double height;
    readonly ScriptPath headShape;
    readonly ScriptPath? wall;
    readonly string cap, lineColor;
    readonly double lineWidth;
    readonly Func<double, ScriptPaint> material;
    /// <summary>見えている面。滑らかに続く所ごと</summary>
    readonly List<ScriptLine> parts = new();
    readonly bool round;
    internal ScriptCanvas? Canvas;

    /// <param name="foot">足元の、見える所</param>
    /// <param name="head">頭の形（壁に入る所も含む）</param>
    /// <param name="material">この柱の素材（幅から。パターン）</param>
    internal ScriptPillar(G foot, G head, double height, ScriptPath? wall, string cap, string lineColor, double lineWidth, Func<ScriptCanvas, double, double, ScriptPaint> material)
    {
        (this.foot, this.height, this.wall, this.cap, this.lineColor, this.lineWidth) = (foot, height, wall, cap, lineColor, lineWidth);
        headShape = ScriptPath.Of(head);
        var faces = Shapes.SweepUp(Shapes.Orient(foot), height).Faces.OrderBy(f => f.A.X).ToList();
        var all = new List<(double, double)>();
        var run = new List<(double, double)>();
        const double Smooth = Math.PI / 6;
        for (int i = 0; i < faces.Count; i++)
        {
            var (a, b) = (faces[i].A, faces[i].B);
            bool joined = i > 0 && faces[i - 1].B.Distance(a) < 1e-6;
            if (all.Count == 0 || !joined) all.Add((a.X, a.Y));
            all.Add((b.X, b.Y));
            double turn = joined ? Math.Abs(Math.Atan2(b.Y - a.Y, b.X - a.X) - Math.Atan2(faces[i - 1].B.Y - faces[i - 1].A.Y, faces[i - 1].B.X - faces[i - 1].A.X)) : Math.PI;
            if (turn > Smooth) { if (run.Count > 0) parts.Add(new(run)); run = [(a.X, a.Y)]; }
            run.Add((b.X, b.Y));
        }
        if (run.Count > 0) parts.Add(new(run));
        front = new ScriptLine(all);
        round = foot.NumPoints > 16;
        this.material = width => material(Canvas!, width, all[0].Item1);
    }

    /// <summary>足元の、見えている側の線（左から右。段があれば、段に沿って曲がる）</summary>
    public ScriptLine front { get; }
    /// <summary>front を、角で分けた物（左から右。丸い面は 1 本のまま）</summary>
    public ScriptLine[] sides => [.. parts];

    /// <summary>地面からの高さ low〜high の部分の形。grow だけ太らせる（足元の台や、頭の張り出しに使う。丸い柱なら、縁も丸くなる）</summary>
    public ScriptPath slice(double low, double high, double grow = 0)
    {
        var f = grow == 0 ? foot : round ? foot.Buffer(grow) : Shapes.BufferMitre(foot, grow);
        return ScriptPath.Of(Shapes.Translate(Shapes.SweepUp(Shapes.Orient(f), Math.Max(high - low, 1e-3)).V, 0, low));
    }

    /// <summary>
    /// 面を塗る。塗りは、柱のまわりに巻き付く（x = 左端からの、面に沿う長さ、y = 地面からの高さ）。
    /// 書かなければ、柱のパターン（無ければ、付いている壁のパターン）。low・high で高さの範囲を決める
    /// </summary>
    public void face(JsValue? paint = null, double low = 0, double? high = null)
    {
        if (paint == null || paint.IsUndefined() || paint.IsNull()) Canvas!.Panel(front, low, high ?? height, material(Math.Max(front.length, 0.05)));
        else Canvas!.panel(front, low, high ?? height, paint);
    }

    /// <summary>
    /// 輪郭線を引く。書かなければ壁の輪郭線と同じ色と太さで、面の境目にも引く。頭の所には引かない（head が引く）。
    /// options: color（色）、width（太さ）、low・high（高さの範囲）
    /// </summary>
    public void lines(ObjectInstance? options = null)
    {
        double? Number(string key) => options?.Get(key) is JsValue v && v.IsNumber() ? v.AsNumber() : null;
        string? color = options?.Get("color") is JsValue c && c.IsString() ? c.AsString() : null;
        double low = Number("low") ?? 0, high = Number("high") ?? height, width = Number("width") ?? lineWidth;
        // とがった角の線を、柱の外へ突き出させない
        var within = ScriptPath.Of(Shapes.BufferMitre(Shapes.Translate(Shapes.SweepUp(Shapes.Orient(foot), high - low).V, 0, low), width / 2));
        foreach (var s in parts) Canvas!.Outline(s.panel(0, s.length, low, high), color, width, high > height + 1e-6 ? null : headShape, within);
    }

    /// <summary>頭を塗る。壁の上面とは、境目の線を残さずにつながる。color を書かなければ、壁の上面の色。shape は、頭の形（書かなければ、足元と同じ形）</summary>
    public void head(string? color = null, ScriptPath? shape = null, string? line = null) =>
        Canvas!.Join(shape ?? headShape, wall, color ?? cap, line ?? lineColor, lineWidth);

    /// <summary>標準の柱を描く（面・輪郭線・頭）</summary>
    public void draw() { face(); lines(); head(); }
}
