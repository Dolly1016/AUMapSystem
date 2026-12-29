using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AUMapSystem.Core;

namespace AUMapSystem.Operations;

/// <summary>
/// まとめて適用する操作。JSON では {"author", "label", "expect", "ops": [{"op": 操作, "as": "$別名", …引数}]}、または ops の並びだけ。
/// expect は、読んだときの版（aumap-cli show の revision）。今の版と違えば適用しない
/// </summary>
public sealed record ChangeRequest(JsonArray Ops, string? Author = null, string? Label = null, string? Expect = null)
{
    public static ChangeRequest Parse(string json)
    {
        JsonNode? node;
        try { node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
        catch (JsonException e) { throw new OperationException("op.error.json", new { message = e.Message }); }
        if (node is JsonArray only) return new ChangeRequest(only);
        if (node is not JsonObject o || o["ops"] is not JsonArray ops) throw new OperationException("op.error.request");
        foreach (var (k, _) in o)
            if (k is not ("ops" or "author" or "label" or "expect")) throw new OperationException("op.error.unknownKey", new { path = k, keys = "author, label, expect, ops" });
        string? Text(string key) => o[key] is null ? null : o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : throw new OperationException("op.error.badValue", new { path = key });
        return new ChangeRequest(ops, Text("author"), Text("label"), Text("expect"));
    }
}

/// <summary>追加した物 1 つ（Op は操作の番号。0 から）</summary>
public sealed record AddedItem(int Op, string Operation, string? Alias, string Id);

/// <summary>適用の結果。Change は記録（dry-run か、何も変わらなければ null）、NewErrors は、この変更で出るようになったエラー</summary>
public sealed record ChangeResult(MapProject Project, DiagnosticLog Diagnostics, IReadOnlyList<Diagnostic> NewErrors, ChangeRecord? Change, IReadOnlyList<AddedItem> Added,
    IReadOnlyList<string> Files, string Label)
{
    /// <summary>操作が自動で直した所</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
}

/// <summary>ops[Index] を適用できない</summary>
public sealed class ChangeException(int index, string op, OperationException reason) : Exception(reason.Message)
{
    public int Index { get; } = index;
    public string Op { get; } = op;
    public OperationException Reason { get; } = reason;
    public string Kind => Reason.Kind;
}

/// <summary>
/// 操作をまとめて適用する。すべてできたときだけ書き、1 つでもできなければ何も変えない。
/// 書く前に、書いた後と同じ物として読み直して検査し、新しくエラーが出るなら書かない（allowErrors で書く）
/// </summary>
public static partial class Changes
{
    const int MaxLabelNames = 1;

    public static ChangeResult Apply(string aumapPath, ChangeRequest request, bool dryRun = false, bool allowErrors = false)
    {
        aumapPath = Path.GetFullPath(aumapPath);
        using var store = ProjectStore.Open(Path.GetDirectoryName(aumapPath)!);
        var before = new DiagnosticLog();
        var project = MapProject.Load(aumapPath, before);
        if (request.Expect != null && request.Expect != project.Files.Revision(project.AumapFile)) throw new ConflictException(UiText.T("store.revision"));

        var draft = new MapDraft(project);
        var (all, label) = Run(draft, request.Ops, new());
        var added = Stored(draft, all);
        var changes = draft.Changes();
        var after = new DiagnosticLog();
        var result = MapProject.Load(aumapPath, after, files: project.Files.With(changes));
        var known = before.Items.Where(d => d.Severity == Severity.Error).Select(Key).ToHashSet();
        var newErrors = after.Items.Where(d => d.Severity == Severity.Error && !known.Contains(Key(d))).ToList();
        var files = changes.Where(c => !Same(project.Files.Read(c.Key), c.Value)).Select(c => c.Key).Order(StringComparer.Ordinal).ToList();
        label = request.Label ?? label;
        bool write = !dryRun && (allowErrors || newErrors.Count == 0);
        var record = write ? store.Commit(changes, label, request.Author, request.Ops.DeepClone().AsArray()) : null;
        return new ChangeResult(result, after, newErrors, record, added, files, label) { Notes = draft.Notes };
    }

    /// <summary>操作を適用した後のマップを、書かずに読む（描いて見るとき）</summary>
    public static MapProject Preview(MapProject project, JsonArray ops, DiagnosticLog diagnostics)
    {
        var draft = new MapDraft(project);
        Run(draft, ops, new());
        return MapProject.Load(project.AumapPath, diagnostics, files: draft.Files.With(draft.Documents()));
    }

