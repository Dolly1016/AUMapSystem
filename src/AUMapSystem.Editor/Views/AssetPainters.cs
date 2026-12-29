using System.Globalization;
using System.Text.Json.Nodes;
using AUMapSystem.Core;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AUMapSystem.Editor;

/// <summary>プレビューに描く物: アセットと、その画像（無ければ null）。後で描き直すときは Redraw</summary>
public sealed record AssetPicture(AssetEntry Asset, Bitmap? Image, Action Redraw);

/// <summary>アセットのプレビューの描き方。画像があれば縦横比を保って描き、無ければ種類の名前を出す。違う描き方をする種類は、継承した物を下の表に並べる</summary>
public class AssetPainter
{
    static readonly AssetPainter Usual = new();
    static readonly Dictionary<AssetKind, AssetPainter> Special = new()
    {
        [AssetKind.Pattern] = new PatternPainter(), [AssetKind.Door] = new DoorPainter(), [AssetKind.Window] = new WindowPainter(), [AssetKind.Pillar] = new PillarPainter(), [AssetKind.Theme] = new ThemePainter(),
        [AssetKind.ScatterBrush] = new MeshPainter(), [AssetKind.MeshStamp] = new MeshPainter(),
        [AssetKind.Railing] = new RoomOnlyPainter(), [AssetKind.FloorRim] = new RoomOnlyPainter(),
        [AssetKind.Sound] = new SoundPainter(), [AssetKind.Footstep] = new SoundPainter(), [AssetKind.Ambient] = new SoundPainter(),
    };
    public static AssetPainter Of(AssetKind kind) => Special.GetValueOrDefault(kind, Usual);

    /// <summary>欄に付ける小さな見本になるか</summary>
    public virtual bool HasSample => true;

    /// <summary>プレビューの画像（無ければ null）</summary>
    public virtual Bitmap? Image(AssetEntry e) => AssetImages.Get(e.Pack, e.PreviewImage);

    public virtual void Paint(DrawingContext ctx, Rect r, AssetPicture p)
    {
        if (p.Image != null) Tiles(ctx, r, p.Image, 1);
        else WithoutImage(ctx, r, p);
    }

    /// <summary>画像の無い物</summary>
    protected virtual void WithoutImage(DrawingContext ctx, Rect r, AssetPicture p)
    {
        var t = new FormattedText(p.Asset.Kind.Name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Yu Gothic UI"), 13, AppTheme.Dim);
        ctx.DrawText(t, new Point((r.Width - t.Width) / 2, (r.Height - t.Height) / 2));
    }

    /// <summary>縮めるときはなめらかに、大きく広げるときは画素のまま</summary>
    protected static IDisposable Smooth(DrawingContext ctx, double scale) =>
        ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = scale >= 2 ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality });

    /// <summary>画像を n × n に並べて、中央に収める</summary>
    protected static void Tiles(DrawingContext ctx, Rect r, Bitmap image, int n)
    {
        double w = image.PixelSize.Width * n, h = image.PixelSize.Height * n;
        double s = Math.Min(r.Width / w, r.Height / h);
        double dw = image.PixelSize.Width * s, dh = image.PixelSize.Height * s;
        double x0 = (r.Width - w * s) / 2, y0 = (r.Height - h * s) / 2;
        using (Smooth(ctx, s))
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    ctx.DrawImage(image, new Rect(x0 + x * dw, y0 + y * dh, dw, dh));
    }
}

/// <summary>
/// パターン: 2 × 2 に並べて、つながり方も見せる。壁は縦に繰り返さず、1 段を横に並べて幅いっぱいに。
/// バリエーションが 2 つまで・値が 3 つまでなら、値ごとの区画に分ける（区画の左上に値）
/// </summary>
sealed class PatternPainter : AssetPainter
{
    const int MaxDimensions = 2, MaxValues = 3;

    public override void Paint(DrawingContext ctx, Rect r, AssetPicture p)
    {
        if (Variations(ctx, r, p)) return;
        if (p.Image == null) WithoutImage(ctx, r, p);
        else if (PatternUses.IsWall(AssetCatalog.UseOf(p.Asset))) Wall(ctx, r, p.Image);
        else Tiles(ctx, r, p.Image, 2);
    }

