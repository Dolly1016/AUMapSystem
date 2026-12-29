using System.Text.Json;
using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>
/// メッシュアセットの絵の面 1 つ。形（shape）を色（color）で塗る。rim を書けば縁の内側に帯を描く。
/// 散布ブラシの面は、色を書かなければ、散布の色（colors か color）で塗る
/// </summary>
public sealed record MeshFace
{
    /// <summary>塗る色。散布ブラシで書かなければ、散布の色</summary>
    public string? Color { get; init; }
    /// <summary>面の形（アセットの座標）</summary>
    public ShapeSpec Shape { get; init; } = new();
    /// <summary>縁の内側の帯</summary>
    public RimSpec? Rim { get; init; }
}

/// <summary>
/// メッシュアセット: 背景メッシュに描く小さな絵。パックの目録の節:
///   scatterBrushes  散布ブラシ。散布（paint の scatter）がばらまく絵。{ "faces": [...], "jitter": 0〜0.5 }。
///                   絵の大きさ（外接する四角の長い辺）を散布の size に合わせ、四角の真ん中を置く所にする。角度 0 は描いたままの向き。
///                   jitter は形の点を、1 つずつ絵の大きさ × jitter までずらす（同じブラシでも 1 つずつ形が違う）
///   meshStamps      メッシュスタンプ。決まった所に置く絵（paint の stamp）。{ "faces": [...] }。原点 (0, 0) を置く所に合わせる
/// faces は下から順に描く（後の面が上）。座標は 1 単位がワールドの 1 単位（スタンプ）
/// </summary>
public static class MeshAssets
{
    public const string BrushSection = "scatterBrushes";
    public const string StampSection = "meshStamps";

    /// <summary>散布ブラシの形の乱れの上限</summary>
    public const double MaxJitter = 0.5;

    /// <summary>絵の面（読めなければ空）</summary>
    public static List<MeshFace> Faces(JsonObject? def)
    {
        if (def?["faces"] is not JsonArray a) return new();
        try { return JsonSerializer.Deserialize<List<MeshFace>>(a.ToJsonString(), ModelJson.Options) ?? new(); }
        catch (JsonException) { return new(); }
    }

    /// <summary>絵の面を定義に書く</summary>
    public static void WriteFaces(JsonObject def, IEnumerable<MeshFace> faces) =>
        def["faces"] = JsonSerializer.SerializeToNode(faces.ToList(), ModelJson.Options);

    /// <summary>新しいメッシュアセットの面（原点を中心にした、直径 1 の丸い曲線）</summary>
    public static MeshFace NewFace(string? color) => new()
    {
        Color = color,
        Shape = new ShapeSpec { Curve = Enumerable.Range(0, 6).Select(i => new CurvePoint { At = new(Math.Round(0.5 * Math.Cos(i * Math.PI / 3), 3), Math.Round(0.5 * Math.Sin(i * Math.PI / 3), 3)) }).ToList() },
    };

    /// <summary>散布ブラシの形の乱れ（0〜MaxJitter。書かなければ 0）</summary>
    public static double Jitter(JsonObject? def) =>
        def?["jitter"] is JsonValue v && v.TryGetValue<double>(out var j) ? Math.Clamp(j, 0, MaxJitter) : 0;

    /// <summary>
    /// 絵の形を、曲線か多角形の点にした物（矩形は角の 4 点の多角形、円は 8 点の曲線）。点の並び（曲線なら角の印も）と、曲線か
    /// </summary>
    public static (List<CurvePoint> Points, bool Curve) Points(ShapeSpec s)
    {
        if (s.Curve is { } cv) return (cv.ToList(), true);
        if (s.Polygon is { } pg) return (pg.Select(p => new CurvePoint { At = p, Corner = true }).ToList(), false);
        if (s.Rect is { Length: 4 } r)
            return (new List<CurvePoint>
            {
                new() { At = new(r[0], r[1]), Corner = true }, new() { At = new(r[2], r[1]), Corner = true },
                new() { At = new(r[2], r[3]), Corner = true }, new() { At = new(r[0], r[3]), Corner = true },
            }, false);
        if (s.Circle is { } c)
            return (Enumerable.Range(0, 8).Select(k => new CurvePoint { At = new(c.Center.X + c.Radius * Math.Cos(k * Math.PI / 4), c.Center.Y + c.Radius * Math.Sin(k * Math.PI / 4)) }).ToList(), true);
        return (new(), false);
    }

