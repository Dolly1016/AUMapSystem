using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Draw;
using AUMapSystem.Imaging;

namespace AUMapSystem.Operations;

/// <summary>3D モデルのファイル（glTF・GLB・OBJ）を、オブジェクトとして置く。使っている画像なども一緒に、map/models/ に写す。向きと大きさを決めている間は、3D モデルをその向きでレンダリングした画像を使う。model.finish で仕上げる</summary>
[Operation("model.place", "model.place.label")]
public sealed record PlaceModel : ObjectOperation
{
    /// <summary>3D モデルのファイル（プロジェクトのディレクトリからの相対パスか絶対パス）。もう置いた物の model.file を書けば、写さずに使う</summary>
    public required string File { get; init; }
    public required RoomPoint At { get; init; }
    public string? Name { get; init; }
    /// <inheritdoc cref="ObjectModel.Turn"/>
    public double? Turn { get; init; }
    /// <inheritdoc cref="ObjectModel.Down"/>
    public double? Down { get; init; }
    /// <inheritdoc cref="ObjectModel.Forward"/>
    public double? Forward { get; init; }
    /// <inheritdoc cref="ObjectModel.Left"/>
    public double? Left { get; init; }
    /// <summary>モデルの高さ（単位）。書かなければ、1 単位。横に長い物は、幅が 2 単位に収まる高さ</summary>
    public double? Height { get; init; }

    public override string Apply(MapDraft draft)
    {
        var host = draft.Host(Building);
        var file = Models.Import(draft, File);
        var model = new ObjectModel { File = file, Turn = Turn ?? 25, Down = Down, Forward = Forward, Left = Left, Height = Height ?? Models.UsualHeight(draft, file) };
        var o = new PlacedObject { Id = Uids.New(Uids.Object, host.Objects.Select(x => x.Id)), Name = Texts.Clean(Name), At = Texts.Round(At), Model = Models.Render(draft, model) };
        draft.SetObjects(host, [.. host.Objects, o]);
        return o.Id;
    }
}

/// <summary>置いた 3D モデルの、向きと大きさを変える。画像は、3D モデルをその向きでレンダリングした物になる</summary>
[Operation("model.pose", "model.pose.label")]
public sealed record PoseModel : ObjectOperation
{
    public required string Object { get; init; }
    /// <inheritdoc cref="ObjectModel.Turn"/>
    public double? Turn { get; init; }
    /// <inheritdoc cref="ObjectModel.Down"/>
    public double? Down { get; init; }
    /// <inheritdoc cref="ObjectModel.Forward"/>
    public double? Forward { get; init; }
    /// <inheritdoc cref="ObjectModel.Left"/>
    public double? Left { get; init; }
    /// <inheritdoc cref="ObjectModel.Height"/>
    public double? Height { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var host = draft.Host(Building);
        var o = draft.Object(host, Object);
        var before = Models.Of(draft, o);
        var next = Models.Render(draft, before with { Turn = Turn ?? before.Turn, Down = Down ?? before.Down, Forward = Forward ?? before.Forward, Left = Left ?? before.Left, Height = Height ?? before.Height });
        if (next == before) return null;
        draft.SetObjects(host, host.Objects.Select(x => x == o ? x with { Model = next } : x).ToList());
        Models.Forget(draft, before.Picture);
        return null;
    }
}

/// <summary>置いた 3D モデルを、描いた画像で仕上げる。画像をオブジェクトのアセットにして、同じ 3D モデルを同じ向き・大きさで置いた物を、すべてそのアセットにする。前に仕上げたアセットをほかで使っていなければ、そのアセットの画像を差し替える</summary>
[Operation("model.finish", "model.finish.label")]
public sealed record FinishModel : ObjectOperation
{
    public required string Object { get; init; }
    /// <summary>仕上げた画像（PNG。1 単位を 100 画素で描く。プロジェクトのディレクトリからの相対パスか絶対パス）</summary>
    public required string File { get; init; }
    /// <summary>画像の中の、床の上の中心の位置（左下からの割合）。aumap-draw model の結果の pivot。書かなければ、仕上げる前の画像と同じ</summary>
    public Offset? Pivot { get; init; }
    /// <summary>新しく作るアセットの名前。書かなければ、オブジェクトの表示名か、モデルのファイルの名前</summary>
    public string? Name { get; init; }