    /// <summary>
    /// バリエーションの値ごとの区画（列 = 1 つ目、行 = 2 つ目の値）に、その値の画像を描く。パターンの継ぎ目は、面の全体で続く
    /// （同じ所で、値だけが変わる）。壁は縦に繰り返さず、1 行が画像 1 枚分の高さ。区画にしないパターンなら null
    /// </summary>
    internal static (List<string> Columns, List<string> Rows, Func<int, int, string?> Image)? VariationGrid(JsonObject? def)
    {
        if (PatternDims.Read(def) is not { Dims.Count: >= 1 and <= MaxDimensions } d || d.Dims.Any(x => x.Values.Count is 0 or > MaxValues) || d.Dims.All(x => x.Values.Count < 2)) return null;
        List<string> rows = d.Dims.Count > 1 ? d.Dims[1].Values : [""];
        bool Fits(PatternDims.Texture t, int i, string value) => t.At.ElementAtOrDefault(i) is not { } at || Names.Same(at, value);
        return (d.Dims[0].Values, rows, (c, r) => d.Textures.FirstOrDefault(t => Fits(t, 0, d.Dims[0].Values[c]) && (d.Dims.Count == 1 || Fits(t, 1, rows[r])))?.Image);
    }

    static bool Variations(DrawingContext ctx, Rect r, AssetPicture p)
    {
        if (VariationGrid(p.Asset.Def) is not var (columns, rows, image) || p.Image is not { } first) return false;
        const int Tiles = 4;                                  // 面の幅に並ぶ画像の枚数
        bool wall = PatternUses.IsWall(AssetCatalog.UseOf(p.Asset));
        double pw = first.PixelSize.Width, ph = first.PixelSize.Height, w = pw * Tiles, h = wall ? ph * rows.Count : w * rows.Count / columns.Count;
        double s = Math.Min(r.Width / w, r.Height / h);
        var area = new Rect((r.Width - w * s) / 2, (r.Height - h * s) / 2, w * s, h * s);
        double cw = area.Width / columns.Count, ch = area.Height / rows.Count;
        for (int k = 0; k < rows.Count; k++)
            for (int c = 0; c < columns.Count; c++)
            {
                if (AssetImages.Get(p.Asset.Pack, image(c, k)) is not { } bmp) continue;   // 当てはまる画像が無い区画は、地のまま
                var cell = new Rect(area.X + cw * c, area.Y + ch * k, cw, ch);
                using (ctx.PushClip(cell))
                using (Smooth(ctx, s))
                    for (double y = area.Y; y < cell.Bottom; y += ph * s)
                        for (double x = area.X; x < cell.Right; x += pw * s)
                            ctx.DrawImage(bmp, new Rect(x, y, pw * s, ph * s));
            }
        var line = new Pen(new SolidColorBrush(Color.FromArgb(160, 255, 255, 255)), 1, DashStyle.Dash);
        for (int c = 1; c < columns.Count; c++) ctx.DrawLine(line, new Point(area.X + cw * c, area.Y), new Point(area.X + cw * c, area.Bottom));
        for (int k = 1; k < rows.Count; k++) ctx.DrawLine(line, new Point(area.X, area.Y + ch * k), new Point(area.Right, area.Y + ch * k));
        if (cw < 50) return true;                             // 小さなタイルには、値の名前を出さない
        for (int k = 0; k < rows.Count; k++)
            for (int c = 0; c < columns.Count; c++)
            {
                var t = new FormattedText(rows[k] == "" ? columns[c] : $"{columns[c]} / {rows[k]}", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default,
                    Math.Clamp(Math.Min(cw, ch) / 9, 8, 12), Brushes.White) { MaxTextWidth = cw - 6, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
                var at = new Point(area.X + cw * c + 3, area.Y + ch * k + 3);
                ctx.FillRectangle(new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)), new Rect(at.X - 2, at.Y - 1, t.Width + 4, t.Height + 2));
                ctx.DrawText(t, at);
            }
        return true;
    }

    /// <summary>壁のパターン: 1 段だけ、継ぎ目を真ん中にして横に繰り返す（高さは 2 枚が横に入る大きさまで）</summary>
    static void Wall(DrawingContext ctx, Rect r, Bitmap bmp)
    {
        double pw = bmp.PixelSize.Width, ph = bmp.PixelSize.Height;
        double s = Math.Min(r.Height / ph, r.Width / (2 * pw));
        double dw = pw * s, dh = ph * s, y0 = (r.Height - dh) / 2;
        double x = r.Width / 2 - dw * Math.Ceiling(r.Width / 2 / dw);
        using (Smooth(ctx, s))
            for (; x < r.Width; x += dw)
                ctx.DrawImage(bmp, new Rect(x, y0, dw, dh));
    }
}

/// <summary>ドア: 画像が無ければ、ゲームのドアの閉じた画像</summary>
sealed class DoorPainter : AssetPainter
{
    public override Bitmap? Image(AssetEntry e) =>
        base.Image(e) ?? ((string?)e.Def?["template"] is { } part && GameData.Load().Door(part, null) is { } door ? AssetImages.File(door.Closed.Image) : null);
}

/// <summary>柵と床の縁: 部屋に置かないと形が決まらないので、見本は無い</summary>
sealed class RoomOnlyPainter : AssetPainter
{
    public override bool HasSample => false;
}

