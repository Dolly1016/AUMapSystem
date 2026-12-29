using System.Text.RegularExpressions;
using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media.Imaging;

namespace AUMapSystem.Editor;

/// <summary>
/// 「ベント・サボタージュ・タスク」のウィンドウ（主な画面の「ゲーム」）。マップ全体で決める物を編集する。
///   左   ベント・サボタージュ・タスクの一覧と、追加のボタン
///   中   ミニマップの上に、ベントとつながり・使うコンソール
///   右   選んだ物の設定
/// </summary>
public sealed class DevicesWindow : EditWindow
{
    readonly DevicesEdit edit;
    readonly DevicesCanvas canvas;
    readonly DevicesPanel panel;
    readonly GroupedList<DeviceSelection> list = new();
    readonly LatestTask render;
    DeviceSelection? selected;
    bool loaded;

    // 画面のテストから触る部品
    internal DevicesEdit Edit => edit;
    internal DevicesCanvas Canvas => canvas;
    internal GroupedList<DeviceSelection> List => list;
    internal DeviceSelection? Selected => selected;
    internal bool Busy => render.Busy;

    public DevicesWindow(MapSession session) : this(session, new DevicesEdit(session.Project)) { }

    DevicesWindow(MapSession session, DevicesEdit edit) : base(session, edit)
    {
        this.edit = edit;
        canvas = new DevicesCanvas(edit);
        panel = new DevicesPanel(edit);
        render = new LatestTask(Draw);
        var tools = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(6, 0),
            Children =
            {
                Icons.Tool(Icons.Save, UiText.T("RoomAssignWindow.RoomAssignWindow.2"), () => _ = Save()),
                Icons.Tool(Icons.Undo, UiText.T("RoomAssignWindow.RoomAssignWindow.3"), Undo),
                Icons.Tool(Icons.Redo, UiText.T("RoomAssignWindow.RoomAssignWindow.4"), Redo),
                DesignTheme.Separator(),
                Icons.Tool(Icons.Fit, UiText.T("RoomAssignWindow.RoomAssignWindow.5"), canvas.FitAll),
            },
        };
        Content = AppLayout.Shell(tools, status, new StackPanel { Margin = new Thickness(8), Width = 300, Children = { list } }, panel, canvas, errors, 150);
        list.IsSelected = key => selected?.Same(key) == true;
        list.Selected += key => { Select(key); canvas.Focus(); };
        canvas.Picked += Select;
        panel.Picked += Select;
        canvas.Message += m => status.Message.Text = m;
        canvas.CursorMoved += w => status.Position.Text = $"x {w.X:0.00}  y {w.Y:0.00}";
        errors.Activated += d => Show(d.Pointer);
        render.Failed += Failed;
        Opened += (_, _) => canvas.Focus();
        Closed += (_, _) => { render.Dispose(); canvas.Dispose(); };
        Begin();
        status.Message.Text = UiText.T("MinimapEditorWindow.Render.1");
    }

    protected override string Caption => UiText.T("devices.title");
    protected override string EditedName => Caption;
    protected override string TitleText(string dirty) => Caption + dirty;
    protected override bool Operating => canvas.MovesDevice;
    protected override void FocusView() => canvas.Focus();

    // ---------------------------------------------------------------- 選ぶ・一覧

    internal void Select(DeviceSelection? s)
    {
        selected = s;
        canvas.Selected = s;
        ShowConsoles();
        panel.Show(s);
        list.Refresh();
    }

    void ShowConsoles() => canvas.Consoles = selected?.Exists(edit) == true ? edit.Consoles(selected.ConsoleType(edit)) : [];

    void FillList()
    {
        var unused = SabotageKind.All.Where(k => edit.Sabotage(k.Id) == null).ToList();
        var none = UiText.T("object.list.empty");
        list.Show([
            new(UiText.T("device.vent"), edit.Vents.Select(v => new GroupedItem<DeviceSelection>(new DeviceSelection.Vent(v.Ref), Named.ObjectLabel(edit.Project, v.Ref))).ToList(), none),
            new(UiText.T("sabotage.title"), edit.Sabotages.Select(s => new GroupedItem<DeviceSelection>(new DeviceSelection.Sabotage(s.Kind), SabotageKind.Of(s.Kind)?.Name ?? s.Kind)).ToList(), none,
                unused.Count == 0 ? null : (UiText.T("sabotage.add"), at => SabotageMenu().Open(at))),
            .. DevicesEdit.TaskLists.Select(l => new GroupedSection<DeviceSelection>(UiText.T("task.list." + l), edit.Tasks(l).Select((t, i) => new GroupedItem<DeviceSelection>(new DeviceSelection.Task(l, i), AssetCatalog.Label(edit.Project, t.Task))).ToList(), none,
                (UiText.T("task.add"), _ => AddTask(l)))),
        ]);
    }

    internal ContextMenu SabotageMenu()
    {
        var menu = new ContextMenu();
        foreach (var k in SabotageKind.All.Where(k => edit.Sabotage(k.Id) == null))
        {
            var item = new MenuItem { Header = k.Name };
            item.Click += (_, _) => { if (edit.SetSabotage(k.Id)) Select(new DeviceSelection.Sabotage(k.Id)); };
            menu.Items.Add(item);
        }
        return menu;
    }

    async void AddTask(string into)
    {
        var (chosen, asset) = await AssetPickerWindow.Pick(this, edit.Project, AssetPurpose.TaskType, null, false);
        if (chosen && asset != null) AddTask(into, asset);
        canvas.Focus();
    }

    internal void AddTask(string into, string asset)
    {
        if (edit.SetTasks("task.add", into, edit.Tasks(into).Append(new TaskRef { Task = asset }))) Select(new DeviceSelection.Task(into, edit.Tasks(into).Count - 1));
    }

    /// <summary>エラー一覧の行の場所の物を選ぶ</summary>
    void Show(string? pointer)
    {
        var m = Regex.Match(pointer ?? "", @"^/(sabotages|vents/links|tasks/(common|long|short))/(\d+)");
        if (!m.Success) return;
        int i = int.Parse(m.Groups[3].Value);
        if (m.Groups[2].Success) Select(new DeviceSelection.Task(m.Groups[2].Value, i));
        else if (m.Groups[1].Value == "sabotages" && i < edit.Sabotages.Count) Select(new DeviceSelection.Sabotage(edit.Sabotages[i].Kind));
        else if (m.Groups[1].Value != "sabotages" && i < edit.Links.Count) Select(new DeviceSelection.Link(edit.Links[i].From, edit.Links[i].To));
    }

    // ---------------------------------------------------------------- 描く

    protected override void Edited()
    {
        if (selected?.Exists(edit) != true) Select(null);
        FillList();
        ShowConsoles();
        canvas.InvalidateVisual();
        render.Request();
    }

    void Failed(string message) => status.Fail($"{UiText.T("MinimapEditorWindow.LoadAsync.1")} — {message}");

    async Task Draw()
    {
        var path = Path.Combine(edit.Project.Root, "build", "editor", "devices.png");
        var r = await Tools.Render(edit.PendingJson, "minimap", edit.Project.AumapPath, "--out", path, "--ops", "-");
        if (render.Disposed) return;
        if (r.ErrorMessage is { } message) { Failed(message); return; }
        status.Drew();
        var bytes = await File.ReadAllBytesAsync(path);
        if (render.Disposed) return;
        var rect = r.Output["rect"]!.AsArray().Select(v => (double)v!).ToArray();
        using (var stream = new MemoryStream(bytes)) canvas.Show(new MapPicture(new Bitmap(stream), new ViewRect(rect[0], rect[1], rect[2], rect[3])),
            r.Output["rooms"]!.AsArray().Select(x => ((string)x!["label"]!, new WorldPoint((double)x["center"]![0]!, (double)x["center"]![1]!))).ToList());
        var own = new DiagnosticLog();
        own.AddRange(r.Diagnostics().Items.Where(d => (int)d.Code / 100 is 27 or 28 or 82 || Regex.IsMatch(d.Pointer ?? "", "^/vents|^/sabotages|^/tasks")));
        ShowErrors(own);
        if (loaded) return;
        loaded = true;
        canvas.FitAll();
        status.Message.Text = UiText.T("MinimapEditorWindow.LoadAsync.2", new { totalSeconds = $"{(double)r.Output["seconds"]!:0.00}" });
    }

    protected override bool KeyPressed(KeyEventArgs e, bool ctrl)
    {
        if (e.Key == Key.F && !ctrl) canvas.FitAll();
        else if (e.Key == Key.Delete && selected != null) selected.Remove(edit);
        else return false;
        return true;
    }
}
