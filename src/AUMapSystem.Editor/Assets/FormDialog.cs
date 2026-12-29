using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace AUMapSystem.Editor;

/// <summary>小さな入力のウィンドウ。入力が足りなければ OK を押せなくする。食い違い（同じ名前がある など）は、下に出す</summary>
public sealed class FormDialog : Window
{
    public PropertySheet Sheet { get; } = new(100) { Margin = new Thickness(14, 10) };
    readonly TextBlock error = new() { Foreground = Brushes.OrangeRed, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 0) };
    readonly Button ok;
    readonly Func<string?> problem;

    public bool Ok { get; private set; }

    /// <param name="problem">入力の問題（無ければ null。足りないだけなら ""）</param>
    public FormDialog(string title, string okLabel, Func<string?> problem)
    {
        this.problem = problem;
        Title = title;
        Width = 420; SizeToContent = SizeToContent.Height; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false; Background = AppTheme.Panel;
        ok = new Button { Content = okLabel, Padding = new Thickness(16, 4), IsDefault = true };
        var cancel = new Button { Content = UiText.T("AssetEditorWindow.OnClosing.4"), Padding = new Thickness(12, 4) };
        ok.Click += (_, _) => { if (problem() == null) { Ok = true; Close(); } };
        cancel.Click += (_, _) => Close();
        Content = new StackPanel
        {
            Children = { Sheet, error, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(10), Children = { cancel, ok } } },
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
        Opened += (_, _) => Check();
    }

    /// <summary>入力が変わった: 問題を出し直す</summary>
    public void Check()
    {
        var p = problem();
        error.Text = p ?? "";
        error.IsVisible = !string.IsNullOrEmpty(p);
        ok.IsEnabled = p == null;
    }

    /// <summary>欄の下（問題の文の上）に置く</summary>
    public void Add(Control c) => ((StackPanel)Content!).Children.Insert(1, c);

    /// <summary>文字の欄（打つたびに set して、問題を出し直す）</summary>
    public TextBox Text(string key, string? value, string? placeholder, Action<string> set)
    {
        var tb = Sheet.TextField(key, value, placeholder, _ => { });
        tb.TextChanged += (_, _) => { set(tb.Text ?? ""); Check(); };
        return tb;
    }

    /// <summary>開いて、OK を押すまで待つ（やめたら false）</summary>
    public async Task<bool> Ask(Window owner)
    {
        await ShowDialog(owner);
        return Ok;
    }
}
