using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>ミニゲームの画像 1 枚: ゲームでのスプライトの名前、置き換えた画像（無ければ、もとの画像）、もとの大きさ（画素）</summary>
public sealed record MinigameImage(string Sprite, AssetPack Pack, string Inner, int Width, int Height, bool Replaced);

/// <summary>
/// ミニゲーム（アセットの節 minigames）。
///   もとのミニゲーム   ゲームから取り込んだ物: class、prefab、source {"map", "mapId", "task"}（そのミニゲームを持つタスク）、sprites {スプライトの名前: {image, size}}
///   画像を変えた物     base にもとのミニゲーム（同じパックの UID か "パック/UID"）、images に {スプライトの名前: 画像}
///   プラグインの物     class にプラグインの型の名前（名前空間を含む）、plugin: true
/// Class・Source は base をたどって決めた物
/// </summary>
public sealed record MinigameInfo(AssetPack Pack, AssetItem Item, string Class, bool Plugin, JsonObject? Source, IReadOnlyList<MinigameImage> Images)
{
    public const string Section = "minigames";
    /// <summary>ゲームから取り込んだミニゲームのパック</summary>

    /// <summary>
    /// タスクの中身（Data・段階）を見ずに、終わったことだけを知らせるミニゲーム。どのタスクの 1 段階にも使える
    /// </summary>
    static readonly HashSet<string> Free = new()
    {
        "AcceptDivertPowerGame", "AdjustSteeringGame", "AirshipUploadGame", "BoardPassGame", "BuildSandcastleMinigame", "BurgerMinigame", "CrankGeneratorMinigame", "CrystalMinigame",
        "DivertPowerMinigame", "DressUpMinigame", "DrillMinigame", "FillCanistersGame", "FindCritterEggMinigame", "HoistSuppliesMinigame", "KeyMinigame", "MonitorOxyMinigame", "NavigationMinigame",
        "PlacePartsMinigame", "PolishRubyGame", "ProcessDataMinigame", "RoastMarshmallowFireMinigame", "RoastMarshmallowStickMinigame", "SafeMinigame", "SortMinigame", "SortSamplesMinigame",
        "SpecimenGame", "SweepMinigame", "TakePartsMinigame", "TelescopeGame", "TempMinigame", "TestFrisbeeMinigame", "ToiletMinigame", "TowelMinigame", "UnlockManifoldsMinigame", "VendingMinigame",
        "Weather1Game", "WeatherMinigame",
    };

    public bool Changed => Images.Any(i => i.Replaced);

    /// <summary>もとのミニゲームが original（クラス）のタスクで使えるか。サボタージュの復旧では、同じクラスだけ</summary>
    public bool Fits(string? original, bool sabotage = false) => Plugin && !sabotage || original == null || Class == original || !sabotage && Free.Contains(Class);

    public static MinigameInfo? Of(MapProject project, string? reference) =>
        project.Asset(Section, reference) is { } a ? Of(project.Packs, a.Pack, a.Item) : null;

    /// <summary>base が見つからない・自分に戻るときは null</summary>
    public static MinigameInfo? Of(IReadOnlyList<AssetPack> packs, AssetPack pack, AssetItem item)
    {
        var chain = new List<(AssetPack Pack, AssetItem Item)> { (pack, item) };
        while (chain[^1] is var (p, i) && i.Def["base"].Text() is { } b)
        {
            if (Find(packs, p, b) is not { } next || chain.Any(c => c.Item == next.Item)) return null;
            chain.Add(next);
        }
        var root = chain[^1].Item.Def;
        if (root["class"].Text() is not { } name) return null;
        var images = new List<MinigameImage>();
        foreach (var (sprite, v) in root["sprites"] as JsonObject ?? new())
        {
            var size = v!["size"]!.AsArray();
            var hit = chain.Select(c => (c.Pack, Image: (c.Item.Def["images"] as JsonObject)?[sprite].Text())).FirstOrDefault(c => c.Image != null);
            images.Add(hit.Image != null ? new(sprite, hit.Pack, hit.Image, (int)size[0]!, (int)size[1]!, true) : new(sprite, chain[^1].Pack, (string)v["image"]!, (int)size[0]!, (int)size[1]!, false));
        }
        return new MinigameInfo(pack, item, name, root["plugin"] is JsonValue pv && pv.TryGetValue<bool>(out var on) && on, root["source"] as JsonObject, images);
    }

    static (AssetPack Pack, AssetItem Item)? Find(IReadOnlyList<AssetPack> packs, AssetPack own, string reference)
    {
        if (Names.SplitAssetRef(reference) is not { } parts) return own.Find(Section, reference) is { } x ? (own, x) : null;
        return packs.FirstOrDefault(p => Names.Same(p.Id, parts.Pack)) is { } pack && pack.Find(Section, parts.Name) is { } item ? (pack, item) : null;
    }


    /// <summary>取り込んだミニゲームのうち、プレハブの名前が prefab の物のクラス（取り込んでいなければ null）</summary>
    public static string? ClassOf(MapProject project, string? prefab) => prefab == null ? null
        : project.Packs.SelectMany(p => p.Items).FirstOrDefault(i => i.Section == Section && i.Def["prefab"].Text() == prefab) is { } item ? item.Def["class"].Text() : null;
}
