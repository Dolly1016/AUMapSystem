using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AUMapSystem.Core;

namespace AUMapSystem.Editor;

/// <summary>
/// メディアの公開・非公開を切り替える、控えめなアイコンのボタン（アセットのエディタの木の、メディアの行の右端）。
/// 外部に公開しているメディアは地球、外部に非公開のメディアは錠。ヒエラルキーの目のボタン（VisibilityToggle）と同じ見せ方で、
/// 普段は薄く、マウスを乗せたときと非公開のときだけ濃くする。canToggle でなければ見せるだけ（objects/ の画像はいつも公開）
/// </summary>
public sealed class MediaPublishToggle : Button
{
    readonly ContentControl _icon = new();
    bool _public;

    /// <summary>切り替えた（新しい値。true が公開）</summary>
    public event Action<bool>? Toggled;

    public MediaPublishToggle(bool isPublic, bool canToggle)
    {
        Content = _icon;
        Background = Brushes.Transparent;
        BorderThickness = new Thickness(0);
        Padding = new Thickness(6, 1);
        MinHeight = 0; MinWidth = 0;
        VerticalAlignment = VerticalAlignment.Center;
        Focusable = false;
        IsHitTestVisible = true;
        if (canToggle)
        {
            Cursor = new Cursor(StandardCursorType.Hand);
            Click += (_, e) => { Public = !Public; Toggled?.Invoke(Public); e.Handled = true; };
        }
        DoubleTapped += (_, e) => e.Handled = true;
        PointerEntered += (_, _) => Opacity = 1.0;
        PointerExited += (_, _) => UpdateLook();
        Public = isPublic;
    }

    public bool Public
    {
        get => _public;
        set { _public = value; UpdateLook(); }
    }

    void UpdateLook()
    {
        _icon.Content = Icons.Line(_public ? Icons.Globe : Icons.Lock, 14);
        Opacity = _public ? 0.35 : 0.8;
        ToolTip.SetTip(this, _public ? UiText.T("media.public") : UiText.T("media.private"));
    }
}
