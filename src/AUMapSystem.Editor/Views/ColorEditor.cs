using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AUMapSystem.Core;

namespace AUMapSystem.Editor;

/// <summary>
/// 色の編集（PropertySheet.ColorField のポップアップの中身）:
///   左に色相環（角度が色相、半径が彩度）、右に明るさのつまみ、下に色の見本と色のコード（#RRGGBB。Enter で反映）。
///   presets を渡すと、その下に「既定の色」（押すとその色にする。天井の色・縁の色など）を並べる。
/// 透明度は扱わない（マップの色は #RRGGBB）
/// </summary>
public sealed class ColorEditor : StackPanel
{
    readonly ColorSpectrum _ring = new()
    {
        Shape = ColorSpectrumShape.Ring, Components = ColorSpectrumComponents.HueSaturation, Width = 220, Height = 220,
    };
    readonly ColorSlider _value = new()
    {
        Orientation = Orientation.Vertical, ColorModel = ColorModel.Hsva, ColorComponent = ColorComponent.Component3,
        IsAlphaVisible = false, IsPerceptive = false, Width = 22, Height = 220,
    };
    readonly Border _swatch = new() { Width = 48, Height = 26, CornerRadius = new CornerRadius(2), BorderBrush = AppTheme.Frame, BorderThickness = new Thickness(1) };
    readonly TextBox _code = new() { Width = 110, MinHeight = 26, Padding = new Thickness(6, 2), VerticalContentAlignment = VerticalAlignment.Center };
    bool _syncing, _started;

    /// <summary>今の色</summary>
    public Color Color { get; private set; }

    /// <summary>色が変わった（つまみ・色相環・色のコード）</summary>
    public event Action<Color>? Changed;

    public ColorEditor(Color initial, IReadOnlyList<(string Label, string Hex)>? presets = null)
    {
        Spacing = 10;
        Margin = new Thickness(4);
        Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _ring, _value } });
        Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { _swatch, _code } });
        if (presets is { Count: > 0 })
        {
            var row = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var (label, hex) in presets)
            {
                if (Parse(hex) is not { } col) continue;
                var b = new Button
                {
                    Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(6, 3),
                    Content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = 6,
                        Children =
                        {
                            new Border { Width = 18, Height = 14, Background = new SolidColorBrush(col), BorderBrush = AppTheme.Frame, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center },
                            new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center },
                        },
                    },
                };
                b.Click += (_, _) => Set(col.ToHsv(), null);
                row.Children.Add(b);
            }
            Children.Add(row);
        }
        Set(initial.ToHsv(), null);
        _ring.ColorChanged += (_, _) => { if (!_syncing) Set(_ring.HsvColor, _ring); };
        _value.ColorChanged += (_, _) => { if (!_syncing) Set(_value.HsvColor, _value); };
        _code.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { ReadCode(); e.Handled = true; }
            else if (e.Key == Key.Escape) { _code.Text = Hex(Color); e.Handled = true; }
        };
        _code.LostFocus += (_, _) => ReadCode();
    }

    public static Color? Parse(string? text) => MapColor.TryParse(text?.Trim(), out var c) ? Color.FromRgb((byte)Math.Round(c[0] * 255), (byte)Math.Round(c[1] * 255), (byte)Math.Round(c[2] * 255)) : null;
    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    void ReadCode()
    {
        if (Parse(_code.Text) is { } c)
        {
            _code.ClearValue(TextBox.BorderBrushProperty);
            if (c != Color) Set(c.ToHsv(), null);
        }
        else _code.BorderBrush = Brushes.IndianRed;
    }

    /// <summary>色を hsv にして、ほかの部品にも反映する（from は変えた部品）</summary>
    void Set(HsvColor hsv, Control? from)
    {
        _syncing = true;
        if (from != _ring) _ring.HsvColor = hsv;
        if (from != _value) _value.HsvColor = hsv;
        Color = hsv.ToRgb();
        _swatch.Background = new SolidColorBrush(Color);
        _code.Text = Hex(Color);
        _syncing = false;
        if (from != null || _started) Changed?.Invoke(Color);
        _started = true;
    }
}
