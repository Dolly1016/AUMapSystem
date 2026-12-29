using System.Runtime.InteropServices;
using AUMapSystem.Core;
using AUMapSystem.Imaging;
using AUMapSystem.Operations;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using static AUMapSystem.Editor.Ops;
using Point = Avalonia.Point;

namespace AUMapSystem.Editor;

/// <summary>ブラシの設定。Size はマスク画像の画素（直径）、Hardness・Opacity は 0〜1</summary>
public sealed record BrushSettings(double Size, double Hardness, double Opacity, bool Erase);

// ペイント: 選んだ調整レイヤーを、左ドラッグで塗る。塗っている間は画面の中だけで塗り、離したら maskLayer.paint の操作 1 つにする
public sealed partial class BuildingCanvas
{
    public BrushSettings PaintBrush { get; set; } = new(24, PaintMaskLayer.DefaultHardness, 1, false);

    /// <summary>塗るレイヤー（マスク画像の ID か、前面マスクの画像のファイルと、レイヤーの Key・名前）</summary>
    public (string Mask, int Key, string Name)? PaintLayer { get; private set; }

    /// <summary>塗っている途中</summary>
    public bool Painting => stroke != null;

    MaskStroke? stroke;
    readonly List<RoomPoint> strokePoints = new();
    WriteableBitmap? overlay;
    /// <summary>overlay に描いてある画素（変わった所だけを描き直すため）</summary>
    PixelTiles? overlayPixels;
    Point? cursor;

    /// <summary>塗るレイヤーの、今の中身と置き場所。Front は、前面マスクを塗る物</summary>
    sealed record PaintTarget(Mask? Mask, FrontMaskOwner? Front, MaskImage Image, MaskImage.Layer Layer, MaskPlacement Placement);

    PaintTarget? Target()
    {
        if (PaintLayer is not { } p) return null;
        if (Front(p.Mask) is { } owner)
            return edit.Image(p.Mask) is { } front && front.Find(p.Key) is { } marked && owner.Place(edit.Project, front.Width, front.Height) is { } place ? new(null, owner, front, marked, place) : null;
        if (B.Masks?.FirstOrDefault(m => Names.Same(m.Id, p.Mask)) is not { } mask || edit.Image(mask) is not { } image) return null;
        return image.Find(p.Key) is { } layer && MaskPlacement.Of(edit.Project, B, mask, image) is { } placement ? new(mask, null, image, layer, placement) : null;
    }

    FrontMaskOwner? Front(string file) => edit.FrontMasks.FirstOrDefault(o => Names.Same(o.Mask!.Custom!, file));

    public void SelectLayer(string? mask, MaskImage.Layer? layer)
    {
        stroke = null;
        PaintLayer = mask != null && layer != null ? (mask, layer.Key, layer.Name) : null;
        EndPickDepth();
        RefreshOverlay(true);
        SelectionChanged?.Invoke();   // 前面マスクなら、位置の欄を出す
    }

    /// <summary>読み直した建物に入れ替わる: 同じ名前のレイヤーに付け替える</summary>
    void FollowLayer(Building after)
    {
        stroke = null;
        if (PaintLayer is not { } p || Front(p.Mask) != null) return;
        var layers = after.Masks?.FirstOrDefault(m => Names.Same(m.Id, p.Mask)) is { } mask ? edit.Image(mask)?.Layers.Where(l => l.Adjusts && Names.Same(l.Name, p.Name)).ToList() : null;
        PaintLayer = (layers?.FirstOrDefault(l => l.Key == p.Key) ?? layers?.FirstOrDefault()) is { } layer ? (p.Mask, layer.Key, layer.Name) : null;
    }

    /// <summary>編集・取り消しの後: 無くなったレイヤーを外し、名前を合わせる</summary>
    void ValidateLayer()
    {
        if (PaintLayer is { } p) PaintLayer = Target() is { } t ? (p.Mask, p.Key, t.Layer.Name) : null;
        RefreshOverlay();
    }

