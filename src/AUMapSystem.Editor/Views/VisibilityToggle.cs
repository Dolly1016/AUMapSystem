using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AUMapSystem.Core;

namespace AUMapSystem.Editor;

/// <summary>
/// 表示・非表示を切り替える、控えめな目のアイコンのボタン（ヒエラルキーの行の右端）。
/// 表示中は目、非表示は斜線の入った目。普段は薄く、マウスを乗せたときと非表示のときだけ濃くする。
/// 続けて押しても、行のダブルクリック（エディタを開く）にはしない
/// </summary>
public sealed class VisibilityToggle : Button
{
    // 目（外形と瞳。偶奇規則で瞳を抜く）と、斜線
    static readonly Avalonia.Media.Geometry Eye = Avalonia.Media.Geometry.Parse("F0 M8,3 C4.2,3 1.6,5.8 0.6,8 C1.6,10.2 4.2,13 8,13 C11.8,13 14.4,10.2 15.4,8 C14.4,5.8 11.8,3 8,3 Z M8,5.6 C9.33,5.6 10.4,6.67 10.4,8 C10.4,9.33 9.33,10.4 8,10.4 C6.67,10.4 5.6,9.33 5.6,8 C5.6,6.67 6.67,5.6 8,5.6 Z");
    static readonly Avalonia.Media.Geometry EyeOff = Avalonia.Media.Geometry.Parse("F0 M8,3 C4.2,3 1.6,5.8 0.6,8 C1.6,10.2 4.2,13 8,13 C11.8,13 14.4,10.2 15.4,8 C14.4,5.8 11.8,3 8,3 Z M8,5.6 C9.33,5.6 10.4,6.67 10.4,8 C10.4,9.33 9.33,10.4 8,10.4 C6.67,10.4 5.6,9.33 5.6,8 C5.6,6.67 6.67,5.6 8,5.6 Z M1.6,1 L15,14.4 L14,15.4 L0.6,2 Z");

    readonly PathIcon _icon = new() { Width = 14, Height = 14 };
    bool _visible = true;

    /// <summary>表示を切り替えた（新しい値）</summary>
    public event Action<bool>? Toggled;

    public VisibilityToggle(bool visible)
    {
        Content = _icon;
        Background = Brushes.Transparent;
        BorderThickness = new Thickness(0);
        Padding = new Thickness(6, 1);   // 押せる幅を少し広く（行のダブルクリックと取り違えないように）
        MinHeight = 0; MinWidth = 0;
        VerticalAlignment = VerticalAlignment.Center;
        Cursor = new Cursor(StandardCursorType.Hand);
        Focusable = false;
        Visible = visible;
        Click += (_, e) => { Visible = !Visible; Toggled?.Invoke(Visible); e.Handled = true; };
        DoubleTapped += (_, e) => e.Handled = true;   // 行（TreeViewItem）まで上げない
        PointerEntered += (_, _) => Opacity = 1.0;
        PointerExited += (_, _) => UpdateLook();
    }

    public bool Visible
    {
        get => _visible;
        set { _visible = value; UpdateLook(); }
    }

    void UpdateLook()
    {
        _icon.Data = _visible ? Eye : EyeOff;
        Opacity = _visible ? 0.35 : 0.8;
        ToolTip.SetTip(this, _visible ? UiText.T("VisibilityToggle.UpdateLook.1") : UiText.T("VisibilityToggle.UpdateLook.2"));
    }
}
