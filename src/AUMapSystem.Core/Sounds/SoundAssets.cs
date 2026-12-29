using System.Text.Json;
using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>ゲームに入っている音。ゲームの中では、名前と長さで探す（名前だけでは、違う音が 2 つあることがある）</summary>
public sealed record GameSound(string Clip, double Length);

/// <summary>
/// 音のアセット（節 sounds）。file（パックの中の audio/ の音のファイル）か、game（ゲームの音 {"clip", "length"}）。
/// ゲームの音は、file があっても試聴にだけ使い、出力には名前だけを書く（ゲームの音を配らない）
/// </summary>
public sealed record SoundInfo(AssetPack Pack, AssetItem Item, string? File, GameSound? Game)
{
    /// <summary>参照（"パック/UID"）</summary>
    public string Ref => $"{Pack.Id}/{Item.Uid}";
    public byte[]? Read() => File == null ? null : Pack.Read(File);

    public static SoundInfo Of(AssetPack pack, AssetItem item)
    {
        var game = item.Def["game"] as JsonObject;
        return new SoundInfo(pack, item, SoundAssets.Text(item.Def["file"]), SoundAssets.Text(game?["clip"]) is { } clip ? new GameSound(clip, game!["length"].Number() ?? 0) : null);
    }
}

/// <summary>足音のアセット（節 footsteps）。1 歩ごとに、sounds の音のどれかが鳴る</summary>
public sealed record FootstepInfo(AssetPack Pack, AssetItem Item, List<SoundInfo> Sounds);

/// <summary>
/// 環境音のアセット（節 ambients）。くり返し鳴る音 1 つと、鳴り方。
/// Distance は、置いた所（領域なら中心）から離れたときに、聞こえなくなる距離。書かなければ、割り当てた範囲の中でだけ鳴る。
/// Walls は、オブジェクトに付けたときに、間の壁 1 枚ごとに下げる音量。Muffled はこもった音。Fade は、音量の変わる速さ
/// </summary>
public sealed record AmbientInfo(AssetPack Pack, AssetItem Item, SoundInfo? Sound, double Volume, double? Distance, double? Walls, bool Muffled, double Fade)
{
    public const double DefaultVolume = 1, DefaultFade = 1, MaxVolume = 2;
    /// <summary>オブジェクトに付けた環境音の、距離の既定</summary>
    public const double DefaultDistance = 8;
}

/// <summary>音のアセットの節と、アセットどうしの参照</summary>
public static class SoundAssets
{
    public const string Sounds = "sounds", Footsteps = "footsteps", Ambients = "ambients";
    /// <summary>音のファイルを置くディレクトリ</summary>
    public const string Folder = "audio/";
    /// <summary>ゲームから取り込んだ音のパック</summary>

    /// <summary>節 section のアセットが、音のアセットを指すキーと、指す先の節（List なら、参照の並び）</summary>
    public static IEnumerable<(string Key, string Target, bool List)> References(string section) => section switch
    {
        Footsteps => [("sounds", Sounds, true)],
        Ambients => [("sound", Sounds, false)],
        "patterns" => [("footstep", Footsteps, false)],
        "doors" => [("openSound", Sounds, false), ("closeSound", Sounds, false)],
        _ => [],
    };

    /// <summary>定義 def が指す音のアセット（場所、指す先の節、参照。文字列でない値は null）</summary>
    public static IEnumerable<(string Pointer, string Target, string? Reference)> ReferencesOf(string section, JsonObject def)
    {
        foreach (var (key, target, list) in References(section))
            if (def[key] is JsonArray all && list) for (int i = 0; i < all.Count; i++) yield return ($"{key}/{i}", target, Text(all[i]));
            else if (def[key] is { } one) yield return (key, target, list ? null : Text(one));
    }

    /// <summary>アセットの中の参照（同じパックの UID か "パック/UID"）が指すアセット</summary>
    public static (AssetPack Pack, AssetItem Item)? Find(IReadOnlyList<AssetPack> packs, AssetPack own, string section, string? reference)
    {
        if (reference == null) return null;
        if (Names.SplitAssetRef(reference) is not { } parts) return own.Find(section, reference) is { } x ? (own, x) : null;
        return packs.FirstOrDefault(p => Names.Same(p.Id, parts.Pack)) is { } pack && pack.Find(section, parts.Name) is { } item ? (pack, item) : null;
    }

    static SoundInfo? Sound(IReadOnlyList<AssetPack> packs, AssetPack own, string? reference) => Find(packs, own, Sounds, reference) is { } a ? SoundInfo.Of(a.Pack, a.Item) : null;

    public static FootstepInfo Footstep(IReadOnlyList<AssetPack> packs, AssetPack pack, AssetItem item) =>
        new(pack, item, (item.Def["sounds"] as JsonArray ?? []).Select(s => Sound(packs, pack, Text(s))).OfType<SoundInfo>().ToList());

    public static AmbientInfo Ambient(IReadOnlyList<AssetPack> packs, AssetPack pack, AssetItem item) =>
        new(pack, item, Sound(packs, pack, Text(item.Def["sound"])), item.Def["volume"].Number() ?? AmbientInfo.DefaultVolume, item.Def["distance"].Number(), item.Def["walls"].Number(),
            item.Def["muffled"].Flag() == true, item.Def["fade"].Number() ?? AmbientInfo.DefaultFade);

    /// <summary>ドアの種類の、開く音か閉まる音（key は openSound か closeSound）</summary>
    public static SoundInfo? DoorSound(IReadOnlyList<AssetPack> packs, AssetPack pack, JsonObject def, string key) => Sound(packs, pack, Text(def[key]));

    /// <summary>床のパターンの足音（"パック/UID"。無ければ null）</summary>
    public static string? FootstepOf(MapProject project, string? pattern) =>
        project.Asset("patterns", pattern) is { } p && Find(project.Packs, p.Pack, Footsteps, Text(p.Item.Def["footstep"])) is { } f ? $"{f.Pack.Id}/{f.Item.Uid}" : null;

    internal static string? Text(JsonNode? n) => n.Text() is { } s && s.Trim().Length > 0 ? s : null;
}
