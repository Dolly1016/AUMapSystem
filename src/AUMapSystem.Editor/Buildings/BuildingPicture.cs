using System.Text.Json.Nodes;
using AUMapSystem.Core;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;
using Point = Avalonia.Point;

namespace AUMapSystem.Editor;

/// <summary>aumap-render building の結果。座標は建物の座標系（y が上）</summary>
/// <param name="Version">描いた建物の、編集の版（BuildingEdit.Version）</param>
/// <param name="Image">建物の画像（形が作れなければ null）</param>
/// <param name="Rect">画像の範囲（X・Y は左下）</param>
/// <param name="Regions">領域の形と、その領域の設定の ID（設定が無ければ null）</param>
/// <param name="Walls">生成した当たり判定の線</param>
/// <param name="Shadows">生成した影の線</param>
/// <param name="Washing">除染室のドアの UID と、その領域の設定の ID（既定なら null）</param>
/// <param name="Sprays">除染室の煙が出る所</param>
public sealed record BuildingPicture(int Version, Bitmap? Image, Rect Rect, IReadOnlyList<(G Shape, string? Id)> Regions,
    IReadOnlyList<List<Point>> Walls, IReadOnlyList<List<Point>> Shadows, IReadOnlyList<(string? Region, string Door)> Washing, IReadOnlyList<Point> Sprays)
{
    public static BuildingPicture Of(int version, Bitmap? image, JsonObject o)
    {
        var r = o["rect"]?.AsArray().Select(x => (double)x!).ToArray();
        return new(version, image, r == null ? default : new Rect(r[0], r[1], r[2] - r[0], r[3] - r[1]),
            (o["regions"]?.AsArray() ?? []).Select(x => (Shape(x!["polygons"]!.AsArray()), (string?)x["region"])).ToList(), Lines(o["walls"]), Lines(o["shadows"]),
            [.. (o["decontaminationDoors"]?.AsArray() ?? []).Select(d => ((string?)d!["region"], (string)d["door"]!))], Lines(new JsonArray(o["sprays"]?.DeepClone() ?? new JsonArray()))[0]);
    }

    static List<List<Point>> Lines(JsonNode? lines) => (lines?.AsArray() ?? []).Select(l => l!.AsArray().Select(p => new Point((double)p![0]!, (double)p[1]!)).ToList()).ToList();

    /// <summary>形（多角形ごとに、外周と穴の点の並び）</summary>
    internal static G Shape(JsonArray polygons)
    {
        var f = new GeometryFactory();
        LinearRing Ring(JsonNode? r) => f.CreateLinearRing(r!.AsArray().Select(p => new Coordinate((double)p![0]!, (double)p[1]!)).ToArray());
        return f.CreateMultiPolygon(polygons.Select(p => f.CreatePolygon(Ring(p![0]), p.AsArray().Skip(1).Select(Ring).ToArray())).ToArray());
    }
}

/// <summary>建物の編集に合わせて、aumap-render building に描かせる</summary>
public sealed class BuildingDrawer : IDisposable
{
    readonly BuildingEdit edit;
    readonly LatestTask work;

    /// <summary>描いているか、これから描く</summary>
    public bool Busy => work.Busy;
    public bool Drawing => work.Running;

    public event Action? Started;
    /// <summary>描いた（画像、建物の診断、かかった秒数）。前の画像の Image は、受け取った側が捨てる</summary>
    public event Action<BuildingPicture, DiagnosticLog, double>? Drawn;
    /// <summary>描けなかった（理由）</summary>
    public event Action<string>? Failed;

    public BuildingDrawer(BuildingEdit edit)
    {
        this.edit = edit;
        work = new LatestTask(DrawOnce);
        work.Started += () => Started?.Invoke();
        work.Failed += m => Failed?.Invoke(m);
    }

    public void Dispose() => work.Dispose();

    /// <summary>少し待ってから描く</summary>
    public void Request() => work.Request();

    Task<ToolResult> Render(string path, params string[] more) =>
        Tools.Render(edit.PendingJson, ["building", edit.Project.AumapPath, "--building", edit.Id, "--out", path, "--ops", "-", .. more]);

    /// <summary>
    /// カスタムレイヤーを重ねない、今の建物の画像（操作の picture の形。描けなければ null）。
    /// 操作は保存するまで何度も適用し直すので、描くたびに別のファイルにする
    /// </summary>
    public async Task<JsonObject?> Plain()
    {
        try
        {
            while (true)
            {
                int version = edit.Version;
                var file = edit.NewFile(".png");
                var r = await Render(edit.Project.Files.FullPath(file), "--no-artwork");
                if (work.Disposed || r.ErrorMessage != null || r.Output["out"] == null) return null;
                if (version == edit.Version) return Ops.Of(("file", file), ("rect", r.Output["rect"]!.DeepClone()));   // 描いている間に変わったら、描き直す
            }
        }
        catch (Exception e) when (Faults.IsProcess(e)) { return null; }
    }

    async Task DrawOnce()
    {
        var project = edit.Project;
        int version = edit.Version;
        var path = Path.Combine(project.Root, "build", "editor", edit.Id + ".png");
        var r = await Render(path);
        if (work.Disposed) return;
        if (r.ErrorMessage is { } message) { Failed?.Invoke(message); return; }
        Bitmap? image = null;
        if (r.Output["out"] != null)
        {
            using var stream = new MemoryStream(await File.ReadAllBytesAsync(path));
            image = new Bitmap(stream);
        }
        Drawn?.Invoke(BuildingPicture.Of(version, image, r.Output), r.Diagnostics(), (double)r.Output["seconds"]!);
    }
}
