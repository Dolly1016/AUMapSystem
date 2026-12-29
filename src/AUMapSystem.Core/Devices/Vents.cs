using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>マップのベント: 見た目（VentStyles。マップに 1 つ）と、ベントどうしのつながり。ベントは建物に置く装置（PlacedObject.Device）</summary>
public sealed record VentSpec
{
    /// <summary>見た目と動き。マップに 1 つ。書かなければ skeld</summary>
    [Choices("skeld", "polus")]
    public string? Style { get; init; }
    /// <summary>ベントどうしのつながり。1 つのベントは 3 つまで</summary>
    public List<VentLink>? Links { get; init; }
}

/// <summary>ベントのつながり 1 つ（どちらからも移動できる）</summary>
public sealed record VentLink
{
    /// <summary>一方のベント</summary>
    public ObjectRef From { get; init; } = new();
    /// <summary>もう一方のベント</summary>
    public ObjectRef To { get; init; } = new();

    /// <summary>同じ 2 つのベントのつながりか（向きは問わない）</summary>
    public bool Joins(ObjectRef a, ObjectRef b) => From.Is(a) && To.Is(b) || From.Is(b) && To.Is(a);
    public bool Uses(string? building, string? obj = null) => new[] { From, To }.Any(r => r.In(building) && (obj == null || Names.Same(r.Object, obj)));
}

/// <summary>置いたオブジェクトの指し方（建物の UID と、オブジェクトの UID。屋外なら、建物は null）</summary>
public sealed record ObjectRef
{
    /// <summary>建物。屋外の物なら書かない</summary>
    public string? Building { get; init; }
    /// <summary>オブジェクト</summary>
    public string Object { get; init; } = "";
    public bool In(string? building) => Building == null || building == null ? Building == building : Names.Same(Building, building);
    public bool Is(ObjectRef other) => In(other.Building) && Names.Same(Object, other.Object);
}

/// <summary>ベントの見た目と動き</summary>
public static class VentStyles
{
    public const string Skeld = "skeld";
    public const string Polus = "polus";
    /// <summary>ベントのアセット（オブジェクト）に、見た目を書くキー</summary>
    public const string AssetKey = "vent";
    public static readonly string[] All = { Skeld, Polus };
    public static bool Known(string? v) => v == null || All.Contains(v);
    public static string Of(MapDocument map) => map.Vents?.Style is { } s && All.Contains(s) ? s : Skeld;
}

/// <summary>オブジェクトに付ける、ゲームの装置の種類: ベントと、調べる装置（DeviceKind）</summary>
public static class Devices
{
    public const string Vent = "vent";
    public const string EmergencyButton = "emergencyButton", AdminMap = "adminMap", Monitor = "monitor", Camera = "camera", Vitals = "vitals";

    /// <summary>調べる装置。使える距離の既定値は、ゲームの装置の値</summary>
    public static readonly DeviceKind[] Kinds =
    [
        new(EmergencyButton, 1.75, "usableDistance", "onlyFromBelow"),
        new(AdminMap, 1, "usableDistance"),
        new(Monitor, 1, "usableDistance", "onlyFromBelow", "screen"),
        new(Camera, 0, "viewOffset", "viewSize"),
        new(Vitals, 1, "usableDistance", "onlyFromBelow"),
    ];
    public static DeviceKind? Kind(string? v) => Kinds.FirstOrDefault(k => k.Id == v);
    public static bool Known(string? v) => v is null or Vent || Kind(v) != null;

    /// <summary>1 つのベントがつながれるベントの数（ゲームの矢印の数）</summary>
    public const int MaxVentLinks = 3;

    /// <summary>
    /// 装置の画像（パックと定義の形にした物）。ベントは、ゲームのベントの画像
    /// </summary>
    public static (AssetPack Pack, JsonObject Def)? Image(MapDocument map, string? device)
    {
        return device == Vent ? VentImage(VentStyles.Of(map)) : null;
    }

    /// <summary>その見た目のベントの画像の PNG</summary>
    public static byte[] VentPng(string style) { var (pack, def) = VentImage(style); return pack.Reader!((string)def["image"]!)!; }

    static (AssetPack Pack, JsonObject Def) VentImage(string style)
    {
        var s = GameData.Load().Vents[style];
        var pack = new AssetPack { Id = "device", Key = "device", Reader = _ => File.ReadAllBytes(s.Image), Stamp = _ => $"{s.Image}|{File.GetLastWriteTimeUtc(s.Image).Ticks}" };
        return (pack, new JsonObject { ["name"] = Vent, ["image"] = $"images/vent-{style}.png", ["ppu"] = s.Ppu, ["pivot"] = new JsonArray(s.PivotX, s.PivotY), ["layer"] = ObjectLayers.Back });
    }

    /// <summary>マップに置いた、調べる装置（建物の順・置いた順。屋外は最後。この順が、モニターに写すカメラの順になる）</summary>
    public static IEnumerable<PlacedDevice> Placed(MapProject project) =>
        ObjectHost.All(project).SelectMany(b => b.Objects.Select(o => (Object: o, Info: DeviceInfo.Of(project, o))).Where(x => x.Info != null).Select(x => new PlacedDevice(b, x.Object, x.Info!)));

    /// <summary>マップに置いたベント（建物の順・置いた順。屋外は最後。この順が、ゲームでの番号になる）</summary>
    public static IEnumerable<PlacedVent> Vents(MapProject project) =>
        ObjectHost.All(project).SelectMany(b => b.Objects.Where(o => o.Device == Vent).Select(o => new PlacedVent(b, o)));
}

/// <summary>マップに置いたベント 1 つ</summary>
public sealed record PlacedVent(ObjectHost Host, PlacedObject Object)
{
    public ObjectRef Ref => new() { Building = Host.Building, Object = Object.Id };
    public WorldPoint At => Object.At.Place(Host.Origin);
}
