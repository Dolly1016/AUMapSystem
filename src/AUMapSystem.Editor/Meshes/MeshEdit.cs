using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Imaging;

namespace AUMapSystem.Editor;

/// <summary>背景 1 つの輪郭・くり抜き・描き込みの、まだ保存していない編集。散布の範囲の画像は、読んだ物をマップに重ねて持つ</summary>
public sealed class MeshEdit : PendingEdit
{
    static readonly string[] Parts = ["shape", "holes", "paint"];

    /// <summary>編集を始めたときの、範囲の画像のファイルの中身</summary>
    Dictionary<string, byte[]> masks = new(), opening = new();

    public MeshEdit(MapProject project, string background) : base(background, project) => Reset(project);

    static BackgroundSpec? Find(MapProject project, string id) => project.Map.Backgrounds?.FirstOrDefault(b => Names.Same(b.Id, id));
    public BackgroundSpec Background => Find(Project, Id)!;
    BackgroundSpec Start => Find(Origin, Id)!;

    protected override void Complete(JsonObject op) => op["background"] = Id;
    protected override bool Adds(string op) => false;

    // ---------------------------------------------------------------- 散布の範囲の画像

    static IEnumerable<string> Images(BackgroundSpec? bg) => (bg?.Paint ?? new()).Select(q => q.Mask?.Image).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase);

    protected override MapProject Open(MapProject project)
    {
        opening = new(StringComparer.OrdinalIgnoreCase);
        var images = new Dictionary<string, IFileDraft>();
        foreach (var file in Images(Find(project, Id)))
        {
            try
            {
                if (project.Files.Read(file) is not { } now) continue;
                images[file] = ScatterMask.Open(now);
                opening[file] = now;
            }
            catch (Exception e) when (Faults.IsLibrary(e)) { }   // 読めない画像は、塗り分けたときの診断に出る
        }
        return images.Count == 0 ? project : project.With(project.Map, project.Buildings, project.Unplaced, project.Files.With(images));
    }

    protected override void Opened() => masks = opening;

    /// <summary>この編集で塗った、もとからある範囲の画像のうち、next で変わっている物</summary>
    IEnumerable<string> ChangedMasks(MapProject next) => masks.Where(m =>
        !Settled.Files.SameDraft(Origin.Files, m.Key) && next.Files.Read(m.Key)?.AsSpan().SequenceEqual(m.Value) != true).Select(m => m.Key);

    // ---------------------------------------------------------------- 外部の変更

    static JsonNode? Part(BackgroundSpec bg, string part) => part switch { "shape" => Ops.Value(bg.Shape), "holes" => Ops.Value(bg.Holes), _ => Ops.Value(bg.Paint) };

    /// <summary>保存していない編集が変えた部分（輪郭・くり抜き・描き込み）</summary>
    IEnumerable<string> Touched()
    {
        var ops = Edits.SelectMany(e => e.Ops).OfType<JsonObject>().ToList();
        return Parts.Where(part => ops.Any(o => (string)o["op"]! == "background.set" ? o["set"]!.AsObject().ContainsKey(part) : part == "paint"));
    }

    public override bool Exists(MapProject project) => Find(project, Id) != null;

    public override bool Conflicts(MapProject next) =>
        Touched().Any(part => !JsonNode.DeepEquals(Part(Start, part), Part(Find(next, Id)!, part))) || ChangedMasks(next).Any();

    protected override JsonArray Restore(MapProject next)
    {
        var back = new JsonArray(Ops.Op("background.set", ("background", Id), ("set", Ops.Of(Touched().Select(part => (part, Part(Start, part))).ToArray()))));
        foreach (var image in ChangedMasks(next).ToList())
        {
            int k = Start.Paint!.FindIndex(q => string.Equals(q.Mask?.Image, image, StringComparison.OrdinalIgnoreCase));
            var file = NewFile(".png");
            Directory.CreateDirectory(Path.GetDirectoryName(next.Files.FullPath(file))!);
            File.WriteAllBytes(next.Files.FullPath(file), masks[image]);
            back.Add(Ops.Op("scatter.import", ("background", Id), ("paint", $"#{k}"), ("file", file)));
        }
        return back;
    }

    public override IReadOnlyList<string> WrittenFiles => [Project.AumapFile, .. Images(Start)];

    public override HeldEdit Held(MapProject external, IReadOnlyList<ChangeRecord> changes) => new("background", Id, Id, Project.AumapFile, Edits,
        ModelJson.ToNode(Start), ModelJson.ToNode(Background), ModelJson.ToNode(Find(external, Id)!), changes);
}

/// <summary>メッシュエディタで編集する背景</summary>
public sealed class BackgroundMesh(MeshEdit edit) : MeshModel(edit)
{
    (BackgroundSpec Of, MeshGeometry Geometry)? read;

    public override MeshGeometry Geometry
    {
        get
        {
            var bg = edit.Background;
            if (read is not { } r || !ReferenceEquals(r.Of, bg)) read = r = (bg, new MeshGeometry(bg.Shape, bg.Holes ?? [], bg.Paint ?? []));
            return r.Geometry;
        }
    }

    public override bool HasOutline => true;
    public override double Grid => 0.25;
    public override float[] BaseColor => MapColor.Parse(edit.Background.Color, AssetThemes.CapColor(edit.Project));

    static JsonObject Set(string key, JsonNode? value) => Ops.Op("background.set", ("set", Ops.Of((key, value))));
    protected override JsonObject SetOutline(ShapeSpec shape) => Set("shape", Ops.Value(shape));
    public override JsonObject SetHoles(IEnumerable<ShapeSpec> holes) => Set("holes", holes.ToList() is { Count: > 0 } l ? Ops.Value(l) : null);
    public override JsonObject SetPaint(int k, params (string Key, JsonNode? Value)[] set) => Ops.Op("paint.set", ("paint", $"#{k}"), ("set", Ops.Of(set)));
    public override JsonObject AddPaint(PaintSpec paint) => Ops.Op("paint.add", ("set", Ops.Value(paint)));
    public override JsonObject RemovePaint(int k) => Ops.Op("paint.remove", ("paint", $"#{k}"));
    public override JsonObject OrderPaint(int k, int target, bool front) => Ops.Op("paint.order", ("paint", $"#{k}"), (front ? "before" : "after", $"#{target}"));
}
