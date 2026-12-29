using AUMapSystem.Core;
using AUMapSystem.Operations;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace AUMapSystem.Editor;

/// <summary>
/// 編集を溜めるウィンドウの土台。編集は、保存するまで画面の中だけに溜める（PendingEdit）。保存すると、溜めた操作を 1 つの変更として aumap-cli で書く。
/// 開いている間に、同じ物が外部で変更されたら、保存していない編集をどうするかを聞く（ExternalChange）。ほかの所だけが変わったら、そのまま続ける。
/// 派生は、部品を作り終えてから Begin を呼ぶ（編集が変わったとき、部品が先に直ってから、ウィンドウが直る）
/// </summary>
public abstract class EditWindow : Window
{
    readonly PendingEdit edit;
    readonly MapSession session;
    protected readonly StatusBar status = new();
    protected readonly ErrorListPanel errors = new();
    DiagnosticLog built = new();
    /// <summary>断った編集の理由（次に編集するまでエラー一覧に出す）</summary>
    Diagnostic? refused;
    int shown = -1;
    bool saving, closing;
    /// <summary>編集を始めたときの、入力の版と、変更の記録の最後の番号</summary>
    string revision = "";
    int lastChange;
    /// <summary>読み直した後の処理を、保存・ドラッグ・問い合わせが終わるまで待たせている</summary>
    bool waiting;
    /// <summary>外部の変更をどうするか聞いている間の処理</summary>
    Task? reconciling;

    // 画面のテストから触る部品
    internal ErrorListPanel Errors => errors;
    internal string StatusMessage => status.Message.Text ?? "";
    /// <summary>ステータスバーの文章（同じ編集の、別のウィンドウにも出す）</summary>
    internal IObservable<string?> StatusText => status.Message.GetObservable(TextBlock.TextProperty);

    /// <summary>ほかで編集する物が削除されたので閉じた（その表示名）</summary>
    public event Action<string>? Gone;

    protected EditWindow(MapSession session, PendingEdit edit)
    {
        (this.session, this.edit) = (session, edit);
        Width = 1300; Height = 860;
        Started();
    }

    /// <summary>ウィンドウの名前（問い合わせの見出し）と、編集している物の表示名</summary>
    protected abstract string Caption { get; }
    protected abstract string EditedName { get; }
    /// <summary>タイトルバーの文章。dirty は、保存していない編集があるときの印</summary>
    protected abstract string TitleText(string dirty);
    /// <summary>ドラッグなど、途中の操作があるか（終わるまで、保存・元に戻す・読み直しを待たせる）</summary>
    protected virtual bool Operating => false;
    /// <summary>編集が変わった（ドラッグの途中は呼ばない）</summary>
    protected abstract void Edited();
    /// <summary>キー操作（保存・元に戻す・やり直すのほか）。扱ったら true</summary>
    protected abstract bool KeyPressed(KeyEventArgs e, bool ctrl);
    /// <summary>キー操作を受ける部品にフォーカスを戻す</summary>
    protected abstract void FocusView();
    /// <summary>入力欄に入力中の文字を確定する（欄は、ほかへ移ると確定する）</summary>
    protected virtual void CommitTyping() { if (AppLayout.IsTyping(this)) FocusView(); }
    /// <summary>検査のエラーが残っていても保存するか（途中の状態を保存できるようにする）</summary>
    protected virtual bool AllowErrors => false;
    /// <summary>外部の変更と比べる前（next は、読み直したマップ）</summary>
    protected virtual void Reloading(MapProject next) { }
    /// <summary>この編集を触る部品を、すべて使える・使えないようにする</summary>
    protected virtual void Enable(bool on) => ((Control)Content!).IsEnabled = on;

