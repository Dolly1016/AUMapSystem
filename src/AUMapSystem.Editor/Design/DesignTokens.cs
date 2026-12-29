using Avalonia.Media;

namespace AUMapSystem.Editor;

/// <summary>
/// デザインの土台（トークン。Visual Studio 風）: 地の色の段階・文字・強調・選択・寸法。画面の部品はこの値だけから色と大きさを決める。
/// 地の色は 4 段: Chrome（メニュー・ツールバー）、Panel（左右下のパネル）、Document（中央のビューの地）、Input（入力欄）
/// </summary>
public sealed record DesignTokens
{
    public required string Id { get; init; }
    public required string Name { get; init; }

    public required Color Chrome { get; init; }
    public required Color Panel { get; init; }
    /// <summary>パネルの見出しの帯（タブの並ぶ所）</summary>
    public required Color PanelHeader { get; init; }
    public required Color Document { get; init; }
    public required Color Input { get; init; }
    /// <summary>パネルの境・入力欄の縁（1 px）</summary>
    public required Color Border { get; init; }
    /// <summary>ボタンの地と、その上に乗ったとき・押したとき</summary>
    public required Color Control { get; init; }
    public required Color ControlHover { get; init; }
    public required Color ControlPressed { get; init; }
    /// <summary>道具のボタン・行の上に乗ったとき</summary>
    public required Color Hover { get; init; }

    public required Color Text { get; init; }
    public required Color TextDim { get; init; }
    /// <summary>強調は 1 色（選択・フォーカス・押したモード・リンク）</summary>
    public required Color Accent { get; init; }
    public required Color OnAccent { get; init; }
    public required Color Selection { get; init; }
    public required Color SelectionInactive { get; init; }

    public required Color StatusBar { get; init; }
    public required Color StatusText { get; init; }
    public required Color Error { get; init; }
    public required Color Warning { get; init; }
    public required Color Info { get; init; }

    public required double FontSize { get; init; }
    public required double SmallFontSize { get; init; }
    /// <summary>一覧・木の行の高さ</summary>
    public required double RowHeight { get; init; }
    /// <summary>入力欄・ボタンの高さ</summary>
    public required double ControlHeight { get; init; }
    public required double Radius { get; init; }
    public required double PanelHeaderHeight { get; init; }
    public required double ToolbarHeight { get; init; }
    public required double IconSize { get; init; }
    /// <summary>タブの見せ方: true は下線（選んだタブに強調の線）、false は面（選んだタブを中身と同じ地にして、上に強調の線）</summary>
    public required bool UnderlineTabs { get; init; }
    /// <summary>パネルどうしの間を空けて、角の丸い島に見せる（false は 1 px の線で区切る）</summary>
    public required bool IslandPanels { get; init; }

    static Color C(string hex) => Color.Parse(hex);

    /// <summary>Visual Studio 風: 地は 3 段の灰、青の強調、ステータスバーは強調の色。角は四角、行は 22 px</summary>
    public static readonly DesignTokens VisualStudio = new()
    {
        Id = "vs", Name = "Visual Studio 風",
        Chrome = C("#2D2D30"), Panel = C("#252526"), PanelHeader = C("#2D2D30"), Document = C("#1E1E1E"), Input = C("#333337"),
        Border = C("#3F3F46"), Control = C("#3E3E42"), ControlHover = C("#505056"), ControlPressed = C("#007ACC"), Hover = C("#3E3E40"),
        Text = C("#F1F1F1"), TextDim = C("#9A9A9A"), Accent = C("#007ACC"), OnAccent = C("#FFFFFF"),
        Selection = C("#094771"), SelectionInactive = C("#3F3F46"),
        StatusBar = C("#007ACC"), StatusText = C("#FFFFFF"), Error = C("#F14C4C"), Warning = C("#CCA700"), Info = C("#3794FF"),
        FontSize = 12, SmallFontSize = 11, RowHeight = 22, ControlHeight = 22, Radius = 0,
        PanelHeaderHeight = 24, ToolbarHeight = 30, IconSize = 20, UnderlineTabs = false, IslandPanels = false,
    };

    /// <summary>今のデザイン</summary>
    public static DesignTokens Current { get; } = VisualStudio;
}
