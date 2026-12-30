using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Draw;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using static AUMapSystem.Editor.Ops;

namespace AUMapSystem.Editor;

/// <summary>置いた 3D モデルのつまみ: 床の輪の上の丸で向き、画像の右上の角で大きさを変える</summary>
public sealed class ModelHandles(Func<double, double, Point> toScreen)
{
    /// <summary>向きの刻み（度）と、大きさの刻み（単位）。Alt を押している間は、細かく変えられる</summary>
    const double TurnStep = 1, FineTurnStep = 0.1, HeightStep = 0.01, FineHeightStep = 0.001;
    /// <summary>輪の大きさの下限（画面の画素）。小さな物でも、つまみが重ならないように</summary>
    const double MinRadius = 28;
    /// <summary>輪のつぶれ方の下限（真横から見るときも、つまめるように）</summary>
    const double MinSquash = 0.25;

    static JsonObject Pose(PlacedObject o, string key, double value) => Op("model.pose", ("object", o.Id), (key, value));

    static double Step(double value, KeyModifiers mods, double usual, double fine)
    {
        double step = mods.HasFlag(KeyModifiers.Alt) ? fine : usual;
        return Math.Round(Math.Round(value / step) * step, 3);
    }

    static double Squash(ObjectModel m) => Math.Max(m.Down ?? ObjectModel.UsualDown, MinSquash);

    Point Base(PlacedObject o) => toScreen(o.At.X, o.At.Y);

    static double Radius(Rect image) => Math.Max(image.Width / 2 + 10, MinRadius);

    /// <summary>向きのつまみ: 物の正面が向いている方の、輪の上</summary>
    Point TurnHandle(PlacedObject o, Rect image)
    {
        var (at, r, turn) = (Base(o), Radius(image), o.Model!.Turn * Math.PI / 180);
        return new(at.X - Math.Sin(turn) * r, at.Y + Math.Cos(turn) * r * Squash(o.Model));
    }

    public void Draw(DrawingContext ctx, PlacedObject o, Rect image)
    {
        var (at, r, handle) = (Base(o), Radius(image), TurnHandle(o, image));
        ctx.DrawEllipse(null, new Pen(AppTheme.Handle, 1.5, DashStyle.Dash), at, r, r * Squash(o.Model!));
        ctx.DrawLine(new Pen(AppTheme.Handle, 1.5), at, handle);
        ctx.DrawEllipse(Brushes.White, new Pen(AppTheme.Handle, 2), handle, 6, 6);
        EditHandles.Vertex(ctx, image.TopRight, false);
    }

    public ObjectGrab? Press(PlacedObject o, Rect image, Point screen)
    {
        var (at, model) = (Base(o), o.Model!);
        switch (EditHandles.Nearest([TurnHandle(o, image), image.TopRight], screen))
        {
            case 0:
                return new("model.turn.label", (q, mods) =>
                {
                    var p = toScreen(q.X, q.Y);
                    double turn = Math.Atan2(at.X - p.X, (p.Y - at.Y) / Squash(model)) * 180 / Math.PI;
                    return Pose(o, "turn", Step(turn, mods, TurnStep, FineTurnStep));
                });
            case 1:
                double start = Math.Max(1, EditHandles.Dist(at, image.TopRight));
                return new("model.height.label", (q, mods) =>
                {
                    double height = Step(model.Height * EditHandles.Dist(at, toScreen(q.X, q.Y)) / start, mods, HeightStep, FineHeightStep);
                    return Pose(o, "height", Math.Clamp(height, ObjectModel.MinHeight, ObjectModel.MaxHeight));
                });
            default: return null;
        }
    }
}

/// <summary>3D モデルを置くときの、ファイルの選び方</summary>
static class ModelFiles
{
    public static async Task<string?> Pick(IStorageProvider storage) =>
        (await storage.OpenFilePickerAsync(new FilePickerOpenOptions { FileTypeFilter = [new FilePickerFileType(UiText.T("model.title")) { Patterns = [.. PosedModel.Extensions.Select(e => "*" + e)] }] })).FirstOrDefault()?.TryGetLocalPath();
}
