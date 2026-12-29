using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using AUMapSystem.Core;

namespace AUMapSystem.Editor;

/// <summary>画面で共通に使う色（デザインのトークン DesignTokens から）</summary>
public static class AppTheme
{
    static DesignTokens T => DesignTokens.Current;
    public static readonly IBrush StatusBar = new SolidColorBrush(T.StatusBar);
    public static readonly IBrush StatusText = new SolidColorBrush(T.StatusText);
    public static readonly IBrush Splitter = new SolidColorBrush(T.Border);
    public static readonly IBrush Panel = new SolidColorBrush(T.Panel);
    public static readonly IBrush ListBackground = new SolidColorBrush(T.Panel);
    public static readonly IBrush Header = new SolidColorBrush(T.PanelHeader);
    /// <summary>中央のビューの地</summary>
    public static readonly IBrush Document = new SolidColorBrush(T.Document);
    /// <summary>項目名など、控えめな文字</summary>
    public static readonly IBrush Dim = new SolidColorBrush(T.TextDim);
    /// <summary>一覧の行: 1 行おきの地と、選んだ行</summary>
    public static readonly IBrush RowAlt = new SolidColorBrush(Color.FromArgb(10, 255, 255, 255));
    public static readonly IBrush RowSelected = new SolidColorBrush(T.Selection);
    /// <summary>強調（選択・フォーカス・接続など。1 色）</summary>
    public static readonly IBrush Accent = new SolidColorBrush(T.Accent);
    /// <summary>編集の画面（キャンバス）の頂点・中点・選んだ線の色。画面の枠の強調とは別に、地図の上で見分けやすい緑</summary>
    public static readonly IBrush Handle = new SolidColorBrush(Color.FromRgb(120, 220, 160));
    /// <summary>一覧の囲み・パネルの境の細い線</summary>
    public static readonly IBrush Frame = new SolidColorBrush(T.Border);

    /// <summary>一覧を細い線で囲む（1 画素の線・角を少し丸める・内側に少しの余白）</summary>
    public static Border Framed(Control content) => new()
    {
        BorderBrush = Frame, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(6),
        Background = ListBackground, Child = content,
    };
}

/// <summary>下のステータスバー: 左に知らせ（Message）、右に位置など（Position）、その左に今の操作の詳しいこと（Detail。ドラッグのスナップの理由など）</summary>
public sealed class StatusBar : DockPanel
{
    public TextBlock Message { get; } = new() { Margin = new Thickness(8, 3), Foreground = AppTheme.StatusText };
    public TextBlock Position { get; } = new() { Margin = new Thickness(8, 3), HorizontalAlignment = HorizontalAlignment.Right, Foreground = AppTheme.StatusText };
    public TextBlock Detail { get; } = new() { Margin = new Thickness(16, 3), HorizontalAlignment = HorizontalAlignment.Right, Foreground = AppTheme.StatusText, FontWeight = FontWeight.SemiBold };

    string? failure;

    /// <summary>描けなかったことを出す</summary>
    public void Fail(string text) => Message.Text = failure = text;

    /// <summary>描けた: 前に描けなかったことを出したままなら、消す（描いている途中で保存すると、1 度描けないことがある）</summary>
    public void Drew()
    {
        if (failure != null && Message.Text == failure) Message.Text = "";
        failure = null;
    }

    public StatusBar()
    {
        Background = AppTheme.StatusBar;
        MinHeight = DesignTokens.Current.RowHeight;
        SetDock(Position, Dock.Right);
        SetDock(Detail, Dock.Right);
        Children.Add(Position);
        Children.Add(Detail);
        Children.Add(Message);
    }
}