    public override string? Apply(MapDraft draft)
    {
        var o = draft.Object(draft.Host(Building), Object);
        var model = Models.Of(draft, o);
        if (model.Picture is not { } picture) throw new OperationException("op.error.modelFinished", new { name = Named.ObjectLabel(draft.Project, o) });
        byte[] png;
        try { png = System.IO.File.ReadAllBytes(draft.Files.FullPath(File)); }
        catch (Exception e) when (Faults.IsFile(e) || e is ArgumentException) { throw new OperationException("op.error.imageFile", new { file = File, message = e.Message }); }
        if (Models.Height(png) is not { } height) throw new OperationException("op.error.mediaFormat", new { file = File });
        // 置いて決めた大きさと違うと、マップの中の大きさが変わる
        if (Models.Height(draft.Files.Read(picture)) is { } planned && Math.Abs(height - planned) > planned * 0.2) draft.Note("model.finish.size", new { height, planned });

        var placed = Models.Placed(draft).Where(x => x.Object.Model?.Picture == picture).ToList();
        var asset = Replaceable(draft, o, placed.Select(x => x.Object)) is { } item ? Replace(draft, item, png, model) : Add(draft, png, Named.ObjectLabel(draft.Project, o), model);
        foreach (var host in placed.GroupBy(x => x.Host.Building).Select(g => g.First().Host))
            draft.SetObjects(host, host.Objects.Select(x => x.Model?.Picture == picture ? x with { Object = asset, Model = x.Model with { Picture = null, Pivot = null } } : x).ToList());
        Models.Forget(draft, picture);
        return null;
    }

    /// <summary>前に仕上げたアセット。これから仕上げる物だけが使っているときだけ</summary>
    static AssetItem? Replaceable(MapDraft draft, PlacedObject o, IEnumerable<PlacedObject> placed)
    {
        if (o.Object is not { } asset || Names.SplitAssetRef(asset) is not { } parts || !Names.Same(parts.Pack, draft.Assets.Pack.Id) || draft.Assets.Pack.ByUid(parts.Name) is not { } item) return null;
        var own = placed.ToHashSet(ReferenceEqualityComparer.Instance);
        return Models.Placed(draft).Any(x => Names.Same(x.Object.Object ?? "", asset) && !own.Contains(x.Object)) ? null : item;
    }

    string Replace(MapDraft draft, AssetItem item, byte[] png, ObjectModel model)
    {
        if ((string?)item.Def["image"] is { } old) draft.Assets.SetMedia(old, null);
        var def = (JsonObject)item.Def.DeepClone();
        def["name"] = item.Name;
        return Put(draft, def, item.Uid, item.Name, png, model);
    }

    string Add(MapDraft draft, byte[] png, string usual, ObjectModel model)
    {
        var kind = AssetKind.OfSection("objects")!;
        var name = Texts.Clean(Name) ?? usual.Replace('/', '_').Replace('\\', '_');
        var used = draft.Assets.Pack.Items.Where(i => i.Section == kind.Section).Select(i => i.Name).ToList();
        if (Name == null) name = Enumerable.Range(1, int.MaxValue).Select(i => i == 1 ? name : $"{name} {i}").First(n => !used.Any(u => Names.Same(u, n)));
        var def = kind.Template();
        def["name"] = draft.Assets.CheckName(kind, name);
        return Put(draft, def, Uids.New(Uids.Asset, draft.Assets.Pack.Items.Select(i => i.Uid)), name, png, model);
    }

    string Put(MapDraft draft, JsonObject def, string uid, string name, byte[] png, ObjectModel model)
    {
        var media = draft.Assets.NewMedia($"images/{Models.FileName(name)}.png");
        draft.Assets.SetMedia(media, png);
        var pivot = Pivot ?? model.Pivot ?? new Offset(0.5, 0);
        (def["image"], def["ppu"], def["pivot"]) = (media, ObjectModel.Ppu, new JsonArray(pivot.X, pivot.Y));
        draft.Assets.Put("objects", uid, def);
        return $"{draft.Assets.Pack.Id}/{uid}";
    }
}

/// <summary>置いた 3D モデルの、ファイルと、仕上げる前の画像</summary>
static class Models
{
    /// <summary>何のモデルか分からない、よくあるファイル名</summary>
    static readonly HashSet<string> UsualNames = new(StringComparer.OrdinalIgnoreCase) { "model", "scene" };
    const string Pictures = ProjectFiles.ModelDir + "/pictures/";

    public static ObjectModel Of(MapDraft draft, PlacedObject o) => o.Model ?? throw new OperationException("op.error.noModel", new { name = Named.ObjectLabel(draft.Project, o) });

    /// <summary>オブジェクトを置ける所すべて（未配置の建物も）の、オブジェクト</summary>
    public static IEnumerable<(ObjectHost Host, PlacedObject Object)> Placed(MapDraft draft)
    {
        var project = draft.Project;
        return ObjectHost.All(project).Concat(project.Unplaced.Select(u => ObjectHost.Find(project, u.Building.Id)).OfType<ObjectHost>()).SelectMany(h => h.Objects.Select(o => (h, o)));
    }

