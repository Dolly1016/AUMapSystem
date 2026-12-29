using System.Globalization;
using AUMapSystem.Core;
using Avalonia.Controls.Primitives;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia;

namespace AUMapSystem.Editor;

/// <summary>
/// 右のパネルの中身（主な画面のインスペクターと、建物エディタの設定のパネルで共通）:
/// 見出し・節・項目名と値の行・注記と、値を変える行（文字・選択・チェック・ボタン）を縦に並べる。
/// 値を変える行は、Enter か、ほかへ移ったとき（文字）・選んだとき（選択・チェック）に commit を呼ぶ。
/// 作り直すとき（Clear）に、入力中だった行（項目名）を覚えておき、作り直した後に同じ項目名の行へ戻す（Refocus）
/// </summary>
public sealed class PropertySheet : StackPanel
{
    readonly double _keyWidth;
    string? _focusedKey;
    Func<bool>? _typing;

    public PropertySheet(double keyWidth = 130)
    {
        _keyWidth = keyWidth;
        Spacing = 2;
    }

    public static string N(double v) => (Math.Round(v, 4) + 0.0).ToString(CultureInfo.InvariantCulture);   // + 0.0 は、−0 を 0 にする
    public static string P(double x, double y) => $"({N(x)}, {N(y)})";

