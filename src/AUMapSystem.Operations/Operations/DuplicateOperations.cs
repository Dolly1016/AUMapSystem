using AUMapSystem.Core;

namespace AUMapSystem.Operations;

/// <summary>
/// 部屋の建物を複製する。反転・回転もできる（反転してから回す）。輪郭・壁・ドア・領域・オブジェクト・塗りは同じ物になる。
/// もとの物とのつながり（接続・通路・ベントのつながり・ゲームの部屋の割り当て）は写さない。画像のファイルは、別のファイルに写す
/// </summary>
[Operation("building.duplicate", "op.label.duplicate")]
public sealed record DuplicateBuilding : BuildingOperation
{
    public string? Name { get; init; }
    /// <summary>複製を置く位置。書かなければ未配置の建物にする</summary>
    public WorldPoint? At { get; init; }

    /// <summary>horizontal（左右）/ vertical（上下）</summary>
    public string? Flip { get; init; }
    /// <summary>右回りの角度（90 / 180 / 270）</summary>
    public int? Rotate { get; init; }

    public override string Apply(MapDraft draft)
    {
        var source = draft.RoomBuilding(Building);
        var b = source with { Id = draft.NewBuildingId(), Name = Texts.Clean(Name) ?? NextName(source.Name, draft.BuildingNames) };
        var turn = TurnBuilding.Of(Flip, Rotate);
        string Copy(string image, string dir)
        {
            if (turn != RoomTurn.None || draft.Files.Read(image) is not { } bytes) return image;   // 向きを変えるときは、変えた画像を別のファイルに書く
            var file = draft.NewImageFile(dir, b, Path.GetExtension(image));
            draft.SetImage(file, new FileBytes(bytes));
            return file;
        }
        b = FrontMaskEdits.Copy(draft, b, turn != RoomTurn.None);
        var regions = b.Interior?.Regions;
        b = b with
        {
            Masks = b.Masks?.Select(m => m with { Image = Copy(m.Image, ProjectFiles.MaskDir) }).ToList(),
            Artwork = b.Artwork is { } art ? art with { Image = Copy(art.Image, ProjectFiles.ArtworkDir) } : null,
            Doors = b.Doors?.Select(d => d with { Room = null }).ToList(),
            Objects = b.Objects?.Select(o => o.Console is { Room: not null } c ? o with { Console = c with { Room = null } } : o).ToList(),
            Interior = regions == null ? b.Interior : b.Interior! with { Regions = regions with { Items = regions.Items?.Select(i => i with { Room = default }).ToList() } },
        };
        draft.Create(b);
        Transports.Copy(draft, source.Id, b.Id);
        if (turn != RoomTurn.None)
        {
            draft.Set(TurnBuilding.Apply(draft, b, turn, out var place));
            Transports.Turn(draft, b.Id, turn, place);
        }
        if (At is { } at) draft.Place(b.Id, Texts.Round(at));
        return b.Id;
    }

    /// <summary>「食堂」→「食堂 2」→「食堂 3」。使われている名前は避ける</summary>
    internal static string? NextName(string? name, IEnumerable<string?> used)
    {
        if (name == null) return null;
        var taken = used.OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        int cut = name.LastIndexOf(' ');
        var stem = cut > 0 && int.TryParse(name[(cut + 1)..], out _) ? name[..cut] : name;
        return Enumerable.Range(2, int.MaxValue - 2).Select(i => $"{stem} {i}").First(n => !taken.Contains(n));
    }
}

/// <summary>オブジェクトを、同じ建物（か屋外）に複製する。設定は同じ。ベントのつながりは写さない</summary>
[Operation("object.duplicate", "op.label.duplicateObject")]
public sealed record DuplicateObject : ObjectOperation
{
    public required string Object { get; init; }
    public required RoomPoint At { get; init; }

    public override string Apply(MapDraft draft)
    {
        var host = draft.Host(Building);
        var o = draft.Object(host, Object);
        var copy = o with { Id = Uids.New(Uids.Object, host.Objects.Select(x => x.Id)), Name = DuplicateBuilding.NextName(o.Name, host.Objects.Select(x => x.Name)), At = Texts.Round(At) };
        copy = copy with { FrontMask = FrontMaskEdits.Copy(draft, host.Building, copy) };
        draft.SetObjects(host, [.. host.Objects, copy]);
        return copy.Id;
    }
}
