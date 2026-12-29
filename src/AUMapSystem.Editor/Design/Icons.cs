using System.Globalization;
using System.Text;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace AUMapSystem.Editor;

/// <summary>
/// 画面のアイコン（線と面の画像）。画像文字・記号の文字は書体によって見た目が変わり安っぽく見えるので使わない。
/// 画像は 24×24 の座標で描き、使う所の大きさに合わせて縮める
/// </summary>
public static class Icons
{
    /// <summary>歯車（設定）: 歯 8 つの外形と、中の穴（偶奇の塗り）</summary>
    public static readonly string Gear = MakeGear(teeth: 8, outer: 10.5, root: 8, hole: 3.4);

    /// <summary>足す</summary>
    public const string Plus = "M11,4 H13 V11 H20 V13 H13 V20 H11 V13 H4 V11 H11 Z";

    /// <summary>ブラシ（柄と穂先）</summary>
    public const string Brush = "M14,2 L18,6 L9,15 L5,11 Z M4,12 L8,16 C7,19 4,20 1,20 C2,18 2,14 4,12 Z";

    /// <summary>消しゴム</summary>
    public const string Eraser = "M12,3 L19,10 L11,18 L5,18 L2,15 Z M8,7 L15,14 M5,18 L19,18";

    /// <summary>調整のレイヤー（半分を塗った丸 = 値を変える）</summary>
    /// <summary>前面マスク: 奥の四角に、手前の四角を重ねた物</summary>
    public const string Front = "M3,3 H16 V6 H6 V16 H3 Z M8,8 H21 V21 H8 Z";
    public const string Adjust = "M12,3 A9,9 0 1 1 12,21 A9,9 0 1 1 12,3 Z M12,5 L12,19 A7,7 0 0 1 12,5 Z";

    /// <summary>カスタムレイヤー（ペン先 = イラスト）</summary>
    public const string Pen = "M16,3 L21,8 L9,20 L3,21 L4,15 Z M14,5 L19,10";

    /// <summary>右上を指す手（使えるコンソール）。線で描く</summary>
    public const string Hand = "M7.24,11.58 L14.95,2.39 A1.5,1.5 0 0 1 17.25,4.32 L12.75,9.68 A1.5,1.5 0 0 1 15.05,11.61 L14.41,12.38 A1.5,1.5 0 0 1 16.71,14.31 L16.06,15.07 A1.5,1.5 0 0 1 18.36,17.00 L16.11,19.68 C13.80,22.44 10.42,22.73 7.66,20.42 L6.59,19.52 C5.06,18.23 4.43,16.80 4.26,14.83 L3.83,9.90 A1.4,1.4 0 0 1 6.65,9.65 L6.92,11.97 M12.75,9.68 L11.15,11.60 M14.41,12.38 L13.12,13.91 M16.06,15.07 L15.10,16.22";

    /// <summary>つまみ（ドラッグで動かせる印。点 2 列）</summary>
    public const string Grip = "M8,6 h2 v2 h-2 Z M14,6 h2 v2 h-2 Z M8,11 h2 v2 h-2 Z M14,11 h2 v2 h-2 Z M8,16 h2 v2 h-2 Z M14,16 h2 v2 h-2 Z";