    // ---------------------------------------------------------------- 塗る

    void PressPaint(RoomPoint at)
    {
        if (Target() is not { } t) { Message?.Invoke(UiText.T("BuildingCanvas.OnPointerPressed.1")); return; }
        strokePoints.Clear();
        stroke = new MaskStroke(t.Layer.Pixels, PaintMaskLayer.Brush(t.Placement, BrushLength(t.Placement), PaintBrush.Hardness, PaintBrush.Opacity, PaintBrush.Erase));
        Extend([at]);
    }

    /// <summary>ブラシの直径（建物の座標の長さ）。画面で塗るときも、操作に書く値を使う（同じ画素になる）</summary>
    double BrushLength(MaskPlacement placement) => Math.Round(PaintBrush.Size / placement.Ppu, 4);

    void Extend(IEnumerable<RoomPoint> points)
    {
        if (stroke == null || Target() is not { } t) return;
        foreach (var p in points)
        {
            var at = PointSnap.OnGrid(p.X, p.Y, true);
            if (strokePoints.Count > 0 && strokePoints[^1] == at) continue;
            strokePoints.Add(at);
            var (x, y) = t.Placement.Pixel(at);
            if (stroke.LineTo(x, y) is not { } r || overlay == null) continue;
            using var frame = overlay.Lock();
            for (int row = r.Y0 / PixelTiles.Size; row <= r.Y1 / PixelTiles.Size; row++)
                for (int c = r.X0 / PixelTiles.Size; c <= r.X1 / PixelTiles.Size; c++) DrawTile(frame, t.Image, c, row, stroke.Tile(c, row));
        }
        InvalidateVisual();
    }

    protected override void OnDragThrough(IReadOnlyList<Point> points, KeyModifiers mods)
    {
        cursor = points[^1];
        if (stroke != null) Extend(points.Select(ToWorld).Select(w => new RoomPoint(w.X, w.Y)));
        else base.OnDragThrough(points, mods);
    }

    void ReleasePaint()
    {
        var t = Target();
        stroke = null;
        if (t is not { } target) return;
        var r = PaintBrush;
        var op = Op(target.Front != null ? "frontMask.paint" : "maskLayer.paint", ("points", Value(strokePoints)), ("size", BrushLength(target.Placement)), ("hardness", r.Hardness), ("opacity", r.Opacity));
        if (target.Front is { } owner) op[owner.Selector.Key] = owner.Selector.Value;
        else (op["mask"], op["layer"]) = (target.Mask!.Id, LayerSelector(target.Image, target.Layer));
        if (r.Erase) op["erase"] = true;
        bool inside = strokePoints.Any(p => target.Placement.Pixel(p) is var (x, y) && x + r.Size / 2 >= 0 && y + r.Size / 2 >= 0 && x - r.Size / 2 < target.Image.Width && y - r.Size / 2 < target.Image.Height);
        if (!inside) edit.CancelPreview();                                    // 画像の外だけをなぞった（待たせている読み直しがあれば、続ける）
        else if (edit.Apply(target.Front is { } front ? UiText.T("frontMask.paint.label", new { name = front.Label(edit.Project) }) : UiText.T("BuildingEditSession.Label.1", new { name = target.Layer.Name }), op) == null) RefreshOverlay(true);
    }

    /// <summary>操作でレイヤーを指す書き方: 名前。同じ名前がほかにもあれば #番号</summary>
    public static string LayerSelector(MaskImage image, MaskImage.Layer layer)
    {
        var layers = image.Layers.Where(l => l.Adjusts).ToList();
        return layers.Count(l => Names.Same(l.Name, layer.Name)) == 1 ? layer.Name : "#" + layers.FindIndex(l => l.Key == layer.Key);
    }

