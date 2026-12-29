using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Operations;
using Avalonia.Controls;

namespace AUMapSystem.Editor;

/// <summary>
/// インスペクタの欄 1 つの編集。確定したら、すぐに適用する。
/// 入力している間（色を選んでいる間）に、同じ値が外部で変更されていたら、どうするかを聞く（ExternalChange）
/// </summary>
/// <param name="read">この欄が変える値</param>
public sealed class FieldEdit(string kind, string id, string name, string file, MapProject project, Func<MapProject, JsonNode?> read)
{
    const int Tries = 3;
    JsonNode? before = read(project);
    int since = ProjectStore.LastNumber(project.Root);

    /// <summary>適用する（op は、適用するときのマップから作る操作）</summary>
    public async Task<ApplyOutcome> Save(Window owner, MapSession session, string label, Func<MapProject, JsonObject> op)
    {
        for (int i = 0; i < Tries; i++)
        {
            var p = session.Project;
            if (!JsonNode.DeepEquals(read(p), before) && Mine(p, op) is { } mine && !JsonNode.DeepEquals(mine.Value, read(p)))
            {
                var changes = ExternalChange.Changes(p.Root, since, file);
                switch (await ExternalChange.Ask(owner, name, changes))
                {
                    case ExternalChangeChoice.Discard:
                        return ApplyOutcome.Conflict;
                    case ExternalChangeChoice.Hold:
                        var held = new HeldEdit(kind, id, name, file, [(label, [op(p)])], before, mine.Value, read(p), changes);
                        await ExternalChange.ShowHeld(owner, name, ExternalChange.Write(p, held));
                        return ApplyOutcome.Conflict;
                }
                Accept(p);   // 聞いている間に、また変わっていれば、もう一度聞く
                if (!ReferenceEquals(p, session.Project)) continue;
            }
            var outcome = await session.ApplyTo(session.Revision, label, [op(p)]);
            if (outcome == ApplyOutcome.Done) Accept(session.Project);
            if (outcome != ApplyOutcome.Conflict) return outcome;
            session.Reload();   // まだ読み直していない変更があった
        }
        session.Say(UiText.T("store.revision"));
        return ApplyOutcome.Failed;
    }

    sealed record Written(JsonNode? Value);

    void Accept(MapProject p) => (before, since) = (read(p), ProjectStore.LastNumber(p.Root));

    /// <summary>適用した後の値（適用できなければ null。理由は、適用するときに出る）</summary>
    Written? Mine(MapProject p, Func<MapProject, JsonObject> op)
    {
        try { return new Written(read(Changes.Preview(p, [op(p)], new DiagnosticLog()))); }
        catch (ChangeException) { return null; }
    }
}