    // ---- 線のアイコン（Line で描く）
    public const string Save = "M5,4 H16 L20,8 V20 H4 V4 Z M8,4 V9 H15 V4 M7,20 V14 H17 V20";
    public const string Undo = "M9,7 L4,12 L9,17 M4,12 H15 A5,5 0 0 1 15,22";
    public const string Redo = "M15,7 L20,12 L15,17 M20,12 H9 A5,5 0 0 0 9,22";
    public const string Fit = "M4,9 V4 H9 M15,4 H20 V9 M20,15 V20 H15 M9,20 H4 V15";
    public const string Delete = "M4,7 H20 M9,7 V4 H15 V7 M6,7 L7,20 H17 L18,7 M10,11 V16 M14,11 V16";
    public const string LinePlus = "M12,5 V19 M5,12 H19";
    /// <summary>ベント（角丸の枠と、横の板 3 枚）</summary>
    public const string Vent = "M6,5 H18 A3,3 0 0 1 21,8 V16 A3,3 0 0 1 18,19 H6 A3,3 0 0 1 3,16 V8 A3,3 0 0 1 6,5 Z M7,9 H17 M7,12 H17 M7,15 H17";
    /// <summary>はしご・ジップライン・移動足場</summary>
    public const string Ladder = "M8,3 V21 M16,3 V21 M8,7 H16 M8,11 H16 M8,15 H16 M8,19 H16", Zipline = "M3,5 L21,15 M12,10 V14 M9,14 H15 L14,19 H10 Z", Platform = "M7,8 H17 V14 H7 Z M2,11 H5 M19,11 H22 M4,9 L2,11 L4,13 M20,9 L22,11 L20,13 M9,17 H15";
    public const string Minus = "M5,12 H19";
    /// <summary>動く画像を動かす</summary>
    public const string Play = "M8,5 L19,12 L8,19 Z";
    public const string Building = "M4,20 V8 L12,4 L20,8 V20 Z M9,20 V14 H15 V20";
    public const string Corridor = "M3,9 H21 M3,15 H21 M7,9 V15 M17,9 V15";
    public const string Layers = "M12,4 L21,9 L12,14 L3,9 Z M3,14 L12,19 L21,14";
    public const string Folder = "M3,6 H10 L12,8 H21 V19 H3 Z";
    /// <summary>地図のピン（スポーン地点）</summary>
    public const string Spawn = "M12,21 C12,21 5,14.5 5,9.5 A7,7 0 0 1 19,9.5 C19,14.5 12,21 12,21 Z M12,7 A2.5,2.5 0 1 1 12,12 A2.5,2.5 0 1 1 12,7 Z";
    /// <summary>地球（外部に公開しているメディア）</summary>
    public const string Globe = "M12,3 A9,9 0 1 1 12,21 A9,9 0 1 1 12,3 Z M3,12 H21 M12,3 C8.5,6.5 8.5,17.5 12,21 M12,3 C15.5,6.5 15.5,17.5 12,21";
    /// <summary>錠（外部に非公開のメディア）</summary>
    public const string Lock = "M6,11 H18 V20 H6 Z M8.5,11 V8 A3.5,3.5 0 0 1 15.5,8 V11 M12,14.5 V16.5";
    public const string Door = "M6,21 V3 H18 V21 M3,21 H21 M14.5,12 V13.5";
    public const string Alert = "M12,4 L21,20 H3 Z M12,10 V14.5 M12,17 V17.5";
    public const string Cloud = "M7,18 A4,4 0 0 1 7,10 A5.5,5.5 0 0 1 17.5,9.5 A4.3,4.3 0 0 1 17.5,18 Z", Star = "M12,3 L14,10 L21,12 L14,14 L12,21 L10,14 L3,12 L10,10 Z", Snow = "M12,3 V21 M4.2,7.5 L19.8,16.5 M19.8,7.5 L4.2,16.5 M9.5,4.5 L12,7 L14.5,4.5 M9.5,19.5 L12,17 L14.5,19.5";
    public const string Check = "M5,12.5 L10,17.5 L19,7";
    public const string Screen = "M3,5 H21 V16 H3 Z M9,20 H15 M12,16 V20";
    public const string ModeView = "M3,12 C6,7 18,7 21,12 C18,17 6,17 3,12 Z M12,10 A2,2 0 1 1 12,14 A2,2 0 1 1 12,10 Z";
    public const string ModeShape = "M5,18 L8,5 L19,8 L17,19 Z";
    public const string ModeRegion = "M4,4 H20 V20 H4 Z M12,4 V20 M4,12 H12";
    public const string ModePaint = "M14,3 L21,10 L11,20 L4,13 Z M4,13 L2,22 L11,20";
    public const string ModeObject = "M12,3 L20,7.5 V16.5 L12,21 L4,16.5 V7.5 Z M4,7.5 L12,12 L20,7.5 M12,12 V21";

