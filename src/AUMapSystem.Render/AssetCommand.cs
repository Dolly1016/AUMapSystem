using System.Diagnostics;
using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Drawing;
using AUMapSystem.Operations;

namespace AUMapSystem.Render;

/// <summary>
/// アセット 1 つ（マップのローカルアセットか、アセットプロジェクトの物）の見た目。
///   ドア・窓・柱・柵・床の縁・通路の枠・スクリプトのパターン   それを置いたプレビューの部屋の画像と、影の線・ドアの画像の配置（ワールド座標）
///   散布ブラシ・メッシュスタンプ   色ごとの面に塗り分けた形（原点のまま）。色の無い面は color が null
/// --ops で操作を渡すと、それを適用した後の姿を描く（入力は変えない）
/// </summary>
static class AssetCommand
{
    public static int Run(string[] args)
    {
        var line = new CommandLine(args, ["--asset", "--out", "--ops"], []);
        line.AtMost(1);
        var path = line.Project();
        var selector = line.Value("--asset") ?? throw new UsageException("--asset を指定してください");
        var sw = Stopwatch.StartNew();
        var project = MapProject.Load(path, new DiagnosticLog());
        var revision = project.Files.Revision(project.AumapFile);
        if (line.Value("--ops") is { } ops) project = Changes.Preview(project, ChangeRequest.Parse(CommandLine.ReadInput(ops)).Ops, new DiagnosticLog());
        var item = new MapDraft(project).Assets.Asset(selector);

        var log = new DiagnosticLog();
        var output = new JsonObject { ["ok"] = true, ["revision"] = revision, ["asset"] = item.Uid };
        switch (item.Section)
        {
            case "doors" or WindowStyle.Section or "pillars" or "railings" or FloorRimStyle.Section or FrameStyle.Section:
            case "patterns" when ScriptProperties.FileOf(item.Def) != null: Room(project, item, line.Value("--out") ?? throw new UsageException("--out を指定してください"), output, log); break;
            case MeshAssets.BrushSection or MeshAssets.StampSection: Faces(item, output); break;
            default: throw new UsageException("ドア・窓・柱・柵・床の縁・通路の枠・スクリプトのパターン・散布ブラシ・メッシュスタンプのどれかを指定してください");
        }
        output["ok"] = !log.HasErrors;
        output["seconds"] = Math.Round(sw.Elapsed.TotalSeconds, 2);
        output["diagnostics"] = CommandOutput.Diagnostics(log, project);
        CommandOutput.Print(output);
        return log.HasErrors ? ExitCodes.Failed : ExitCodes.Ok;
    }

    static void Faces(AssetItem item, JsonObject output)
    {
        // 色の無い面は、散布の色で塗られる。ありえない色を渡して見分ける
        float[] none = [-1, -1, -1, -1];
        output["faces"] = new JsonArray(PaintBuilder.ArtFaces(MeshAssets.Faces(item.Def), none, MeshBuilder.DefaultTolerance).Select(f => (JsonNode)new JsonObject
        {
            ["color"] = f.Color[0] < 0 ? null : MapColor.Hex(f.Color), ["area"] = Math.Round(f.Geometry.Area, 4), ["polygons"] = BuildingCommand.Polygons(f.Geometry, default),
        }).ToArray());
    }

    static void Room(MapProject project, AssetItem item, string png, JsonObject output, DiagnosticLog log)
    {
        png = Path.GetFullPath(png);
        if (!png.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) throw new UsageException("--out は .png で終わるファイルにしてください");
        if (AssetPreviewRoom.Of(project.OwnAssets, item, log) is not { } room) { if (!log.HasErrors) log.Add(DiagnosticCode.BuildFailed, ProjectFiles.AssetManifest, null, new { error = item.Name }); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(png)!);
        Png.Save(room.Image, png);
        var o = room.Result.Output;
        var rect = room.Rect;
        var view = room.View ?? (rect[0] - 1, rect[1] - 1, rect[2] + 1, rect[3] + 1);   // 部屋のまわりに余白を付ける（ドアから外へ漏れる光が見えるように）
        output["out"] = png;
        output["size"] = new JsonArray(room.Image.Width, room.Image.Height);
        output["rect"] = Numbers(rect);
        output["view"] = Numbers(view.X0, view.Y0, view.X1, view.Y1);
        output["light"] = Numbers(room.Light.X, room.Light.Y);
        output["shadows"] = new JsonArray(ShadowCasters.Walls(o).Select(s => (JsonNode)Numbers(s.Ax, s.Ay, s.Bx, s.By)).ToArray());
        var game = GameData.Load();
        JsonObject? Sprite(int door, bool closed) => DoorSprites.Place(o, door, game, closed) is { } p
            ? new JsonObject { ["image"] = p.Sprite.Image, ["rect"] = Numbers(p.Left, p.Bottom, p.Right, p.Top), ["flipX"] = p.FlipX, ["flipY"] = p.FlipY } : null;
        output["doors"] = new JsonArray(Enumerable.Range(0, ShadowCasters.DoorCount(o)).Select(i => (JsonNode)new JsonObject
        {
            ["shadow"] = ShadowCasters.ClosedDoor(o, i) is { } s ? Numbers(s.Ax, s.Ay, s.Bx, s.By) : null, ["open"] = Sprite(i, false), ["closed"] = Sprite(i, true),
        }).ToArray());
    }

    static JsonArray Numbers(params double[] values) => new(values.Select(v => (JsonNode)Math.Round(v, 4)).ToArray());
}
