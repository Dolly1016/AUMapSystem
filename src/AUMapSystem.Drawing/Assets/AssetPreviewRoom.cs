using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Drawing;

/// <summary>プレビューの部屋の生成の結果（ワールドの座標は建物の座標と同じ。原点に置く）</summary>
/// <param name="Rect">画像の範囲（左・下・右・上）</param>
/// <param name="View">見せる範囲（ワールド。左・下・右・上）。無ければ部屋の全体</param>
/// <param name="Light">光源の初めの位置</param>
public sealed record PreviewRoom(LoadedBuilding Building, RoomBuildResult Result, Rgba8Image Image, double[] Rect, (double X0, double Y0, double X1, double Y1)? View, (double X, double Y) Light);

/// <summary>
/// アセットのプレビューの部屋: 6 × 4.5 の四角い部屋を、本番と同じ生成（RoomBuilder・RoomRenderer）で描く。
///   ドア  上の壁（横開き）か右の壁（縦開き）の真ん中に、そのドアを置く。見せるのはドアのまわりだけ
///   柱    部屋の真ん中に、その柱を 1 本置く。スクリプトの柱は、奥の壁の内側と、手前の壁の外側にも置く
///   窓    奥の壁の内側と、手前の壁の外側に付ける
///   柵・床の縁   左の手前の角だけが丸い小さな部屋の、奥の壁を除いた縁に付ける
///   スクリプトのパターン   床・内壁・外壁のうち、使える所に使う
/// 床・壁のパターンは、メモリの中で作る無地の物（PreviewPack）を使う
/// </summary>
public static class AssetPreviewRoom
{
    public const double Width = 6, Depth = 4.5;
    /// <summary>ドアのまわりの、見せる余白（部屋の中・外とも。外へ漏れる光が見える）</summary>
    public const double DoorViewMargin = 1.2;
    const string PreviewPackId = "aumapPreview";

    /// <summary>プレビューの部屋（作れなければ null。理由は diags）</summary>
    public static PreviewRoom? Of(AssetPack pack, AssetItem item, DiagnosticLog diags)
    {
        var reference = $"{pack.Id}/{item.Uid}";
        return item.Section switch
        {
            "doors" => Door(pack, reference, DoorKinds.Of(item.Def) == DoorKinds.Side, diags),
            "pillars" => Pillar(pack, reference, true, diags),
            WindowStyle.Section => Window(pack, item, reference, diags),
            "railings" => Terrace(pack, "railing", reference, diags),
            FloorRimStyle.Section => Terrace(pack, "floorRim", reference, diags),
            FrameStyle.Section => Frame(pack, reference, diags),
            "patterns" => Build(pack, _ => { }, diags, style: s =>
            {
                foreach (var (key, use) in new[] { ("floor", PatternUses.Floor), ("wall", PatternUses.InnerWall), ("exterior", PatternUses.OuterWall) })
                    if (PatternUses.Fits(PatternUses.Of(item.Def), use)) s["patterns"]![key] = reference;
            }),
            _ => throw new ArgumentException(item.Section, nameof(item)),
        };
    }

    static PreviewRoom? Pillar(AssetPack pack, string reference, bool scripted, DiagnosticLog diags)
    {
        double w = scripted ? 3 : Width, d = scripted ? 1.8 : Depth;
        var list = new JsonArray(new JsonObject { ["type"] = reference, ["at"] = new JsonArray(w / 2, d / 2) });
        if (scripted)
        {
            list.Add(new JsonObject { ["type"] = reference, ["edge"] = V(2), ["positions"] = new JsonArray(w / 4, w * 3 / 4) });
            list.Add(new JsonObject { ["type"] = reference, ["edge"] = V(0), ["positions"] = new JsonArray(w / 4, w * 3 / 4), ["side"] = PillarSides.Outside });
        }
        return Build(pack, b =>
        {
            b["interior"]!["pillars"] = list;
            if (scripted) b["outline"]!["vertices"] = new JsonArray(Vertex(0, 0, 0), Vertex(1, w, 0), Vertex(2, w, d), Vertex(3, 0, d));
        }, diags) is { } p ? scripted ? p with { View = (p.Rect[0], p.Rect[1], p.Rect[2], p.Rect[3]), Light = (w / 2, d / 3) } : p : null;
    }

    /// <summary>奥の壁の内側と、手前の壁の外側に付ける。光源は部屋の中なので、影が無くなる窓なら、外が見える</summary>
    static PreviewRoom? Window(AssetPack pack, AssetItem item, string reference, DiagnosticLog diags)
    {
        var style = WindowStyle.Of(item.Def);
        double w = Math.Max(3, style.Width + 1), d = 1.8;
        JsonObject On(int edge) => new() { ["edge"] = V(edge), ["at"] = w / 2, ["type"] = reference };
        return Build(pack, b =>
        {
            b["windows"] = new JsonArray(On(2), On(0));
            b["outline"]!["vertices"] = new JsonArray(Vertex(0, 0, 0), Vertex(1, w, 0), Vertex(2, w, d), Vertex(3, 0, d));
        }, diags, Math.Max(0.7, style.Bottom + style.Height)) is { } p ? p with { View = (p.Rect[0] - 0.3, p.Rect[1] - 0.3, p.Rect[2] + 0.3, p.Rect[3] + 0.3), Light = (w / 2, d / 3) } : null;
    }

