using AUMapSystem.Core;

namespace AUMapSystem.Operations;

/// <summary>翻訳のキー: 種類（TranslationKinds）と、部屋・タスクの種類名（マップの表示名なら空）</summary>
public sealed record TranslationKey(string Kind, string Name = "");

public static class TranslationKinds
{
    public const string DisplayName = "displayName", SystemType = "systemType", TaskType = "taskType";
    public static readonly string[] All = [DisplayName, SystemType, TaskType];
}

/// <summary>マップの翻訳: マップの表示名と、このマップで追加した部屋・タスクの種類の、ゲームの中の名前（言語 → 文章）</summary>
public static class Translations
{
    static readonly Dictionary<string, string> None = new();

    public static IReadOnlyList<TranslationKey> Keys(MapDocument map) =>
    [
        new(TranslationKinds.DisplayName),
        .. Types(map, TranslationKinds.SystemType).Select(t => new TranslationKey(TranslationKinds.SystemType, t.Name)),
        .. Types(map, TranslationKinds.TaskType).Select(t => new TranslationKey(TranslationKinds.TaskType, t.Name)),
    ];

    /// <summary>キーの訳（言語 → 文章）。キーが無ければ空</summary>
    public static IReadOnlyDictionary<string, string> Of(MapDocument map, TranslationKey key) =>
        (key.Kind == TranslationKinds.DisplayName ? map.Definition?.DisplayName : Types(map, key.Kind).FirstOrDefault(t => t.Name == key.Name)?.Text) ?? None;

    static List<TypeDef> Types(MapDocument map, string kind) => (kind == TranslationKinds.SystemType ? map.Definition?.SystemTypes : map.Definition?.TaskTypes) ?? new();

    internal static void Set(MapDraft draft, TranslationKey key, Dictionary<string, string>? text)
    {
        var definition = draft.Map.Definition ?? new MapDefinitionSpec();
        List<TypeDef> Changed()
        {
            var types = Types(draft.Map, key.Kind).ToList();
            int i = types.FindIndex(t => t.Name == key.Name);
            types[i] = types[i] with { Text = text };
            return types;
        }
        draft.Map = draft.Map with
        {
            Definition = key.Kind switch
            {
                TranslationKinds.DisplayName => definition with { DisplayName = text },
                TranslationKinds.SystemType => definition with { SystemTypes = Changed() },
                _ => definition with { TaskTypes = Changed() },
            },
        };
    }
}

[Operation("translation.set", "op.label.setTranslation")]
public sealed record SetTranslation : Operation
{
    public required string Kind { get; init; }
    public string? Name { get; init; }
    public required Dictionary<string, string?> Set { get; init; }

    /// <summary>書いた言語の訳だけを変える。null か空なら、その言語の訳を消す</summary>
    public override string? Apply(MapDraft draft)
    {
        if (!TranslationKinds.All.Contains(Kind)) throw new OperationException("op.error.translationKind", new { kind = Kind, kinds = string.Join(", ", TranslationKinds.All) });
        var key = new TranslationKey(Kind, Kind == TranslationKinds.DisplayName ? "" : Name ?? throw new OperationException("op.error.missing", new { path = "translation.set.name" }));
        if (!Translations.Keys(draft.Map).Contains(key))
            throw new OperationException(Kind == TranslationKinds.SystemType ? "op.error.unknownRoomType" : "op.error.unknownTaskType", new { name = Name });
        var text = new Dictionary<string, string>(Translations.Of(draft.Map, key));
        var languages = GameData.Load().Languages;
        foreach (var (language, value) in Set)
        {
            if (string.IsNullOrWhiteSpace(value)) { text.Remove(language); continue; }
            // ゲームに無い言語の訳は、ゲームに出ない
            if (languages.All(l => l.Id != language)) throw new OperationException("op.error.unknownLanguage", new { language, languages = string.Join(", ", languages.Select(l => l.Id)) });
            text[language] = value.Trim();
        }
        Translations.Set(draft, key, text.Count > 0 ? text : null);
        return null;
    }

    protected override string LabelName(MapDraft draft) => Kind == TranslationKinds.DisplayName ? UiText.T("TranslationEditorWindow.KindLabel.1") : Name!;
}
