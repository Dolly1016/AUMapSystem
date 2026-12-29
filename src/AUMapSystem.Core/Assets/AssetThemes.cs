using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>
/// アセットテーマ: パックの目録の themes の節。いろいろなアセットの既定を 1 つにまとめた物。
/// 小さな分類（type）ごとに、持つ値が決まる:
///   building  建物のアセットテーマ。床（floor）・外壁（outerWall）・内壁（innerWall）のパターンと、縦開き（sideDoor）・横開き（frontDoor）のドアの種類。
///             値は、同じパックのアセットの UID
/// マップは style.themes.building、建物は theme でテーマを指す（"パック/UID"）。建物で書かなかったパターンは、
/// 建物の値 → 建物のテーマ → マップの style.patterns → マップのテーマ の順に決まる。ドアは、足すときに辺の向きでテーマのドアを選ぶ
/// </summary>
public static class AssetThemes
{
    /// <summary>目録の節</summary>
    public const string Section = "themes";

    /// <summary>小さな分類: 建物のアセットテーマ</summary>
    public const string Building = "building";
    /// <summary>小さな分類: マップのアセットテーマ。壁の色（cap）・縁の色（line）。値は色（#RRGGBB）</summary>
    public const string Map = "map";
    public const string Cap = "cap", Line = "line";
    /// <summary>マップのアセットテーマの値（画面の並び）</summary>
    public static readonly string[] MapSlots = { Cap, Line };
    /// <summary>壁の色・縁の色の既定（テーマにも無いとき）</summary>
    public const string DefaultCap = "#3B4A47", DefaultLine = "#151B1B";

    /// <summary>建物のアセットテーマの値（キー）</summary>
    public const string Floor = "floor", OuterWall = "outerWall", InnerWall = "innerWall", SideDoor = "sideDoor", FrontDoor = "frontDoor";

    /// <summary>建物のアセットテーマの値（画面の並び）と、指すアセットの節</summary>
    public static readonly (string Key, string Section)[] BuildingSlots =
    {
        (Floor, "patterns"), (OuterWall, "patterns"), (InnerWall, "patterns"), (SideDoor, "doors"), (FrontDoor, "doors"),
    };

    public static readonly string[] Types = { Building, Map };

    /// <summary>建物のアセットテーマの値 key に、このアセットの定義が使えるか（パターンの種別・ドアの種別が合う）</summary>
    public static bool Fits(string key, JsonObject? def) => def != null && key switch
    {
        Floor => PatternUses.Fits(PatternUses.Of(def), PatternUses.Floor),
        InnerWall => PatternUses.Fits(PatternUses.Of(def), PatternUses.InnerWall),
        OuterWall => PatternUses.Fits(PatternUses.Of(def), PatternUses.OuterWall),
        SideDoor => DoorKinds.Of(def) == DoorKinds.Side,
        _ => DoorKinds.Of(def) == DoorKinds.Front,
    };

    /// <summary>テーマの値の指す節（テーマの値でなければ null）</summary>
    public static string? SlotSection(string key) => BuildingSlots.FirstOrDefault(s => s.Key == key).Section;

    /// <summary>テーマの小さな分類（書かなければ建物）</summary>
    public static string TypeOf(JsonObject? def) => def?["type"].Text() ?? Building;

    /// <summary>テーマ（"パック/UID"）の値 key の指すアセット（"パック/UID"）。テーマが無いか、値を書いていなければ null</summary>
    public static string? Slot(MapProject project, string? theme, string key)
    {
        if (project.Asset(Section, theme) is not { } t) return null;
        if (t.Item.Def[key]?.GetValue<string>() is not { Length: > 0 } uid) return null;
        return Names.SplitAssetRef(uid) is { } ? uid : $"{t.Pack.Id}/{uid}";
    }

    /// <summary>建物 b（null ならマップ）の値 key: 建物のテーマ → マップの style の値（patterns。ドアは無し） → マップのテーマ</summary>
    public static string? Resolve(MapProject project, Building? b, string key)
    {
        var style = project.Map.Style;
        var mapTheme = style?.Themes?.Building;
        string? direct = key switch
        {
            Floor => style?.Patterns?.Floor,
            InnerWall => style?.Patterns?.Wall,
            OuterWall => style?.Patterns?.Exterior,
            _ => null,
        };
        return (b != null ? Slot(project, b.Theme, key) : null) ?? direct ?? Slot(project, mapTheme, key);
    }

