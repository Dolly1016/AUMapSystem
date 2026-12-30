namespace AUMapSystem.Core;

/// <summary>
/// UID か表示名で探す（画面の引数・テスト・ツールで、人が名前で指すとき）。UID が合う物を先に、無ければ表示名（大文字小文字・空白を区別しない）。
/// データの中の結び付けには使わない（データはいつも UID で指す）
/// </summary>
public static class Named
{
    /// <summary>建物（置き場所の UID か表示名）。見つからなければ null</summary>
    public static LoadedBuilding? Building(MapProject p, string idOrName) =>
        p.Buildings.TryGetValue(idOrName, out var lb) ? lb
        : p.Buildings.Values.FirstOrDefault(b => Names.Same(b.Placement.Id, idOrName))
          ?? p.Buildings.Values.FirstOrDefault(b => b.Building.Name != null && Names.Same(b.Building.Name, idOrName));

    /// <summary>建物の UID（置き場所の id）。見つからなければ null</summary>
    public static string? BuildingId(MapProject p, string idOrName) => Building(p, idOrName)?.Placement.Id;

    public static Door? Door(Building b, string idOrName) =>
        b.Doors?.FirstOrDefault(d => Names.Same(d.Id, idOrName)) ?? b.Doors?.FirstOrDefault(d => d.Name != null && Names.Same(d.Name, idOrName));

    /// <summary>ゲームの部屋（マップの rooms[]）</summary>
    public static MapRoom? Room(MapProject p, string idOrName) => Room(p.Map, idOrName);

    public static MapRoom? Room(MapDocument m, string idOrName) =>
        m.Rooms?.FirstOrDefault(r => Names.Same(r.Id, idOrName)) ?? m.Rooms?.FirstOrDefault(r => r.Name != null && Names.Same(r.Name, idOrName));

    /// <summary>部屋の種類の、ゲームの中の名前（マップで追加した種類の訳か、手元の Among Us から取り出したゲームの訳。無ければ種類の名前）</summary>
    public static string SystemType(MapDocument m, string type) =>
        m.Definition?.SystemTypes?.FirstOrDefault(t => t.Name == type) is { } t
            ? t.Text?.GetValueOrDefault("Japanese") ?? t.Text?.GetValueOrDefault("English") ?? t.Name
            : GameData.Load().Translate(type) ?? type;

    /// <summary>部屋の、ゲームの中の名前（種類の名前。種類が無ければ表示名）</summary>
    public static string GameRoom(MapDocument m, MapRoom r) => r.SystemType is { } type ? SystemType(m, type) : r.DisplayName;

    /// <summary>描き込みの種類の、画面に出す名前</summary>
    public static string PaintKind(string kind) => UiText.T("meshEditor.kind." + (kind is "path" or "scatter" or "stamp" ? kind : "area"));

    /// <summary>描き込み k の、画面に出す名前（名前が無ければ、種類と番号）</summary>
    public static string PaintLabel(IReadOnlyList<PaintSpec> paint, int k) => k >= paint.Count ? "" : paint[k].Id ?? UiText.T("meshEditor.paintItem", new { kind = PaintKind(paint[k].Kind), n = k + 1 });

    public static Vertex? Vertex(Building b, string idOrName) =>
        b.Outline.AsVertices() is { } vo
            ? vo.Vertices.FirstOrDefault(v => Names.Same(v.Id, idOrName)) ?? vo.Vertices.FirstOrDefault(v => v.Name != null && Names.Same(v.Name, idOrName))
            : null;

    /// <summary>頂点の、画面に出す名前（名前が無ければ「#番号」）</summary>
    public static string VertexLabel(VertexOutline vo, Vertex v) => v.Name ?? $"#{vo.Vertices.IndexOf(v)}";

    /// <summary>頂点の、画面に出す名前（UID で指定。無ければ UID のまま）</summary>
    public static string VertexLabel(Building b, string id) =>
        b.Outline.AsVertices() is { } vo && vo.Vertices.FirstOrDefault(v => Names.Same(v.Id, id)) is { } v ? VertexLabel(vo, v) : id;

    /// <summary>ドアの、画面に出す名前（UID で指定）</summary>
    /// <summary>領域の境界のドアも</summary>
    public static string DoorLabel(Building b, string id) => Door(b, id)?.DisplayName
        ?? (b.Interior?.Partitions ?? []).SelectMany(p => p.Doors ?? []).FirstOrDefault(d => Names.Same(d.Id, id))?.DisplayName ?? id;

    /// <summary>置いたオブジェクトの、画面に出す名前（建物の名前か「屋外」も付ける。見つからなければ UID のまま）</summary>
    public static string ObjectLabel(MapProject p, ObjectRef r) =>
        ObjectHost.Find(p, r.Building) is { } host && host.Find(r.Object) is { } o ? $"{host.Name} {ObjectLabel(p, o)}" : r.Object;

    /// <summary>オブジェクトの、画面に出す名前: 表示名か、装置の種類・アセットの名前（アセットが無ければ参照のまま）</summary>
    public static string ObjectLabel(MapProject p, PlacedObject o) => o.Name ?? (o.Device != null ? UiText.T("device." + o.Device) : o.Object == null && o.Model != null ? o.Model.Name : AssetCatalog.Label(p, o.Object));

    /// <summary>移動装置の、画面に出す名前: 表示名か、種類の名前</summary>
    public static string TransportLabel(TransportSpec t) => t.Name ?? TransportKinds.Of(t.Kind)?.Name ?? t.Id;

    /// <summary>景色の、画面に出す名前: 表示名か、種類の名前</summary>
    public static string SceneryLabel(ScenerySpec s) => s.Name ?? SceneryKinds.Of(s.Kind)?.Label ?? s.Id;

    /// <summary>部屋の、画面に出す名前（UID で指定）</summary>
    public static string RoomLabel(MapProject p, string id) => Room(p, id)?.DisplayName ?? id;

    /// <summary>
    /// UID → 表示名の表（建物・ドア・ゲームの部屋・UID を持つ頂点）。診断の本文を名前で出すときに使う（DiagnosticLog.WithNames）
    /// </summary>
    public static Dictionary<string, string> Labels(MapProject? p)
    {
        var outp = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (p == null) return outp;
        foreach (var lb in p.Buildings.Values)
        {
            var b = lb.Building;
            outp.TryAdd(lb.Placement.Id, b.DisplayName);
            foreach (var d in b.Doors ?? new()) outp.TryAdd(d.Id, d.DisplayName);
            if (b.Outline.AsVertices() is { } vo)
                foreach (var v in vo.Vertices.Where(v => !v.Transient)) outp.TryAdd(v.Id, VertexLabel(vo, v));
        }
        foreach (var r in p.Map.Rooms ?? new()) outp.TryAdd(r.Id, r.DisplayName);
        return outp;
    }

    /// <summary>建物の、画面に出す名前（UID で指定）</summary>
    public static string BuildingLabel(MapProject p, string id) => Building(p, id)?.Building.DisplayName ?? id;
}
