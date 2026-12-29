using System.Text.Json.Nodes;
using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AUMapSystem.Editor;

/// <summary>
/// 建物の追加のウィンドウの、建物のサイズ。マップのアセットテーマで描いた四角い部屋（aumap-render building）に、幅（下）と奥行き（右）の寸法線を引き、
/// その上に数の欄と、1 ずつ小さく・大きくするボタンを置く。数を変えると描き直す
/// </summary>
public sealed class RoomSizeView : Grid
{
    /// <summary>ボタンで変えられる範囲（打てば小数も入る。0 より大きい数）</summary>
    public const double Min = 1, Max = 60;
    const string PreviewName = "aumap-room-size";
    /// <summary>部屋のまわりに付く、壁の分の余白（描く細かさを決めるための、おおよその幅・高さ）</summary>
    const double AroundWidth = 3, AroundDepth = 4;
    /// <summary>ウィンドウが開く前の、プレビューの大きさ</summary>
    static readonly Size Expected = new(510, 312);

    readonly MapSession session;
    readonly ScenePreview preview = new() { Margin = new Thickness(12, 12, 90, 56), IsHitTestVisible = false };
    readonly Dimensions lines = new() { IsHitTestVisible = false };
    readonly LatestTask drawing;

    public double? RoomWidth => WidthStepper.Value;
    public double? RoomDepth => DepthStepper.Value;
    /// <summary>幅か奥行きが変わった（読めない数のときも）</summary>
    public event Action? Changed;

    internal ScenePreview Preview => preview;
    internal SizeStepper WidthStepper { get; }
    internal SizeStepper DepthStepper { get; }
    internal bool Busy => drawing.Busy;

    public RoomSizeView(MapSession session, double width, double depth)
    {
        this.session = session;
        Height = 380;
        Background = AppTheme.Document;
        WidthStepper = new SizeStepper(width, UiText.T("add.building.width"));
        DepthStepper = new SizeStepper(depth, UiText.T("add.building.depth"), vertical: true);
        drawing = new LatestTask(Draw);
        foreach (var s in new[] { WidthStepper, DepthStepper })
        {
            s.Changed += () => { Changed?.Invoke(); drawing.Request(); };
            s.SizeChanged += (_, _) => Place();
        }
        preview.SizeChanged += (_, _) => Place();
        Children.Add(preview);
        Children.Add(lines);
        Children.Add(new Canvas { Children = { WidthStepper, DepthStepper } });
        drawing.Request();
        DetachedFromVisualTree += (_, _) => { drawing.Dispose(); preview.Show(null); };
    }

