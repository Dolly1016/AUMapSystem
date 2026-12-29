using System.Text.Json.Nodes;
using AUMapSystem.Core;
using static AUMapSystem.Editor.Ops;

namespace AUMapSystem.Editor;

/// <summary>前面マスクで塗った所を描く位置の欄。柵とオブジェクトのインスペクタと、ペイントで共通</summary>
public static class FrontDepthFields
{
    /// <param name="target">操作で、マスクを付けた物を指す引数</param>
    /// <param name="y">指定した位置の y（建物の座標）</param>
    /// <param name="pick">画面で位置を選び始める（選べない画面なら null）</param>
    public static void Add(PropertySheet sheet, (string Key, JsonNode Value) target, FrontMask? mask, double? y, Action<string, JsonObject> apply, Action? pick)
    {
        JsonObject Set(string depth, double? at = null)
        {
            var op = Op("frontMask.depth", (target.Key, target.Value.DeepClone()), ("depth", depth));
            if (at != null) op["y"] = at;
            return op;
        }
        const string Label = "frontMask.depth.label";
        var depth = FrontMaskDepths.Of(mask);
        sheet.Choice(UiText.T("frontMask.depth"), [UiText.T("object.layer.front"), UiText.T("object.layer.just"), UiText.T("frontMask.depth.at")], Array.IndexOf(FrontMaskDepths.All, depth), i =>
        {
            apply(Label, Set(FrontMaskDepths.All[i]));
            if (FrontMaskDepths.All[i] == FrontMaskDepths.At) pick?.Invoke();
        });
        if (depth != FrontMaskDepths.At) return;
        sheet.NumberField(UiText.T("frontMask.depth.y"), y, null, v => { if (v != null) apply(Label, Set(FrontMaskDepths.At, v)); });
        if (pick != null) sheet.Button(UiText.T("frontMask.depth.pick"), pick);
    }
}
