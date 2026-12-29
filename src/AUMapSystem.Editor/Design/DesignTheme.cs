using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Styling;

namespace AUMapSystem.Editor;

/// <summary>
/// トークンを画面に効かせる。2 つの道で効かせる:
///   1. Fluent の部品が引く資源（ButtonBackground・TreeViewItemMinHeight など）を、アプリの資源で上書きする（乗ったとき・押したときの色も変わる）
///   2. 部品の役割ごとのスタイル（class）: 道具のボタン tool、モードの切り替え mode、タブ tab、パネルの見出し panelHeader、控えめな文字 dim など
/// 色と大きさは DesignTokens だけから決める
/// </summary>
public static class DesignTheme
{
    static Styles? _applied;

    public static void Apply(Application app, DesignTokens t)
    {
        app.RequestedThemeVariant = ThemeVariant.Dark;
        Resources(app.Resources, t);
        if (_applied != null) app.Styles.Remove(_applied);
        _applied = Styles(t);
        app.Styles.Add(_applied);
    }

    /// <summary>
    /// モードの切り替え（mode）の見た目にする: 選択の印の丸ではなく、アイコンと名前のボタンで、選んだ物が沈む。
    /// RadioButton のまま（同じ組の 1 つだけを選ぶ働きは残す）、ToggleButton の見た目を使う
    /// </summary>
    public static void AsMode(RadioButton rb, string icon, string text)
    {
        if (Application.Current?.FindResource(typeof(ToggleButton)) is ControlTheme theme) rb.Theme = theme;
        rb.Classes.Add("mode");
        rb.Content = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6,
            Children = { Icons.Line(icon, 16), new TextBlock { Text = text, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center } },
        };
    }

    /// <summary>ツールバーの区切りの縦線</summary>
    public static Control Separator()
    {
        var b = new Border();
        b.Classes.Add("separator");
        return b;
    }

    static ISolidColorBrush B(Color c) => new SolidColorBrush(c);
    static Color Mix(Color a, Color b, double f) => Color.FromArgb(255, (byte)(a.R + (b.R - a.R) * f), (byte)(a.G + (b.G - a.G) * f), (byte)(a.B + (b.B - a.B) * f));

    /// <summary>Fluent の資源の上書き</summary>
    static void Resources(IResourceDictionary r, DesignTokens t)
    {
        void Br(Color c, params string[] keys) { foreach (var k in keys) r[k] = B(c); }

        // 文字・寸法
        r["ControlContentThemeFontSize"] = t.FontSize;
        r["ToolTipContentThemeFontSize"] = t.SmallFontSize;
        r["TabItemHeaderFontSize"] = t.FontSize;
        r["TabItemMinHeight"] = t.PanelHeaderHeight + 4;
        r["TabItemHeaderMargin"] = new Thickness(10, 0);
        r["ControlCornerRadius"] = new CornerRadius(t.Radius);
        r["OverlayCornerRadius"] = new CornerRadius(t.Radius);
        r["TreeViewItemMinHeight"] = t.RowHeight;
        r["TreeViewItemIndent"] = 14.0;
        r["TextControlThemeMinHeight"] = t.ControlHeight;
        r["TextControlThemePadding"] = new Thickness(6, (t.ControlHeight - t.FontSize * 1.33) / 2 - 1, 6, 0);
        r["ComboBoxMinHeight"] = t.ControlHeight;
        r["ComboBoxPadding"] = new Thickness(8, 0, 0, 0);
        r["ComboBoxItemThemePadding"] = new Thickness(8, 3);
        r["ButtonPadding"] = new Thickness(10, 2);
        r["CheckBoxMinHeight"] = t.ControlHeight;
        r["RadioButtonMinHeight"] = t.ControlHeight;
        r["MenuBarHeight"] = t.ControlHeight + 4;
        r["MenuBarItemPadding"] = new Thickness(8, 2);
        r["MenuFlyoutItemThemePadding"] = new Thickness(10, 4);
        r["ScrollBarSize"] = 10.0;
        r["ListBoxItemPadding"] = new Thickness(8, 2);

        // 強調
        r["SystemAccentColor"] = t.Accent;
        r["SystemAccentColorLight1"] = Mix(t.Accent, Colors.White, 0.15);
        r["SystemAccentColorLight2"] = Mix(t.Accent, Colors.White, 0.3);
        r["SystemAccentColorLight3"] = Mix(t.Accent, Colors.White, 0.45);
        r["SystemAccentColorDark1"] = Mix(t.Accent, Colors.Black, 0.15);
        r["SystemAccentColorDark2"] = Mix(t.Accent, Colors.Black, 0.3);
        r["SystemAccentColorDark3"] = Mix(t.Accent, Colors.Black, 0.45);
        Br(t.Panel, "SystemRegionBrush");
        r["SystemRegionColor"] = t.Panel;

        // ボタン
        Br(t.Control, "ButtonBackground");
        Br(t.ControlHover, "ButtonBackgroundPointerOver");
        Br(t.ControlPressed, "ButtonBackgroundPressed");
        Br(t.Text, "ButtonForeground", "ButtonForegroundPointerOver", "ButtonForegroundPressed");
        Br(t.Border, "ButtonBorderBrush", "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed");
        Br(t.Panel, "ButtonBackgroundDisabled", "ToggleButtonBackgroundDisabled");
        Br(t.Border, "ButtonBorderBrushDisabled", "ToggleButtonBorderBrushDisabled");
        Br(Color.FromArgb(150, t.TextDim.R, t.TextDim.G, t.TextDim.B), "ButtonForegroundDisabled", "ToggleButtonForegroundDisabled");
        Br(t.Control, "ToggleButtonBackground");
        Br(t.ControlHover, "ToggleButtonBackgroundPointerOver");
        Br(t.ControlPressed, "ToggleButtonBackgroundPressed");
        // 押したままの切り替え（ブラシ・絞り込みなど）は、強調の塗りではなく選択の色で沈める
        Br(t.Selection, "ToggleButtonBackgroundChecked", "ToggleButtonBackgroundCheckedPointerOver", "ToggleButtonBackgroundCheckedPressed");
        Br(t.Accent, "ToggleButtonBorderBrushChecked", "ToggleButtonBorderBrushCheckedPointerOver", "ToggleButtonBorderBrushCheckedPressed");
        Br(t.Text, "ToggleButtonForegroundChecked", "ToggleButtonForegroundCheckedPointerOver", "ToggleButtonForegroundCheckedPressed");
        Br(t.Border, "ToggleButtonBorderBrush", "ToggleButtonBorderBrushPointerOver", "ToggleButtonBorderBrushPressed");
        Br(t.Text, "ToggleButtonForeground", "ToggleButtonForegroundPointerOver", "ToggleButtonForegroundPressed");

        // 入力欄・選ぶ欄
        Br(t.Input, "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused");
        Br(t.Border, "TextControlBorderBrush");
        Br(Mix(t.Border, t.Text, 0.25), "TextControlBorderBrushPointerOver");
        Br(t.Accent, "TextControlBorderBrushFocused");
        Br(t.Text, "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused");
        Br(t.TextDim, "TextControlPlaceholderForeground", "TextControlPlaceholderForegroundPointerOver", "TextControlPlaceholderForegroundFocused");
        r["TextControlBorderThemeThickness"] = new Thickness(1);
        r["TextControlBorderThemeThicknessFocused"] = new Thickness(1);
        Br(t.Input, "ComboBoxBackground", "ComboBoxBackgroundUnfocused");
        Br(Mix(t.Input, t.Text, 0.06), "ComboBoxBackgroundPointerOver", "ComboBoxBackgroundPressed");
        Br(t.Border, "ComboBoxBorderBrush", "ComboBoxBorderBrushPressed");
        Br(Mix(t.Border, t.Text, 0.25), "ComboBoxBorderBrushPointerOver");
        Br(t.Text, "ComboBoxForeground", "ComboBoxForegroundFocused", "ComboBoxForegroundFocusedPressed", "ComboBoxItemForeground", "ComboBoxDropDownGlyphForeground");
        Br(t.Panel, "ComboBoxDropDownBackground", "MenuFlyoutPresenterBackground");
        Br(t.Border, "ComboBoxDropDownBorderBrush", "MenuFlyoutPresenterBorderBrush");
        Br(t.Hover, "ComboBoxItemBackgroundPointerOver", "MenuFlyoutItemBackgroundPointerOver");
        Br(t.Selection, "ComboBoxItemBackgroundSelected", "ComboBoxItemBackgroundSelectedPointerOver");
        Br(t.Text, "MenuFlyoutItemForeground", "MenuFlyoutItemForegroundPointerOver");

        // 木の行
        Br(t.Hover, "TreeViewItemBackgroundPointerOver");
        Br(t.Selection, "TreeViewItemBackgroundSelected", "TreeViewItemBackgroundSelectedPointerOver", "TreeViewItemBackgroundPressed", "TreeViewItemBackgroundSelectedPressed");
        Br(t.Text, "TreeViewItemForeground", "TreeViewItemForegroundPointerOver", "TreeViewItemForegroundSelected", "TreeViewItemForegroundSelectedPointerOver", "TreeViewItemForegroundPressed");

        // チェック
        Br(t.Accent, "CheckBoxCheckBackgroundFillChecked", "CheckBoxCheckBackgroundFillCheckedPointerOver", "CheckBoxCheckBackgroundFillCheckedPressed");
        Br(t.OnAccent, "CheckBoxCheckGlyphForegroundChecked", "CheckBoxCheckGlyphForegroundCheckedPointerOver");
        Br(t.Input, "CheckBoxCheckBackgroundFillUnchecked", "CheckBoxCheckBackgroundFillUncheckedPointerOver");
        Br(Mix(t.Border, t.Text, 0.3), "CheckBoxCheckBackgroundStrokeUnchecked", "CheckBoxCheckBackgroundStrokeUncheckedPointerOver");
        Br(t.Text, "CheckBoxForegroundUnchecked", "CheckBoxForegroundChecked", "CheckBoxForegroundUncheckedPointerOver", "CheckBoxForegroundCheckedPointerOver");

        // 畳む欄（Expander）: 見出しはパネルの見出しの帯、中身はパネルの地
        Br(t.PanelHeader, "ExpanderHeaderBackground");
        Br(t.Hover, "ExpanderHeaderBackgroundPointerOver", "ExpanderHeaderBackgroundPressed");
        Br(t.Border, "ExpanderHeaderBorderBrush", "ExpanderHeaderBorderBrushPointerOver", "ExpanderHeaderBorderBrushPressed", "ExpanderContentBorderBrush");
        Br(t.Text, "ExpanderHeaderForeground", "ExpanderHeaderForegroundPointerOver", "ExpanderHeaderForegroundPressed", "ExpanderChevronForeground", "ExpanderChevronForegroundPointerOver");
        Br(t.Panel, "ExpanderContentBackground");
        r["ExpanderMinHeight"] = t.ControlHeight + 6;
        r["ExpanderHeaderPadding"] = new Thickness(10, 0, 4, 0);
        r["ExpanderContentPadding"] = new Thickness(10);
        Br(Colors.Transparent, "ExpanderChevronBackground", "ExpanderChevronBackgroundPointerOver", "ExpanderChevronBackgroundPressed");

        // ツールチップ・スクロールバー
        Br(t.Panel, "ToolTipBackground");
        Br(t.Border, "ToolTipBorderBrush");
        Br(t.Text, "ToolTipForeground");
        r["ScrollBarThumbBackgroundColor"] = Mix(t.Panel, t.Text, 0.25);
    }

    /// <summary>役割ごとのスタイル</summary>
    static Styles Styles(DesignTokens t)
    {
        var s = new Styles();
        void Add(Func<Selector?, Selector> sel, params (AvaloniaProperty P, object? V)[] setters)
        {
            var st = new Style(sel);
            foreach (var (p, v) in setters) st.Setters.Add(new Setter(p, v));
            s.Add(st);
        }
        static Selector Presenter(Selector x) => x.Template().OfType<ContentPresenter>().Name("PART_ContentPresenter");

        // 書体は UiFonts（今の言語の書体。Program の With(UiFonts.Options())）に任せる
        Add(x => x.OfType<Window>(), (TemplatedControl.FontSizeProperty, t.FontSize),
            (TemplatedControl.BackgroundProperty, B(t.Chrome)), (TemplatedControl.ForegroundProperty, B(t.Text)));
        Add(x => x.OfType<TextBlock>().Class("dim"), (TextBlock.ForegroundProperty, B(t.TextDim)));
        Add(x => x.OfType<TextBlock>().Class("small"), (TextBlock.FontSizeProperty, t.SmallFontSize));
        Add(x => x.OfType<TextBlock>().Class("strong"), (TextBlock.FontWeightProperty, FontWeight.SemiBold));
        Add(x => x.OfType<TextBlock>().Class("accent"), (TextBlock.ForegroundProperty, B(t.Accent)));

        // パネル・見出しの帯・境
        Add(x => x.OfType<Border>().Class("panel"), (Border.BackgroundProperty, B(t.Panel)),
            (Border.CornerRadiusProperty, new CornerRadius(t.IslandPanels ? 8 : 0)), (Border.ClipToBoundsProperty, true));
        Add(x => x.OfType<Border>().Class("panelHeader"), (Border.BackgroundProperty, B(t.PanelHeader)), (Border.MinHeightProperty, t.PanelHeaderHeight),
            (Border.BorderBrushProperty, B(t.Border)), (Border.BorderThicknessProperty, new Thickness(0, 0, 0, t.IslandPanels || t.UnderlineTabs ? 0 : 1)));
        Add(x => x.OfType<Border>().Class("document"), (Border.BackgroundProperty, B(t.Document)),
            (Border.CornerRadiusProperty, new CornerRadius(t.IslandPanels ? 8 : 0)), (Border.ClipToBoundsProperty, true));
        Add(x => x.OfType<Border>().Class("toolbar"), (Border.BackgroundProperty, B(t.Chrome)), (Border.MinHeightProperty, t.ToolbarHeight),
            (Border.BorderBrushProperty, B(t.Border)), (Border.BorderThicknessProperty, new Thickness(0, 0, 0, t.IslandPanels ? 0 : 1)));
        Add(x => x.OfType<Border>().Class("statusBar"), (Border.BackgroundProperty, B(t.StatusBar)), (Border.MinHeightProperty, t.RowHeight),
            (Border.BorderBrushProperty, B(t.Border)), (Border.BorderThicknessProperty, new Thickness(0, t.StatusBar == t.Chrome && !t.IslandPanels ? 1 : 0, 0, 0)));
        Add(x => x.OfType<Border>().Class("statusBar").Descendant().OfType<TextBlock>(), (TextBlock.ForegroundProperty, B(t.StatusText)), (TextBlock.FontSizeProperty, t.SmallFontSize));
        Add(x => x.OfType<Border>().Class("separator"), (Border.BackgroundProperty, B(t.Border)), (Border.WidthProperty, 1.0), (Border.MarginProperty, new Thickness(6, 6)));
        Add(x => x.OfType<GridSplitter>(), (GridSplitter.BackgroundProperty, B(t.IslandPanels ? t.Chrome : t.Border)), (GridSplitter.MinWidthProperty, 0.0), (GridSplitter.MinHeightProperty, 0.0));

        // 道具のボタン（アイコンだけ。乗ると地が出る）
        Add(x => x.OfType<Button>().Class("tool"), (Button.BackgroundProperty, Brushes.Transparent), (Button.BorderThicknessProperty, new Thickness(0)),
            (Button.PaddingProperty, new Thickness(0)), (Button.WidthProperty, t.ToolbarHeight - 6), (Button.HeightProperty, t.ToolbarHeight - 6),
            (Button.CornerRadiusProperty, new CornerRadius(Math.Max(t.Radius, 2))), (Button.HorizontalContentAlignmentProperty, Avalonia.Layout.HorizontalAlignment.Center),
            (Button.VerticalContentAlignmentProperty, Avalonia.Layout.VerticalAlignment.Center));
        Add(x => Presenter(x.OfType<Button>().Class("tool").Class(":pointerover")), (ContentPresenter.BackgroundProperty, B(t.Hover)));
        Add(x => Presenter(x.OfType<Button>().Class("tool").Class(":pressed")), (ContentPresenter.BackgroundProperty, B(t.ControlPressed)));
        Add(x => x.OfType<Button>().Class("small"), (Button.WidthProperty, t.PanelHeaderHeight - 6), (Button.HeightProperty, t.PanelHeaderHeight - 6));

        // モードの切り替え（押した物が沈む。アイコンと名前）
        Add(x => x.Is<ToggleButton>().Class("mode"), (ToggleButton.BackgroundProperty, Brushes.Transparent), (ToggleButton.BorderThicknessProperty, new Thickness(0)),
            (ToggleButton.HeightProperty, t.ToolbarHeight - 6), (ToggleButton.PaddingProperty, new Thickness(8, 0)),
            (ToggleButton.CornerRadiusProperty, new CornerRadius(Math.Max(t.Radius, 2))), (ToggleButton.ForegroundProperty, B(t.TextDim)));
        Add(x => Presenter(x.Is<ToggleButton>().Class("mode").Class(":pointerover")), (ContentPresenter.BackgroundProperty, B(t.Hover)), (ContentPresenter.ForegroundProperty, B(t.Text)));
        Add(x => Presenter(x.Is<ToggleButton>().Class("mode").Class(":checked")), (ContentPresenter.BackgroundProperty, B(t.Selection)), (ContentPresenter.ForegroundProperty, B(t.Text)));

        // タブ（ドキュメント・下のパネル）
        Add(x => x.OfType<ToggleButton>().Class("tab"), (ToggleButton.BackgroundProperty, Brushes.Transparent), (ToggleButton.CornerRadiusProperty, new CornerRadius(0)),
            (ToggleButton.MinHeightProperty, t.PanelHeaderHeight), (ToggleButton.PaddingProperty, new Thickness(12, 0)), (ToggleButton.ForegroundProperty, B(t.TextDim)),
            (ToggleButton.VerticalContentAlignmentProperty, Avalonia.Layout.VerticalAlignment.Center), (ToggleButton.BorderThicknessProperty, new Thickness(0)));
        Add(x => Presenter(x.OfType<ToggleButton>().Class("tab").Class(":pointerover")), (ContentPresenter.BackgroundProperty, t.UnderlineTabs ? Brushes.Transparent : B(t.Hover)), (ContentPresenter.ForegroundProperty, B(t.Text)));
        Add(x => Presenter(x.OfType<ToggleButton>().Class("tab").Class(":checked")),
            (ContentPresenter.BackgroundProperty, t.UnderlineTabs ? Brushes.Transparent : B(t.Panel)), (ContentPresenter.ForegroundProperty, B(t.Text)),
            (ContentPresenter.BorderBrushProperty, B(t.Accent)), (ContentPresenter.BorderThicknessProperty, t.UnderlineTabs ? new Thickness(0, 0, 0, 2) : new Thickness(0, 2, 0, 0)));
        Add(x => Presenter(x.OfType<ToggleButton>().Class("tab").Class("document").Class(":checked")), (ContentPresenter.BackgroundProperty, t.UnderlineTabs ? Brushes.Transparent : B(t.Document)));

        // インスペクターの節の見出し（押すと畳む）
        Add(x => x.OfType<ToggleButton>().Class("section"), (ToggleButton.BackgroundProperty, Brushes.Transparent), (ToggleButton.BorderThicknessProperty, new Thickness(0)),
            (ToggleButton.HorizontalAlignmentProperty, Avalonia.Layout.HorizontalAlignment.Stretch), (ToggleButton.HorizontalContentAlignmentProperty, Avalonia.Layout.HorizontalAlignment.Left),
            (ToggleButton.MinHeightProperty, t.RowHeight + 2), (ToggleButton.PaddingProperty, new Thickness(4, 0)), (ToggleButton.FontWeightProperty, FontWeight.SemiBold),
            (ToggleButton.CornerRadiusProperty, new CornerRadius(t.Radius)));
        Add(x => Presenter(x.OfType<ToggleButton>().Class("section").Class(":checked")), (ContentPresenter.BackgroundProperty, Brushes.Transparent), (ContentPresenter.ForegroundProperty, B(t.Text)));
        Add(x => Presenter(x.OfType<ToggleButton>().Class("section").Class(":pointerover")), (ContentPresenter.BackgroundProperty, B(t.Hover)));

        // 木: 行の中身を横いっぱいに（右端の目のボタンをそろえる）
        Add(x => x.OfType<TreeViewItem>().Template().OfType<ContentPresenter>().Name("PART_HeaderPresenter"), (ContentPresenter.HorizontalAlignmentProperty, Avalonia.Layout.HorizontalAlignment.Stretch), (ContentPresenter.HorizontalContentAlignmentProperty, Avalonia.Layout.HorizontalAlignment.Stretch), (ContentPresenter.MarginProperty, new Thickness(0, 0, 6, 0)));
        // 一覧の行
        Add(x => x.OfType<Border>().Class("row"), (Border.MinHeightProperty, t.RowHeight), (Border.BackgroundProperty, Brushes.Transparent));
        Add(x => x.OfType<Border>().Class("row").Class(":pointerover"), (Border.BackgroundProperty, B(t.Hover)));
        Add(x => x.OfType<Border>().Class("row").Class("selected"), (Border.BackgroundProperty, B(t.Selection)));
        return s;
    }
}