    protected override void OnHover(Point screen, WorldPoint world)
    {
        if (Mode != EditorMode.Paint && !PickingDepth) return;
        cursor = screen;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (cursor == null) return;
        cursor = null;
        InvalidateVisual();
    }

    // ---------------------------------------------------------------- 塗った所を見せる

    /// <summary>塗った所の画像を、今のレイヤーに合わせる（変わった所だけ。all なら全部）</summary>
    void RefreshOverlay(bool all = false)
    {
        if (stroke != null) return;
        if (Mode != EditorMode.Paint || Target() is not { } t)
        {
            overlay?.Dispose();
            (overlay, overlayPixels) = (null, null);
            InvalidateVisual();
            return;
        }
        var now = t.Layer.Pixels;
        if (overlay == null || overlay.PixelSize.Width != now.Width || overlay.PixelSize.Height != now.Height)
        {
            overlay?.Dispose();
            overlay = new WriteableBitmap(new PixelSize(now.Width, now.Height), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Unpremul);
            all = true;
        }
        using (var frame = overlay.Lock())
            for (int r = 0; r < now.Rows; r++)
                for (int c = 0; c < now.Columns; c++)
                    if (all || overlayPixels == null || !ReferenceEquals(overlayPixels.Tile(c, r), now.Tile(c, r))) DrawTile(frame, t.Image, c, r, now.Tile(c, r));
        overlayPixels = now;
        InvalidateVisual();
    }

    /// <summary>レイヤーの不透明度（マスクの強さ）を濃さに、明るさを色にする（黒 = 青、白 = 黄）</summary>
    static void DrawTile(ILockedFramebuffer frame, MaskImage image, int c, int r, byte[]? tile)
    {
        const int Size = PixelTiles.Size;
        int w = Math.Min(Size, image.Width - c * Size), h = Math.Min(Size, image.Height - r * Size);
        var row = new byte[w * 4];
        for (int y = 0; y < h; y++)
        {
            if (tile != null)
                for (int x = 0; x < w; x++)
                {
                    int s = (y * Size + x) * 4, d = x * 4;
                    float b = (0.299f * tile[s] + 0.587f * tile[s + 1] + 0.114f * tile[s + 2]) / 255f;
                    row[d] = (byte)(40 + (255 - 40) * b);
                    row[d + 1] = (byte)(110 + (220 - 110) * b);
                    row[d + 2] = (byte)(255 + (50 - 255) * b);
                    row[d + 3] = (byte)(tile[s + 3] / 255f * 170);
                }
            Marshal.Copy(row, 0, frame.Address + (r * Size + y) * frame.RowBytes + c * Size * 4, row.Length);
        }
    }

    /// <summary>塗った所と、マスク画像の範囲（破線）</summary>
    void DrawPaint(DrawingContext ctx)
    {
        if (overlay == null || Target() is not { Placement: var p }) return;
        var rect = new Rect(ToScreen(p.Origin.X, p.Origin.Y + p.Height / p.Ppu), ToScreen(p.Origin.X + p.Width / p.Ppu, p.Origin.Y));
        using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
        using (ctx.PushTransform(p.FlipX ? Matrix.CreateTranslation(-rect.Center.X, 0) * Matrix.CreateScale(-1, 1) * Matrix.CreateTranslation(rect.Center.X, 0) : Matrix.Identity)) ctx.DrawImage(overlay, rect);
        ctx.DrawRectangle(null, new Pen(Color(255, 255, 255, 160), 1, DashStyle.Dash), rect);
    }

    void DrawBrush(DrawingContext ctx)
    {
        if (cursor is not { } c || Target() is not { } t) return;
        double r = PaintBrush.Size / 2 / t.Placement.Ppu * Scale;
        ctx.DrawEllipse(null, new Pen(Brushes.White, 1), c, r, r);
        ctx.DrawEllipse(null, new Pen(Brushes.Black, 1), c, r + 1, r + 1);
    }
}
