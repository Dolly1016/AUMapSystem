using System.Text.RegularExpressions;
using AUMapSystem.Core;
using AUMapSystem.Operations;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace AUMapSystem.Editor;

/// <summary>
/// 部屋割りの編集（RoomsEdit）をするウィンドウの土台（部屋割り・ミニマップ）。
///   左   ゲームの部屋の一覧
///   中   ビュー。編集のたびに、保存していない編集を適用した姿を aumap-render に求める
///   右   選んだ部屋の設定
/// </summary>
public abstract class RoomsWindow : EditWindow
{
    readonly RoomsEdit edit;
    readonly RoomsCanvas canvas;
    readonly LatestTask render;
    protected readonly RoomListPanel list;
    protected readonly RoomSettingsPanel panel;
    RoomTranslationWindow? translations;
    bool loaded;

    // 画面のテストから触る部品
    internal RoomsEdit Edit => edit;
    internal RoomListPanel List => list;
    internal RoomTranslationWindow? Translations => translations;
    internal bool Busy => render.Busy;

    /// <summary>assign は、部屋の追加・削除と割り当てをするか（しなければ、ミニマップでの位置を変える）</summary>
    protected RoomsWindow(MapSession session, RoomsEdit edit, RoomsCanvas canvas, bool assign) : base(session, edit)
    {
        (this.edit, this.canvas) = (edit, canvas);
        list = new RoomListPanel(edit, assign);
        panel = new RoomSettingsPanel(edit, !assign);
        render = new LatestTask(Render);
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

        list.SelectionChanged += id => { Selected(id); panel.Show(id); };
        canvas.Picked += list.Select;
        panel.TranslationRequested += Translate;
        canvas.Message += m => status.Message.Text = m;
        canvas.CursorMoved += w => status.Position.Text = $"x {w.X:0.00}  y {w.Y:0.00}";
        errors.Activated += d => { if (Regex.Match(d.Pointer ?? "", @"^/rooms/(\d+)") is { Success: true } m && int.Parse(m.Groups[1].Value) is var i && i < edit.Rooms.Count) list.Select(edit.Rooms[i].Id); };
        render.Failed += Failed;
        Opened += (_, _) => canvas.Focus();
        Closed += (_, _) => render.Dispose();
    }

    /// <summary>一覧で選んだ部屋が変わった</summary>
    protected abstract void Selected(string? room);
    /// <summary>aumap-render に、保存していない編集を適用した姿を求める</summary>
    protected abstract Task<ToolResult> RenderNow();
    /// <summary>結果を見せる（領域のほか）。部屋の設定に出す物が変わったら true</summary>
    protected virtual Task<bool> Show(ToolResult result) => Task.FromResult(false);
    /// <summary>最初の結果が出たとき・求められなかったときの知らせ</summary>
    protected abstract string LoadedText(ToolResult result);
    protected abstract string FailedText { get; }

    void Failed(string message) => status.Fail($"{FailedText} — {message}");

    async Task Render()
    {
        var r = await RenderNow();
        if (render.Disposed) return;
        if (r.ErrorMessage is { } message) { Failed(message); return; }
        status.Drew();
        bool changed = await Show(r);
        if (render.Disposed) return;
        var areas = RoomArea.Read(r.Output);
        changed |= areas.Count != edit.Areas.Count || !areas.Zip(edit.Areas).All(x =>
            (x.First.Building, x.First.Corridor, x.First.Index) == (x.Second.Building, x.Second.Corridor, x.Second.Index) && x.First.Shape.EqualsExact(x.Second.Shape));
        edit.Show(areas);
        canvas.Waiting = false;
        canvas.Refresh();
        if (changed) { list.Refresh(); panel.Refresh(); }   // 同じなら、入力中の欄を作り直さない
        ShowErrors(Own(r.Diagnostics()));
        if (loaded) return;
        loaded = true;
        canvas.FitAll();
        status.Message.Text = LoadedText(r);
    }

    /// <summary>部屋割りの診断だけを残す（領域が 1 つも無ければ、その理由が分かるようにすべて出す）</summary>
    DiagnosticLog Own(DiagnosticLog all)
    {
        if (edit.Areas.Count == 0) return all;
        var own = new DiagnosticLog();
        own.AddRange(all.Items.Where(d => Regex.IsMatch(d.Pointer ?? "", "^/rooms|^/definition/systemTypes|^/interior/regions|/room$")));
        return own;
    }

    /// <summary>部屋の種類の翻訳を開く（もう開いていれば、前に出す）。編集は、このウィンドウと同じ物</summary>
    void Translate(string type)
    {
        if (translations == null)
        {
            translations = new RoomTranslationWindow(this);
            translations.Closed += (_, _) => translations = null;
            translations.Show(this);
        }
        else translations.Activate();
        translations.View.Select(new TranslationKey(TranslationKinds.SystemType, type));
    }

    protected override string EditedName => Caption;
    protected override bool Operating => edit.Previewing;
    protected override void FocusView() { if (translations is { IsActive: true } t) t.View.Focus(); else canvas.Focus(); }
    protected override void CommitTyping() { translations?.View.Commit(); if (AppLayout.IsTyping(this)) canvas.Focus(); }
    protected override void Reloading(MapProject next) => translations?.View.CommitChanged(next);
    protected override void Enable(bool on)
    {
        base.Enable(on);
        if (translations?.Content is Control content) content.IsEnabled = on;
    }
    protected override void Edited() => render.Request();

    protected override bool KeyPressed(KeyEventArgs e, bool ctrl)
    {
        if (e.Key != Key.F || ctrl) return false;
        canvas.FitAll();
        return true;
    }
}
