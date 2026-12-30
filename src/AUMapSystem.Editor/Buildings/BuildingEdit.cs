using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Imaging;
using AUMapSystem.Operations;

namespace AUMapSystem.Editor;

/// <summary>部屋の建物 1 つの、まだ保存していない編集。マスク画像は、読んだ物をマップに重ねて持つ（塗るたびに PSD を読み書きしないように）</summary>
public sealed class BuildingEdit : PendingEdit
{
    /// <summary>編集を始めたときのマスク画像のファイルの中身（Origin には、読んだ画像を重ねてある）</summary>
    Dictionary<string, byte[]> masks = new(), opening = new();

    public BuildingEdit(MapProject project, string building) : base(building, project)
    {
        Reset(project);
        Building = Loaded.Building;
    }

    public LoadedBuilding Loaded => Project.RoomBuilding(Id)!;
    public Building Building { get; private set; } = null!;
    public VertexOutline Outline => Building.Outline.NeedVertices();
    /// <summary>編集を始めたときの建物</summary>
    Building Start => Origin.RoomBuilding(Id)!.Building;

    /// <summary>読み直した建物に入れ替わる（前の建物、新しい建物）。名前の無い頂点と追加した物は、UID が変わる</summary>
    public event Action<Building, Building>? Renewed;

    protected override void Replaced()
    {
        var before = Building;
        Building = Loaded.Building;
        Renewed?.Invoke(before, Building);
    }

    protected override void Updated() => Building = Loaded.Building;

    /// <summary>頂点（その頂点からの辺）を操作で指す書き方。名前の無い頂点の UID は読むたびに変わるので、番号で指す</summary>
    public string V(string id) => "#" + Outline.Vertices.FindIndex(v => Names.Same(v.Id, id));

    protected override void Complete(JsonObject op) => op["building"] = Id;
    protected override bool Adds(string op) => op is "door.add" or "object.add" or "model.place" or "object.duplicate";

    // ---------------------------------------------------------------- マスク画像

    /// <summary>マスク画像の今の中身（編集できない形式か、読めなければ null）</summary>
    public MaskImage? Image(Mask mask) => Project.Files.Draft<MaskImage>(mask.Image);

    public MaskImage? Image(string file) => Project.Files.Draft<MaskImage>(file);

    /// <summary>この建物のオブジェクトと柵の、塗った前面マスク</summary>
    public IEnumerable<FrontMaskOwner> FrontMasks => FrontMaskOwner.Custom(ObjectHost.Of(Loaded));

    /// <summary>建物が使うマスク画像（ペイントと、前面マスク）</summary>
    static List<string> MaskFiles(LoadedBuilding? b) =>
        b == null ? [] : (b.Building.Masks ?? new()).Select(m => m.Image).Concat(FrontMaskOwner.Custom(ObjectHost.Of(b)).Select(o => o.Mask!.Custom!)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>建物のマスク画像を読んで、マップに重ねる。前と同じ中身なら、読んである物を使う</summary>
    protected override MapProject Open(MapProject project)
    {
        opening = new(StringComparer.OrdinalIgnoreCase);
        var images = new Dictionary<string, IFileDraft>();
        foreach (var file in MaskFiles(project.RoomBuilding(Id)).Where(MaskImage.CanEdit))
        {
            try
            {
                if (project.Files.Read(file) is not { } now) continue;
                images[file] = masks.GetValueOrDefault(file) is { } before && Origin.Files.Draft<MaskImage>(file) is { } same && before.AsSpan().SequenceEqual(now) ? same : MaskImage.Open(now, file);
                opening[file] = now;
            }
            catch (Exception e) when (Faults.IsLibrary(e)) { }   // 読めない PSD は、描いたときの診断に出る
        }
        return images.Count == 0 ? project : project.With(project.Map, project.Buildings, project.Unplaced, project.Files.With(images));
    }

    protected override void Opened() => masks = opening;

    bool MaskChanged(MapProject next, string file) => next.Files.Read(file) is not { } now || !now.AsSpan().SequenceEqual(masks[file]);

    // ---------------------------------------------------------------- 外部の変更

    public override bool Exists(MapProject project) => project.RoomBuilding(Id) != null;

    /// <summary>この建物か、保存していない編集で塗ったマスク画像が、変わっているか</summary>
    public override bool Conflicts(MapProject next) => ModelJson.Write(Start) != ModelJson.Write(next.RoomBuilding(Id)!.Building)
        || masks.Keys.Any(f => !Settled.Files.SameDraft(Origin.Files, f) && MaskChanged(next, f));

    /// <summary>建物の内容と、マスク画像の内容を戻す</summary>
    protected override JsonArray Restore(MapProject next)
    {
        var back = new JsonArray(Ops.Op("building.replace", ("building", Id), ("content", ModelJson.ToNode(Start))));
        void Put(string image, string op, (string Key, JsonNode Value) target)
        {
            if (!masks.ContainsKey(image) || !MaskChanged(next, image)) return;
            var file = NewFile(".psd");
            Directory.CreateDirectory(Path.GetDirectoryName(next.Files.FullPath(file))!);
            File.WriteAllBytes(next.Files.FullPath(file), masks[image]);
            back.Add(Ops.Op(op, ("building", Id), (target.Key, target.Value), ("file", file)));
        }
        foreach (var m in Start.Masks ?? new()) Put(m.Image, "mask.import", ("mask", m.Id));
        foreach (var o in FrontMaskOwner.Custom(ObjectHost.Of(Origin.RoomBuilding(Id)!))) Put(o.Mask!.Custom!, "frontMask.import", o.Selector);
        return back;
    }

    public override IReadOnlyList<string> WrittenFiles => [Loaded.Placement.File, .. MaskFiles(Origin.RoomBuilding(Id))];

    public override HeldEdit Held(MapProject external, IReadOnlyList<ChangeRecord> changes) => new("building", Id, Building.DisplayName, Loaded.Placement.File, Edits,
        ModelJson.ToNode(Start), ModelJson.ToNode(Building), ModelJson.ToNode(external.RoomBuilding(Id)!.Building), changes);
}