    /// <summary>左右へ進む道の口と途中、上下へ進む道の途中と口に置く</summary>
    static PreviewRoom? Frame(AssetPack pack, string reference, DiagnosticLog diags)
    {
        const double W = 3.4, D = 2.4, A = 1.13, L = 1.9;   // 左右へ進む道の幅は A。上下へ進む道は、右の L から先
        List<FramePlace> places = [new(new(0.06, D - A), new(0.06, D), true), new(new(1.2, D - A), new(1.2, D), false), new(new(L, D - A - 0.12), new(W, D - A - 0.12), false), new(new(L, 0.09), new(W, 0.09), true)];
        return Build(pack, b => b["outline"]!["vertices"] = new JsonArray(Vertex(0, L, 0), Vertex(1, W, 0), Vertex(2, W, D), Vertex(3, 0, D), Vertex(4, 0, D - A), Vertex(5, L, D - A)), diags,
            frames: new(new CorridorFrames { Type = reference }, places)) is { } p ? p with { View = (p.Rect[0], p.Rect[1], p.Rect[2], p.Rect[3]), Light = (W * 0.75, D / 2) } : null;
    }

    static JsonObject Vertex(int i, double x, double y) => new() { ["id"] = V(i), ["at"] = new JsonArray(x, y) };

    /// <summary>奥だけに壁のある、小さな部屋の縁に付ける</summary>
    static PreviewRoom? Terrace(AssetPack pack, string key, string reference, DiagnosticLog diags)
    {
        const double W = 3, D = 1.8, R = 0.4, M = R * 0.2929;   // M は、四分円の真ん中の点の、角からの距離
        JsonObject Edge(JsonArray? arc = null)
        {
            var e = new JsonObject { ["wallKind"] = WallKinds.Open, [key] = new JsonObject { ["type"] = reference } };
            if (arc != null) e["curve"] = new JsonObject { ["arc"] = arc };
            return e;
        }
        JsonObject Vertex(int i, double x, double y, JsonObject? edge) { var v = AssetPreviewRoom.Vertex(i, x, y); if (edge != null) v["edge"] = edge; return v; }
        return Build(pack, b => b["outline"]!["vertices"] = new JsonArray(Vertex(0, R, 0, Edge()), Vertex(1, W, 0, Edge()), Vertex(2, W, D, null), Vertex(3, 0, D, Edge()), Vertex(4, 0, R, Edge(new JsonArray(M, M)))), diags) is { } p
            ? p with { View = (p.Rect[0] - 0.2, p.Rect[1] - 0.2, p.Rect[2] + 0.2, p.Rect[3] + 0.2), Light = (W / 2, D / 2) } : null;
    }

    static PreviewRoom? Door(AssetPack pack, string reference, bool side, DiagnosticLog diags)
    {
        var (edge, at) = side ? (V(1), Depth / 2) : (V(2), Width / 2);
        var door = new JsonObject { ["id"] = Uids.Derived(Uids.Door, "preview"), ["name"] = "door", ["edge"] = edge, ["at"] = at, ["type"] = reference };
        return Build(pack, b => b["doors"] = new JsonArray(door), diags, MapLayout.DoorHeight(pack.Type("doors", reference[(reference.IndexOf('/') + 1)..]))) is { } p ? FocusDoor(p) : null;
    }

    /// <summary>ドアの開口と、その上の壁に余白を付けた範囲だけを見せる。光源は、部屋の中のドアの少し手前</summary>
    static PreviewRoom FocusDoor(PreviewRoom p)
    {
        var o = p.Result.Output;
        if (o["doors"] is not JsonArray { Count: > 0 } doors || doors[0] is not JsonObject d) return p;
        double h = o["wallHeight"]?.GetValue<double>() ?? 0, t = o["wallThickness"]?.GetValue<double>() ?? 0;
        double cx = d["center"]![0]!.GetValue<double>(), cy = d["center"]![1]!.GetValue<double>();
        double o0 = d["opening"]![0]!.GetValue<double>(), o1 = d["opening"]![1]!.GetValue<double>();
        const double m = DoorViewMargin;
        return d["kind"]?.GetValue<string>() == "front"
            ? p with { View = (o0 - m, cy - m, o1 + m, cy + h + t + m), Light = ((o0 + o1) / 2 - 0.6, cy - 0.9) }     // 上の壁
            : p with { View = (cx - m, o0 - m, cx + t + m, o1 + h + m), Light = (cx - 0.9, (o0 + o1) / 2 - 0.4) };   // 右の壁
    }

