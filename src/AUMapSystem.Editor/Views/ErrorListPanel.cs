using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AUMapSystem.Core;

namespace AUMapSystem.Editor;

/// <summary>診断の重さの印（図形で描く）: エラーは赤い丸に白い ×、警告は黄色い三角に黒い !、情報は青い丸に白い i</summary>
public sealed class SeverityIcon : Control
{
    readonly Severity _severity;
    public Severity Severity => _severity;
    public SeverityIcon(Severity severity, double size = 14)
    {
        _severity = severity;
        Width = size; Height = size;
        VerticalAlignment = VerticalAlignment.Center;
    }

    public override void Render(DrawingContext ctx)
    {
        double s = Math.Min(Bounds.Width, Bounds.Height), c = s / 2;
        switch (_severity)
        {
            case Severity.Error:
            {
                ctx.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xE5, 0x3E, 0x3E)), null, new Point(c, c), c, c);
                var pen = new Pen(Brushes.White, s * 0.14, lineCap: PenLineCap.Round);
                double d = s * 0.2;
                ctx.DrawLine(pen, new Point(c - d, c - d), new Point(c + d, c + d));
                ctx.DrawLine(pen, new Point(c + d, c - d), new Point(c - d, c + d));
                break;
            }
            case Severity.Warning:
            {
                var tri = new StreamGeometry();
                using (var g = tri.Open())
                {
                    g.BeginFigure(new Point(c, s * 0.04), true);
                    g.LineTo(new Point(s * 0.98, s * 0.94));
                    g.LineTo(new Point(s * 0.02, s * 0.94));
                    g.EndFigure(true);
                }
                ctx.DrawGeometry(new SolidColorBrush(Color.FromRgb(0xF2, 0xC0, 0x1E)), null, tri);
                var pen = new Pen(new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), s * 0.13, lineCap: PenLineCap.Round);
                ctx.DrawLine(pen, new Point(c, s * 0.36), new Point(c, s * 0.62));
                ctx.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), null, new Point(c, s * 0.78), s * 0.07, s * 0.07);
                break;
            }
            default:
            {
                ctx.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x2F, 0x8C, 0xE0)), null, new Point(c, c), c, c);
                var pen = new Pen(Brushes.White, s * 0.14, lineCap: PenLineCap.Round);
                ctx.DrawLine(pen, new Point(c, s * 0.46), new Point(c, s * 0.74));
                ctx.DrawEllipse(Brushes.White, null, new Point(c, s * 0.28), s * 0.08, s * 0.08);
                break;
            }
        }
    }
}

/// <summary>
/// エラー一覧（主な画面の、中央のプレビューの下。Visual Studio のエラー一覧にならう）。
///   上の帯   エラー・警告・メッセージの数のボタン（押すと、その重さの行を出す / 隠す）。「エラー一覧」の見出しは、画面の下のタブ
///   表       印・コード・説明・ファイル・場所。説明にマウスを乗せると詳しい説明。行をダブルクリックで、その行のファイルの建物を選ぶ
/// </summary>
public sealed class ErrorListPanel : DockPanel
{
    const string Columns = "28,80,*,190,150";
    readonly StackPanel _rows = new();
    readonly ToggleButton _errors, _warnings, _infos;
    readonly TextBlock _empty = new() { Text = UiText.T("ErrorListPanel._empty.1"), Opacity = 0.6, Margin = new Thickness(10, 6) };
    IReadOnlyList<Diagnostic> _items = Array.Empty<Diagnostic>();
    Border? _selected;

    /// <summary>数が変わった（エラー、警告、メッセージ）。タブの見出しに出す</summary>
    public event Action<int, int, int>? CountsChanged;

    /// <summary>行をダブルクリックした（その診断）</summary>
    public event Action<Diagnostic>? Activated;

    static readonly IBrush Header = AppTheme.Header;
    static readonly IBrush RowAlt = AppTheme.RowAlt;
    static readonly IBrush RowSel = AppTheme.RowSelected;
    static readonly IBrush Dim = AppTheme.Dim;

