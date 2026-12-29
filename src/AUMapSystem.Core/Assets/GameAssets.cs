using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>ゲームの画像 1 枚: プラグインが実行時に探すときの、スプライトの名前と、もとの大きさ。Map は、使っているマップ</summary>
public sealed record GameImage(string Sprite, int Width, int Height, string Map);

/// <summary>
/// Among Us のアセット（パック amongUs）。ゲームの中のどのデータを使うかと、大きさだけを持ち、画像や音は持たない。
///   ツールに入っている一覧     GameAssets/pack.json（aumap-game list で作る）。節はほかのパックと同じ。media はファイルの一覧:
///                              画像は {"size": [幅, 高さ], "sprite", "native": [もとの幅, 高さ], "map"}、音は {}
///   手元の Among Us から抽出した物   GameData.Dir/media/（aumap-game import）。エディタの表示と試聴にだけ使う
///   書き出したマップ           ゲームの画像と音は入れない。プラグインが、実行時にゲームから探す
/// 抽出していない画像を読むと、表示できないことを示す模様（Unavailable）になる
/// </summary>
public static class GameAssets
{
    public const string Id = "amongUs", Version = "1.0.0";
    public const string MediaSection = "media";
    /// <summary>前の、種類ごとに分かれていたパック。UID は同じなので、参照はそのまま使える</summary>
    static readonly string[] OldIds = ["amongUsConsoles", "amongUsDevices", "amongUsSurfaces", "amongUsMinigames", "amongUsSounds"];

    public static bool Is(string id) => string.Equals(id, Id, StringComparison.OrdinalIgnoreCase) || IsOld(id);
    public static bool IsOld(string id) => OldIds.Contains(id, StringComparer.OrdinalIgnoreCase);

    /// <summary>一覧のディレクトリ（ツールの出力の GameAssets/）</summary>
    public static string Dir => Path.Combine(AppContext.BaseDirectory, "GameAssets");
    /// <summary>抽出した画像と音のディレクトリ</summary>
    public static string MediaDir => Path.Combine(GameData.Dir, "media");
    /// <summary>どのゲームから抽出したか。書き終えてから置くので、これがあれば、抽出は終わっている</summary>
    public const string StampFile = "extracted.json";
    /// <summary>手元の Among Us から抽出してあるか</summary>
    public static bool Extracted => File.Exists(Path.Combine(MediaDir, StampFile));

    static readonly Lazy<JsonObject> manifest = new(() => JsonNode.Parse(File.ReadAllText(Path.Combine(Dir, "pack.json")))!.AsObject());
    public static JsonObject Manifest => manifest.Value;
    /// <summary>一覧の中身のハッシュ（一覧が変わったら、抽出し直す）</summary>
    public static string ListHash => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(Dir, "pack.json"))));

    static readonly Dictionary<string, AssetPack> read = new();

    /// <summary>除染室の煙（Polus）のアセットの UID</summary>
    static readonly string SmokeUid = AssetPack.DerivedUid("objects", "particles/Polus/LowerDecon/ParticlesLeft");
    /// <summary>除染室が出す煙</summary>
    public static (AssetPack Pack, JsonObject Def) DecontaminationSmoke => Read() is var pack ? (pack, pack.ByUid(SmokeUid)!.Def) : default;

    /// <summary>新しいマップが使うパックの指定（一覧はツールに入っているので、sha256 は書かない）</summary>
    public static PackRef Ref => new() { Id = Id, Version = Version };

    /// <summary>
    /// 書き出すマップに焼き込む、ゲームの床・壁（部屋の画像の一部になるので、実行時には差し替えられない）。使っているパターンの名前。
    /// 抽出していなければ、書き出せない
    /// </summary>
    public static IEnumerable<string> Baked(MapProject project)
    {
        var used = AssetCatalog.Usage(project);
        return project.Packs.Where(p => p.IsGame).SelectMany(p => p.Items.Where(i => i.Section == "patterns" && used.ContainsKey(Names.Normalize($"{p.Id}/{i.Uid}")))).Select(i => i.Name).Distinct();
    }

    public static AssetPack Read(string id = Id, string version = Version)
    {
        var media = Manifest[MediaSection]!.AsObject();
        var dir = MediaDir;
        var stamp = Path.Combine(dir, StampFile);
        var made = File.Exists(stamp) ? File.GetLastWriteTimeUtc(stamp).Ticks.ToString() : "";
        lock (read)
        {
            var key = $"{id}|{version}|{dir}|{made}";
            return read.TryGetValue(key, out var pack) ? pack : read[key] = Make(id, version, media, dir, made);
        }
    }

    static AssetPack Make(string id, string version, JsonObject media, string dir, string made) =>
        AssetPack.Create(Manifest, id, version, media.Select(kv => kv.Key).ToList(), null, null) with
        {
            Key = $"{Id}|{dir}", Media = media, Stamp = _ => made,
            Reader = inner => media[inner] is not JsonObject m ? null : Extract(dir, inner) ?? (Size(m) is var (w, h) ? Unavailable.Png(w, h) : null),
        };

    static byte[]? Extract(string dir, string inner)
    {
        var path = Path.Combine(dir, inner);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    internal static (int, int)? Size(JsonObject media) => media["size"] is JsonArray a ? ((int)a[0]!, (int)a[1]!) : null;
}
