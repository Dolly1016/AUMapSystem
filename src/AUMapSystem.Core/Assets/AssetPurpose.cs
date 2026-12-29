namespace AUMapSystem.Core;

/// <summary>
/// アセットを選ぶ目的（設定する欄）。目的ごとに、選べる種類と、マップでの使い道（使っている所の印）が決まる。
/// Role はパターンの役割（PatternUses の Floor / InnerWall / OuterWall）、ThemeType はアセットテーマの分類（その目的でなければ null）
/// </summary>
public sealed record AssetPurpose(AssetKind Kind, string NameKey, params string[] UseKeys)
{
    public string? Role { get; private init; }
    public string? ThemeType { get; private init; }

    public static readonly AssetPurpose
        FloorPattern = new(AssetKind.Pattern, "AssetCatalog.PurposeName.1", "AssetCatalog.PurposeUses.1") { Role = PatternUses.Floor },
        InnerWallPattern = new(AssetKind.Pattern, "AssetCatalog.PurposeName.2", "AssetCatalog.PurposeUses.2", "AssetCatalog.PurposeUses.3") { Role = PatternUses.InnerWall },
        OuterWallPattern = new(AssetKind.Pattern, "AssetCatalog.PurposeName.3", "AssetCatalog.PurposeUses.4") { Role = PatternUses.OuterWall },
        PillarType = new(AssetKind.Pillar, "AssetCatalog.PurposeName.4", "AssetCatalog.KindName.3"),
        DoorType = new(AssetKind.Door, "AssetCatalog.PurposeName.5", "AssetCatalog.KindName.2"),
        BuildingTheme = new(AssetKind.Theme, "theme.building", "theme.building") { ThemeType = AssetThemes.Building },
        MapTheme = new(AssetKind.Theme, "theme.map", "theme.map") { ThemeType = AssetThemes.Map },
        ObjectType = Usual(AssetKind.Object, "AssetCatalog.KindName.5"), TaskType = Usual(AssetKind.Task, "AssetCatalog.KindName.6"),
        ScatterBrush = Usual(AssetKind.ScatterBrush, "asset.kind.scatterBrush"), MeshStamp = Usual(AssetKind.MeshStamp, "asset.kind.meshStamp"),
        RailingType = Usual(AssetKind.Railing, "asset.kind.railing"), FloorRimType = Usual(AssetKind.FloorRim, "asset.kind.floorRim"),
        MinigameType = Usual(AssetKind.Minigame, "asset.kind.minigame"), WindowType = Usual(AssetKind.Window, "asset.kind.window"), FrameType = Usual(AssetKind.Frame, "asset.kind.frame"),
        SoundType = Usual(AssetKind.Sound, "asset.kind.sound"), FootstepType = Usual(AssetKind.Footstep, "asset.kind.footstep"), AmbientType = Usual(AssetKind.Ambient, "asset.kind.ambient");

    /// <summary>種類の名前が、そのまま目的と使い道の名前になる物</summary>
    static AssetPurpose Usual(AssetKind kind, string key) => new(kind, key, key);

    public string Name => UiText.T(NameKey);
    /// <summary>目的に合った使い道の名前（AssetCatalog.Usage の値のうち、目的に合う物の始まり）</summary>
    public IReadOnlyList<string> Uses => UseKeys.Select(k => UiText.T(k)).ToList();

    /// <summary>この目的で選べるアセットか</summary>
    public bool Accepts(AssetEntry e) => e.Kind == Kind && (Role == null || PatternUses.Fits(AssetCatalog.UseOf(e), Role)) && (ThemeType == null || AssetThemes.TypeOf(e.Def) == ThemeType);
}