/// <summary>
/// 画面の枠（主な画面と建物エディタで同じ形）:
///   上 = メニューやツールバー、下 = ステータスバー、左 = サイドパネル（縦に流れる）、右 = インスペクター（任意）、
///   中央 = 主のビューと、その下のエラー一覧（任意。境をドラッグで高さを変えられる）
/// </summary>
public static class AppLayout
{
    /// <summary>中央のビューに「…しています」を出す（別のスレッドで生成している間）</summary>
    public static void DrawWaiting(DrawingContext ctx, Size size, string text)
    {
        var ft = new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 16, AppTheme.Dim);
        ctx.DrawText(ft, new Point((size.Width - ft.Width) / 2, (size.Height - ft.Height) / 2));
    }

    /// <summary>
    /// 枠を組む。上の帯はツールバー（下に境の線）、左右はパネル（中央との境に 1 px の線）、中央はビューの地
    /// </summary>
    public static DockPanel Shell(Control top, StatusBar status, Control side, Control? right, Control main, ErrorListPanel? errors, double errorHeight, Control? assets = null)
    {
        var root = new DockPanel();
        var topBar = new Border { Child = top };
        topBar.Classes.Add("toolbar");
        DockPanel.SetDock(topBar, Dock.Top);
        DockPanel.SetDock(status, Dock.Bottom);
        var sideScroll = new Border
        {
            Background = AppTheme.Panel, BorderBrush = AppTheme.Frame, BorderThickness = new Thickness(0, 0, 1, 0),
            Child = new ScrollViewer { Content = side },
        };
        DockPanel.SetDock(sideScroll, Dock.Left);
        root.Children.Add(topBar);
        root.Children.Add(status);
        root.Children.Add(sideScroll);
        if (right != null)
        {
            var rightPanel = new Border { Background = AppTheme.Panel, BorderBrush = AppTheme.Frame, BorderThickness = new Thickness(1, 0, 0, 0), Child = right };
            DockPanel.SetDock(rightPanel, Dock.Right);
            root.Children.Add(rightPanel);
        }
        root.Children.Add(errors == null ? main : WithBottomTabs(main, errors, errorHeight, assets));
        return root;
    }

    /// <summary>
    /// 上に main、下にタブ（エラー一覧と、あればアセット一覧。高さ bottomHeight。境をドラッグで変えられる）。
    /// エラー一覧のタブの見出しには、エラーと警告の数を出す
    /// </summary>
    public static Grid WithBottomTabs(Control main, ErrorListPanel errors, double bottomHeight, Control? assets = null)
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions($"*,4,{bottomHeight.ToString(System.Globalization.CultureInfo.InvariantCulture)}"), Background = AppTheme.Document };
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Rows, Background = AppTheme.Splitter };
        var errorTab = new TabItem { Header = UiText.T("AppLayout.WithBottomTabs.1"), Content = errors };
        var tabs = new TabControl
        {
            Padding = new Thickness(0), Background = AppTheme.Panel,
            Items = { errorTab },
        };
        if (assets != null) tabs.Items.Add(new TabItem { Header = UiText.T("AppLayout.WithBottomTabs.2"), Content = assets });
        errors.CountsChanged += (e, w, _) => errorTab.Header = e + w > 0 ? UiText.T("AppLayout.WithBottomTabs.3", new { e = e, w = w }) : UiText.T("AppLayout.WithBottomTabs.1");
        Grid.SetRow(splitter, 1);
        Grid.SetRow(tabs, 2);
        grid.Children.Add(main);
        grid.Children.Add(splitter);
        grid.Children.Add(tabs);
        return grid;
    }

    /// <summary>
    /// 文字の入力欄（TextBox）に入力中か。画面の 1 文字のキー操作（数字でモード、Delete、F など）は、入力中には効かせない
    /// </summary>
    public static bool IsTyping(Visual v) => TopLevel.GetTopLevel(v)?.FocusManager?.GetFocusedElement() is TextBox;

    /// <summary>小さな問い合わせ（押したボタンの番号。閉じたら最後のボタン）</summary>
    public static Task<int> Ask(Window owner, string title, string message, params string[] buttons) => Ask(owner, title, message, buttons.Length - 1, buttons);

    /// <summary>小さな問い合わせ（押したボタンの番号。選ばずに閉じたら closed）</summary>
    public static async Task<int> Ask(Window owner, string title, string message, int closed, params string[] buttons)
    {
        var dlg = new Window { Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        int result = closed;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        for (int i = 0; i < buttons.Length; i++)
        {
            int k = i;
            var b = new Button { Content = buttons[i] };
            b.Click += (_, _) => { result = k; dlg.Close(); };
            row.Children.Add(b);
        }
        dlg.Content = new StackPanel { Margin = new Thickness(16), Spacing = 16, Children = { new TextBlock { Text = message }, row } };
        await dlg.ShowDialog(owner);
        return result;
    }
}
