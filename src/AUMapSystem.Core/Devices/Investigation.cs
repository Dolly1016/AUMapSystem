using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>調べる装置の設定。書かない項目は、アセットの値、種類の既定値の順で決まる</summary>
public sealed record DeviceSpec
{
    /// <summary>使える距離（0 より大きく 10 以下）</summary>
    public double? UsableDistance { get; init; }
    /// <summary>下側（南）からだけ使えるようにする（adminMap と camera では使えない）</summary>
    public bool? OnlyFromBelow { get; init; }
    /// <summary>モニターの画面（monitor だけ）。switch = 1 つの画面を切り替える（既定）、grid = 4 つの画面に同時に写す</summary>
    [Choices("switch", "grid")]
    public string? Screen { get; init; }
    /// <summary>カメラが写す範囲の中心（カメラの位置からのずれ。camera だけ）</summary>
    public RoomPoint? ViewOffset { get; init; }
    /// <summary>カメラが写す範囲の高さの半分（0 より大きく 20 以下。書かなければ 2。camera だけ）</summary>
    public double? ViewSize { get; init; }
}

/// <summary>調べる装置の種類 1 つ。働きと画面はゲームの物、画像は置いたアセットの物を使う</summary>
/// <param name="Settings">使う設定（DeviceSpec の JSON のキー）</param>
public sealed record DeviceKind(string Id, double UsableDistance, params string[] Settings)
{
    public const double MaxUsableDistance = 10, MaxViewSize = 20;
    public string Name => UiText.T("device." + Id);
    /// <summary>近づいて使う装置か（カメラは使わない）</summary>
    public bool Usable => Id != Devices.Camera;

    /// <summary>この種類に使えない設定・値の範囲を外れた設定（キーと値）</summary>
    public IEnumerable<(string Key, string Value)> Invalid(DeviceSpec spec)
    {
        foreach (var (key, value) in ModelJson.ToNode(spec).AsObject())
        {
            bool ok = Settings.Contains(key) && key switch
            {
                "usableDistance" => spec.UsableDistance is > 0 and <= MaxUsableDistance,
                "viewSize" => spec.ViewSize is > 0 and <= MaxViewSize,
                "screen" => MonitorScreens.All.Contains(spec.Screen),
                _ => true,
            };
            if (!ok) yield return (key, value!.ToJsonString());
        }
    }
}

/// <summary>モニターの画面の種類と、カメラを写す枠の縦横比（幅 / 高さ。ゲームの画面の実測）</summary>
public static class MonitorScreens
{
    /// <summary>4 つの画面に同時に写す（Skeld）</summary>
    public const string Grid = "grid";
    /// <summary>1 つの画面を切り替える（Polus・Airship）</summary>
    public const string Switch = "switch";
    public static readonly string[] All = { Switch, Grid };
    /// <summary>4 画面に写せるカメラの数</summary>
    public const int GridCameras = 4;
    public static double Aspect(string screen) => screen == Grid ? 2.6 / 1.75 : 330.0 / 230;
}

/// <summary>置いた装置 1 つの、決まった設定</summary>
public sealed record DeviceInfo(DeviceKind Kind, double UsableDistance, bool OnlyFromBelow, string Screen, RoomPoint ViewOffset, double ViewSize, string? ActiveImage)
{
    /// <summary>写す範囲の高さの半分の既定値（ゲームの、切り替える画面と同じ）</summary>
    public const double DefaultViewSize = 2;

    /// <summary>画面 screen に写す範囲（中心から左右・上下）</summary>
    public (double Width, double Height) ViewHalf(string screen) => (ViewSize * MonitorScreens.Aspect(screen), ViewSize);

    /// <summary>アセットの定義の device（種類・設定の既定値・activeImage）が正しいか</summary>
    public static bool ValidDefault(JsonNode def)
    {
        if (def is not JsonObject o || Devices.Kind(o["kind"] is JsonValue v && v.TryGetValue<string>(out var k) ? k : null) is not { } kind) return false;
        try { return !kind.Invalid(ModelJson.Read<DeviceSpec>(o.ToJsonString())).Any() && (o["activeImage"] == null || kind.Id == Devices.Camera); }
        catch (System.Text.Json.JsonException) { return false; }
    }

    public static DeviceInfo? Of(MapProject project, PlacedObject o)
    {
        if (Devices.Kind(o.Device) is not { } kind) return null;
        // アセットの既定値は、同じ種類の装置として使うときだけ使う
        var def = project.AssetType("objects", o.Object)?.Def["device"] is JsonObject d && (string?)d["kind"] == o.Device ? d : null;
        var usual = def == null ? new DeviceSpec() : ModelJson.Read<DeviceSpec>(def.ToJsonString());
        var own = o.DeviceSettings ?? new();
        var screen = own.Screen ?? usual.Screen;
        return new DeviceInfo(kind, own.UsableDistance ?? usual.UsableDistance ?? kind.UsableDistance, own.OnlyFromBelow ?? usual.OnlyFromBelow ?? false,
            MonitorScreens.All.Contains(screen) ? screen! : MonitorScreens.Switch, own.ViewOffset ?? (usual.ViewOffset is { } v ? o.FlipX == true ? new RoomPoint(-v.X, v.Y) : v : new RoomPoint(0, 0)), own.ViewSize ?? usual.ViewSize ?? DefaultViewSize,
            (string?)def?["activeImage"]);
    }
}

/// <summary>マップに置いた、調べる装置 1 つ</summary>
public sealed record PlacedDevice(ObjectHost Host, PlacedObject Object, DeviceInfo Info)
{
    public string File => Host.File;
    public string Pointer => Host.Pointer(Object);
}
