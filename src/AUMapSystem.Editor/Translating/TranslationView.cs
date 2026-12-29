using AUMapSystem.Core;
using AUMapSystem.Operations;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace AUMapSystem.Editor;

/// <summary>
/// 翻訳の画面の部品: キーの一覧（List）と、選んだキーの言語ごとの訳の欄（Fields）。編集は edit に溜める。
/// 欄は、キーを選び直すまで作り直さない（Tab で次の欄へ移ったとき、入力中にほかの訳が変わったときも、入力を続けられる）
/// </summary>
public sealed class TranslationView
{
    /// <summary>訳の欄。Shown は最後に出した訳（今の文字がこれと違えば、入力中）</summary>
    sealed class Field(string language, TextBox box)
    {
        public string Language => language;
        public TextBox Box => box;
        public string Shown = "";
        public string Typed => (box.Text ?? "").Trim();
    }

    readonly PendingEdit edit;
    readonly bool roomTypesOnly;
    readonly GroupedList<TranslationKey> list = new();
    readonly PropertySheet sheet = new(220) { Margin = new Thickness(14, 10) };
    readonly TextBlock summary = new() { Foreground = AppTheme.Dim, Margin = new Thickness(0, 0, 0, 4) };
    List<Field> fields = new();
    Field? last;
    TranslationKey? shown;
    int position;
    bool filling;

    public Control List { get; }
    public Control Fields { get; }
    public TranslationKey? Selected { get; private set; }

    /// <summary>roomTypesOnly なら、部屋の種類の翻訳だけ（部屋割りのウィンドウの編集）</summary>
    public TranslationView(PendingEdit edit, bool roomTypesOnly)
    {
        (this.edit, this.roomTypesOnly) = (edit, roomTypesOnly);
        List = new StackPanel { Margin = new Thickness(8), Width = 260, Children = { list } };
        Fields = new ScrollViewer { Content = sheet, Background = AppTheme.Panel };
        list.Selected += Select;
        list.IsSelected = k => k.Equals(Selected);
        edit.Changed += Refresh;
        Refresh();
    }

    MapDocument Map => edit.Project.Map;
    static IReadOnlyList<GameLanguage> Languages => GameData.Load().Languages;
    IReadOnlyList<TranslationKey> Keys => Translations.Keys(Map).Where(k => !roomTypesOnly || k.Kind == TranslationKinds.SystemType).ToList();
    string Text(TranslationKey key, string language) => Translations.Of(Map, key).GetValueOrDefault(language) ?? "";
    string NameOf(TranslationKey key) => key.Name != "" ? key.Name : Map.Id != "" ? Map.Id : Path.GetFileNameWithoutExtension(edit.Project.AumapFile);
    int Filled(TranslationKey key) => Languages.Count(l => Text(key, l.Id) != "");

    /// <summary>キーを選ぶ（入力中の訳は、先に確定する）</summary>
    public void Select(TranslationKey key)
    {
        Commit();
        Selected = key;
        Refresh();
    }

    static string KindLabel(string kind) => UiText.T(kind switch
    {
        TranslationKinds.DisplayName => "TranslationEditorWindow.KindLabel.1",
        TranslationKinds.SystemType => "TranslationEditorWindow.KindLabel.2",
        _ => "TranslationEditorWindow.KindLabel.3",
    });

    string Label(TranslationKey key)
    {
        var text = Text(key, "Japanese") is { Length: > 0 } ja ? ja : Text(key, "English");
        return UiText.T("TranslationEditorWindow.Refresh.2", new { name = NameOf(key), name2 = text != "" && text != NameOf(key) ? $"  {text}" : "", k = Filled(key), languagesCount = Languages.Count });
    }