/// <summary>窓: 標準の描き方なら、枠とガラス</summary>
sealed class WindowPainter : AssetPainter
{
    protected override void WithoutImage(DrawingContext ctx, Rect r, AssetPicture p)
    {
        if (ScriptProperties.FileOf(p.Asset.Def) != null) { base.WithoutImage(ctx, r, p); return; }
        var style = WindowStyle.Of(p.Asset.Def);
        var look = WindowStyle.Standard.Merge(p.Asset.Def?["values"] as JsonObject);
        double V(string key) => double.Parse(look[key]!.ToJsonString(), CultureInfo.InvariantCulture);
        IBrush C(string key, double opacity = 1) => MapColor.TryParse((string?)look[key], out var c) ? new SolidColorBrush(Color.FromArgb((byte)(c[3] * 255 * opacity), (byte)(c[0] * 255), (byte)(c[1] * 255), (byte)(c[2] * 255))) : Brushes.Gray;
        double u = Math.Min(r.Width * 0.85 / style.Width, r.Height * 0.8 / style.Height);
        var outer = new Rect(r.Center.X - style.Width * u / 2, r.Center.Y - style.Height * u / 2, style.Width * u, style.Height * u);
        int n = Math.Max(1, (int)V("panes"));
        double border = V("border") * u, bar = V("bar") * u, each = (outer.Width - 2 * border - (n - 1) * bar) / n;
        ctx.DrawRectangle(C("frame"), new Pen(Brushes.Black, 1), outer);
        if (each > 0 && outer.Height > 2 * border)
            for (int i = 0; i < n; i++) ctx.DrawRectangle(C("glass"), null, new Rect(outer.X + border + i * (each + bar), outer.Y + border, each, outer.Height - 2 * border));
    }
}

/// <summary>柱: 形（円・矩形・多角形）</summary>
sealed class PillarPainter : AssetPainter
{
    protected override void WithoutImage(DrawingContext ctx, Rect r, AssetPicture p)
    {
        if (p.Asset.Def?["shape"] is not JsonObject shape) { base.WithoutImage(ctx, r, p); return; }
        // 柱の形（1 単位 = 短い辺の 0.8 倍）
        double u = Math.Min(r.Width, r.Height) * 0.8;
        var c = r.Center;
        var fill = new SolidColorBrush(Color.FromRgb(200, 190, 160)); var pen = new Pen(Brushes.Black, 1.5);
        if (shape["circle"] is { } cr) { double rad = cr.GetValue<double>() * u; ctx.DrawEllipse(fill, pen, c, rad, rad); }
        else if (shape["rect"] is JsonArray re && re.Count >= 2)
        {
            double w = re[0]!.GetValue<double>() * u, h = re[1]!.GetValue<double>() * u;
            ctx.DrawRectangle(fill, pen, new Rect(c.X - w / 2, c.Y - h / 2, w, h));
        }
        else if (shape["polygon"] is JsonArray pg && pg.Count >= 3)
        {
            var pts = pg.Select(q => new Point(c.X + q![0]!.GetValue<double>() * u, c.Y - q[1]!.GetValue<double>() * u)).ToList();
            ctx.DrawGeometry(fill, pen, new PolylineGeometry(pts, true));
        }
    }
}

/// <summary>
/// アセットテーマ: 斜めの線で分けた帯（国旗を斜めに倒した形）。建物は床・内壁・外壁のパターン、マップは壁の色・縁の色。決めていない値の帯は地のまま
/// </summary>
sealed class ThemePainter : AssetPainter
{
    /// <summary>帯の境目の傾き（縦 1 に対する横のずれ）</summary>
    const double Slant = 0.35;

