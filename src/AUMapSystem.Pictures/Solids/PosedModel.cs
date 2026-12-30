using AUMapSystem.Imaging;

namespace AUMapSystem.Draw;

/// <summary>
/// 3D モデルのファイル 1 つを、向きと高さを決めて、ふつうの描き方で描く（マップに置いて、向きと大きさを決めている間の画像）。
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
    /// <param name="height">モデルの高さ（画素）</param>
    /// <returns>画像と、床の上の中心の位置（左下からの割合）</returns>
    public static (Rgba8Image Image, double PivotX, double PivotY) Draw(string path, Func<string, byte[]?> files, string key, double turn, double down, double height)
    {
        var spec = new ModelSpec
        {
            View = new() { Turn = turn, Down = down },
            Parts = [new MeshSolid { File = path, Height = height, Color = "#9aa2ab", Loaded = Model(key, () => ModelFile.Load(path, inner => files(inner))) }],
        };
        var (image, origin) = ModelPainter.Draw(spec);
        return (image, Math.Round(origin.X / image.Width, 4), Math.Round(1 - origin.Y / image.Height, 4));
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
