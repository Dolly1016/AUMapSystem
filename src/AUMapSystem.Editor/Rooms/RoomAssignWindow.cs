using AUMapSystem.Core;

namespace AUMapSystem.Editor;

/// <summary>部屋割りのウィンドウ（主な画面の「部屋 → 部屋割り」）。一覧で選んだ部屋を、左クリックで領域に割り当てる</summary>
public sealed class RoomAssignWindow : RoomsWindow
{
    readonly RoomAssignCanvas canvas;

    // 画面のテストから触る部品
    internal RoomAssignCanvas Canvas => canvas;

    public RoomAssignWindow(MapSession session) : this(session, new RoomsEdit(session.Project, UiText.T("RoomAssignWindow.RoomAssignWindow.1"))) { }
    RoomAssignWindow(MapSession session, RoomsEdit edit) : this(session, edit, new RoomAssignCanvas(edit)) { }

    RoomAssignWindow(MapSession session, RoomsEdit edit, RoomAssignCanvas canvas) : base(session, edit, canvas, true)
    {
        this.canvas = canvas;
        Begin();
        status.Message.Text = UiText.T("RoomAssignWindow.RoomAssignWindow.8");
    }

    protected override void Selected(string? room) => canvas.Brush = room;
    protected override Task<ToolResult> RenderNow() => Tools.Render(Edit.PendingJson, "regions", Edit.Project.AumapPath, "--ops", "-");
    protected override string LoadedText(ToolResult r) => UiText.T("RoomAssignWindow.LoadAsync.1", new { areasCount = Edit.Areas.Count, roomsCount = Edit.Rooms.Count });
    protected override string FailedText => UiText.T("RoomAssignWindow.LoadAsync.2");
    protected override string Caption => UiText.T("RoomAssignWindow.RoomAssignWindow.1");
    protected override string TitleText(string dirty) => UiText.T("RoomAssignWindow.UpdateTitle.1", new { dirty });
}
