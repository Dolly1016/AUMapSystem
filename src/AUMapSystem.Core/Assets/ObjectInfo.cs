using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>
/// 置いたオブジェクトの、決まった設定。アセットの既定値（layer・collider・shadow）を、置いたオブジェクトで上書きした物。
/// Collider・Shadow は基準点からの多角形（ワールド単位）。カスタムならオブジェクトの形（アセットの形は使わない）。
/// 置かないときと、アセットに形が無いときは null
/// </summary>
public sealed record ObjectInfo(PlacedObject Placed, AssetPack Pack, JsonObject Def, string Image, double Ppu, double PivotX, double PivotY,
    string Layer, bool Bake, List<(double X, double Y)>? Collider, List<(double X, double Y)>? Shadow)
{
    public bool FlipX => Placed.FlipX == true;
    /// <summary>前面マスクの画像（アセットの物ならパックの中、カスタムなら、パックが null でプロジェクトの中）。描く位置が前面の物は使わない</summary>
    public (AssetPack? Pack, string File)? FrontMask { get; init; }
    /// <summary>動き。動かない物は null（動く物は、背面でも焼き込まない）</summary>
    public ObjectAnimation? Animation { get; init; }
    public bool IsConsole => Placed.Console != null;
    /// <summary>煙などのパーティクルの設定。画像を 1 枚置く物なら null</summary>
    public ParticleSpec? Particles => ParticleSpec.Of(Def);
    /// <summary>絵の範囲（建物の座標系。x0, y0, x1, y1）。w・h は画像の画素</summary>
    public double[] Rect(int w, int h)
    {
        double x0 = Placed.At.X - PivotX * w / Ppu, y0 = Placed.At.Y - PivotY * h / Ppu;
        return new[] { x0, y0, x0 + w / Ppu, y0 + h / Ppu };
    }

    /// <summary>
    /// オブジェクトの決まった設定。アセットが無い・画像が無いときは null（diags があれば、そのわけを足す）。
    /// canvas は部屋の画像の範囲（建物の座標系。x0, y0, x1, y1）。無ければ焼き込まない
    /// </summary>
    public static ObjectInfo? Of(MapProject project, PlacedObject o, DiagnosticLog? diags = null, string file = "", string? ptr = null, double[]? canvas = null)
    {
        if ((o.Device == Devices.Vent ? Devices.Image(project.Map, o.Device) : o.Model?.Unfinished == true ? Unfinished(project, o) : project.AssetType("objects", o.Object)) is not { } def) return null;   // 参照の検査で知らせている
        var (pack, d) = def;
        var inner = d["image"]?.GetValue<string>();
        if (inner == null || pack.ImageSize(inner) == null)
        {
            diags?.Add(DiagnosticCode.ObjectImageInvalid, file, ptr + "/object", new { asset = Named.ObjectLabel(project, o), image = inner ?? UiText.T("ObjectsBuilder.Build.1"), error = inner == null ? UiText.T("ObjectsBuilder.Build.2") : UiText.T("ObjectsBuilder.Build.3") });
            return null;
        }
        var layer = o.Layer ?? d["layer"]?.GetValue<string>() ?? ObjectLayers.Just;
        if (!ObjectLayers.Known(layer)) layer = ObjectLayers.Just;   // 置いた方の誤りは参照の検査で知らせている
        List<(double, double)>? Shape(string key, string what, ObjectShapeSpec? spec)
        {
            switch (ObjectShapeUses.Of(spec))
            {
                case ObjectShapeUses.None: return null;
                case ObjectShapeUses.Custom:
                    if (spec!.Points is { Count: >= 3 } own) return own.Select(q => (q.X, q.Y)).ToList();
                    diags?.Add(DiagnosticCode.ObjectShapeInvalid, file, $"{ptr}/{key}/points", new { asset = o.Object, what });
                    return null;
            }
            if (d[key] is not JsonArray a) return null;
            try
            {
                var pts = a.Select(q => (o.FlipX == true ? -q![0].Number()!.Value : q![0].Number()!.Value, q[1].Number()!.Value)).ToList();
                if (pts.Count >= 3) return pts;
            }
            catch (Exception e) when (Faults.IsUnreadable(e)) { }   // 下で知らせる
            diags?.Add(DiagnosticCode.ObjectShapeInvalid, file, ptr + "/object", new { asset = o.Object, what });
            return null;
        }
        double ppu = d["ppu"] != null ? d["ppu"].Number()!.Value : 100.0;
        var pv = d["pivot"] as JsonArray;
        double pivotX = pv != null ? pv[0].Number()!.Value : 0.5;
        var info = new ObjectInfo(o, pack, d, inner, ppu, o.FlipX == true ? 1 - pivotX : pivotX, pv != null ? pv[1].Number()!.Value : 0.5, layer, false,
            Shape("collider", UiText.T("ObjectsBuilder.Shape.collider"), o.Collider), Shape("shadow", UiText.T("ObjectsBuilder.Shape.shadow"), o.Shadow));
        info = info with
        {
            FrontMask = info.Particles != null || layer == FrontMaskDepths.Of(o.FrontMask) ? null : (o.FrontMask?.Use ?? ObjectShapeUses.Asset) switch
            {
                ObjectShapeUses.Custom => o.FrontMask!.Image is { } own ? (null, own) : null,
                ObjectShapeUses.Asset => d["frontMask"]?.GetValue<string>() is { } usual ? (pack, usual) : null,
                _ => null,
            },
        };
        if (o.Device != Devices.Vent && info.Particles == null) info = info with { Animation = ObjectAnimation.Of(o, d) };
        if (o.Decontaminating == true || o.Parallax != null) return info with { Collider = null, Shadow = null };   // いつもは見えない物・カメラで位置が変わる物は、焼き込まず、通れる
        if (layer != ObjectLayers.Back || info.Animation != null || info.FrontMask != null || o.Console != null || o.Device != null || pack.IsGame || canvas == null) return info;   // ゲームの画像は、書き出す画像に入れない
        var (w, h) = pack.ImageSize(inner)!.Value;
        var rc = info.Rect(w, h);
        const double eps = 1e-6;
        bool inside = rc[0] >= canvas[0] - eps && rc[1] >= canvas[1] - eps && rc[2] <= canvas[2] + eps && rc[3] <= canvas[3] + eps;
        return inside ? info with { Bake = true } : info;
    }

    /// <summary>仕上げていない 3D モデルの、画像と基準点。形やコンソールの既定値は、前に仕上げたアセットの物を使う</summary>
    static (AssetPack Pack, JsonObject Def) Unfinished(MapProject project, PlacedObject o)
    {
        var def = (JsonObject?)project.AssetType("objects", o.Object)?.Def.DeepClone() ?? new JsonObject();
        foreach (var key in new[] { "frontMask", "animation" }) def.Remove(key);   // 前の画像に合わせた物
        (def["image"], def["ppu"]) = (o.Model!.Picture, ObjectModel.Ppu);
        def["pivot"] = new JsonArray(o.Model.Pivot?.X ?? 0.5, o.Model.Pivot?.Y ?? 0);
        return (AssetPack.OfProject(project.Files), def);
    }
}
