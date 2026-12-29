using AUMapSystem.Core;

namespace AUMapSystem.Drawing;

/// <summary>スクリプトから使う、マップのアセット（画像と、壁のパターン）</summary>
/// <param name="wall">この部品が付く壁のパターン（g.pattern(null, …)）。WallFace.Pattern と同じ書き方</param>
public sealed class ScriptAssets(MapProject project, string? wall = null)
{
    readonly PatternLibrary library = new(project);

    /// <summary>画像などのファイル。file は、アセットのパックの中のパスか、「パック/パス」（マップに取り込んだ画像は local/…）</summary>
    public byte[]? Read(AssetPack own, string file) =>
        own.Read(file) ?? (file.IndexOf('/') is > 0 and var i && project.Packs.FirstOrDefault(p => Names.Same(p.Id, file[..i])) is { } pack ? pack.Read(file[(i + 1)..]) : null);

    /// <summary>長さ length・高さ height の壁面 1 枚の画像。横は、壁と同じ縮尺で繰り返す</summary>
    /// <param name="own">reference が、パックの中の名前（UID）だけのときに探すパック</param>
    /// <param name="start">左端の、パターンの横の位置</param>
    public Rgba8Image Pattern(string? reference, AssetPack? own, double length, double height, double scale, string lineColor, double lineWidth, double start = 0)
    {
        bool dark = reference == null && wall?.StartsWith(WallFace.Dark) == true;
        var name = reference ?? (dark ? wall![WallFace.Dark.Length..] : wall);
        if (string.IsNullOrEmpty(name)) throw new DiagnosticException(DiagnosticCode.PatternWallMissing);
        var image = Draw(library.Resolve(name, reference == null ? null : own), length, height, scale, lineColor, lineWidth, start);
        if (dark) for (int i = 0; i < image.Data.Length; i++) if (i % 4 != 3) image.Data[i] = (byte)Math.Round(image.Data[i] * WallFace.DarkLight);
        return image;
    }

    static Rgba8Image Draw(PatternSet p, double length, double height, double scale, string lineColor, double lineWidth, double start)
    {
        if (p.Script != null) return p.Script.Draw(0, 0, length, height, scale, new Dictionary<string, object?>
        {
            ["length"] = length, ["height"] = height, ["start"] = "side", ["end"] = "side", ["side"] = "pillar", ["openings"] = new List<object?>(),
        }, null, lineColor, lineWidth);
        int w = Math.Max(1, (int)Math.Ceiling(length * scale)), h = Math.Max(1, (int)Math.Ceiling(height * scale));
        double[] u = new double[w * h], v = new double[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) (u[y * w + x], v[y * w + x]) = ((start + (x + 0.5) / scale) * p.Across(height), p.Stretch == null ? Math.Min((y + 0.5) / scale / height, 0.9999) * p.Height : Math.Clamp(p.Row(1 - (y + 0.5) / scale / height, height), 0, p.Height - 1e-3));
        var colors = new float[w * h * 4];
        p.Compose(u, v, PatternSet.Weights(w * h, p.Default), colors);
        var image = new Rgba8Image(w, h);
        for (int i = 0; i < colors.Length; i++) image.Data[i] = (byte)Math.Clamp((int)Math.Round(colors[i] * 255), 0, 255);
        return image;
    }
}
