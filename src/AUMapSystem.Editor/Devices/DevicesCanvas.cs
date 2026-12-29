using AUMapSystem.Core;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using AUMapSystem.Imaging;
using Avalonia.Media.Imaging;

namespace AUMapSystem.Editor;

/// <summary>
/// 「ベント・サボタージュ・タスク」のビュー。ミニマップの画像の上に、ベントとつながり、選んだ物に使うコンソールを描く。
///   クリック               ベント・つながりを選ぶ
///   ベントからドラッグ     別のベントで離すと、つなぐ
/// </summary>
public sealed class DevicesCanvas : WorldCanvas, IDisposable
{
    const double Radius = 14, DragStart = 5, LineReach = 6;
    static readonly IBrush RoomName = new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), Ground = new SolidColorBrush(Color.FromRgb(20, 22, 26)), LinkColor = new SolidColorBrush(Color.FromRgb(120, 220, 150)), ConsoleFill = new SolidColorBrush(Color.FromRgb(235, 170, 60));

    /// <summary>ベントのアイコン（Skeld のベントの画像から作る）: ふだん・選んだとき・ポインターを重ねたとき</summary>
    static readonly Lazy<(Bitmap Usual, Bitmap Selected, Bitmap Over)> VentIcons = new(() =>
    {
        var source = Png.Decode(Devices.VentPng(VentStyles.Skeld));
        Bitmap Icon(byte r, byte g, byte b) { using var stream = new MemoryStream(Png.Encode(VentIcon.Make(source, (r, g, b)))); return new Bitmap(stream); }
        return (Icon(20, 22, 26), Icon(255, 255, 255), Icon(120, 220, 150));
    });

    readonly DevicesEdit edit;
    MapPicture? picture;
    IReadOnlyList<(string Name, WorldPoint At)> rooms = [];
    DeviceSelection? selected;
    PlacedVent? hover;
    /// <summary>つなぐドラッグ: 始めたベント、押した所、今の所</summary>
    (PlacedVent From, Point Pressed, Point Now)? drag;

    public bool Waiting => picture == null;
    public DeviceSelection? Selected { get => selected; set { selected = value; InvalidateVisual(); } }
    /// <summary>強調するコンソール（選んだサボタージュ・タスクの物）</summary>
    public IReadOnlyList<PlacedConsole> Consoles { get; set; } = [];
    internal bool MovesDevice => drag != null;

    public event Action<DeviceSelection?>? Picked;
    public event Action<string>? Message;

    public DevicesCanvas(DevicesEdit edit)
    {
        this.edit = edit;
        edit.Changed += InvalidateVisual;
    }

    /// <summary>names は、部屋の名前と中心</summary>
    public void Show(MapPicture next, IReadOnlyList<(string Name, WorldPoint At)> names)
    {
        picture?.Image.Dispose();
        (picture, rooms) = (next, names);
        InvalidateVisual();
    }

    public void Dispose()
    {
        picture?.Image.Dispose();
        picture = null;
    }

    public void FitAll() { if (picture is { Rect: var r }) Fit(r.X0, r.Y0, r.X1, r.Y1); }

    Point At(PlacedVent v) => ToScreen(v.At.X, v.At.Y);
    PlacedVent? Find(ObjectRef r) => edit.Vents.FirstOrDefault(v => v.Ref.Is(r));

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(Ground, new Rect(Bounds.Size));
        if (picture is not { } p) { AppLayout.DrawWaiting(ctx, Bounds.Size, UiText.T("MinimapEditorWindow.Render.1")); return; }
        ctx.DrawImage(p.Image, new Rect(ToScreen(p.Rect.X0, p.Rect.Y1), ToScreen(p.Rect.X1, p.Rect.Y0)));
        foreach (var r in rooms) Text(ctx, r.Name, ToScreen(r.At.X, r.At.Y), 14, RoomName, outline: false);
        foreach (var l in edit.Links)
            if (Find(l.From) is { } a && Find(l.To) is { } b)
            {
                bool on = selected?.Marks(l) == true;
                ctx.DrawLine(new Pen(Brushes.Black, on ? 7 : 5), At(a), At(b));
                ctx.DrawLine(new Pen(on ? Brushes.White : LinkColor, on ? 4 : 2.5), At(a), At(b));
            }
        if (drag is { } d && Moved(d.Pressed, d.Now)) ctx.DrawLine(new Pen(Brushes.White, 2.5, DashStyle.Dash), At(d.From), VentAt(d.Now) is { } to ? At(to) : d.Now);
        foreach (var c in Consoles)
        {
            var at = ToScreen(c.At.X, c.At.Y);
            ctx.DrawRectangle(ConsoleFill, new Pen(Brushes.Black, 1.5), new Rect(at.X - 7, at.Y - 7, 14, 14), 3, 3);
        }
        foreach (var v in edit.Vents)
        {
            var at = At(v);
            bool on = selected?.Marks(v) == true;
            var icon = on ? VentIcons.Value.Selected : hover?.Ref.Is(v.Ref) == true ? VentIcons.Value.Over : VentIcons.Value.Usual;
            double w = Radius * 2.7, h = w * icon.Size.Height / icon.Size.Width;
            using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality })) ctx.DrawImage(icon, new Rect(at.X - w / 2, at.Y - h / 2, w, h));
            if (on || hover?.Ref.Is(v.Ref) == true) Text(ctx, Named.ObjectLabel(edit.Project, v.Ref), at + new Point(0, -Radius * 2), 13, Brushes.White, bold: true);
        }
    }

    static bool Moved(Point a, Point b) => Point.Distance(a, b) >= DragStart;

    PlacedVent? VentAt(Point screen) => edit.Vents.Where(v => Point.Distance(At(v), screen) <= Radius * 1.5).MinBy(v => Point.Distance(At(v), screen));

    VentLink? LinkAt(Point screen) => edit.Links.FirstOrDefault(l => Find(l.From) is { } a && Find(l.To) is { } b && Distance(screen, At(a), At(b)) <= LineReach);

    static double Distance(Point p, Point a, Point b)
    {
        var ab = b - a;
        double length = ab.X * ab.X + ab.Y * ab.Y, t = length == 0 ? 0 : Math.Clamp(((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / length, 0, 1);
        return Point.Distance(p, a + ab * t);
    }

    protected override void OnHover(Point screen, WorldPoint world)
    {
        if (Waiting) return;
        var next = VentAt(screen);
        Cursor = next != null || LinkAt(screen) != null ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
        if (next?.Ref == hover?.Ref) return;
        hover = next;
        InvalidateVisual();
    }

    protected override void OnLeftPress(Point screen, WorldPoint world, KeyModifiers mods)
    {
        drag = null;
        if (Waiting) return;
        if (VentAt(screen) is { } v)
        {
            drag = (v, screen, screen);
            Picked?.Invoke(new DeviceSelection.Vent(v.Ref));
        }
        else Picked?.Invoke(LinkAt(screen) is { } l ? new DeviceSelection.Link(l.From, l.To) : null);
    }

    protected override void OnDrag(Point screen, WorldPoint world, KeyModifiers mods)
    {
        if (drag is not { } d) return;
        drag = d with { Now = screen };
        InvalidateVisual();
    }

    protected override void OnLeftRelease(Point screen, WorldPoint world)
    {
        if (drag is not { } d) return;
        drag = null;
        InvalidateVisual();
        if (!Moved(d.Pressed, screen) || VentAt(screen) is not { } to || to.Ref.Is(d.From.Ref)) return;
        if (edit.Link(d.From.Ref, to.Ref)) Message?.Invoke(UiText.T("vent.linked", new { from = Named.ObjectLabel(edit.Project, d.From.Ref), to = Named.ObjectLabel(edit.Project, to.Ref) }));
    }
}
