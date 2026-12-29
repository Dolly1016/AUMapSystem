using AUMapSystem.Core;
using AUMapSystem.Operations;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace AUMapSystem.Editor;

/// <summary>
/// 翻訳のウィンドウ（主な画面の「部屋 → 翻訳」）。
///   左   キー（マップの表示名・このマップで追加した部屋の種類・タスクの種類）の一覧と、訳を書いた言語の数
///   中   選んだキーの、言語ごとの訳
/// </summary>
public sealed class TranslationWindow : EditWindow
{
    readonly TranslationEdit edit;
    readonly TranslationView view;

    // 画面のテストから触る部品
    internal TranslationEdit Edit => edit;
    internal TranslationView View => view;

    public TranslationWindow(MapSession session) : this(session, new TranslationEdit(session.Project)) { }

    TranslationWindow(MapSession session, TranslationEdit edit) : base(session, edit)
    {
        this.edit = edit;
        Width = 980; Height = 780;
        view = new TranslationView(edit, false);
        Content = AppLayout.Shell(Tools(() => _ = Save(), Undo, Redo), status, view.List, null, view.Fields, errors, 90);
        Begin();
    }

    internal static StackPanel Tools(Action save, Action undo, Action redo) => new()
    {
        Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(6, 0),
        Children =
        {
            Icons.Tool(Icons.Save, UiText.T("TranslationEditorWindow.TranslationEditorWindow.1"), save),
            Icons.Tool(Icons.Undo, UiText.T("TranslationEditorWindow.TranslationEditorWindow.2"), undo),
            Icons.Tool(Icons.Redo, UiText.T("TranslationEditorWindow.TranslationEditorWindow.4"), redo),
        },
    };

    protected override string Caption => UiText.T("TranslationEditorWindow.Refresh.5");
    protected override string EditedName => Caption;
    protected override string TitleText(string dirty) => UiText.T("TranslationEditorWindow.Refresh.1", new { dirty });
    protected override void Edited() { }
    protected override bool KeyPressed(KeyEventArgs e, bool ctrl) => false;
    protected override void FocusView() => view.Focus();
    protected override void CommitTyping() => view.Commit();
    protected override void Reloading(MapProject next) => view.CommitChanged(next);
}

/// <summary>
/// 部屋割りとミニマップのウィンドウの「翻訳を編集」で開く、部屋の種類の翻訳。編集は、開いたウィンドウと同じ物で、保存・元に戻す・外部の変更との調整も、そのウィンドウがする
/// （まだ保存していない種類も訳せる）
/// </summary>
public sealed class RoomTranslationWindow : Window
{
    internal TranslationView View { get; }

    public RoomTranslationWindow(RoomsWindow rooms)
    {
        Width = 980; Height = 700;
        View = new TranslationView(rooms.Edit, true);
        var status = new StatusBar();
        status.Message.Bind(TextBlock.TextProperty, rooms.StatusText);
        Content = AppLayout.Shell(TranslationWindow.Tools(() => _ = rooms.Save(), rooms.Undo, rooms.Redo), status, View.List, null, View.Fields, null, 0);
        void ShowTitle() => Title = UiText.T("TranslationEditorWindow.Refresh.1", new { dirty = rooms.Edit.Dirty ? " *" : "" });
        rooms.Edit.Changed += ShowTitle;
        ShowTitle();
        KeyDown += rooms.OnKey;
        Closing += (_, _) => View.Commit();
        Closed += (_, _) => { rooms.Edit.Changed -= ShowTitle; View.Detach(); };
    }
}