    /// <summary>
    /// 線のアイコン（24 × 24 の枠のまま縮める。形の外接矩形に合わせて伸ばさない）。線は出来上がりで 1.3 px ほど。
    /// brush が無ければ、置いた所の文字の色（ContentPresenter の Foreground）で描く（乗ったとき・選んだときに文字と一緒に変わる）
    /// </summary>
    public static Control Line(string data, double size = 20, IBrush? brush = null)
    {
        var p = new Avalonia.Controls.Shapes.Path
        {
            Data = Avalonia.Media.Geometry.Parse(data), StrokeThickness = 1.3 * 24 / size, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
        };
        if (brush != null) p.Stroke = brush;
        else p.Bind(Shape.StrokeProperty, new Avalonia.Data.Binding("Foreground") { RelativeSource = new Avalonia.Data.RelativeSource(Avalonia.Data.RelativeSourceMode.FindAncestor) { AncestorType = typeof(Avalonia.Controls.Presenters.ContentPresenter) } });
        return new Viewbox { Width = size, Height = size, Child = new Canvas { Width = 24, Height = 24, Children = { p } } };
    }

    /// <summary>道具のボタン（アイコンだけ。説明はツールチップ）</summary>
    public static Button Tool(string data, string tip, Action click, bool small = false)
    {
        var b = new Button { Content = Line(data, small ? 16 : DesignTokens.Current.IconSize) };
        b.Classes.Add("tool");
        if (small) b.Classes.Add("small");
        ToolTip.SetTip(b, tip);
        b.Click += (_, _) => click();
        return b;
    }

    static string MakeGear(int teeth, double outer, double root, double hole)
    {
        const double c = 12;
        string P(double r, double deg)
        {
            double a = deg * Math.PI / 180;
            return string.Create(CultureInfo.InvariantCulture, $"{c + r * Math.Cos(a):0.###},{c + r * Math.Sin(a):0.###}");
        }
        double step = 360.0 / teeth;
        var sb = new StringBuilder("F0 M");
        for (int i = 0; i < teeth; i++)
        {
            double b = i * step;
            // 歯の根元（広め）→ 歯先（狭め）→ 歯先 → 根元
            sb.Append(i == 0 ? "" : " L").Append(P(root, b - step * 0.30));
            sb.Append(" L").Append(P(outer, b - step * 0.17));
            sb.Append(" L").Append(P(outer, b + step * 0.17));
            sb.Append(" L").Append(P(root, b + step * 0.30));
        }
        sb.Append(" Z");
        // 中の穴（2 つの半円）
        sb.Append(string.Create(CultureInfo.InvariantCulture, $" M{c + hole},{c} A{hole},{hole} 0 1 0 {c - hole},{c} A{hole},{hole} 0 1 0 {c + hole},{c} Z"));
        return sb.ToString();
    }

    /// <summary>アイコンの画像（size 四方）。fill なら塗り、そうでなければ線</summary>
    public static Control Make(string data, double size = 18, IBrush? brush = null, bool fill = true) => new Avalonia.Controls.Shapes.Path
    {
        Data = Avalonia.Media.Geometry.Parse(data),
        Fill = fill ? brush ?? Brushes.White : null,
        Stroke = fill ? null : brush ?? Brushes.White,
        StrokeThickness = fill ? 0 : 1.5,
        Width = size, Height = size, Stretch = Stretch.Uniform,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>アイコンと文字（ブラシ・消しゴムのボタンなど）</summary>
    public static Control WithText(string data, string text, bool fill = false) => new StackPanel
    {
        Orientation = Orientation.Horizontal, Spacing = 6,
        Children = { Make(data, 20, fill: fill), new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } },
    };
}
