using System.Text.Json.Nodes;
using AUMapSystem.Core;
using Avalonia.Media.Imaging;

namespace AUMapSystem.Editor;

/// <summary>ミニマップのウィンドウ（主な画面の「部屋 → ミニマップ」）。部屋名・人数・ドアサボタージュのボタンの位置を、ドラッグか数で変える</summary>
public sealed class MinimapWindow : RoomsWindow
{
    readonly MinimapCanvas canvas;

    // 画面のテストから触る部品
    internal MinimapCanvas Canvas => canvas;

    public MinimapWindow(MapSession session) : this(session, new RoomsEdit(session.Project, UiText.T("MinimapEditorWindow.MinimapEditorWindow.1"))) { }
    MinimapWindow(MapSession session, RoomsEdit edit) : this(session, edit, new MinimapCanvas(edit)) { }

    MinimapWindow(MapSession session, RoomsEdit edit, MinimapCanvas canvas) : base(session, edit, canvas, false)
    {
        this.canvas = canvas;
        Closed += (_, _) => canvas.Dispose();
        Begin();
        status.Message.Text = UiText.T("MinimapEditorWindow.Render.1");
    }

    string PicturePath => Path.Combine(Edit.Project.Root, "build", "editor", "minimap.png");

    protected override Task<ToolResult> RenderNow() => Tools.Render(Edit.PendingJson, "minimap", Edit.Project.AumapPath, "--out", PicturePath, "--ops", "-");

    protected override async Task<bool> Show(ToolResult r)
    {
        var rect = r.Output["rect"]!.AsArray().Select(v => (double)v!).ToArray();
        using (var stream = new MemoryStream(await File.ReadAllBytesAsync(PicturePath)))
            canvas.Show(new MapPicture(new Bitmap(stream), new ViewRect(rect[0], rect[1], rect[2], rect[3])));
        var doors = r.Output["rooms"]!.AsArray().OfType<JsonObject>().Where(x => x["doorAt"] != null).Select(x => (string)x["room"]!).ToHashSet();
        Edit.ShowButtons(r.Output["sabotages"]!.AsArray().Where(x => (bool)x!["default"]! && x["at"] != null).Select(x => ((string)x!["kind"]!, new WorldPoint((double)x["at"]![0]!, (double)x["at"]![1]!))));
        return Edit.ShowMinimap((double)r.Output["mapScale"]!, doors);
    }

    protected override void Selected(string? room) => canvas.Selected = room;
    protected override string LoadedText(ToolResult r) => UiText.T("MinimapEditorWindow.LoadAsync.2", new { totalSeconds = $"{(double)r.Output["seconds"]!:0.00}" });
    protected override string FailedText => UiText.T("MinimapEditorWindow.LoadAsync.1");
    protected override string Caption => UiText.T("MinimapEditorWindow.MinimapEditorWindow.1");
    protected override string TitleText(string dirty) => UiText.T("MinimapEditorWindow.MinimapEditorWindow.10", new { dirty });
}
