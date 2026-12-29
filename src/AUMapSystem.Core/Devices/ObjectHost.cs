namespace AUMapSystem.Core;

/// <summary>
/// オブジェクトを置いた所: 建物か、屋外（マップの objects。Loaded が null）。オブジェクトの位置は、建物の原点から（屋外ならワールド座標）
/// </summary>
/// <param name="Building">建物の UID（屋外なら null）</param>
/// <param name="File">オブジェクトを書いてあるファイル</param>
public sealed record ObjectHost(string? Building, string File, WorldPoint Origin, IReadOnlyList<PlacedObject> Objects, LoadedBuilding? Loaded)
{
    /// <summary>屋外の、部屋の種類（ゲームの「屋外」）</summary>
    public const string OutdoorRoom = "Outside";

    public bool IsOutdoor => Building == null;
    /// <summary>画面に出す名前</summary>
    public string Name => Loaded?.Building.DisplayName ?? UiText.T("object.outdoor");
    /// <summary>オブジェクトの、ファイルの中の場所</summary>
    public string Pointer(PlacedObject o) => $"/objects/{Objects.ToList().IndexOf(o)}";
    public PlacedObject? Find(string id) => Objects.FirstOrDefault(o => Names.Same(o.Id, id));

    public static ObjectHost Of(LoadedBuilding b) => new(b.Placement.Id, b.Placement.File, b.Origin, b.Building.Objects ?? [], b);
    public static ObjectHost Outdoor(MapProject project) => new(null, project.AumapFile, new WorldPoint(0, 0), project.Map.Objects ?? [], null);

    /// <summary>マップに置いた部屋の建物（建物の順）と、最後に屋外</summary>
    public static IEnumerable<ObjectHost> All(MapProject project) =>
        project.Map.Buildings.Select(b => project.Buildings.GetValueOrDefault(b.Id)).OfType<LoadedBuilding>().Where(b => b.Building.Outline.IsRoom).Select(Of).Append(Outdoor(project));

    /// <summary>建物（未配置の物も。名前でもよい）か、null なら屋外</summary>
    public static ObjectHost? Find(MapProject project, string? building) =>
        building == null ? Outdoor(project) : (Named.Building(project, building) ?? project.RoomBuilding(building)) is { } b ? Of(b) : null;
}
