using AUMapSystem.Imaging;

namespace AUMapSystem.Draw;

/// <summary>3D モデルの姿。どの値も、ModelSpec に書く物と同じ</summary>
/// <param name="Rotate">立体を傾ける角度（Solid.Rotate）</param>
/// <param name="Height">モデルの高さ（画素）</param>
public sealed record ModelPose(double Turn, double Down, double[] Rotate, double Height);

/// <summary>
/// 3D モデルのファイル 1 つを、姿を決めてレンダリングする（マップに置いて、向きと大きさを決めている間の画像）。
/// 読んだモデルは、向きを変えるたびに読み直さないように、少しだけ覚えておく
/// </summary>
public static class PosedModel
{
    const int Remembered = 4;
    static readonly LinkedList<(string Key, ModelFile Model)> recent = new();

    public static IReadOnlyCollection<string> Extensions => ModelFile.Extensions;

    /// <summary>モデルが使うファイル（モデルのファイルと、色のファイル・画像）。モデルのあるディレクトリから見たパス → 中身。読めないモデルなら DrawException</summary>
    public static Dictionary<string, byte[]> Files(string path)
    {
        var used = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        ModelFile.Load(Path.GetFileName(path), inner =>
        {
            var file = Path.GetFullPath(Path.Combine(directory, inner));
            if (!File.Exists(file)) return null;
            var relative = Path.GetRelativePath(directory, file).Replace('\\', '/');
            if (relative.StartsWith("..") || Path.IsPathRooted(relative)) throw new DrawException($"3D モデルが、ほかのディレクトリのファイルを使っています（{inner}）。GLB に書き出してください");
            return used[relative] = File.ReadAllBytes(file);
        });
        return used;
    }

    /// <param name="path">モデルのファイル</param>
    /// <param name="files">モデルのあるディレクトリから見たパスのファイルを読む</param>
    /// <param name="key">中身を見分ける鍵</param>
    /// <returns>画像と、床の上の中心の位置（左下からの割合）</returns>
    public static (Rgba8Image Image, double PivotX, double PivotY) Render(string path, Func<string, byte[]?> files, string key, ModelPose pose)
    {
        var (image, origin) = ModelRenderer.Draw(Model(key, () => ModelFile.Load(path, inner => files(inner))), pose);
        return (image, Math.Round(origin.X / image.Width, 4), Math.Round(1 - origin.Y / image.Height, 4));
    }

    /// <summary>横と奥行きの長い方に対する、高さの割合</summary>
    public static double Proportion(string path, Func<string, byte[]?> files, string key)
    {
        var (min, max) = Model(key, () => ModelFile.Load(path, inner => files(inner))).Bounds();
        return (max.Y - min.Y) / Math.Max(Math.Max(max.X - min.X, max.Z - min.Z), 1e-6);
    }

    static ModelFile Model(string key, Func<ModelFile> load)
    {
        lock (recent)
        {
            var found = recent.FirstOrDefault(r => r.Key == key);
            if (found.Model != null) recent.Remove(found); else found = (key, load());
            recent.AddFirst(found);
            if (recent.Count > Remembered) recent.RemoveLast();
            return found.Model;
        }
    }
}