    protected void Begin()
    {
        edit.Changed += EditChanged;
        edit.Refused += Refuse;
        session.Reloaded += MapReloaded;
        session.Said += SessionSaid;
        KeyDown += OnKey;
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            session.Reloaded -= MapReloaded;
            session.Said -= SessionSaid;
            edit.DeleteFiles();
        };
        EditChanged();
    }

    void EditChanged()
    {
        Title = TitleText(edit.Dirty ? " *" : "");
        if (waiting && !edit.Previewing && !Operating) Dispatcher.UIThread.Post(MapReloaded);
        if (edit.Previewing || shown == edit.Version) return;
        shown = edit.Version;
        if (refused != null) { refused = null; ShowErrors(); }
        Edited();
    }

    // ---------------------------------------------------------------- エラー

    void Refuse(OperationException e)
    {
        status.Message.Text = e.Message;
        if (e.Diagnostic is not { } d) return;
        refused = new Diagnostic(d.Code, edit.WrittenFiles[0], null, d.Args);
        ShowErrors();
    }

    /// <summary>ツールの診断をエラー一覧に出す</summary>
    protected void ShowErrors(DiagnosticLog diagnostics)
    {
        built = diagnostics;
        ShowErrors();
    }

    void ShowErrors()
    {
        var log = new DiagnosticLog();
        if (refused != null) log.AddRange([refused]);
        log.AddRange(built.Items);
        errors.Names = Named.Labels(edit.Project);
        errors.Show(log);
    }

    // ---------------------------------------------------------------- 保存・元に戻す

    protected internal void Undo() { if (!saving && !Operating && edit.Undo() is { } label) status.Message.Text = $"{UiText.T("MainWindow.MainWindow.7")}: {label}"; }
    protected internal void Redo() { if (!saving && !Operating && edit.Redo() is { } label) status.Message.Text = $"{UiText.T("MainWindow.MainWindow.9")}: {label}"; }

    /// <summary>溜めた編集を保存する（保存する編集が無いか、書けたら true）</summary>
    public async Task<bool> Save()
    {
        if (saving || reconciling != null || edit.Previewing || Operating) return false;
        var before = refused;
        CommitTyping();
        if (refused != null && refused != before) return false;   // 入力中の値を断った
        if (!edit.Dirty) { status.Message.Text = UiText.T("BuildingEditorWindow.Save.3"); return true; }
        for (int i = 0; i < 3; i++)
        {
            var outcome = await Write();
            if (outcome == ApplyOutcome.Done) return true;
            if (outcome == ApplyOutcome.Failed) { if (waiting) MapReloaded(); return false; }
            // まだ読み直していない変更があった。読み直して、同じ物が変わっていれば聞く。ほかの所だけなら、もう一度書く
            session.Reload();
            if (reconciling is { } asking) { await asking; return !closing && !edit.Dirty; }
            if (closing) return false;
        }
        status.Message.Text = UiText.T("store.revision");
        return false;
    }

    async Task<ApplyOutcome> Write()
    {
        saving = true;
        Enable(false);   // 保存している間の編集は、保存した物に入らないので受け付けない
        try
        {
            var (label, ops) = edit.Pending;
            var outcome = await session.ApplyTo(revision, label, ops, AllowErrors);
            if (outcome != ApplyOutcome.Done) return outcome;
            waiting = false;
            StartFrom(session.Project);
            status.Message.Text = UiText.T("BuildingEditorWindow.Save.2");
            return outcome;
        }
        finally
        {
            saving = false;
            Enable(reconciling == null);
            FocusView();
        }
    }

    void SessionSaid(string text) { if (saving) status.Message.Text = text; }

    // ---------------------------------------------------------------- 外部の変更

    /// <summary>編集を空にして、読み直したマップから始める</summary>
    void StartFrom(MapProject project)
    {
        edit.Reset(project);
        Started();
    }

    void Started() => (revision, lastChange) = (session.Revision, ProjectStore.LastNumber(session.Project.Root));

    void MapReloaded()
    {
        waiting = saving || edit.Previewing || Operating || reconciling != null;
        if (waiting || closing) return;
        var next = session.Project;
        Reloading(next);
        if (!edit.Exists(next)) CloseGone();
        else if (!edit.Dirty) StartFrom(next);
        else if (!edit.Conflicts(next) && edit.Rebase(next)) Started();   // ほかの所だけが変わった
        else reconciling = Reconcile();
    }

    /// <summary>編集している物が外部で変更された。保存していない編集をどうするかを聞いて、そのとおりにする</summary>
    async Task Reconcile()
    {
        await Task.Yield();   // reconciling に入ってから始める
        Enable(false);
        try
        {
            while (true)
            {
                var choice = await ExternalChange.Ask(this, Caption, ExternalChange.Changes(session.Project.Root, lastChange, edit.WrittenFiles));
                var next = session.Project;   // 聞いている間にも変わる
                if (!edit.Exists(next)) { CloseGone(); return; }
                switch (choice)
                {
                    case ExternalChangeChoice.Discard:
                        StartFrom(next);
                        return;
                    case ExternalChangeChoice.Hold:
                        string path;
                        try { path = ExternalChange.Write(next, edit.Held(next, ExternalChange.Changes(next.Root, lastChange, edit.WrittenFiles))); }
                        catch (Exception e) when (Faults.IsFile(e)) { status.Message.Text = e.Message; continue; }   // 書き出せないうちは、編集を捨てない
                        edit.KeepFiles();
                        StartFrom(next);
                        await ExternalChange.ShowHeld(this, Caption, path);
                        return;
                    default:
                        if (!edit.Overwrite(next)) { status.Message.Text = UiText.T("externalChange.overwriteFailed"); continue; }
                        Started();
                        if (await Write() != ApplyOutcome.Conflict) return;   // 書けなければ、理由を出して編集は残す
                        session.Reload();                                     // 書く前に、また変わった
                        continue;
                }
            }
        }
        finally
        {
            reconciling = null;
            Enable(true);
            if (!closing) FocusView();
            if (waiting) Dispatcher.UIThread.Post(MapReloaded);
        }
    }

    // ---------------------------------------------------------------- 閉じる

    /// <summary>編集する物が無くなったので閉じる</summary>
    void CloseGone()
    {
        closing = true;
        Close();
        Gone?.Invoke(EditedName);
    }

    async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (closing) return;
        CommitTyping();
        if (!edit.Dirty) return;
        e.Cancel = true;
        await CloseAsking();
    }

    /// <summary>保存していない編集があれば聞いてから閉じる（閉じたら true）</summary>
    public async Task<bool> CloseAsking()
    {
        CommitTyping();
        if (edit.Dirty)
        {
            Activate();
            var choice = await AppLayout.Ask(this, Caption, UiText.T("BuildingEditorWindow.OnClosing.2"),
                UiText.T("BuildingEditorWindow.OnClosing.3"), UiText.T("BuildingEditorWindow.OnClosing.4"), UiText.T("BuildingEditorWindow.OnClosing.5"));
            if (choice == 2 || choice == 0 && !await Save()) return false;
        }
        closing = true;
        Close();
        return true;
    }

    /// <summary>キー操作。同じ編集の、別のウィンドウからも呼ぶ（保存・元に戻す・やり直すだけ）</summary>
    internal void OnKey(object? sender, KeyEventArgs e)
    {
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        // 入力欄に入力中は、保存（Ctrl+S）のほかは入力欄に任せる（数字・Delete・F・Ctrl+Z などは、その欄の文字の操作）
        if (AppLayout.IsTyping((Window)sender!) && !(ctrl && e.Key == Key.S)) return;
        switch (e.Key)
        {
            case Key.S when ctrl: _ = Save(); break;
            case Key.Z when ctrl && e.KeyModifiers.HasFlag(KeyModifiers.Shift): Redo(); break;
            case Key.Z when ctrl: Undo(); break;
            case Key.Y when ctrl: Redo(); break;
            default: if (sender != this || !KeyPressed(e, ctrl)) return; break;
        }
        e.Handled = true;
    }
}
