using AUMapSystem.Core;

namespace AUMapSystem.Editor;

/// <summary>
/// オブジェクトの描く位置の選択肢: 0 はアセットの既定（その値の名前を添える）、1 は背面、2 はジャスト、3 は前面、4 は背景の後ろ（屋外だけ）
/// </summary>
public static class ObjectLayerChoices
{
    static readonly string?[] Values = { null, ObjectLayers.Back, ObjectLayers.Just, ObjectLayers.Front, ObjectLayers.Under };

    public static string Name(string value) => value switch
    {
        ObjectLayers.Back => UiText.T("object.layer.back"),
        ObjectLayers.Front => UiText.T("object.layer.front"),
        ObjectLayers.Under => UiText.T("object.layer.under"),
        _ => UiText.T("object.layer.just"),
    };

    public static List<ChoiceItem> Items(string assetValue, bool outdoor = false)
    {
        List<ChoiceItem> items =
        [
            ChoiceItem.Default(UiText.T("asset.default", new { value = Name(assetValue) })),
            new(Name(ObjectLayers.Back)), new(Name(ObjectLayers.Just)), new(Name(ObjectLayers.Front)),
        ];
        if (outdoor) items.Add(new(Name(ObjectLayers.Under)));
        return items;
    }

    public static int Index(string? value) => Math.Max(0, Array.IndexOf(Values, value));

    public static string? Value(int index) => Values[Math.Clamp(index, 0, Values.Length - 1)];
}