    void Refresh()
    {
        var keys = Keys;
        if (Selected == null || !keys.Contains(Selected))
        {
            // 種類名が変わったら、同じ位置の種類。初めは、このマップで追加した種類を先に
            bool renamed = Selected != null && position < keys.Count && keys[position].Kind == Selected.Kind;
            Selected = renamed ? keys[position] : keys.FirstOrDefault(k => k.Kind != TranslationKinds.DisplayName) ?? keys.FirstOrDefault();
        }
        position = keys.TakeWhile(k => k != Selected).Count();
        list.Show(TranslationKinds.All.Where(k => !roomTypesOnly || k == TranslationKinds.SystemType).Select(kind => new GroupedSection<TranslationKey>(KindLabel(kind),
            keys.Where(k => k.Kind == kind).Select(k => new GroupedItem<TranslationKey>(k, Label(k))).ToList(), UiText.T(kind == TranslationKinds.SystemType ? "TranslationEditorWindow.Refresh.3" : "TranslationEditorWindow.Refresh.4"))));

        // 言語の一覧に無い言語の訳（手で書いた物など）も、消せるように出す
        var languages = Selected == null ? [] : Languages.Select(l => l.Id).Concat(Translations.Of(Map, Selected).Keys.Where(id => Languages.All(l => l.Id != id))).ToList();
        if (Selected != shown || Selected == null || !languages.SequenceEqual(fields.Select(f => f.Language))) Rebuild(languages);
        if (Selected is not { } key) return;
        summary.Text = UiText.T("TranslationEditorWindow.Refresh.7", new { kind = KindLabel(key.Kind), key = Filled(key), languagesCount = Languages.Count });
        foreach (var f in fields)
        {
            f.Box.PlaceholderText = f.Language != "English" && Text(key, "English") is { Length: > 0 } english ? english : NameOf(key);   // ゲームで代わりに出る名前
            var text = Text(key, f.Language);
            if (text == f.Shown) continue;
            f.Shown = f.Box.Text = text;
        }
    }

    void Rebuild(List<string> languages)
    {
        filling = true;
        var focused = fields.FirstOrDefault(f => f.Box.IsFocused)?.Language;
        sheet.Children.Clear();
        filling = false;
        (shown, last, fields) = (Selected, null, new());
        if (Selected is not { } key) { sheet.Title(UiText.T("TranslationEditorWindow.Refresh.5")); return; }
        sheet.Title(NameOf(key));
        sheet.Children.Add(summary);
        sheet.Section(UiText.T("TranslationEditorWindow.Refresh.12"));
        foreach (var id in languages)
        {
            var language = Languages.FirstOrDefault(l => l.Id == id);
            var font = UiFonts.ForLanguage(id);
            var box = new TextBox { MinHeight = 26, Padding = new Thickness(6, 2) };
            if (font != null) box.FontFamily = font;
            var field = new Field(id, box);
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) Commit(key, field);
                else if (e.Key == Key.Escape) box.Text = field.Shown;
                else return;
                e.Handled = true;
            };
            box.GotFocus += (_, _) => last = field;
            box.LostFocus += (_, _) => Commit(key, field);
            fields.Add(field);
            sheet.Field(language?.Name ?? id, box, language == null ? UiText.T("TranslationEditorWindow.Refresh.13") : id != language.Name ? id : "", font);
        }
        fields.FirstOrDefault(f => f.Language == focused)?.Box.Focus();
    }

    void Commit(TranslationKey key, Field f)
    {
        if (filling || !Keys.Contains(key)) return;
        if (f.Typed == f.Shown) { if (f.Box.Text != f.Shown) f.Box.Text = f.Shown; return; }
        var label = UiText.T("op.label.setTranslation", new { name = key.Name != "" ? key.Name : KindLabel(key.Kind) });
        if (edit.Apply(label, TranslationEdit.Set(key, (f.Language, f.Typed == "" ? null : f.Typed))) == null) f.Box.Text = f.Shown;
    }

    /// <summary>入力中の訳を確定する（フォーカスは動かさない）</summary>
    public void Commit()
    {
        if (shown is { } key && fields.FirstOrDefault(f => f.Box.IsFocused) is { } f) Commit(key, f);
    }

    /// <summary>入力中の訳が next でも変わっていれば、確定する（溜めた編集として、外部の変更と比べる）</summary>
    public void CommitChanged(MapProject next)
    {
        if (shown is { } key && fields.FirstOrDefault(f => f.Box.IsFocused) is { } f && (Translations.Of(next.Map, key).GetValueOrDefault(f.Language) ?? "") != f.Shown) Commit(key, f);
    }

    /// <summary>画面を閉じた（編集が続いても、もう直さない）</summary>
    public void Detach() => edit.Changed -= Refresh;

    /// <summary>最後に入力していた欄に戻る</summary>
    public void Focus() => last?.Box.Focus();
}
