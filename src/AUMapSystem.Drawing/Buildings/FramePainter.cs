using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Geometry;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>通路の枠を、描いた床と奥の壁の上に描く。床に付いているので、いつもプレイヤーより奥になる</summary>
static class FramePainter
{
    /// <summary>床へはみ出す部品と、壁の上端の線のための余白</summary>
    const double Margin = 0.3;

    /// <param name="shown">枠の見える所（床と、奥の壁の壁面）</param>
    public static void Paint(Canvas cv, MapProject project, PlacedFrames frames, double wallHeight, G shown, ScriptAssets assets, string lineColor, double lineWidth, string file, DiagnosticLog diags)
    {
        if (project.Asset(FrameStyle.Section, frames.Frames.Type) is not { } asset) return;   // 参照の検査で知らせている
        foreach (var place in frames.Places)
        {
            try { One(cv, asset.Pack, asset.Item, place, frames.Frames.Values, wallHeight, shown, assets, lineColor, lineWidth); }
            catch (DiagnosticException e) { diags.Add(e, file, "/outline/frames/type"); return; }
        }
    }

    static void One(Canvas cv, AssetPack pack, AssetItem item, FramePlace f, Dictionary<string, JsonNode?>? values, double wallHeight, G shown, ScriptAssets assets, string lineColor, double lineWidth)
    {
        var def = item.Def;
        lineColor = ScriptProperties.LineColor(def) ?? lineColor;
        double length = f.Upright ? f.To.Y - f.From.Y : f.To.X - f.From.X;
        var area = new NetTopologySuite.Geometries.Envelope(f.From.X - Margin, f.To.X + Margin, f.From.Y - Margin, f.To.Y + Margin + (f.Upright ? wallHeight : 0));
        // 標準の描き方の値。スクリプトでも、同じ名前のプロパティは標準の描き方に効く
        var look = FrameStyle.Standard.Merge(FrameStyle.Standard.Known(ScriptProperties.Of(pack, FrameStyle.Section, def).Merge(def["values"] as JsonObject)), FrameStyle.Standard.Known(values));
        var standard = new ScriptFrame(f.From.X, f.From.Y, length, wallHeight, f.Upright, f.End, look, lineColor, lineWidth);
        Rgba8Image image;
        if (DrawingScript.Of(pack, def, $"{pack.Id}/{item.Name}") is { } script)
            image = script.Draw(area.MinX, area.MinY, area.MaxX, area.MaxY, cv.S, new Dictionary<string, object?>
            {
                ["path"] = new ScriptLine([(f.From.X, f.From.Y), (f.To.X, f.To.Y)]), ["length"] = length, ["height"] = wallHeight,
                ["upright"] = f.Upright, ["end"] = f.End, ["frame"] = standard,
            }, values, lineColor, lineWidth, assets, g => standard.Canvas = g);
        else
        {
            using var g = new ScriptCanvas(area.MinX, area.MinY, area.MaxX, area.MaxY, cv.S, pack.Read, lineColor, lineWidth);
            standard.Canvas = g;
            // 帯か柱に画像があれば、画像のある部品だけを描く
            var (strip, post) = (Picture(pack, def, "image"), Picture(pack, def, "postImage"));
            if (strip == null && post == null) standard.draw();
            double ppu = def["ppu"].Number() is > 0 and var n ? n : 100;
            if (strip != null)
            {
                double w = g.size(strip).height / ppu;
                void Draw(double x, double y) => g.Fill(g.rect(x, y - w / 2, length, w), g.texture(strip, g.size(strip).width / ppu, w, x, y - w / 2));
                if (f.Upright) g.Turned(f.From.X, f.From.Y, () => Draw(f.From.X, f.From.Y)); else Draw(f.From.X, f.From.Y);
            }
            if (post != null && f.Upright)
            {
                var (w, h) = (g.size(post).width / ppu, g.size(post).height / ppu);
                g.image(post, f.From.X - w / 2, f.To.Y + wallHeight - h, w, h);
            }
            image = g.Image();
        }
        Over(cv, cv.Mask(shown.Intersection(Shapes.Box(area.MinX, area.MinY, area.MaxX, area.MaxY))), image, area.MinX, area.MinY);
    }

    static string? Picture(AssetPack pack, JsonObject def, string key)
    {
        if (def[key] is not JsonValue v || !v.TryGetValue<string>(out var name) || name.Length == 0) return null;
        return pack.Read(name) != null ? name : throw new DiagnosticException(DiagnosticCode.AssetImageMissing, new { pack = pack.Id, image = name });
    }

    /// <summary>左下が (x0, y0) の画像を、画素 m に重ねる（隣の画素と、透明度を考えて混ぜる）</summary>
    static void Over(Canvas cv, PixelSet m, Rgba8Image im, double x0, double y0)
    {
        var o = new float[m.Count * 4];
        for (int k = 0; k < m.Count; k++)
        {
            int at = m.Index[k];
            double u = (cv.X(at % cv.W) - x0) * cv.S - 0.5, v = im.Height - (cv.Y(at / cv.W) - y0) * cv.S - 0.5;
            int ix = (int)Math.Floor(u), iy = (int)Math.Floor(v);
            for (int q = 0; q < 4; q++)
            {
                int px = ix + (q & 1), py = iy + (q >> 1);
                if (px < 0 || py < 0 || px >= im.Width || py >= im.Height) continue;
                float share = (float)(((q & 1) == 1 ? u - ix : 1 - (u - ix)) * (q >> 1 == 1 ? v - iy : 1 - (v - iy)));
                int s = (py * im.Width + px) * 4;
                float a = im.Data[s + 3] / 255f * share;
                for (int c = 0; c < 3; c++) o[k * 4 + c] += im.Data[s + c] / 255f * a;
                o[k * 4 + 3] += a;
            }
            float rest = 1 - o[k * 4 + 3];
            for (int c = 0; c < 4; c++) o[k * 4 + c] += cv.Rgba[at * 4 + c] * rest;
        }
        cv.Paint(m, o);
    }
}