    /// <summary>数を読む（小数点は .。空なら null）。読めなければ false</summary>
    public static bool TryNumber(string text, out double? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !double.IsFinite(v)) return false;
        value = v;
        return true;
    }

    /// <summary>文字の欄に、まだ commit していない入力がある（その間は、欄を作り直さない）</summary>
    public bool Typing => _typing?.Invoke() ?? false;
    /// <summary>文字の欄から離れたか、色を選び終えた（commit の後）</summary>
    public event Action? Finished;

    void Track(TextBox tb, Func<bool> typing)
    {
        tb.GotFocus += (_, _) => _typing = typing;
        tb.LostFocus += (_, _) => { _typing = null; Finished?.Invoke(); };
    }

    /// <summary>中身を消す（入力中だった行の項目名は覚えておく）</summary>
    public void Clear()
    {
        _focusedKey = Children.OfType<Control>().Select(FocusedKeyIn).FirstOrDefault(k => k != null);
        Children.Clear();
    }

    static string? FocusedKeyIn(Control c) =>
        c.GetSelfAndLogicalDescendants().OfType<InputElement>().Any(x => x.IsFocused) ? c.Tag as string : null;

    /// <summary>作り直した後に、入力中だった行（同じ項目名）へ戻す</summary>
    public void Refocus()
    {
        if (_focusedKey == null) return;
        var row = Children.OfType<Control>().FirstOrDefault(c => c.Tag as string == _focusedKey);
        _focusedKey = null;
        var input = row?.GetSelfAndLogicalDescendants().OfType<InputElement>().FirstOrDefault(x => x is TextBox or ComboBox or CheckBox);
        input?.Focus();
        if (input is TextBox box) box.CaretIndex = box.Text?.Length ?? 0;   // 続けて打てるように
    }

    /// <summary>見出し。button があれば右端に置く</summary>
    public void Title(string text, string? sub = null, Control? button = null)
    {
        var name = new TextBlock { Text = text, FontSize = 18, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        if (button == null) Children.Add(name);
        else
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            g.Children.Add(name);
            Grid.SetColumn(button, 1);
            g.Children.Add(button);
            Children.Add(g);
        }
        if (sub != null) Children.Add(new TextBlock { Text = sub, Foreground = AppTheme.Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
    }

    /// <summary>
    /// 書き換えられる見出し（表示名）。見た目は見出しのまま、押すと入力できる。Enter か、ほかへ移ったときに、変わっていれば commit（Esc で戻す）。
    /// 空にすると commit(null)（表示名を消す）。fallback は表示名が無いときに薄く出す物（UID など）。button があれば右端に置く
    /// </summary>
    public TextBox EditableTitle(string? name, string fallback, string? sub, Control? button, Action<string?> commit)
    {
        var tb = new TextBox
        {
            Text = name ?? "", PlaceholderText = fallback, FontSize = 18, FontWeight = FontWeight.Bold, Padding = new Thickness(4, 2), MinHeight = 30,
            Background = Brushes.Transparent, BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, Tag = "title",
            VerticalAlignment = VerticalAlignment.Center,
        };
        var original = name ?? "";
        void Commit() { if ((tb.Text ?? "").Trim() != original) { original = (tb.Text ?? "").Trim(); commit(original == "" ? null : original); } }
        tb.GotFocus += (_, _) => tb.BorderBrush = AppTheme.Accent;
        tb.LostFocus += (_, _) => { tb.BorderBrush = Brushes.Transparent; Commit(); };
        Track(tb, () => (tb.Text ?? "").Trim() != original);
        tb.PointerEntered += (_, _) => { if (!tb.IsFocused) tb.BorderBrush = AppTheme.Dim; };
        tb.PointerExited += (_, _) => { if (!tb.IsFocused) tb.BorderBrush = Brushes.Transparent; };
        tb.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
            else if (e.Key == Key.Escape) { tb.Text = original; e.Handled = true; }
        };
        if (button == null) Children.Add(tb);
        else
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Tag = "title" };
            g.Children.Add(tb);
            Grid.SetColumn(button, 1);
            g.Children.Add(button);
            Children.Add(g);
        }
        if (sub != null) Children.Add(new TextBlock { Text = sub, Foreground = AppTheme.Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 0, 0, 4) });
        return tb;
    }

    public void Section(string text) =>
        Children.Add(new TextBlock { Text = text, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 12, 0, 3) });

    /// <summary>項目名と値の 1 行（値は折り返して、選んでコピーできる）</summary>
    public void Row(string key, string? value, bool dim = false) =>
        Field(key, new SelectableTextBlock { Text = value ?? UiText.T("PropertySheet.Row.1"), TextWrapping = TextWrapping.Wrap, Opacity = dim || value == null ? 0.55 : 1 });

    /// <summary>項目名と値。書いていない（own が null）なら、「マップの既定（0.7）」の形の usual を出す</summary>
    public void RowOrDefault(string key, string? own, string usual) =>
        Field(key, own != null ? new SelectableTextBlock { Text = own, TextWrapping = TextWrapping.Wrap } : DefaultText.Write(new SelectableTextBlock { TextWrapping = TextWrapping.Wrap }, usual));

    public void Note(string text) =>
        Children.Add(new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 0, 0, 0) });

    /// <summary>控えめな説明（操作の手引きなど）</summary>
    public void Hint(string text) =>
        Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = AppTheme.Dim, Margin = new Thickness(0, 4) });

    /// <summary>項目名と、任意の部品の 1 行。sub は項目名に添える補足（さらに薄く。翻訳のエディタの言語の名前「日本語 Japanese」など）</summary>
    public void Field(string key, Control value, string? sub = null, FontFamily? keyFont = null)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions($"{_keyWidth.ToString(CultureInfo.InvariantCulture)},*"), Tag = key, Margin = new Thickness(0, 1) };
        var label = new TextBlock { Text = key, Foreground = AppTheme.Dim, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        if (sub != null) label.Inlines = new Avalonia.Controls.Documents.InlineCollection
        {
            keyFont != null ? new Avalonia.Controls.Documents.Run(key) { Foreground = Brushes.White, FontFamily = keyFont } : new Avalonia.Controls.Documents.Run(key) { Foreground = Brushes.White },
            new Avalonia.Controls.Documents.Run("  " + sub) { Foreground = AppTheme.Dim },
        };
        g.Children.Add(label);
        Grid.SetColumn(value, 1);
        g.Children.Add(value);
        Children.Add(g);
    }

    /// <summary>文字の入力。Enter か、ほかへ移ったときに、変わっていれば commit（Esc で元に戻す）。placeholder は空のときに薄く出す（既定の値など）</summary>
    /// <remarks>font を渡すと、その書体で書く（翻訳のエディタの、言語ごとの欄。項目名もその書体）</remarks>
    /// <summary>欄 key を必須の欄にする: 名前の後に赤い * を付ける</summary>
    public void MarkRequired(string key)
    {
        if (Children.OfType<Grid>().FirstOrDefault(g => Equals(g.Tag, key))?.Children.OfType<TextBlock>().FirstOrDefault() is not { } label) return;
        label.Inlines = new Avalonia.Controls.Documents.InlineCollection
        {
            new Avalonia.Controls.Documents.Run(key),
            new Avalonia.Controls.Documents.Run(" *") { Foreground = new SolidColorBrush(DesignTokens.Current.Error) },
        };
    }

    public TextBox TextField(string key, string? value, string? placeholder, Action<string> commit, string? sub = null, FontFamily? font = null)
    {
        var tb = new TextBox { Text = value ?? "", PlaceholderText = placeholder, MinHeight = 26, Padding = new Thickness(6, 2) };
        if (font != null) tb.FontFamily = font;
        var original = value ?? "";
        void Commit() { if ((tb.Text ?? "") != original) { original = tb.Text ?? ""; commit(original); } }
        tb.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
            else if (e.Key == Key.Escape) { tb.Text = original; e.Handled = true; }
        };
        tb.LostFocus += (_, _) => Commit();
        Track(tb, () => (tb.Text ?? "") != original);
        Field(key, tb, sub, font);
        return tb;
    }

    /// <summary>数の入力（空なら null。読めない数は、エラーの色にして commit しない）</summary>
    public TextBox NumberField(string key, double? value, string? placeholder, Action<double?> commit)
    {
        TextBox? tb = null;
        tb = TextField(key, value is { } v ? N(v) : null, placeholder, text =>
        {
            if (TryNumber(text, out var d)) { tb!.ClearValue(TextBox.BorderBrushProperty); commit(d); }
            else tb!.BorderBrush = Brushes.IndianRed;
        });
        return tb;
    }

    /// <summary>
    /// 横向きのスライドバーと数の入力。バーは step の刻みで動き、動かしている間は live、離したとき（キーで動かしたときは、そのたび）に commit。
    /// 数の入力は、Enter か、ほかへ移ったときに、min〜max に収めて commit
    /// </summary>
    public Slider SliderField(string key, double value, double min, double max, double step, Action<double> live, Action<double> commit)
    {
        var slider = new Slider
        {
            Minimum = min, Maximum = Math.Max(min, max), Value = Math.Clamp(value, min, Math.Max(min, max)),
            SmallChange = step, LargeChange = step * 10, TickFrequency = step, IsSnapToTickEnabled = true,
            VerticalAlignment = VerticalAlignment.Center, IsEnabled = max > min,
        };
        var box = new TextBox { Text = N(value), Width = 64, MinHeight = 26, Padding = new Thickness(6, 2), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        double committed = value;
        bool setting = false, moved = false;
        void Finish()
        {
            if (!moved) return;
            moved = false;
            committed = Math.Round(slider.Value, 4);
            commit(committed);
        }
        slider.ValueChanged += (_, e) =>
        {
            if (setting) return;
            var v = Math.Round(e.NewValue, 4);
            box.Text = N(v);
            moved = true;
            live(v);
        };
        slider.AddHandler(InputElement.PointerReleasedEvent, (_, _) => Finish(), Avalonia.Interactivity.RoutingStrategies.Tunnel | Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        slider.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => Finish(), Avalonia.Interactivity.RoutingStrategies.Tunnel | Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        slider.AddHandler(InputElement.KeyUpEvent, (_, _) => Finish(), Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        void Typed()
        {
            if (!TryNumber(box.Text ?? "", out var d) || d is not { } v) { box.Text = N(committed); return; }
            v = Math.Round(Math.Clamp(v, slider.Minimum, slider.Maximum), 4);
            box.Text = N(v);
            setting = true; slider.Value = v; setting = false;
            if (v != committed) { committed = v; commit(v); }
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Typed(); e.Handled = true; }
            else if (e.Key == Key.Escape) { box.Text = N(committed); e.Handled = true; }
        };
        box.LostFocus += (_, _) => Typed();
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        row.Children.Add(slider);
        Grid.SetColumn(box, 1);
        row.Children.Add(box);
        Field(key, row);
        return slider;
    }

    /// <summary>選択。selected が -1 なら、何も選んでいない（値がいろいろ など）</summary>
    public ComboBox Choice(string key, IReadOnlyList<string> options, int selected, Action<int> commit) =>
        Choice(key, options.Select(o => new ChoiceItem(o)).ToList(), selected, commit);

    /// <summary>
    /// 選択肢を「名前 補足」の形で出す（補足は灰色。部屋の種類の「管理室 Admin」など）。
    /// add を渡すと、選択の右に小さなボタン（「＋」など。押すとすぐに足す）を並べる
    /// </summary>
    public ComboBox Choice(string key, IReadOnlyList<ChoiceItem> options, int selected, Action<int> commit, (string Label, string Tip, Action Click)? add = null)
    {
        var cb = new ComboBox
        {
            ItemsSource = options.ToList(), SelectedIndex = selected, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 26,
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<ChoiceItem>((item, _) =>
            {
                var tb = new TextBlock { Text = item?.Text };
                if (item is { IsDefault: true }) return DefaultText.Write(tb, item.Text);
                if (item?.Sub is { } sub) tb.Inlines = new Avalonia.Controls.Documents.InlineCollection
                {
                    new Avalonia.Controls.Documents.Run(item.Text),
                    new Avalonia.Controls.Documents.Run("  " + sub) { Foreground = AppTheme.Dim },
                };
                return tb;
            }),
        };
        cb.ContainerPrepared += (_, e) => { if (e.Index >= 0 && e.Index < options.Count && !options[e.Index].Enabled) e.Container.IsEnabled = false; };
        cb.SelectionChanged += (_, _) =>
        {
            if (cb.SelectedIndex < 0 || cb.SelectedIndex == selected) return;
            if (!options[cb.SelectedIndex].Enabled) { cb.SelectedIndex = selected; return; }   // 選べない物（キーで移ったときも）
            selected = cb.SelectedIndex; commit(selected);
        };
        if (add is { } a)
        {
            var btn = new Button { Content = a.Label, MinHeight = 26, MinWidth = 30, Padding = new Thickness(8, 0), Margin = new Thickness(4, 0, 0, 0), VerticalContentAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(btn, a.Tip);
            btn.Click += (_, _) => a.Click();
            var row = new DockPanel();
            DockPanel.SetDock(btn, Dock.Right);
            row.Children.Add(btn);
            row.Children.Add(cb);
            Field(key, row);
        }
        else Field(key, cb);
        return cb;
    }

    /// <summary>チェック（null は、いろいろ）</summary>
    public CheckBox Check(string key, bool? value, string? label, Action<bool> commit)
    {
        var c = new CheckBox { IsChecked = value, Content = label, IsThreeState = false };
        c.IsCheckedChanged += (_, _) => commit(c.IsChecked == true);
        Field(key, c);
        return c;
    }

    /// <summary>
    /// アセットを選ぶ欄: 今の値（小さなプレビューと参照）を出したボタン。押すと目的別のアセットビューア（小さな別のウィンドウ）が開き、選んだ参照で commit。
    /// 空（既定）にできる欄（allowNone）は、ビューアの「既定に戻す」で null を commit。placeholder は空のときに薄く出す
    /// </summary>
    public Button AssetField(string key, string? value, string? placeholder, AssetPurpose purpose, MapProject project, Action<string?> commit, bool allowNone = true)
    {
        var entry = value == null ? null : AssetCatalog.List(project).FirstOrDefault(e => e.Kind == purpose.Kind
            && AssetCatalog.Keys(value).Contains(Names.Normalize(e.Ref)));   // 参照は「パック/UID」
        var row = new DockPanel { LastChildFill = true };
        if (entry != null && AssetPainter.Of(entry.Kind).HasSample)
        {
            var pv = new AssetPreview(entry) { Width = 34, Height = 24, Margin = new Thickness(0, 0, 6, 0) };
            DockPanel.SetDock(pv, Dock.Left);
            row.Children.Add(pv);
        }
        var arrow = new TextBlock { Text = "…", Foreground = AppTheme.Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        DockPanel.SetDock(arrow, Dock.Right);
        row.Children.Add(arrow);
        var label = new TextBlock
        {
            Text = entry?.Name ?? value ?? placeholder ?? UiText.T("PropertySheet.Row.1"), Opacity = value == null ? 0.55 : 1, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        if (value != null && entry == null) label.Foreground = Brushes.IndianRed;   // 見つからないアセット
        if (value == null && placeholder != null) DefaultText.Write(label, placeholder);
        row.Children.Add(label);
        var b = new Button { Content = row, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, MinHeight = 28, Padding = new Thickness(6, 2) };
        if (entry == null && value != null) ToolTip.SetTip(b, UiText.T("PropertySheet.AssetField.1", new { valueValue = value }));
        b.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not Window owner) return;
            var (chosen, r) = await AssetPickerWindow.Pick(owner, project, purpose, value, allowNone);
            if (chosen && !string.Equals(r, value, StringComparison.Ordinal)) commit(r);
        };
        Field(key, b);
        return b;
    }

    /// <summary>
    /// 色（#RRGGBB）の欄: 色の見本と色のコードのボタン。押すと ColorEditor が開き、閉じたときに変わっていれば commit。
    /// fallback は、value が無いときに薄く出す色。live は選んでいる間に色が変わるたびに呼び、変えずに閉じたら null で呼ぶ。presets はすぐに選べる色。
    /// empty は、fallback も無いときに出す文字。reset があれば、「既定に戻す」のボタンを付ける
    /// </summary>
    public Button ColorField(string key, string? value, string? fallback, Action<string> commit, Action<string?>? live = null, IReadOnlyList<(string Label, string Hex)>? presets = null,
        string? empty = null, Action? reset = null)
    {
        var shown = value ?? fallback;
        var color = ColorEditor.Parse(shown) ?? Colors.Transparent;
        var swatch = new Border
        {
            Width = 34, Height = 18, CornerRadius = new CornerRadius(2), BorderBrush = AppTheme.Frame, BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(color), VerticalAlignment = VerticalAlignment.Center,
        };
        var code = new TextBlock { Text = shown ?? empty ?? "", Opacity = value == null ? 0.55 : 1, VerticalAlignment = VerticalAlignment.Center };
        ColorEditor? view = null;
        var flyout = new Flyout { Placement = PlacementMode.LeftEdgeAlignedTop };
        flyout.Opening += (_, _) => { flyout.Content = view = new ColorEditor(color, presets); view.Changed += c => live?.Invoke(ColorEditor.Hex(c)); ColorOpen = true; };
        flyout.Closed += (_, _) =>
        {
            ColorOpen = false;
            if (view?.Color is { } chosen && chosen != color) commit(ColorEditor.Hex(chosen));
            else live?.Invoke(null);
            ColorClosed?.Invoke();
            Finished?.Invoke();
        };
        var b = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { swatch, code } }, Flyout = flyout,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, MinHeight = 28, Padding = new Thickness(6, 2),
        };
        if (reset == null) Field(key, b);
        else
        {
            var back = new Button { Content = UiText.T("property.reset"), MinHeight = 28, Padding = new Thickness(8, 2), Margin = new Thickness(4, 0, 0, 0) };
            back.Click += (_, _) => reset();
            DockPanel.SetDock(back, Dock.Right);
            Field(key, new DockPanel { Children = { back, b } });
        }
        return b;
    }

    /// <summary>色を選んでいる（その間は、欄を作り直さない）</summary>
    public bool ColorOpen { get; private set; }
    public event Action? ColorClosed;

    /// <summary>ボタンを横に並べる（enabled が false のボタンは押せない。理由は tip に）</summary>
    public void Buttons(params (string Label, Action Click, bool Enabled, string? Tip)[] buttons)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 2) };
        foreach (var (label, click, enabled, tip) in buttons)
        {
            var b = new Button { Content = label, IsEnabled = enabled, Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(10, 3) };
            if (tip != null) ToolTip.SetTip(b, tip);
            b.Click += (_, _) => click();
            row.Children.Add(b);
        }
        Children.Add(row);
    }

    /// <summary>ボタン 1 つ</summary>
    public void Button(string label, Action click, bool enabled = true, string? tip = null) => Buttons((label, click, enabled, tip));
}

/// <summary>選択肢の 1 つ: 名前と、灰色で添える補足（内部の名前など）。Enabled が false なら選べない（灰色で出す）</summary>
public sealed record ChoiceItem(string Text, string? Sub = null, bool Enabled = true)
{
    /// <summary>書かなかったときの値の選択肢。text は「アセットの既定（ジャスト）」の形</summary>
    public static ChoiceItem Default(string text) => new(text) { IsDefault = true };
    public bool IsDefault { get; init; }
}
