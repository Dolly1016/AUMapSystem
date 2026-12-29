using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Operations;
using static AUMapSystem.Editor.Ops;

namespace AUMapSystem.Editor;

/// <summary>翻訳のウィンドウの、まだ保存していない編集。外部の変更との重なりは、キーと言語ごとに見る</summary>
public sealed class TranslationEdit(MapProject project) : PendingEdit("translations", project)
{
    protected override bool Adds(string op) => false;

    static Dictionary<(TranslationKey Key, string Language), string> Parts(MapProject p) =>
        Translations.Keys(p.Map).Distinct().SelectMany(k => Translations.Of(p.Map, k).Select(t => ((k, t.Key), t.Value))).ToDictionary(x => x.Item1, x => x.Value);

    public override bool Conflicts(MapProject next)
    {
        var (start, mine, theirs) = (Parts(Origin), Parts(Settled), Parts(next));
        var keys = Translations.Keys(next.Map);
        return start.Keys.Union(mine.Keys).Where(k => start.GetValueOrDefault(k) != mine.GetValueOrDefault(k)).Any(k =>
            !keys.Contains(k.Key)                                            // 訳した種類が無くなった（種類名の変更も）
            || theirs.GetValueOrDefault(k) != start.GetValueOrDefault(k) && theirs.GetValueOrDefault(k) != mine.GetValueOrDefault(k));
    }

    protected override JsonArray Restore(MapProject next)
    {
        var (start, theirs) = (Parts(Origin), Parts(next));
        return new(Translations.Keys(next.Map).Intersect(Translations.Keys(Origin.Map)).Select(key => (Key: key, Texts: start.Keys.Union(theirs.Keys)
                .Where(k => k.Key == key && start.GetValueOrDefault(k) != theirs.GetValueOrDefault(k)).Select(k => (k.Language, start.GetValueOrDefault(k))).ToArray()))
            .Where(x => x.Texts.Length > 0).Select(x => (JsonNode)Set(x.Key, x.Texts)).ToArray());
    }

    /// <summary>訳を変える操作（null なら、その言語の訳を消す）</summary>
    public static JsonObject Set(TranslationKey key, params (string Language, string? Text)[] texts)
    {
        var op = Op("translation.set", ("kind", key.Kind));
        if (key.Name != "") op["name"] = key.Name;
        op["set"] = new JsonObject(texts.Select(t => KeyValuePair.Create(t.Language, (JsonNode?)t.Text)));
        return op;
    }

    public override IReadOnlyList<string> WrittenFiles => [Origin.AumapFile];

    static JsonNode Content(MapProject p) => new JsonArray(Translations.Keys(p.Map).Select(k =>
        (JsonNode)new JsonObject { ["kind"] = k.Kind, ["name"] = k.Name, ["text"] = new JsonObject(Translations.Of(p.Map, k).Select(t => KeyValuePair.Create(t.Key, (JsonNode?)t.Value))) }).ToArray());

    public override HeldEdit Held(MapProject external, IReadOnlyList<ChangeRecord> changes) => new("translations", Project.Map.Id, UiText.T("TranslationEditorWindow.Refresh.5"), Origin.AumapFile, Edits,
        Content(Origin), Content(Settled), Content(external), changes);
}