    /// <summary>モデルのファイルを、使っている画像などと一緒に写す。中身の同じ物がもうあれば、それを使う</summary>
    /// <returns>プロジェクトの中のパス</returns>
    public static string Import(MapDraft draft, string file)
    {
        var path = ProjectFiles.Normalize(file);
        if (path.StartsWith(ProjectFiles.ModelDir + "/", StringComparison.OrdinalIgnoreCase) && draft.Files.Exists(path)) return path;
        Dictionary<string, byte[]> files;
        try { files = PosedModel.Files(draft.Files.FullPath(file)); }
        catch (Exception e) when (e is DrawException or ArgumentException) { throw new OperationException("op.error.model", new { message = e.Message }); }
        var name = Path.GetFileName(path);
        var own = Path.GetFileNameWithoutExtension(name);
        // どのモデルも同じファイル名の配布物では、ディレクトリの名前で見分ける
        if (UsualNames.Contains(own) && Path.GetFileName(Path.GetDirectoryName(draft.Files.FullPath(file))) is { Length: > 0 } parent) own = parent;
        foreach (var folder in Enumerable.Range(1, int.MaxValue).Select(i => $"{ProjectFiles.ModelDir}/{FileName(own)}{(i == 1 ? "" : "_" + i)}"))
        {
            var now = files.ToDictionary(f => $"{folder}/{f.Key}", f => (Before: draft.Files.Read($"{folder}/{f.Key}"), f.Value));
            if (now.Values.Any(f => f.Before != null && !f.Before.AsSpan().SequenceEqual(f.Value))) continue;   // 名前が同じ、別のモデル
            foreach (var (to, (before, bytes)) in now) if (before == null) draft.SetImage(to, new FileBytes(bytes));
            return $"{folder}/{name}";
        }
        throw new InvalidOperationException();
    }

    /// <summary>モデルと同じディレクトリのファイルを読む</summary>
    static Func<string, byte[]?> Beside(MapDraft draft, string file) => inner => draft.Files.Read(file[..(file.LastIndexOf('/') + 1)] + inner);
    static string Key(MapDraft draft, string file) => $"{draft.Files.FullPath(file)}|{draft.Files.Stamp(file)}";

    /// <summary>置いたときの高さ（単位）</summary>
    public static double UsualHeight(MapDraft draft, string file)
    {
        const double Usual = 1, Widest = 2;
        try { return Math.Clamp(PosedModel.Proportion(Path.GetFileName(file), Beside(draft, file), Key(draft, file)) * Widest, ObjectModel.MinHeight, Usual); }
        catch (DrawException e) { throw new OperationException("op.error.model", new { message = e.Message }); }
    }

    static double Degrees(double angle) => Math.Round((angle % 360 + 360) % 360, 1);
    /// <summary>傾きは、-180 より大きく 180 まで。傾いていなければ null</summary>
    static double? Lean(double? angle) => Degrees(angle ?? 0) switch { 0 or 360 => null, > 180 and var a => Math.Round(a - 360, 1), var a => a };

    /// <summary>決めた向きと大きさで、3D モデルをレンダリングする。同じ姿の画像は、同じファイルになる</summary>
    public static ObjectModel Render(MapDraft draft, ObjectModel model)
    {
        model = model with { Turn = Degrees(model.Turn), Forward = Lean(model.Forward), Left = Lean(model.Left), Down = model.Down is { } d && d != ObjectModel.UsualDown ? Math.Round(d, 3) : null, Height = Math.Round(model.Height, 3) };
        if (model.Height is < ObjectModel.MinHeight or > ObjectModel.MaxHeight) throw new OperationException("op.error.badValue", new { path = "height" });
        if (model.Down is < 0 or > 1.5) throw new OperationException("op.error.badValue", new { path = "down" });
        double down = model.Down ?? ObjectModel.UsualDown;
        var pose = $"{model.File}|{model.Turn:R}|{down:R}|{model.Forward:R}|{model.Left:R}|{model.Height:R}";
        var picture = $"{Pictures}{model.Name}_{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(pose)))[..10]}.png";
        if (model.Picture == picture) return model;
        try
        {
            var (image, x, y) = PosedModel.Render(Path.GetFileName(model.File), Beside(draft, model.File), Key(draft, model.File), new(model.Turn, down, model.Rotate, model.Height * ObjectModel.Ppu));
            draft.SetImage(picture, new FileBytes(Png.Encode(image)));
            return model with { Picture = picture, Pivot = new Offset(x, y) };
        }
        catch (DrawException e) { throw new OperationException("op.error.model", new { message = e.Message }); }
    }

    /// <summary>どこにも使っていない、仕上げる前の画像を消す</summary>
    public static void Forget(MapDraft draft, string? picture)
    {
        if (picture != null && !Placed(draft).Any(x => x.Object.Model?.Picture == picture)) draft.RemoveImage(picture);
    }

    public static string FileName(string name) => string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '_'));

    /// <summary>PNG の高さ（PNG でなければ null）</summary>
    public static int? Height(byte[]? png) => png is { Length: >= 24 } && png.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G']) ? png[20] << 24 | png[21] << 16 | png[22] << 8 | png[23] : null;
}
