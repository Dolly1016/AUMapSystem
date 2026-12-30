using System.Numerics;
using System.Text.Json;
using SkiaSharp;

namespace AUMapSystem.Draw;

/// <summary>3D モデルの中の材料。色か、色の画像を持つ</summary>
sealed record ModelMaterial(string Name, SKColor? Color = null, Texture? Texture = null, bool TwoSided = false)
{
    public SKColor? At(Vector2 uv) => Texture == null ? Color : Texture.At(uv, Color ?? SKColors.White);
}

/// <summary>三角形の角。Uv は、色の画像の中の位置（左上が 0）</summary>
readonly record struct ModelCorner(int Point, Vector2 Uv);

/// <param name="Part">モデルの中の、部品の名前</param>
readonly record struct ModelTriangle(ModelCorner A, ModelCorner B, ModelCorner C, ModelMaterial Material, string Part);

/// <summary>3D モデルのファイルの中身。Y が上。同じ位置の点は、1 つにまとめてある</summary>
sealed record ModelFile(Vector3[] Points, IReadOnlyList<ModelTriangle> Triangles)
{
    /// <summary>ファイルを読む。path は、モデルのファイルから見たパス。無ければ null</summary>
    public delegate byte[]? FileReader(string path);

    static readonly Dictionary<string, Func<string, FileReader, ModelFile>> Readers = new(StringComparer.OrdinalIgnoreCase) { [".obj"] = ObjFile.Read, [".gltf"] = GltfFile.Read, [".glb"] = GltfFile.Read };

    /// <summary>読めるファイルの拡張子</summary>
    public static IReadOnlyCollection<string> Extensions => Readers.Keys;

    public static ModelFile Load(string path) =>
        Load(Path.GetFileName(path), inner => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, inner) is var file && File.Exists(file) ? File.ReadAllBytes(file) : null);

    /// <param name="path">モデルのファイル。色のファイルや画像は、このファイルのあるディレクトリから探す</param>
    public static ModelFile Load(string path, FileReader files)
    {
        if (!Readers.TryGetValue(Path.GetExtension(path), out var read)) throw new DrawException($"3D モデルは {string.Join("・", Readers.Keys)} のどれかです: {path}");
        try
        {
            var model = read(path, files);
            return model.Triangles.Count == 0 ? throw new DrawException($"3D モデルに面がありません: {path}") : model;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new DrawException($"3D モデルを読めません: {e.Message}"); }
        catch (Exception e) when (e is FormatException or ArgumentException or IndexOutOfRangeException or JsonException or KeyNotFoundException or InvalidOperationException) { throw new DrawException($"3D モデルの中身が正しくありません（{path}）: {e.Message}"); }
    }

    /// <summary>面に使っている点の範囲</summary>
    public (Vector3 Min, Vector3 Max) Bounds()
    {
        var used = Triangles.SelectMany(t => new[] { t.A.Point, t.B.Point, t.C.Point }).Distinct().Select(i => Points[i]).ToList();
        return (used.Aggregate(Vector3.Min), used.Aggregate(Vector3.Max));
    }

    /// <summary>面を集める。向きのそろった、つぶれていない三角形だけを残す</summary>
    public sealed class Builder
    {
        readonly List<Vector3> points = [];
        readonly Dictionary<Vector3, int> index = [];
        readonly List<ModelTriangle> triangles = [];

        /// <summary>これから足す面の、部品の名前</summary>
        public string Part { get; set; } = "";

        public int Point(Vector3 p)
        {
            if (!index.TryGetValue(p, out int at)) { at = index[p] = points.Count; points.Add(p); }
            return at;
        }

        public void Triangle(ModelCorner a, ModelCorner b, ModelCorner c, ModelMaterial material)
        {
            if (a.Point != b.Point && b.Point != c.Point && c.Point != a.Point) triangles.Add(new(a, b, c, material, Part));
        }

        public ModelFile Build() => new([.. points], triangles);
    }
}

static class ModelFileReading
{
    public static byte[] Need(this ModelFile.FileReader files, string path) => files(path) ?? throw new FileNotFoundException($"{path} がありません");
}

/// <summary>モデルの色の画像</summary>
sealed class Texture
{
    readonly SKColor[] pixels;
    readonly int width, height;

    Texture(SKBitmap bitmap) => (pixels, width, height) = (bitmap.Pixels, bitmap.Width, bitmap.Height);

    public static Texture Of(byte[] data)
    {
        using var bitmap = SKBitmap.Decode(data) ?? throw new DrawException("3D モデルの色の画像を読めません（PNG か JPEG）");
        return new(bitmap);
    }

    /// <summary>画像の外は、繰り返す</summary>
    public SKColor At(Vector2 uv, SKColor tint)
    {
        static int Cell(float t, int n) => Math.Min((int)((t - MathF.Floor(t)) * n), n - 1);
        var c = pixels[Cell(uv.Y, height) * width + Cell(uv.X, width)];
        static byte Times(byte a, byte b) => (byte)(a * b / 255);
        return new(Times(c.Red, tint.Red), Times(c.Green, tint.Green), Times(c.Blue, tint.Blue));
    }
}