    static bool Same(byte[]? a, byte[]? b) => a == null ? b == null : b != null && a.AsSpan().SequenceEqual(b);

    static string Key(Diagnostic d) => $"{d.Code}|{d.File}|{d.Message}";

    /// <summary>操作を順に適用する。aliases（"$名前" → 追加した物の UID）は、前の操作の分を受け取り、この操作の分を足す</summary>
    public static (List<AddedItem> Added, string Label) Run(MapDraft draft, JsonArray ops, Dictionary<string, string> aliases)
    {
        var added = new List<AddedItem>();
        var labels = new List<string>();
        for (int i = 0; i < ops.Count; i++)
        {
            string name = "";
            try
            {
                if (ops[i] is not JsonObject o || o["op"] is not JsonValue v || !v.TryGetValue(out name!)) throw new OperationException("op.error.noOp");
                var alias = AliasOf(o, aliases);
                var arguments = new JsonObject(o.Where(kv => kv.Key is not ("op" or "as")).Select(kv => KeyValuePair.Create(kv.Key, Resolve(kv.Value, aliases))));
                var op = OperationCatalog.Parse(name, arguments);
                if (draft.IsAssetProject && !op.ForAssetProject) throw new OperationException("op.error.mapOnly", new { op = name });
                var ladders = Transports.Ladders(draft);
                var id = op.Apply(draft);
                Transports.Straighten(draft, ladders, !op.ShapesTransports);
                labels.Add(op.Label(draft));
                if (id != null) added.Add(new AddedItem(i, name, alias, id));
                else if (alias != null) throw new OperationException("op.error.aliasNothing", new { op = name });
                if (alias != null) aliases[alias] = id!;
            }
            catch (OperationException e) { throw new ChangeException(i, name ?? "", e); }
        }
        return (added, labels.Count <= MaxLabelNames ? labels.FirstOrDefault() ?? "" : UiText.T("op.label.more", new { label = labels[0], count = labels.Count - 1 }));
    }

    /// <summary>UID を書かない頂点（名前も参照も無い物）は、後から UID で指せないので、結果に出さない</summary>
    static List<AddedItem> Stored(MapDraft draft, List<AddedItem> added)
    {
        var p = draft.Project;
        var written = p.Buildings.Values.Select(b => b.Building).Concat(p.Unplaced.Select(u => u.Building)).Where(b => b.Outline.IsRoom)
            .SelectMany(b => MapDraft.Outline(b.ForSave()).Vertices.Select(v => v.Id)).ToHashSet();
        return added.Where(a => !Uids.IsUid(a.Id, Uids.Vertex) || written.Contains(a.Id)).ToList();
    }

    /// <summary>操作の "as"（無ければ null）。形が違うか、もう使っていればエラー</summary>
    static string? AliasOf(JsonObject op, Dictionary<string, string> aliases)
    {
        if (op["as"] is not { } node) return null;
        var alias = node is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
        return Alias().IsMatch(alias) && !aliases.ContainsKey(alias) ? alias : throw new OperationException("op.error.alias", new { alias });
    }

    /// <summary>別名（"$名前"）を UID に置き換えた写し</summary>
    static JsonNode? Resolve(JsonNode? node, Dictionary<string, string> aliases) => node switch
    {
        JsonObject o => new JsonObject(o.Select(kv => KeyValuePair.Create(kv.Key, Resolve(kv.Value, aliases)))),
        JsonArray a => new JsonArray(a.Select(x => Resolve(x, aliases)).ToArray()),
        JsonValue v when v.TryGetValue<string>(out var s) && Alias().IsMatch(s) => aliases.TryGetValue(s, out var id) ? id : throw new OperationException("op.error.unknownAlias", new { alias = s }),
        _ => node?.DeepClone(),
    };

    [GeneratedRegex(@"^\$[A-Za-z_]\w*$")]
    private static partial Regex Alias();

    /// <summary>変更を元に戻す（number を書かなければ、まだ戻していないいちばん新しい変更）</summary>
    public static ChangeRecord Revert(string aumapPath, int? number = null, string? author = null)
    {
        var root = Path.GetDirectoryName(Path.GetFullPath(aumapPath))!;
        using var store = ProjectStore.Open(root);
        var history = ProjectStore.History(root);
        var target = number == null ? ProjectStore.LastUndoable(history) : history.FirstOrDefault(h => h.Number == number);
        if (target == null) throw new ConflictException(number == null ? UiText.T("store.nothingToRevert") : UiText.T("store.noChange", new { number }));
        return store.Revert(target.Number, UiText.T("store.revertLabel", new { label = target.Label }), author);
    }
}