    public ErrorListPanel()
    {
        Background = AppTheme.ListBackground;
        _errors = Filter(Severity.Error);
        _warnings = Filter(Severity.Warning);
        _infos = Filter(Severity.Info);
        var bar = new Border
        {
            Background = Header, Padding = new Thickness(8, 4),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                Children = { _errors, _warnings, _infos },
            },
        };
        DockPanel.SetDock(bar, Dock.Top);
        Children.Add(bar);
        var head = Row(null, new TextBlock(), Cell(UiText.T("ErrorListPanel.ErrorListPanel.1"), true), Cell(UiText.T("ErrorListPanel.ErrorListPanel.2"), true), Cell(UiText.T("ErrorListPanel.ErrorListPanel.3"), true), Cell(UiText.T("ErrorListPanel.ErrorListPanel.4"), true));
        head.Background = Header;
        DockPanel.SetDock(head, Dock.Top);
        Children.Add(head);
        Children.Add(new ScrollViewer { Content = _rows });
        Show(new DiagnosticLog());
    }

    ToggleButton Filter(Severity sv)
    {
        var count = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var b = new ToggleButton
        {
            IsChecked = true, Padding = new Thickness(6, 0), MinHeight = DesignTokens.Current.ControlHeight, BorderThickness = new Thickness(1),
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { new SeverityIcon(sv), count } },
            Tag = count,
        };
        b.IsCheckedChanged += (_, _) => Fill();
        return b;
    }

    static TextBlock Cell(string text, bool header = false) => new()
    {
        Text = text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(4, 0), FontWeight = header ? FontWeight.SemiBold : FontWeight.Normal, Opacity = header ? 0.8 : 1,
    };

    static Border Row(IBrush? bg, Control icon, params Control[] cells)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns), MinHeight = 22 };
        icon.Margin = new Thickness(7, 0, 0, 0);
        g.Children.Add(icon);
        for (int i = 0; i < cells.Length; i++) { Grid.SetColumn(cells[i], i + 1); g.Children.Add(cells[i]); }
        return new Border { Background = bg ?? Brushes.Transparent, Child = g, Padding = new Thickness(0, 1) };
    }

    /// <summary>本文の UID を表示名にする表（Named.Labels。無ければ UID のまま）</summary>
    public IReadOnlyDictionary<string, string>? Names { get; set; }

    /// <summary>出している診断（画面のテスト用）</summary>
    internal IReadOnlyList<Diagnostic> Shown { get; private set; } = [];

    /// <summary>診断を出す</summary>
    public void Show(DiagnosticLog diags)
    {
        Shown = diags.Items.ToList();
        if (Names != null) diags = diags.WithNames(Names);
        _items = diags.Items.OrderBy(d => d.Severity).ToList();
        void Count(ToggleButton b, Severity sv, string label) =>
            ((TextBlock)b.Tag!).Text = $"{_items.Count(d => d.Severity == sv)} {label}";
        Count(_errors, Severity.Error, UiText.T("ErrorListPanel.Show.1"));
        Count(_warnings, Severity.Warning, UiText.T("ErrorListPanel.Show.2"));
        Count(_infos, Severity.Info, UiText.T("ErrorListPanel.Show.3"));
        CountsChanged?.Invoke(_items.Count(d => d.Severity == Severity.Error), _items.Count(d => d.Severity == Severity.Warning), _items.Count(d => d.Severity == Severity.Info));
        Fill();
    }

    void Fill()
    {
        _rows.Children.Clear();
        _selected = null;
        bool Want(Severity sv) => sv switch { Severity.Error => _errors.IsChecked == true, Severity.Warning => _warnings.IsChecked == true, _ => _infos.IsChecked == true };
        var shown = _items.Where(d => Want(d.Severity)).ToList();
        if (shown.Count == 0) { _rows.Children.Add(_empty); return; }
        for (int i = 0; i < shown.Count; i++)
        {
            var d = shown[i];
            var desc = Cell(d.Message);
            var detail = DiagnosticText.Detail(d.Code);
            ToolTip.SetTip(desc, string.IsNullOrEmpty(detail) ? d.Message : $"{DiagnosticText.Title(d.Code)}\n\n{d.Message}\n\n{detail}");
            var code = Cell(d.Id); code.Foreground = Dim;
            var file = Cell(d.File); file.Foreground = Dim; ToolTip.SetTip(file, d.File);
            var where = Cell(d.Pointer ?? ""); where.Foreground = Dim; ToolTip.SetTip(where, d.Pointer ?? "");
            var bg = i % 2 == 1 ? RowAlt : Brushes.Transparent;
            var row = Row(bg, new SeverityIcon(d.Severity), code, desc, file, where);
            row.PointerPressed += (_, e) =>
            {
                if (_selected != null) _selected.Background = (IBrush?)_selected.Tag;
                row.Tag ??= bg;
                row.Background = RowSel;
                _selected = row;
                if (e.ClickCount == 2) Activated?.Invoke(d);
            };
            row.Tag = bg;
            _rows.Children.Add(row);
        }
    }
}
