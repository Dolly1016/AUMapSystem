using System.Security.Cryptography;
using System.Text;

namespace AUMapSystem.Core;

/// <summary>まだファイルの形にしていない中身（編集中の画像など。ファイルの形にするのに時間がかかるので、書くときまで待つ）</summary>
public interface IFileDraft
{
    byte[] ToBytes();
}

/// <summary>中身が決まっている下書き</summary>
public sealed record FileBytes(byte[] Bytes) : IFileDraft
{
    public byte[] ToBytes() => Bytes;
}

/// <summary>
/// マッププロジェクトの入力のファイル（プロジェクトのディレクトリからの相対パスで指す）。
/// まだ書いていない変更（pending）を重ねると、書いた後と同じ物として読める。操作の適用は、書く前にこれで読み直して確かめる
/// </summary>
public sealed class ProjectFiles
{
    /// <summary>建物のファイルのディレクトリ</summary>
    public const string BuildingDir = "map/buildings";

    public string Root { get; }
    /// <summary>まだ書いていない変更（相対パス → 中身。null は削除）</summary>
    readonly IReadOnlyDictionary<string, byte[]?> pending;
    /// <summary>まだ書いていない変更のうち、ファイルの形にしていない物</summary>
    readonly IReadOnlyDictionary<string, IFileDraft> drafts;

    /// <summary>マスク画像のディレクトリ</summary>
    public const string MaskDir = "map/masks";
    /// <summary>カスタムレイヤーのディレクトリ</summary>
    public const string ArtworkDir = "map/artwork";
    /// <summary>背景の散布の範囲の画像のディレクトリ</summary>
    public const string PaintDir = "map/paint";
    /// <summary>オブジェクトとして置いた 3D モデルのディレクトリ。pictures/ に、仕上げる前の画像を置く</summary>
    public const string ModelDir = "map/models";
    /// <summary>アセットのディレクトリと、その目録</summary>
    public const string AssetDir = "assets", AssetManifest = "assets/pack.json";

    public ProjectFiles(string root) : this(root, new Dictionary<string, byte[]?>(), new Dictionary<string, IFileDraft>()) { }

    ProjectFiles(string root, IReadOnlyDictionary<string, byte[]?> pending, IReadOnlyDictionary<string, IFileDraft> drafts) =>
        (Root, this.pending, this.drafts) = (Path.GetFullPath(root), pending, drafts);

    /// <summary>まだ書いていない変更を重ねた写し</summary>
    public ProjectFiles With(IReadOnlyDictionary<string, byte[]?> changes)
    {
        var all = new Dictionary<string, byte[]?>(pending, StringComparer.OrdinalIgnoreCase);
        var rest = new Dictionary<string, IFileDraft>(drafts, StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in changes) { all[Normalize(k)] = v; rest.Remove(Normalize(k)); }
        return new ProjectFiles(Root, all, rest);
    }

    /// <summary>ファイルの形にしていない変更を重ねた写し</summary>
    public ProjectFiles With(IReadOnlyDictionary<string, IFileDraft> changes)
    {
        var all = new Dictionary<string, IFileDraft>(drafts, StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in changes) all[Normalize(k)] = v;
        return new ProjectFiles(Root, pending, all);
    }

    IFileDraft? Draft(string relative) => drafts.GetValueOrDefault(Normalize(relative));

    /// <summary>ファイルの形にしていない中身が T なら、それ（無いか、ほかの形なら null）</summary>
    public T? Draft<T>(string relative) where T : class, IFileDraft => Draft(relative) as T;

    /// <summary>ファイルの形にしていない中身が、other と同じ物か（画素は比べない）</summary>
    public bool SameDraft(ProjectFiles other, string relative) => ReferenceEquals(Draft(relative), other.Draft(relative));

    /// <summary>まだ書いていない変更があるか</summary>
    public bool Pending(string relative) => drafts.ContainsKey(Normalize(relative)) || pending.ContainsKey(Normalize(relative));

    public static string Normalize(string relative) => relative.Replace('\\', '/');
    public string FullPath(string relative) => Path.Combine(Root, relative);
    public string Relative(string path) => Normalize(Path.GetRelativePath(Root, path));

    public bool Exists(string relative) => Draft(relative) != null || (pending.TryGetValue(Normalize(relative), out var b) ? b != null : File.Exists(FullPath(relative)));

    /// <summary>中身（無ければ null）</summary>
    public byte[]? Read(string relative)
    {
        if (Draft(relative) is { } draft) return draft.ToBytes();
        if (pending.TryGetValue(Normalize(relative), out var b)) return b;
        var p = FullPath(relative);
        return File.Exists(p) ? File.ReadAllBytes(p) : null;
    }

    public string ReadText(string relative)
    {
        var b = Read(relative) ?? throw new FileNotFoundException(relative);
        return Encoding.UTF8.GetString(b.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? b.AsSpan(3) : b);
    }

    /// <summary>map/buildings/ にある建物のファイル（相対パス。名前の順）</summary>
    public List<string> BuildingFiles()
    {
        var dir = FullPath(BuildingDir);
        var found = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.json").Select(Relative) : [];
        return found.Concat(pending.Keys.Where(k => k.StartsWith(BuildingDir + "/", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase).Where(Exists).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>directory にあるファイル（下のディレクトリも。相対パス。名前の順）</summary>
    List<string> FilesIn(string directory)
    {
        var dir = FullPath(directory);
        var found = Directory.Exists(dir) ? Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".tmp", StringComparison.Ordinal)).Select(Relative) : [];
        return found.Concat(pending.Keys.Concat(drafts.Keys).Where(k => k.StartsWith(directory + "/", StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase).Where(Exists).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>assets/ にあるファイル（同梱したパックの写し assets/packs/ は除く）</summary>
    public List<string> AssetFiles() => FilesIn(AssetDir).Where(f => !f.StartsWith(AssetDir + "/packs/", StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>中身を見分ける印。ファイルなら時刻と大きさ、まだ書いていない物なら中身から決める（無ければ空）</summary>
    public string Stamp(string relative)
    {
        if (Pending(relative)) return Read(relative) is { } b ? Convert.ToHexString(SHA256.HashData(b))[..16] : "";
        var f = new FileInfo(FullPath(relative));
        return f.Exists ? $"{f.LastWriteTimeUtc.Ticks:x}-{f.Length:x}" : "";
    }

    /// <summary>入力（.aumap か .auasset・建物のファイル・マスク画像・散布の範囲の画像・アセット）の版。どれかの中身が変わると変わる</summary>
    public string Revision(string main)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var f in BuildingFiles().Prepend(main).Concat(FilesIn(MaskDir)).Concat(FilesIn(PaintDir)).Concat(FilesIn(ModelDir)).Concat(AssetFiles()))
        {
            h.AppendData(Encoding.UTF8.GetBytes(f + "\n"));
            h.AppendData(SHA256.HashData(Read(f) ?? []));
        }
        return Convert.ToHexString(h.GetHashAndReset())[..16].ToLowerInvariant();
    }
}