    static string V(int i) => Uids.Derived(Uids.Vertex, "preview" + i);

    static PreviewRoom? Build(AssetPack pack, Action<JsonObject> place, DiagnosticLog diags, double height = 0.7, Action<JsonObject>? style = null, PlacedFrames? frames = null)
    {
        const string File = "preview.json";
        var json = new JsonObject
        {
            ["format"] = "aumap.building/3", ["id"] = Uids.Derived(Uids.Building, "preview"), ["name"] = "preview",
            ["outline"] = new JsonObject { ["vertices"] = new JsonArray(Vertex(0, 0, 0), Vertex(1, Width, 0), Vertex(2, Width, Depth), Vertex(3, 0, Depth)) },
            ["interior"] = new JsonObject(),
        };
        place(json);
        string Ref(string name) => $"{PreviewPackId}/{Uids.Derived(Uids.Asset, name)}";
        var look = new JsonObject
        {
            ["wall"] = new JsonObject { ["height"] = height, ["thickness"] = 0.3, ["kind"] = "shell" },
            ["patterns"] = new JsonObject { ["floor"] = Ref("floor"), ["wall"] = Ref("wall"), ["exterior"] = Ref("exterior") },
            ["colors"] = new JsonObject { ["cap"] = "#3B4A47", ["line"] = "#151B1B" },
        };
        style?.Invoke(look);
        try
        {
            var b = ModelJson.Read<Building>(json.ToJsonString()) with { Frames = frames };
            var placement = new BuildingPlacement { Id = b.Id, File = File, Position = new WorldPoint(0, 0) };
            var project = new MapProject
            {
                AumapPath = Path.Combine(Path.GetTempPath(), "aumap-asset-preview", "preview.aumap"),
                Files = new ProjectFiles(Path.Combine(Path.GetTempPath(), "aumap-asset-preview")),
                Map = new MapDocument { Id = "assetPreview", Style = ModelJson.Read<MapStyle>(look.ToJsonString()), Buildings = [placement] },
                Buildings = new Dictionary<string, LoadedBuilding> { [b.Id] = new(placement, b) },
                Packs = [Plain.Value, pack],
            };
            project = project.With(project.Map, project.Buildings, []);   // 建物の位置を決める
            var lb = project.Buildings[b.Id];
            if (RoomBuilder.Build(project, lb, diags) is not { } result) return null;
            if (RoomRenderer.Render(project, lb, result, new PatternLibrary(project), diags) is not { } plain) return null;
            var (image, rect) = RailingLayers.Over(project, lb, result, plain, ObjectsBuilder.LocalCanvas(result, lb), diags);
            return new PreviewRoom(lb, result, image, rect, null, (1.4, 1.2));
        }
        catch (Exception e) when (Faults.IsLibrary(e))
        {
            diags.Add(DiagnosticCode.BuildFailed, File, null, new { error = e.Message });
            return null;
        }
    }

    /// <summary>無地の床・内壁・外壁のパターンのパック（メモリの中だけ）</summary>
    static readonly Lazy<AssetPack> Plain = new(() =>
    {
        var files = new Dictionary<string, byte[]>
        {
            ["images/floor.png"] = Png.Encode(Tile((88, 92, 100), (78, 82, 90), 32)),
            ["images/wall.png"] = Png.Encode(Tile((120, 118, 112), (104, 102, 96), 16)),
            ["images/exterior.png"] = Png.Encode(Tile((70, 72, 78), (62, 64, 70), 16)),
        };
        JsonObject Pattern(string name, string use) => new() { ["name"] = name, ["use"] = use, ["image"] = $"images/{name}.png" };
        var manifest = new JsonObject
        {
            ["patterns"] = new JsonObject
            {
                [Uids.Derived(Uids.Asset, "floor")] = Pattern("floor", PatternUses.Floor),
                [Uids.Derived(Uids.Asset, "wall")] = Pattern("wall", PatternUses.InnerWall),
                [Uids.Derived(Uids.Asset, "exterior")] = Pattern("exterior", PatternUses.OuterWall),
            },
        };
        return AssetPack.Create(manifest, PreviewPackId, "1.0.0", files.Keys.ToList(), null, null) with { Reader = inner => files.GetValueOrDefault(inner), Key = PreviewPackId };
    });

    /// <summary>64 画素四方のパターン: 地の色に、step ごとの目地の線</summary>
    static Rgba8Image Tile((byte R, byte G, byte B) fill, (byte R, byte G, byte B) line, int step)
    {
        const int Size = 64;
        var px = new byte[Size * Size * 4];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                var c = x % step == 0 || y % step == 0 ? line : fill;
                int i = (y * Size + x) * 4;
                (px[i], px[i + 1], px[i + 2], px[i + 3]) = (c.R, c.G, c.B, 255);
            }
        return new Rgba8Image(Size, Size, px);
    }
}
