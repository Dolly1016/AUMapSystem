using AUMapSystem.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace AUMapSystem.Editor;

/// <summary>画面に出ている間だけ、動く画像の時刻を進めて描き直す</summary>
public sealed class AnimationTimer
{
    static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    readonly DispatcherTimer timer;

    public AnimationTimer(Action draw)
    {
        timer = new DispatcherTimer(TimeSpan.FromSeconds(1.0 / 30), DispatcherPriority.Background, (_, _) => draw());
        timer.Stop();
    }

    /// <summary>時刻（秒）。どの画面でも同じ</summary>
    public static double Now => clock.Elapsed.TotalSeconds;
    public bool Running { get => timer.IsEnabled; set { if (value) timer.Start(); else timer.Stop(); } }
}

/// <summary>オブジェクトのアセットのプレビュー: 動きを付けた姿を見せる</summary>
public sealed class AnimationPreview : Control
{
    readonly ObjectInfo info;
    readonly MotionClock? clock;
    readonly AnimationTimer timer;
    double[]? area;

    AnimationPreview(ObjectInfo info)
    {
        this.info = info;
        clock = info.Animation?.Clock(null, "");
        timer = new AnimationTimer(InvalidateVisual);
        ClipToBounds = true;
    }

    /// <summary>煙などが届く範囲（正方形）</summary>
    double[] ParticleReach()
    {
        double r = Enumerable.Range(0, 40).SelectMany(i => info.Particles!.At(ParticleSpec.StillTime + i * 0.05)).Select(p => Math.Max(Math.Abs(p.X), Math.Abs(p.Y)) + p.Size / 2).DefaultIfEmpty(1).Max();
        return [-r, -r, r, r];
    }

    /// <summary>動かないアセットなら null</summary>
    public static AnimationPreview? Of(AssetEntry e)
    {
        if (e.Def is not { } def || (string?)def["image"] is not { } image || e.Pack.ImageSize(image) == null || (ObjectAnimation.Of(new PlacedObject(), def) is var moves && moves == null && ParticleSpec.Of(def) == null)) return null;
        double N(System.Text.Json.Nodes.JsonNode? n, double usual) => n == null ? usual : double.Parse(n.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture);
        return new(new ObjectInfo(new PlacedObject(), e.Pack, def, image, N(def["ppu"], 100), N(def["pivot"]?[0], 0.5), N(def["pivot"]?[1], 0.5), ObjectLayers.Just, false, null, null) { Animation = moves });
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); timer.Running = true; }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); timer.Running = false; }

    /// <summary>動いてもはみ出さない範囲（左, 下, 右, 上）</summary>
    double[] Reach(double[] picture)
    {
        var (a, clock) = (info.Animation!, this.clock!);
        double loop = AnimationChannel.Loop(AnimationChannel.All.SelectMany(c => c.Of(a) ?? []));
        double[] all = [double.MaxValue, double.MaxValue, double.MinValue, double.MinValue];
        for (int i = 0; i < 400; i++)
        {
            double t = i * loop / 400, angle = MotionWave.Sum(clock.Angle, t) * Math.PI / 180, scale = clock.Scale.Length == 0 ? 1 : Math.Max(0, MotionWave.Sum(clock.Scale, t));
            double dx = MotionWave.Sum(clock.X, t), dy = MotionWave.Sum(clock.Y, t) + MotionWave.Sum(clock.Lift, t), cos = Math.Cos(angle) * scale, sin = Math.Sin(angle) * scale;
            foreach (var (x, y) in new[] { (picture[0], picture[1]), (picture[2], picture[1]), (picture[2], picture[3]), (picture[0], picture[3]) })
            {
                double px = x * cos - y * sin + dx, py = x * sin + y * cos + dy;
                all = [Math.Min(all[0], px), Math.Min(all[1], py), Math.Max(all[2], px), Math.Max(all[3], py)];
            }
        }
        double w = (a.Scatter?[0] ?? 0) / 2, h = (a.Scatter?[1] ?? 0) / 2;
        return [all[0] - w, all[1] - h, Math.Max(all[2] + w, all[0] - w + 0.01), Math.Max(all[3] + h, all[1] - h + 0.01)];
    }

    public override void Render(DrawingContext ctx)
    {
        var r = new Rect(Bounds.Size);
        ctx.FillRectangle(AppTheme.Document, r);
        if (ObjectHandles.Image(info) is not { } still) return;
        area ??= info.Particles != null ? ParticleReach() : Reach(info.Rect(still.PixelSize.Width, still.PixelSize.Height));
        double w = area[2] - area[0], h = area[3] - area[1], scale = Math.Min(r.Width / w, r.Height / h);
        double left = (r.Width - w * scale) / 2, top = (r.Height - h * scale) / 2;
        var handles = new ObjectHandles((x, y) => new Point(left + (x - area[0]) * scale, top + (area[3] - y) * scale));
        using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
            if (clock == null) handles.DrawParticles(ctx, info, AnimationTimer.Now);
            else handles.DrawMoving(ctx, info, clock.At(AnimationTimer.Now));
    }
}
