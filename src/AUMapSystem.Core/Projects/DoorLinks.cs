namespace AUMapSystem.Core;

/// <summary>建物の接続先の候補: 自分のドア Door を、建物 Parent のドア ParentDoor につなぐ</summary>
public sealed record AttachCandidate(string Door, string Parent, string ParentDoor);

/// <summary>ドアのつなぎ方。1 つのドアは、接続か通路の端の、どれか 1 つにだけ使える</summary>
public static class DoorLinks
{
    /// <summary>通路の端に使っているドアか</summary>
    public static bool UsedByCorridor(MapProject project, string building, string door) =>
        project.Buildings.Values.SelectMany(b => b.Building.Outline.LinkedTo).Any(e => e.Uses(building, door));

    /// <summary>接続にも通路にも使っていないドアか</summary>
    public static bool Free(MapProject project, string building, string door) => project.Layout.ConnectionOf(building, door) == null && !UsedByCorridor(project, building, door);

    /// <summary>部屋の建物 child をつなげる相手: 空いたドアどうしで、向かい合う物（自分の子孫は除く。今の自分の接続に使っているドアは、空いている物とする）</summary>
    public static List<AttachCandidate> Candidates(MapProject project, string child)
    {
        var found = new List<AttachCandidate>();
        if (!project.Buildings.TryGetValue(child, out var c) || !c.Building.Outline.IsRoom) return found;
        bool Usable(string building, string door) => !UsedByCorridor(project, building, door) && (project.Layout.ConnectionOf(building, door) is not { } used || Names.Same(used.Child, child));
        foreach (var door in c.Building.Doors ?? [])
        {
            if (!Usable(child, door.Id) || MapLayout.Anchor(project, c.Building, door) is not { } at) continue;
            foreach (var (id, parent) in project.Buildings.Where(b => b.Value.Building.Outline.IsRoom && !project.Layout.IsDescendant(b.Key, child)))
                found.AddRange((parent.Building.Doors ?? []).Where(d => Usable(id, d.Id) && MapLayout.Anchor(project, parent.Building, d) is { } p && at.Side == MapLayout.Opposite(p.Side))
                    .Select(d => new AttachCandidate(door.Id, id, d.Id)));
        }
        return found;
    }
}
