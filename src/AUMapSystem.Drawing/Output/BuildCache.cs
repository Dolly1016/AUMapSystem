using System.Security.Cryptography;
using System.Text;
using AUMapSystem.Core;

namespace AUMapSystem.Drawing;

/// <summary>建物の画像と、その PNG のバイト列（出力を書くときに作り直さない）。Hit はキャッシュから出したか</summary>
public sealed record CachedImage(Rgba8Image Image, byte[]? Png, Rgba8Image? Top, byte[]? TopPng, bool Hit = false);

/// <summary>
/// 生成した建物の画像のキャッシュ。置き場は &lt;プロジェクト&gt;/build/image-cache/&lt;建物の id&gt;.&lt;鍵&gt;.png（壁の天井は .top.png）。
/// 鍵は、画像を決める入力すべてのハッシュ:
///   共通   生成のプログラムの版・マップのスタイル・アセットパック（ファイルの大きさと時刻）
///   建物   建物の JSON・幾何の出力（RoomBuilder の Output）・マスクとカスタムレイヤーのファイル（大きさと時刻）
/// 入力が同じなら、描かずにキャッシュの画像を使う。描くときに診断が出た画像はキャッシュしない（使うときに診断が消えないように）。
/// 建物ごとに新しい方から Keep 個だけ残す（取り消しで戻ったときにも使える）
/// </summary>
public sealed class BuildCache
{
    public const int Keep = 4;

    public string Dir { get; }
    readonly string common;

    public BuildCache(MapProject project, string? dir = null)
    {
        Dir = dir ?? Path.Combine(project.Root, "build", "image-cache");
        var sb = new StringBuilder();
        sb.Append(typeof(BuildCache).Assembly.ManifestModule.ModuleVersionId).Append('|').Append(typeof(LayeredImage).Assembly.ManifestModule.ModuleVersionId).Append('|');
        sb.Append(ModelJson.Write(project.Map.Style ?? new MapStyle())).Append('|');
        foreach (var p in project.Packs) sb.Append(PackStamp(p)).Append('|');
        common = sb.ToString();
    }

    /// <summary>鍵（共通の入力と、建物ごとの入力のハッシュ）</summary>
    public string Key(params string?[] parts)
    {
        var sb = new StringBuilder(common);
        foreach (var p in parts) sb.Append(p ?? "∅").Append('\u001f');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..24].ToLowerInvariant();
    }

    /// <summary>ファイルの印（大きさと書いた時刻。無ければ「無い」）</summary>
    public static string FileStamp(string path)
    {
        var fi = new FileInfo(path);
        return fi.Exists ? $"{path}:{fi.Length}:{fi.LastWriteTimeUtc.Ticks}" : $"{path}:none";
    }

    static string PackStamp(AssetPack p)
    {
        if (p.IsGame) return $"{p.Key}|{p.Version}|{p.Stamp!("")}";
        if (p.ZipPath != null) return FileStamp(p.ZipPath);
        if (p.Stamp is { } stamp) return $"{p.Key}|{p.Manifest.ToJsonString()}|{string.Join("|", p.Files.Order(StringComparer.Ordinal).Select(f => $"{f}:{stamp(f)}"))}";
        if (p.Directory == null || !System.IO.Directory.Exists(p.Directory)) return p.Id;
        var sb = new StringBuilder(p.Directory);
        foreach (var f in System.IO.Directory.EnumerateFiles(p.Directory, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal))
            sb.Append('|').Append(FileStamp(f));
        return sb.ToString();
    }

    string PathOf(string id, string key, bool top) => Path.Combine(Dir, $"{id}.{key}{(top ? ".top" : "")}.png");

    /// <summary>キャッシュにあれば読む（使った印に時刻を新しくする）。壊れていたら無いのと同じ</summary>
    public CachedImage? Get(string id, string key, bool hasTop)
    {
        var path = PathOf(id, key, false);
        var topPath = PathOf(id, key, true);
        if (!File.Exists(path) || (hasTop && !File.Exists(topPath))) return null;
        try
        {
            var png = File.ReadAllBytes(path);
            byte[]? topPng = hasTop ? File.ReadAllBytes(topPath) : null;
            var hit = new CachedImage(Png.Decode(png), png, topPng != null ? Png.Decode(topPng) : null, topPng, true);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            return hit;
        }
        catch (Exception e) when (Faults.IsLibrary(e)) { return null; }
    }

    /// <summary>キャッシュに書く（書けなくても生成は続ける）。古い物を消す。PNG はゲームに出す形（透明な画素に近くの色を入れた物。EdgeBleed）</summary>
    public CachedImage Put(string id, string key, Rgba8Image image, Rgba8Image? top)
    {
        var item = new CachedImage(image, EdgeBleed.Png(image), top, top != null ? EdgeBleed.Png(top) : null);
        try
        {
            Directory.CreateDirectory(Dir);
            Write(PathOf(id, key, false), item.Png!);
            if (item.TopPng != null) Write(PathOf(id, key, true), item.TopPng);
            Prune(id);
        }
        catch (Exception e) when (Faults.IsFile(e)) { }
        return item;
    }

    static void Write(string path, byte[] bytes)
    {
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, path, overwrite: true);
    }

    void Prune(string id)
    {
        var old = Directory.GetFiles(Dir, id + ".*.png").Where(f => !f.EndsWith(".top.png"))
            .OrderByDescending(File.GetLastWriteTimeUtc).Skip(Keep).ToList();
        foreach (var f in old)
        {
            File.Delete(f);
            var t = f[..^4] + ".top.png";
            if (File.Exists(t)) File.Delete(t);
        }
    }

    // ---------------------------------------------------------------- 部屋・通路の画像

    /// <summary>部屋の建物の画像（RoomRenderer.Render）。入力が同じならキャッシュから</summary>
    public CachedImage? Room(MapProject project, LoadedBuilding lb, RoomBuildResult res, PatternLibrary lib, DiagnosticLog diags,
        Neighbors? others = null)
    {
        var b = lb.Building;
        var key = Key("room", ModelJson.Write(b), b.Frames == null ? null : ModelJson.Write(b.Frames), string.Join("|", (b.Doors ?? []).Select(d => d.Reach)), CanonicalJson.Write(res.Output), others?.Key,   // 外壁と上面の縁を切るほかの部屋の建物の形
            string.Join("|", (b.Masks ?? new()).Select(m => FileStamp(Path.Combine(project.Root, m.Image)))),
            b.Artwork != null ? FileStamp(Path.Combine(project.Root, b.Artwork.Image)) : null,   // カスタムレイヤーの PSD
            string.Join("|", (b.Objects ?? new()).Select(o => ObjectInfo.Of(project, o, canvas: ObjectsBuilder.LocalCanvas(res, lb))).OfType<ObjectInfo>().Where(x => x.Bake)
                .Select(x => $"{x.Pack.FileKey(x.Image)}@{x.Pack.Version}")));   // 焼き込むオブジェクトの画像
        bool hasTop = b.Outline.AsVertices() is { WallTopOverlay: not null };
        if (Get(lb.Placement.Id, key, hasTop) is { } hit) return hit;
        var log = new DiagnosticLog();
        var img = RoomRenderer.Render(project, lb, res, lib, log, out var top, others: others);
        diags.AddRange(log.Items);
        if (img == null) return null;
        if (log.Items.Count > 0) return new CachedImage(img, EdgeBleed.Png(img), top, top != null ? EdgeBleed.Png(top) : null);
        return Put(lb.Placement.Id, key, img, top);
    }
}
