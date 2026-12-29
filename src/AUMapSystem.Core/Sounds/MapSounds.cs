namespace AUMapSystem.Core;

/// <summary>割り当てた環境音 1 つ</summary>
public sealed record AmbientUse
{
    /// <summary>環境音のアセット（"パック/UID"）</summary>
    public string Type { get; init; } = "";
    /// <summary>音量（0〜2）。書かなければアセットの値</summary>
    public double? Volume { get; init; }
    /// <summary>聞こえる距離。書かなければアセットの値</summary>
    public double? Distance { get; init; }
}

/// <summary>マップの音。書かない音は、ゲームの音のまま</summary>
public sealed record MapSounds
{
    /// <summary>足音の決まらない床の足音（"パック/UID"）</summary>
    public string? Footstep { get; init; }
    /// <summary>屋外で、足音のある背景の上でない所の足音</summary>
    public string? OutdoorFootstep { get; init; }
    /// <summary>マップのどこでも鳴る環境音。書かなければ、土台の船（Skeld）の環境音。空の並びなら、鳴らさない</summary>
    public List<AmbientUse>? Ambients { get; init; }
    /// <summary>屋外にいる間だけ鳴る環境音</summary>
    public List<AmbientUse>? OutdoorAmbients { get; init; }
    /// <summary>サボタージュの警報</summary>
    public string? Alarm { get; init; }
    /// <summary>ベントに入る音</summary>
    public string? VentEnter { get; init; }
    /// <summary>ベントから出る音</summary>
    public string? VentExit { get; init; }
    /// <summary>ベントの間を移動する音。移動のたびに、どれかが鳴る</summary>
    public List<string>? VentMove { get; init; }

    /// <summary>何も書いていないか</summary>
    public bool Empty => this is { Footstep: null, OutdoorFootstep: null, Ambients: null, OutdoorAmbients: null, Alarm: null, VentEnter: null, VentExit: null, VentMove: null };
}

/// <summary>領域・通路・背景の音</summary>
public sealed record AreaSounds
{
    /// <summary>足音のアセット（"パック/UID"）。書かなければ、床のパターンの足音</summary>
    public string? Footstep { get; init; }
    /// <summary>そこにいる間だけ鳴る環境音（距離のあるアセットは、離れても小さく聞こえる）。領域で書かなければ、建物の既定の領域の物。空の並びなら、鳴らさない</summary>
    public List<AmbientUse>? Ambients { get; init; }

    public static AreaSounds? OrNull(AreaSounds? s) => s is { Footstep: null, Ambients: null } ? null : s;

    /// <summary>領域の足音: 領域の指定 → 領域の床のパターン → 既定の領域の指定 → 床のパターン → マップの既定</summary>
    public static string? Footsteps(MapProject project, Building b, RegionItem? item)
    {
        var usual = b.Interior?.Regions?.Default;
        var own = item?.Floor?.Pattern;
        return item?.Sounds?.Footstep ?? SoundAssets.FootstepOf(project, own) ?? usual?.Sounds?.Footstep
            ?? (own == null ? SoundAssets.FootstepOf(project, usual?.Floor?.Pattern ?? AssetThemes.FloorOf(project, b)) : null) ?? project.Map.Sounds?.Footstep;
    }

    public static List<AmbientUse> AmbientsOf(Building b, RegionItem? item) => item?.Sounds?.Ambients ?? b.Interior?.Regions?.Default?.Sounds?.Ambients ?? [];
}