    /// <summary>絵の外接する四角（面が無ければ null）。曲線は点で見る（曲線は点の外へ少しはみ出すことがある）</summary>
    public static (double X0, double Y0, double X1, double Y1)? Bounds(IEnumerable<MeshFace> faces, double tolerance = 0.005)
    {
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var f in faces)
        {
            var (pts, curve) = Points(f.Shape);
            var ring = curve ? SmoothCurves.Flatten(pts, true, tolerance) : pts.Select(p => p.At).ToList();
            foreach (var p in ring)
            {
                x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y);
            }
        }
        return x0 > x1 ? null : (x0, y0, x1, y1);
    }

    /// <summary>"パック/UID" の参照が指す、節 section のアセットの定義（無ければ null）</summary>
    public static JsonObject? Find(IEnumerable<AssetPack> packs, string section, string? reference)
    {
        if (reference == null || Names.SplitAssetRef(reference) is not { } parts) return null;
        return packs.FirstOrDefault(p => Names.Same(p.Id, parts.Pack))?.Find(section, parts.Name)?.Def;
    }

    /// <summary>絵の誤り（無ければ null）: faces が 1 つ以上あり、どの形も正しい。色は読める。jitter は 0〜0.5</summary>
    public static string? Check(JsonObject def, bool brush)
    {
        if (def["faces"] is not JsonArray { Count: > 0 }) return "faces";
        var faces = Faces(def);
        if (faces.Count == 0) return "faces";
        for (int i = 0; i < faces.Count; i++)
        {
            if (faces[i].Shape.Problem() != null) return $"faces/{i}/shape";
            if (faces[i].Color != null && !MapColor.TryParse(faces[i].Color!, out _)) return $"faces/{i}/color";
            if (faces[i].Rim is { } rim && (rim.Width is <= 0 || rim.Color != null && !MapColor.TryParse(rim.Color, out _))) return $"faces/{i}/rim";
        }
        if (brush && def["jitter"] is { } j && !(j is JsonValue v && v.TryGetValue<double>(out var x) && x >= 0 && x <= MaxJitter)) return "jitter";
        return null;
    }
}

/// <summary>
/// 散布の範囲のマスクの画素。Data は 1 画素 1 バイトの明るさ（上の行から）。128 以上を範囲にする（2 値）。
/// 位置（左下の角と 1 単位の画素の数）は PaintMaskSpec が持つ
/// </summary>
public sealed class PaintMask
{
    public const double DefaultPpu = 8;
    public int Width { get; }
    public int Height { get; }
    public byte[] Data { get; }

    public PaintMask(int width, int height, byte[]? data = null)
    {
        Width = width; Height = height;
        Data = data ?? new byte[width * height];
        if (Data.Length != width * height) throw new ArgumentException("size");
    }

    public PaintMask Clone() => new(Width, Height, (byte[])Data.Clone());

    /// <summary>画素 (x, y)（上の行が 0）が範囲か</summary>
    public bool On(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height && Data[y * Width + x] >= 128;

    /// <summary>ワールドの点 (wx, wy) が範囲か</summary>
    public bool Inside(PaintMaskSpec spec, double wx, double wy)
    {
        double ppu = spec.Ppu ?? DefaultPpu;
        int x = (int)Math.Floor((wx - spec.Origin.X) * ppu);
        int y = Height - 1 - (int)Math.Floor((wy - spec.Origin.Y) * ppu);
        return On(x, y);
    }

    /// <summary>範囲の画素の数</summary>
    public int Count => Data.Count(b => b >= 128);

    /// <summary>範囲の画素の入る四角（画素。無ければ null）</summary>
    public (int X0, int Y0, int X1, int Y1)? OnBounds()
    {
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                if (Data[y * Width + x] >= 128) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
        return x1 < 0 ? null : (x0, y0, x1, y1);
    }

    /// <summary>RGBA（行ごと、上の行から）から作る。明るさ（RGB の平均）× 不透明度</summary>
    public static PaintMask FromRgba(int width, int height, byte[] rgba)
    {
        var d = new byte[width * height];
        for (int i = 0; i < d.Length; i++)
            d[i] = (byte)Math.Round((rgba[i * 4] + rgba[i * 4 + 1] + rgba[i * 4 + 2]) / 3.0 * rgba[i * 4 + 3] / 255.0);
        return new PaintMask(width, height, d);
    }

    /// <summary>RGBA（範囲は白、外は透明な黒）</summary>
    public byte[] ToRgba()
    {
        var o = new byte[Width * Height * 4];
        for (int i = 0; i < Data.Length; i++)
        {
            byte v = Data[i] >= 128 ? (byte)255 : (byte)0;
            o[i * 4] = o[i * 4 + 1] = o[i * 4 + 2] = v;
            o[i * 4 + 3] = v;
        }
        return o;
    }
}