    async Task Draw()
    {
        if (RoomWidth is not { } width || RoomDepth is not { } depth) return;
        double w = Math.Min(width, Max), d = Math.Min(depth, Max);
        var size = preview.Bounds.Width > 0 ? preview.Bounds.Size : Expected;
        double ppu = Math.Max(4, Math.Min(size.Width / (w + AroundWidth), size.Height / (d + AroundDepth)) * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1));
        var path = Path.Combine(session.Project.Root, "build", "editor", "room-size.png");
        var ops = new JsonArray(
            Ops.Op("map.set", ("set", Ops.Of(("style", Ops.Of(("ppu", Math.Round(ppu, 2))))))),
            Ops.Op("building.add", ("name", PreviewName), ("size", new JsonArray(w, d))));
        var r = await Tools.Render(ops.ToJsonString(), "building", session.AumapPath, "--building", PreviewName, "--ops", "-", "--no-cache", "--out", path);
        if (drawing.Disposed || r.Output["rect"] is not JsonArray rect || r.Output["out"] == null) return;
        var v = rect.Select(x => (double)x!).ToArray();
        var range = new ViewRect(v[0], v[1], v[2], v[3]);
        using var stream = new MemoryStream(await File.ReadAllBytesAsync(path));
        if (drawing.Disposed) return;
        preview.Show(new PreviewScene(new Bitmap(stream), range, range, default, [], []));
        lines.Room = (w, d);
        Place();
    }

    /// <summary>寸法線と数の欄を、描いた部屋の下・右に合わせる</summary>
    void Place()
    {
        if (preview.Scene is not { } scene || lines.Room is not { } room) return;
        Point S(double x, double y) => preview.ToScreen(x, y) + new Point(preview.Margin.Left, preview.Margin.Top);
        var (a, b, c) = (S(0, 0), S(room.W, 0), S(room.W, room.D));
        double bottom = S(0, scene.Rect.Y0).Y + 24, right = S(scene.Rect.X1, 0).X + 32;   // 外壁の下と、数の欄が部屋に掛からない所
        lines.Set(a, b, c, bottom, right);
        Canvas.SetLeft(WidthStepper, (a.X + b.X - WidthStepper.Bounds.Width) / 2);
        Canvas.SetTop(WidthStepper, bottom - WidthStepper.Bounds.Height / 2);
        Canvas.SetLeft(DepthStepper, right - DepthStepper.Bounds.Width / 2);
        Canvas.SetTop(DepthStepper, (b.Y + c.Y - DepthStepper.Bounds.Height) / 2);
    }

    /// <summary>寸法線（部屋の角からの引き出し線と、端の印のある線）</summary>
    sealed class Dimensions : Control
    {
        public (double W, double D)? Room;
        Point a, b, c;
        double bottom, right;

        public void Set(Point southWest, Point southEast, Point northEast, double bottom, double right)
        {
            (a, b, c, this.bottom, this.right) = (southWest, southEast, northEast, bottom, right);
            InvalidateVisual();
        }

        public override void Render(DrawingContext ctx)
        {
            if (Room == null) return;
            const double End = 6;
            var (line, lead) = (new Pen(AppTheme.Dim), new Pen(AppTheme.Dim, 1, new DashStyle([3, 3], 0)));
            foreach (var corner in new[] { a, b })
            {
                ctx.DrawLine(lead, corner, new Point(corner.X, bottom + End));
                ctx.DrawLine(line, new Point(corner.X, bottom - End), new Point(corner.X, bottom + End));
            }
            ctx.DrawLine(line, new Point(a.X, bottom), new Point(b.X, bottom));
            foreach (var corner in new[] { b, c })
            {
                ctx.DrawLine(lead, corner, new Point(right + End, corner.Y));
                ctx.DrawLine(line, new Point(right - End, corner.Y), new Point(right + End, corner.Y));
            }
            ctx.DrawLine(line, new Point(right, b.Y), new Point(right, c.Y));
        }
    }
}

/// <summary>数の欄と、1 ずつ小さく（−）・大きく（＋）するボタン。縦に並べるなら、上が ＋</summary>
public sealed class SizeStepper : Border
{
    readonly TextBox box;

    public double? Value { get; private set; }
    public event Action? Changed;
    internal TextBox Box => box;

    public SizeStepper(double value, string tip, bool vertical = false)
    {
        Value = value;
        Background = AppTheme.Panel;
        CornerRadius = new CornerRadius(3);
        box = new TextBox { Text = PropertySheet.N(value), Width = 52, HorizontalContentAlignment = HorizontalAlignment.Center, MinHeight = 26, Padding = new Thickness(4, 3) };
        ToolTip.SetTip(box, tip);
        box.TextChanged += (_, _) =>
        {
            var typed = PropertySheet.TryNumber(box.Text ?? "", out var v) && v > 0 ? v : null;
            if (typed == Value) return;
            Value = typed;
            Changed?.Invoke();
        };
        var (up, down) = (Button(Icons.LinePlus, 1), Button(Icons.Minus, -1));
        Child = new StackPanel { Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal, Spacing = 2, Children = { vertical ? up : down, box, vertical ? down : up } };
    }

    Button Button(string icon, int delta)
    {
        var b = new Button
        {
            Content = Icons.Line(icon, 14), Padding = new Thickness(5), MinHeight = 26, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        b.Click += (_, _) => Step(delta);
        return b;
    }

    /// <summary>1 だけ変える（整数に寄せる: 5.5 から ＋ で 6、− で 5）</summary>
    internal void Step(int delta)
    {
        var v = Value ?? RoomSizeView.Min;
        box.Text = PropertySheet.N(Math.Clamp(delta > 0 ? Math.Floor(v) + 1 : Math.Ceiling(v) - 1, RoomSizeView.Min, RoomSizeView.Max));
    }
}
