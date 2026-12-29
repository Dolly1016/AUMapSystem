using Avalonia.Controls;
using Avalonia.Controls.Documents;

namespace AUMapSystem.Editor;

/// <summary>「アセットの既定（ジャスト）」の形の文。括弧の中（実際に使われる値）は、灰色で小さく書く</summary>
public static class DefaultText
{
    const double ValueSize = 0.92;

    /// <summary>括弧で終わる文なら、括弧の前と、括弧から後に分ける。そうでなければ Value は空</summary>
    public static (string Source, string Value) Split(string text) =>
        text.EndsWith('）') && text.IndexOf('（') is > 0 and var i ? (text[..i], text[i..]) : (text, "");

    /// <summary>block に書く</summary>
    public static T Write<T>(T block, string text) where T : TextBlock
    {
        var (source, value) = Split(text);
        block.Text = text;
        if (value == "") return block;
        block.Inlines = new InlineCollection { new Run(source), new Run(value) { Foreground = AppTheme.Dim, FontSize = Math.Round(block.FontSize * ValueSize, 1) } };
        return block;
    }
}