    /// <summary>n 本の帯の i 本目（左から）の形: 左右の境目は、上が右へ、下が左へずれた斜めの線。端の帯は外へはみ出す（描くときに枠で切る）</summary>
    public static StreamGeometry ThemeBand(Rect r, int i, int n)
    {
        double d = r.Height * Slant / 2;
        double X(int k) => k <= 0 ? r.X - r.Width : k >= n ? r.Right + r.Width : r.X + r.Width * k / n;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(X(i) + d, r.Y), true);
            c.LineTo(new Point(X(i + 1) + d, r.Y));
            c.LineTo(new Point(X(i + 1) - d, r.Bottom));
            c.LineTo(new Point(X(i) - d, r.Bottom));
            c.EndFigure(true);
        }
        return g;
    }

    /// <summary>アセットテーマの帯</summary>
    public override void Paint(DrawingContext ctx, Rect r, AssetPicture p)
    {
        var def = p.Asset.Def;
        if (AssetThemes.TypeOf(def) == AssetThemes.Map)
        {
            var keys = AssetThemes.MapSlots;
            for (int i = 0; i < keys.Length; i++)
                if (def?[keys[i]]?.GetValue<string>() is { } hex && MapColor.TryParse(hex, out var c))
                    ctx.DrawGeometry(new SolidColorBrush(Color.FromRgb((byte)Math.Round(c[0] * 255), (byte)Math.Round(c[1] * 255), (byte)Math.Round(c[2] * 255))), null, ThemeBand(r, i, keys.Length));
            return;
        }
        // 建物: 床・内壁・外壁（テーマの値は同じアセットパックの UID）
        var slots = new[] { AssetThemes.Floor, AssetThemes.InnerWall, AssetThemes.OuterWall };
        for (int i = 0; i < slots.Length; i++)
        {
            if (def?[slots[i]]?.GetValue<string>() is not { } uid || p.Asset.Pack.Find("patterns", uid)?.Def is not { } pd) continue;
            if (AssetImages.Get(p.Asset.Pack, AssetKind.Pattern.Preview(p.Asset.Pack, pd)) is not { } bmp) continue;
            using (ctx.PushGeometryClip(ThemeBand(r, i, slots.Length)))
            {
                // 床は 2 段に並べる。壁は縦に繰り返さず、高さいっぱいの 1 段
                bool wall = slots[i] != AssetThemes.Floor;
                double s = wall ? r.Height / bmp.PixelSize.Height : r.Height / 2 / bmp.PixelSize.Height;
                double dw = bmp.PixelSize.Width * s, dh = bmp.PixelSize.Height * s;
                using (Smooth(ctx, s))
                    for (double y = r.Y; y < r.Bottom; y += dh)
                        for (double x = r.X; x < r.Right; x += dw)
                            ctx.DrawImage(bmp, new Rect(x, y, dw, dh));
            }
        }
    }
}

/// <summary>音の波形</summary>
sealed class SoundPainter : AssetPainter
{
    /// <summary>音の波形（左から右へ。真ん中の線から、上下に同じ幅）</summary>
    public override void Paint(DrawingContext ctx, Rect r, AssetPicture p)
    {
        if (SoundPlayer.Unavailable(p.Asset)) { UnavailableView.Draw(ctx, r); return; }
        if (SoundPlayer.Wave(p.Asset, p.Redraw) is not { } wave) return;
        double most = Math.Max(wave.Max(), 0.05), half = r.Height / 2 - 2;   // 小さい音も見えるように、一番大きい所を枠いっぱいに
        int n = Math.Clamp((int)(r.Width / 3), 1, wave.Length);
        for (int i = 0; i < n; i++)
        {
            double h = Math.Max(0.5, wave[(i * wave.Length / n)..((i + 1) * wave.Length / n)].Max() / most * half);
            ctx.FillRectangle(AppTheme.Accent, new Rect(i * r.Width / n, r.Center.Y - h, 2, 2 * h));
        }
    }
}

/// <summary>散布ブラシ・メッシュスタンプの面</summary>
sealed class MeshPainter : AssetPainter
{
    /// <summary>色を書かない塗りつぶし（散布の色で塗る物）を示す色</summary>
    public static readonly Color ScatterFill = Color.FromRgb(158, 158, 168);

    /// <summary>メッシュアセットの塗りつぶし（縁取りは、縁の線を形の内側だけに描く）</summary>
    public override void Paint(DrawingContext ctx, Rect r, AssetPicture p)
    {
        var faces = MeshAssets.Faces(p.Asset.Def).Where(f => f.Shape.Problem() == null).ToList();
        if (MeshAssets.Bounds(faces) is not { } b) return;
        double scale = Math.Min(r.Width * 0.8 / Math.Max(b.X1 - b.X0, 1e-6), r.Height * 0.8 / Math.Max(b.Y1 - b.Y0, 1e-6));
        foreach (var f in faces)
        {
            var points = ShapeEdits.Outline(f.Shape).Select(q => new Point(r.Center.X + (q.X - (b.X0 + b.X1) / 2) * scale, r.Center.Y - (q.Y - (b.Y0 + b.Y1) / 2) * scale)).ToList();
            var shape = new PolylineGeometry(points, true);
            var color = ColorEditor.Parse(f.Color) ?? ScatterFill;
            ctx.DrawGeometry(new SolidColorBrush(color), null, shape);
            if (f.Rim is not { } rim) continue;
            var edge = ColorEditor.Parse(rim.Color) ?? Color.FromRgb((byte)(color.R * 0.75), (byte)(color.G * 0.75), (byte)(color.B * 0.75));
            using (ctx.PushGeometryClip(shape))
                ctx.DrawGeometry(null, new Pen(new SolidColorBrush(edge), (rim.Width ?? RimSpec.DefaultWidth) * 2 * scale), shape);
        }
    }
}
