namespace AUMapSystem.Core;

/// <summary>
/// AUMapEditor に組み込みのアセット。アセットパック aumapDefault（版 1.0.0）として、ツールの出力の BuiltinAssets/ に置く。
/// 中身は自作の素材だけで、ゲームの素材は入れない:
///   床 tiles・内壁 panelWall（どちらも Shadow の Off・On）・外壁 brickWall・ドアの脇の壁 doorJamb、横開き frontDoor・縦開き sideDoor のドア、
///   建物のアセットテーマ default（床・内壁・外壁・2 種類のドア）とマップのアセットテーマ default（壁の色・縁の色）、
///   散布ブラシ 粒・ひびと、メッシュスタンプ 大きなひび（色の無い絵）
/// 新しいマップは、アセットを何も指定していなければ、このパックを使い、2 つのテーマを指定して作る（NewProjects.CreateMap）。
/// マップからはほかのパックと同じく「aumapDefault/UID」で指す。置き場（アセット置き場）には入れず、ツールと一緒に配る
/// </summary>
public static class BuiltinAssets
{
    public const string Id = "aumapDefault";
    public const string Version = "1.0.0";
    /// <summary>建物のアセットテーマ・マップのアセットテーマの UID</summary>
    public const string BuildingTheme = "a-dftb23", MapTheme = "a-dftm23";
    /// <summary>散布ブラシ「粒」「ひび」と、メッシュスタンプ「大きなひび」の UID</summary>
    public const string SpeckBrush = "a-dfsp23", CrackBrush = "a-dfck23", BigCrackStamp = "a-dfbc23";

    /// <summary>組み込みのアセットのディレクトリ（ツールの出力の BuiltinAssets/）</summary>
    public static string Dir => Path.Combine(AppContext.BaseDirectory, "BuiltinAssets");

    /// <summary>このパックか（id と版が組み込みの物）</summary>
    public static bool Is(string id, string version) => string.Equals(id, Id, StringComparison.OrdinalIgnoreCase) && version == Version;

    /// <summary>新しいマップが使うパックの指定（sha256 は書かない。ツールと一緒に配るので）</summary>
    public static PackRef Ref => new() { Id = Id, Version = Version };

    /// <summary>新しいマップのテーマ（マップ・建物）</summary>
    public static ThemeRefs Themes => new() { Map = $"{Id}/{MapTheme}", Building = $"{Id}/{BuildingTheme}" };
}
