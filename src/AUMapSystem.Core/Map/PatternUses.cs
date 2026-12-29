namespace AUMapSystem.Core;

/// <summary>
/// パターンの種別（アセットの目録 pack.json の patterns の use）。床・汎用壁・内壁・外壁。汎用壁は、内壁にも外壁にも使える。
/// 書かないパターンは種別なし（ドアのレール・柱・通路の壁など。床や壁の欄では、最後に出す）
/// </summary>
public static class PatternUses
{
    public const string Floor = "floor";
    public const string Wall = "wall";
    public const string InnerWall = "innerWall";
    public const string OuterWall = "outerWall";

    public static bool Known(string? use) => use is null or Floor or Wall or InnerWall or OuterWall;

    /// <summary>種別の名前（画面に出す）</summary>
    public static string Name(string? use) => use switch
    {
        Floor => UiText.T("PatternUses.Name.1"), Wall => UiText.T("PatternUses.Name.2"), InnerWall => UiText.T("PatternUses.Name.3"), OuterWall => UiText.T("PatternUses.Name.4"), null => UiText.T("PatternUses.Name.5"), _ => use,
    };

    /// <summary>種別 use のパターンを、役割 role（Floor / InnerWall / OuterWall）に使えるか。種別なしは、どこにでも使える（知らせない）</summary>
    public static bool Fits(string? use, string role) => use == null || use == role || (use == Wall && role is InnerWall or OuterWall);

    /// <summary>壁の種別か（汎用壁・内壁・外壁。壁は縦に繰り返さない）</summary>
    public static bool IsWall(string? use) => use is Wall or InnerWall or OuterWall;

    /// <summary>パターンの定義の種別（無ければ null）</summary>
    public static string? Of(System.Text.Json.Nodes.JsonObject? def) => def?["use"].Text();
}