    /// <summary>マップのアセットテーマ（style.themes.map）の色 key（cap・line）。無ければ null</summary>
    public static string? MapColor(MapProject project, string key) =>
        project.Asset(Section, project.Map.Style?.Themes?.Map) is { } t ? t.Item.Def[key]?.GetValue<string>() : null;

    /// <summary>壁の色: style.colors.cap → マップのアセットテーマ → 既定</summary>
    public static string CapColor(MapProject project) => project.Map.Style?.Colors?.Cap ?? MapColor(project, Cap) ?? DefaultCap;

    /// <summary>縁の色: style.colors.line → マップのアセットテーマ → 既定</summary>
    public static string LineColor(MapProject project) => project.Map.Style?.Colors?.Line ?? MapColor(project, Line) ?? DefaultLine;

    /// <summary>建物の床のパターンの既定（領域で書かなかった時）</summary>
    public static string? FloorOf(MapProject project, Building? b) => Resolve(project, b, Floor);

    /// <summary>建物の内壁（壁面）のパターン（walls.pattern → テーマ・マップ）</summary>
    public static string? InnerWallOf(MapProject project, Building b) => b.Walls?.Pattern ?? Resolve(project, b, InnerWall);

    /// <summary>建物の外壁の既定（walls.exterior を書かなかった時。テーマ・マップ）</summary>
    public static string? OuterWallOf(MapProject project, Building? b) => Resolve(project, b, OuterWall);

    /// <summary>建物 b に足すドアの種類: 横の辺（horizontal）なら横開き、縦の辺なら縦開きのドア（テーマ。無ければ null）</summary>
    public static string? DoorOf(MapProject project, Building? b, bool horizontal) => Resolve(project, b, horizontal ? FrontDoor : SideDoor);

    /// <summary>
    /// ドア type の、向きの違う壁（horizontal なら横の壁）に付く種類。そのままで付くなら type。
    /// 対になる物は、両方を並べたテーマ（建物 → マップ → パックにある物）、同じパックの、名前の始めが同じドア（polusFront と polusSide）、
    /// 建物 b に足すドアの種類、同じパックのどれか、の順に探す。無ければ null
    /// </summary>
    public static string? DoorFor(MapProject project, Building b, string type, bool horizontal)
    {
        if (project.AssetType("doors", type) is { } now && DoorKinds.Of(now.Def) == (horizontal ? DoorKinds.Front : DoorKinds.Side)) return type;
        var (from, to) = horizontal ? (SideDoor, FrontDoor) : (FrontDoor, SideDoor);
        var themes = new[] { b.Theme, project.Map.Style?.Themes?.Building }.Concat(project.Packs.SelectMany(p => p.Items.Where(i => i.Section == Section).Select(i => $"{p.Id}/{i.Uid}")));
        return themes.Where(t => Slot(project, t, from) is { } slot && Names.Same(slot, type)).Select(t => Slot(project, t, to)).FirstOrDefault(t => t != null)
            ?? SameSet(3) ?? DoorOf(project, b, horizontal) ?? SameSet(0);

        // 同じパックの、高さが同じドアのうち、名前の始めが common 文字以上同じで、いちばん長く同じ物
        string? SameSet(int common)
        {
            if (project.Asset("doors", type) is not { } own) return null;
            int Shared(string name) => name.Zip(own.Item.Name).TakeWhile(p => p.First == p.Second).Count();
            return own.Pack.Items.Where(i => i.Section == "doors" && DoorKinds.Of(i.Def) == (horizontal ? DoorKinds.Front : DoorKinds.Side)
                    && Math.Abs(MapLayout.DoorHeight(i.Def) - MapLayout.DoorHeight(own.Item.Def)) < 1e-6 && Shared(i.Name) >= common)
                .OrderByDescending(i => Shared(i.Name)).ThenBy(i => i.Name.Length).Select(i => $"{own.Pack.Id}/{i.Uid}").FirstOrDefault();
        }
    }
}

/// <summary>ドアのアセットの種別: 横開き（横の壁に付く。front）・縦開き（縦の壁に付く。side）</summary>
public static class DoorKinds
{
    public const string Front = "front", Side = "side";

    /// <summary>ドアの定義の種別（書いていなければ、部品の名前から。Left・Right を含めば縦開き）</summary>
    public static string Of(JsonObject? def) => Written(def) is { } k && (k == Front || k == Side) ? k
        : def?["template"].Text() is { } t && (t.Contains("Right") || t.Contains("Left")) ? Side : Front;

    /// <summary>書いてある種別（無ければ null）</summary>
    public static string? Written(JsonObject? def) => def?["kind"].Text();

    public static bool Known(string? kind) => kind is null or Front or Side;
}
