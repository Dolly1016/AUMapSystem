using AUMapSystem.Core;

namespace AUMapSystem.Editor;

/// <summary>
/// ドアの開け方の選択肢（部屋の設定・ドアの設定で共通）: 0 は上の設定に従う（inherit に、その値の名前を添える）、1 は 10 秒で開く、2 はミニゲームで開ける
/// </summary>
public static class DoorOpeningChoices
{
    static readonly string?[] Values = { null, DoorOpenings.Auto, DoorOpenings.Minigame };

    public static string Name(string value) => UiText.T(value == DoorOpenings.Minigame ? "door.opening.minigame" : "door.opening.auto");

    public static List<ChoiceItem> Items(string inherit) => new() { ChoiceItem.Default(inherit), new(Name(DoorOpenings.Auto)), new(Name(DoorOpenings.Minigame)) };

    public static int Index(string? value) => Math.Max(0, Array.IndexOf(Values, value));

    public static string? Value(int index) => Values[Math.Clamp(index, 0, Values.Length - 1)];
}
