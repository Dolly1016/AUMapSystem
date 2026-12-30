using System.Numerics;
using AUMapSystem.Imaging;
using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>
/// 3D モデルを、モデルの色と滑らかな陰影のまま写す。位置・大きさ・見る向きは、ModelPainter で描いた画像と同じになる
/// </summary>
static class ModelRenderer
{
    /// <summary>1 画素を、縦横いくつに分けて調べるか</summary>
    const int Fine = 3;
    /// <summary>隣り合う面の向きがこれより離れていれば、角として陰影を分ける（角度の余弦）</summary>
    const float Crease = 0.77f;
    /// <summary>陰になった所の明るさ</summary>
    const float Ambient = 0.5f;
    static readonly SKColor NoColor = new(0xB4, 0xB9, 0xC0);
    static readonly Vector3 Light = Vector3.Normalize(new(-0.45f, 0.9f, 0.7f));

    /// <returns>画像と、床の上の中心の位置（画像の画素）</returns>
    public static (Rgba8Image Image, SKPoint Origin) Draw(ModelFile model, ModelPose pose)
    {
        var points = Placed(model, pose);
        float down = (float)pose.Down;
        var flat = points.Select(p => new SKPoint(p.X, -p.Y + p.Z * down)).ToArray();
        var used = model.Triangles.SelectMany(t => new[] { t.A.Point, t.B.Point, t.C.Point }).Distinct().Select(i => flat[i]).ToList();
        var box = new SKRect(used.Min(p => p.X), used.Min(p => p.Y), used.Max(p => p.X), used.Max(p => p.Y));
        // 仕上げた画像の、外側の線の分だけ広げる
        float margin = Projector.MarginOf(new ModelSpec { Parts = [] });
        box.Inflate(margin, margin);
        var (width, height) = ((int)MathF.Ceiling(box.Width), (int)MathF.Ceiling(box.Height));
        Projector.CheckSize(width, height);
        SKPoint shift = new(-box.Left + (width - box.Width) / 2, -box.Top + (height - box.Height) / 2);

        var (wide, high) = (width * Fine, height * Fine);
        var close = new float[wide * high];
        var color = new SKColor[wide * high];
        Array.Fill(close, float.MinValue);
        var faces = model.Triangles.Select(t => Vector3.Cross(points[t.B.Point] - points[t.A.Point], points[t.C.Point] - points[t.A.Point])).ToArray();
        var smooth = new Vector3[points.Length];
        foreach (var (i, t) in model.Triangles.Index()) foreach (int p in new[] { t.A.Point, t.B.Point, t.C.Point }) smooth[p] += faces[i];
        foreach (var (index, t) in model.Triangles.Index())
        {
            var face = Patch.Unit(faces[index]);
            float toward = face.Z + face.Y * down;
            if (toward <= 0 && !t.Material.TwoSided) continue;
            float side = toward < 0 ? -1 : 1;
            float Shade(int point) => Bright(Patch.Unit(smooth[point]) is var n && Vector3.Dot(n, face) > Crease ? n * side : face * side);
            var (la, lb, lc) = (Shade(t.A.Point), Shade(t.B.Point), Shade(t.C.Point));
            float Near(int point) => points[point].Z + points[point].Y * down;
            var (na, nb, nc) = (Near(t.A.Point), Near(t.B.Point), Near(t.C.Point));
            Projector.Fill(flat[t.A.Point] + shift, flat[t.B.Point] + shift, flat[t.C.Point] + shift, Fine, wide, high, (at, a, b, c) =>
            {
                float near = a * na + b * nb + c * nc;
                if (near <= close[at]) return;
                close[at] = near;
                color[at] = Lit(t.Material.At(t.A.Uv * a + t.B.Uv * b + t.C.Uv * c) ?? NoColor, a * la + b * lb + c * lc);
            });
        }
        return (Shrink(color, width, height), shift);
    }

    /// <summary>高さをそろえ、傾けて、見る向きへ回した点。床の上の中心が原点</summary>
    static Vector3[] Placed(ModelFile model, ModelPose pose)
    {
        var (min, max) = model.Bounds();
        float scale = (float)pose.Height / Math.Max(max.Y - min.Y, 1e-6f);
        Vector3 origin = new((min.X + max.X) / 2, min.Y, (min.Z + max.Z) / 2);
        var turn = Matrix4x4.CreateFromQuaternion(Solid.Spin(pose.Rotate)) * Matrix4x4.CreateRotationY((float)(-pose.Turn * Math.PI / 180));
        return [.. model.Points.Select(p => Vector3.Transform((p - origin) * scale, turn))];
    }

    static float Bright(Vector3 normal) => Ambient + (1 - Ambient) * 1.15f * Math.Max(0, Vector3.Dot(normal, Light));

    static SKColor Lit(SKColor c, float light)
    {
        byte Times(byte v) => (byte)Math.Clamp(v * light, 0, 255);
        return new(Times(c.Red), Times(c.Green), Times(c.Blue));
    }

    static Rgba8Image Shrink(SKColor[] from, int width, int height)
    {
        var image = new Rgba8Image(width, height);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int r = 0, g = 0, b = 0, n = 0;
                for (int j = 0; j < Fine; j++)
                    for (int i = 0; i < Fine; i++)
                        if (from[(y * Fine + j) * width * Fine + x * Fine + i] is { Alpha: > 0 } c) (r, g, b, n) = (r + c.Red, g + c.Green, b + c.Blue, n + 1);
                if (n == 0) continue;
                int to = (y * width + x) * 4;
                (image.Data[to], image.Data[to + 1], image.Data[to + 2], image.Data[to + 3]) = ((byte)(r / n), (byte)(g / n), (byte)(b / n), (byte)(255 * n / (Fine * Fine)));
            }
        return image;
    }
}
