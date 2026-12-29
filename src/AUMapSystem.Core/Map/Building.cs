using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace AUMapSystem.Core;

// 建物（map/buildings/<ファイル名>.json）。DataModel.md の 5.2。
// プロパティの順が、書き出すときのキーの順。型に無い項目は Extra に持って書き戻す。
// 結び付け（接続・通路の端・ドアの辺など）は、いつも id（UID。Uids で作る）で行う。画面には表示名（name）を出す。

public sealed record Building
{
    public const string FormatName = "aumap.building/3";
    public string Format { get; init; } = FormatName;
    /// <summary>UID（b-…）。置き場所（.aumap の buildings[].id）・接続・通路の端はこれで指す</summary>
    public string Id { get; init; } = "";
    /// <summary>表示名（画面に出す。書かなければ UID）</summary>
    public string? Name { get; init; }
    /// <summary>建物のアセットテーマ（"パック/UID"）。書かなかった床・内壁・外壁のパターンと、足すドアの種類の既定。書かなければマップの style.themes.building</summary>
    public string? Theme { get; init; }
    public Outline Outline { get; init; } = new VertexOutline();
    public Walls? Walls { get; init; }
    public List<Door>? Doors { get; init; }
    /// <summary>壁に付ける窓</summary>
    public List<WallWindow>? Windows { get; init; }
    /// <summary>曲線の天井</summary>
    public List<WallCeiling>? Ceilings { get; init; }
    public Interior? Interior { get; init; }
    public List<Mask>? Masks { get; init; }
    /// <summary>カスタムレイヤー: 生成した画像の上に、最後に重ねるイラスト（PSD）。書き出しはエディタのペイント</summary>
    public Artwork? Artwork { get; init; }
    /// <summary>建物に置く物（小物・コンソール）。座標は建物の座標系</summary>
    public List<PlacedObject>? Objects { get; init; }
    public BuildingMinimap? Minimap { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
    /// <summary>通路の枠の、決まった場所（生成のときに LinkCorridors が付ける）</summary>
    [JsonIgnore] public PlacedFrames? Frames { get; init; }

    /// <summary>画面に出す名前（表示名。無ければ UID）</summary>
    [JsonIgnore] public string DisplayName => Name ?? Id;

    /// <summary>
    /// 書き出す前に整える: 名前が無く、どこからも指されていない頂点のうち、読んだときに UID が無かった物（Transient）は、UID を書かない
    /// </summary>
    public Building ForSave()
    {
        if (Outline.AsVertices() is not { } vo || !vo.Vertices.Any(v => v.Transient)) return this;
        var refs = VertexReferences.Ids(this);
        if (!vo.Vertices.Any(v => v.Transient && v.Name == null && !refs.Contains(Names.Normalize(v.Id)))) return this;
        return this with
        {
            Outline = vo with { Vertices = vo.Vertices.Select(v => v.Transient && v.Name == null && !refs.Contains(Names.Normalize(v.Id)) ? v with { Id = "" } : v).ToList() },
        };
    }
}

/// <summary>頂点を UID で指している所（ドアの辺・窓の辺・曲線の天井の区間・壁の影の区間・柱の区間・マスクの基準・外壁の上書きの辺）</summary>
public static class VertexReferences
{
    /// <summary>指されている頂点の UID（そろえた形）</summary>
    public static HashSet<string> Ids(Building b) => All(b).Select(x => Names.Normalize(x.Id)).ToHashSet();

    /// <summary>(頂点の UID, 指している所の JSON Pointer) をすべて</summary>
    public static IEnumerable<(string Id, string Pointer)> All(Building b)
    {
        for (int k = 0; k < (b.Doors?.Count ?? 0); k++) yield return (b.Doors![k].Edge, $"/doors/{k}/edge");
        for (int k = 0; k < (b.Windows?.Count ?? 0); k++) yield return (b.Windows![k].Edge ?? "", $"/windows/{k}/edge");
        for (int k = 0; k < (b.Ceilings?.Count ?? 0); k++)
        {
            yield return (b.Ceilings![k].Along.From, $"/ceilings/{k}/along/from");
            yield return (b.Ceilings![k].Along.To, $"/ceilings/{k}/along/to");
        }
        for (int k = 0; k < (b.Walls?.Shading?.Count ?? 0); k++)
        {
            var a = b.Walls!.Shading![k].Along;
            yield return (a.From, $"/walls/shading/{k}/along/from");
            yield return (a.To, $"/walls/shading/{k}/along/to");
        }
        for (int k = 0; k < (b.Interior?.Pillars?.Count ?? 0); k++)
        {
            var pillar = b.Interior!.Pillars![k];
            if (pillar.Edge is { } edge) yield return (edge, $"/interior/pillars/{k}/edge");
            if (pillar.Along is not { } al) continue;
            yield return (al.From, $"/interior/pillars/{k}/along/from");
            yield return (al.To, $"/interior/pillars/{k}/along/to");
        }
        for (int k = 0; k < (b.Masks?.Count ?? 0); k++) yield return (b.Masks![k].Anchor.Vertex, $"/masks/{k}/anchor/vertex");
        if (b.Artwork?.Anchor is { } aa) yield return (aa.Vertex, "/artwork/anchor/vertex");   // 古い形（今は at）
        if (b.Outline.AsVertices() is { } vo)
            for (int k = 0; k < (vo.WallOverrides?.Count ?? 0); k++) yield return (vo.WallOverrides![k].Edge, $"/outline/wallOverrides/{k}/edge");
    }
}

// ---------------------------------------------------------------- オブジェクト（装飾・コンソール）

/// <summary>
/// 建物に置くオブジェクト 1 つ。絵はアセットのオブジェクト（"パック/UID"。パックの objects か objects/ ディレクトリの画像）。
/// device を書くとゲームの装置（ベント）になる。
/// console を書くとタスクのコンソールになる（書いた項目が、アセットの console の既定値を上書きする。{} なら既定値のまま）。
/// 書かなければ装飾（アセットに当たり判定・影の形があれば、それも置く）
/// </summary>
public sealed record PlacedObject
{
    /// <summary>UID（o-…）。古いデータは名前のまま</summary>
    public string Id { get; init; } = "";
    /// <summary>表示名（書かなければアセットの名前）</summary>
    public string? Name { get; init; }
    /// <summary>オブジェクトの種類（"パック/UID"）</summary>
    public string? Object { get; init; }
    /// <summary>ゲームの装置（Devices）。ベントは画像もゲームの物なので、object を書かない。ほかの装置は object の画像を使う</summary>
    public string? Device { get; init; }
    /// <summary>調べる装置の設定（書かない項目は、アセットの device の値、種類の既定値）</summary>
    public DeviceSpec? DeviceSettings { get; init; }
    /// <summary>絵の基準点（アセットの pivot）を置く位置。建物の座標系</summary>
    public RoomPoint At { get; init; }
    /// <summary>画像を左右に反転する（アセットの当たり判定・影の形と、カメラが写す位置も。カスタムの形は、書いたまま使う）</summary>
    public bool? FlipX { get; init; }
    /// <summary>描く位置（ObjectLayers。書かなければアセットの layer、それも無ければ just）</summary>
    public string? Layer { get; init; }
    /// <summary>当たり判定（書かなければアセットの形）</summary>
    public ObjectShapeSpec? Collider { get; init; }
    /// <summary>影（書かなければアセットの形）</summary>
    public ObjectShapeSpec? Shadow { get; init; }
    /// <summary>前面マスク（書かなければアセットの物）</summary>
    public FrontMask? FrontMask { get; init; }
    /// <summary>動き（書いた項目だけが、アセットの物を上書きする）</summary>
    public ObjectAnimation? Animation { get; init; }
    /// <summary>除染中だけ表示する（同じ建物の、いちばん近い除染室）。当たり判定と影は持たない</summary>
    public bool? Decontaminating { get; init; }
    /// <summary>パララックス: カメラの動きに合わせてずらす割合（−1〜1）。屋外の「背景の後ろ」の物だけ。当たり判定と影は持たない</summary>
    public Offset? Parallax { get; init; }
    /// <summary>ここから鳴る環境音。離れると小さくなる</summary>
    public List<AmbientUse>? Ambients { get; init; }
    public ConsoleSpec? Console { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
}

/// <summary>
/// オブジェクトの当たり判定・影の形。use が asset（既定）ならアセットの形、custom なら points（基準点からの多角形。単位）、none なら置かない。
/// アセットの形に戻しても points は残す（もう一度カスタムにすると、その形に戻る）
/// </summary>
public sealed record ObjectShapeSpec
{
    public string? Use { get; init; }
    public List<RoomPoint>? Points { get; init; }
}

/// <summary>
/// 前面マスク: 画像のうち、塗った所だけを別の画像に分けて、depth の決めた z に描く（書かなければ前面 = いつもプレイヤーより手前）。
/// 前面に描く物どうしの前後は、ジャストと同じ（基準の y が小さい方が手前）。
/// use が asset（既定）ならアセットの frontMask、custom なら image、none なら使わない。柵のアセットは、マスクを持たない
/// </summary>
public sealed record FrontMask
{
    public string? Use { get; init; }
    /// <summary>マスク画像（PSD。プロジェクトの中のパス）。オブジェクトの物は、反転する前のオブジェクトの画像の全体に重ねる</summary>
    public string? Image { get; init; }
    /// <summary>柵のマスク画像の、左下の位置（建物の座標系）と、1 単位の画素数</summary>
    public RoomPoint? At { get; init; }
    public double? Ppu { get; init; }
    /// <summary>塗った所を描く位置（FrontMaskDepths。書かなければ前面）</summary>
    public string? Depth { get; init; }
    /// <summary>depth が at のときの、前後を決める y。柵は建物の座標、オブジェクトは基準点からのずれ（動かすと付いて行く）</summary>
    public double? Y { get; init; }

    /// <summary>使うマスク画像（カスタムのときだけ）</summary>
    [JsonIgnore] public string? Custom => Use == ObjectShapeUses.Custom ? Image : null;
}

/// <summary>当たり判定・影の形と、前面マスクの決め方</summary>
public static class ObjectShapeUses
{
    public const string Asset = "asset";
    public const string Custom = "custom";
    public const string None = "none";
    public static bool Known(string? v) => v is null or Asset or Custom or None;
    public static string Of(ObjectShapeSpec? s) => s?.Use ?? Asset;
}

/// <summary>前面マスクで塗った所を描く位置。前面・ジャストは、オブジェクトを描く位置と同じ意味</summary>
public static class FrontMaskDepths
{
    public const string Front = ObjectLayers.Front;
    public const string Just = ObjectLayers.Just;
    /// <summary>ジャストの微調整: 指定した y にある物として、プレイヤーと前後する（z = y / 1000）</summary>
    public const string At = "at";
    public static readonly string[] All = [Front, Just, At];
    public static bool Known(string? v) => v == null || All.Contains(v);
    public static string Of(FrontMask? m) => m?.Depth ?? Front;
}

/// <summary>オブジェクトを描く位置</summary>
public static class ObjectLayers
{
    /// <summary>背面: 部屋の画像と同じ所（いつもプレイヤーより奥）。装飾なら部屋の画像に焼き込める</summary>
    public const string Back = "back";
    /// <summary>ジャスト: z = y / 1000（y は基準点。プレイヤーと y で前後する）</summary>
    public const string Just = "just";
    /// <summary>前面: いつもプレイヤーより手前</summary>
    public const string Front = "front";
    /// <summary>背景の後ろ: 屋外の物だけ。どの背景よりも奥</summary>
    public const string Under = "under";
    public static bool Known(string? v) => v is null or Back or Just or Front or Under;
}

/// <summary>コンソールの設定（ゲームの Console コンポーネント）</summary>
public sealed record ConsoleSpec
{
    /// <summary>受け付けるタスクの種類（TaskTypes の名前）</summary>
    public List<string>? TaskTypes { get; init; }
    /// <summary>段階を限って受け付けるタスク（ゲームの ValidTasks）</summary>
    public List<ValidTaskSpec>? ValidTasks { get; init; }
    public int? ConsoleId { get; init; }
    /// <summary>部屋（建物の rooms[].id）。書かなければ、置いた位置の領域の部屋</summary>
    public string? Room { get; init; }
    public double? UsableDistance { get; init; }
    public bool? CheckWalls { get; init; }
    public bool? OnlyFromBelow { get; init; }
    public bool? OnlySameRoom { get; init; }
}

public sealed record ValidTaskSpec
{
    public string TaskType { get; init; } = "";
    /// <summary>[最初の段階, 最後の段階]（0 から）</summary>
    public int[] Steps { get; init; } = { 0, 0 };
}

// ---------------------------------------------------------------- 形（outline）

/// <summary>
/// 形。mode で中身が変わる: visible / floor は頂点の輪郭（VertexOutline）、link は通路（LinkOutline）。
/// 部屋か通路か、何につながるかは、ここに聞く。その種類だけが持つ値は AsVertices・AsLink で受け取る（型は調べない）
/// </summary>
[JsonConverter(typeof(OutlineConverter))]
public abstract record Outline
{
    public abstract string Mode { get; }
    /// <summary>部屋の建物か（置く位置・頂点・ドアを持ち、接続できる）。でなければ通路</summary>
    public abstract bool IsRoom { get; }
    /// <summary>通路の端（始めの 2 つが本線）。部屋の建物なら空</summary>
    public abstract IReadOnlyList<OutlineEnd> LinkedTo { get; }
    /// <summary>通路の本線の経由点（ワールド座標）。部屋の建物なら空</summary>
    public abstract IReadOnlyList<WorldPoint> Waypoints { get; }

    /// <summary>頂点の輪郭（通路なら null）</summary>
    public virtual VertexOutline? AsVertices() => null;
    /// <summary>通路（部屋の建物なら null）</summary>
    public virtual LinkOutline? AsLink() => null;
    /// <summary>頂点の輪郭。部屋の建物だと分かっている所で使う</summary>
    public VertexOutline NeedVertices() => AsVertices() ?? throw new InvalidOperationException($"outline.mode = {Mode}");
    /// <summary>通路。通路だと分かっている所で使う</summary>
    public LinkOutline NeedLink() => AsLink() ?? throw new InvalidOperationException($"outline.mode = {Mode}");

    /// <summary>JSON のプロパティを書く（{ } は OutlineConverter が書く）</summary>
    internal abstract void WriteProperties(Utf8JsonWriter w, JsonSerializerOptions o);
}

/// <summary>通路の端 1 つ: つなぐ建物と、決めてあればドア・近くの点。Pointer は、建物のファイルの中の場所</summary>
public sealed record OutlineEnd(string Pointer, string Building, string? Door, WorldPoint? At)
{
    public bool Uses(string building, string door) => Door != null && Names.Same(Building, building) && Names.Same(Door, door);
}

public sealed record VertexOutline : Outline
{
    /// <summary>visible（既定）か floor</summary>
    public string? ModeValue { get; init; }
    public override string Mode => ModeValue ?? "visible";
    public override bool IsRoom => true;
    public override VertexOutline? AsVertices() => this;
    public override IReadOnlyList<OutlineEnd> LinkedTo => [];
    public override IReadOnlyList<WorldPoint> Waypoints => [];
    public List<Vertex> Vertices { get; init; } = new();
    /// <summary>外壁の作りの上書き: 隣り合う 2 つの頂点の間の範囲を、別の作り（WallKinds）にする（後に書いた物が優先）</summary>
    public List<WallOverride>? WallOverrides { get; init; }
    /// <summary>外壁を描かない辺（埋め込み）のドアでも、開口の両脇の線（互いに向かい合う 2 本）を引く</summary>
    public bool? DoorSideLines { get; init; }
    /// <summary>壁の天井（上面）を、建物の画像とは別にもう一度描く（重ね描き）</summary>
    public WallTopOverlay? WallTopOverlay { get; init; }
    public Dictionary<string, JsonElement>? Extra { get; init; }

    internal override void WriteProperties(Utf8JsonWriter w, JsonSerializerOptions o)
    {
        w.WriteOptional("mode", ModeValue, o);
        w.WriteValue("vertices", Vertices, o);
        w.WriteOptional("wallOverrides", WallOverrides, o);
        w.WriteOptional("doorSideLines", DoorSideLines, o);
        w.WriteOptional("wallTopOverlay", WallTopOverlay, o);
        w.WriteExtra(Extra);
    }
}

/// <summary>
/// 壁の天井の重ね描き: 壁の天井（上面）だけを描いた画像を、建物の画像とは別に、z の所に置く
/// （z を書かなければ −1。プレイヤーや建物より手前）。当たり判定は持たない
/// </summary>
public sealed record WallTopOverlay
{
    public double? Z { get; init; }
    public const double DefaultZ = -1;
}

/// <summary>
/// 外壁の作りの上書き 1 つ。辺 edge（ドアと同じく、辺の始点の頂点の ID）の上の range = [始め, 終わり] の範囲を kind にする。
/// 範囲の端は、辺の始点を 0・終点を 1 とした割合か、その辺の上のドアの名前（ドアの中心の所。ドアを動かすと範囲も動く）。
/// 例: {"edge": "a", "range": [0, 0.25], "kind": "embedded"} は辺の始点 a に近い 1/4、{"edge": "a", "range": [0, "door1"]} は a からドア door1 の中心まで
/// </summary>
public sealed record WallOverride
{
    public string Edge { get; init; } = "";
    public RangePoint[] Range { get; init; } = { RangePoint.Of(0), RangePoint.Of(1) };
    public string Kind { get; init; } = "";
}

/// <summary>範囲の端: 割合（数。辺の始点が 0、終点が 1）かドアの名前（文字列）</summary>
[JsonConverter(typeof(RangePointConverter))]
public readonly record struct RangePoint(double? Fraction, string? Door)
{
    public static RangePoint Of(double f) => new(f, null);
    public static RangePoint OfDoor(string door) => new(null, door);
    public override string ToString() => Door ?? Fraction?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
}

/// <summary>範囲の上書きの、割合への直し方（検査と生成で同じ物を使う）</summary>
public static class WallOverrideRanges
{
    /// <summary>
    /// 範囲を、辺の始点を 0・終点を 1 とした割合 (t0, t1) に直す。Edge は辺の始点の頂点の番号。
    /// 直せなければ Error: "edge"（辺の頂点が無い）/ "door"（ドアがその辺に無い）/ "range"（0 ≤ 始め < 終わり ≤ 1 でない）。
    /// ドアの割合は、ドアの at（辺の始点からの距離）/ 辺の長さ（ドアの中心）
    /// </summary>
    public static (int Edge, double T0, double T1, string? Error) Resolve(VertexOutline vo, IReadOnlyList<Door>? doors, WallOverride ov)
    {
        int n = vo.Vertices.Count;
        int edge = vo.Vertices.FindIndex(v => Names.Same(v.Id, ov.Edge));
        if (edge < 0 || n < 2) return (-1, 0, 0, "edge");
        if (ov.Range.Length != 2) return (edge, 0, 0, "range");
        var a = vo.Vertices[edge].At; var c = vo.Vertices[(edge + 1) % n].At;
        double len = Math.Sqrt((c.X - a.X) * (c.X - a.X) + (c.Y - a.Y) * (c.Y - a.Y));
        double? Point(RangePoint p)
        {
            if (p.Fraction is { } f) return f;
            var d = doors?.FirstOrDefault(x => Names.Same(x.Id, p.Door ?? ""));
            if (d == null || !Names.Same(d.Edge, ov.Edge) || len < 1e-9) return null;
            return d.At / len;
        }
        double? t0 = Point(ov.Range[0]), t1 = Point(ov.Range[1]);
        if (t0 == null || t1 == null) return (edge, 0, 0, "door");
        if (t0 < 0 || t1 > 1 || t0 >= t1) return (edge, t0.Value, t1.Value, "range");
        return (edge, t0.Value, t1.Value, null);
    }
}

/// <summary>
/// 通路。つなぐ相手だけを持つ。形・ドアの無い開口は、生成のときに LinkCorridors が作る（部屋を動かすと、付いてくる）。
/// ends の始めの 2 つが本線、3 つ目からは本線への枝
/// </summary>
public sealed record LinkOutline : Outline
{
    public override string Mode => "link";
    public override bool IsRoom => false;
    public override LinkOutline? AsLink() => this;
    public override IReadOnlyList<OutlineEnd> LinkedTo => Ends.Select((e, i) => new OutlineEnd($"/outline/ends/{i}", e.Building, e.Door, e.At)).ToList();
    public override IReadOnlyList<WorldPoint> Waypoints => Via ?? [];
    public List<LinkEnd> Ends { get; init; } = new();
    /// <summary>本線が通る点（ワールド座標）</summary>
    public List<WorldPoint>? Via { get; init; }
    public double? Width { get; init; }
    /// <summary>曲がり角: square（既定）/ bevel（斜め）/ round（丸）</summary>
    public string? Corner { get; init; }
    public double? CornerSize { get; init; }
    public CorridorFrames? Frames { get; init; }

    internal override void WriteProperties(Utf8JsonWriter w, JsonSerializerOptions o)
    {
        w.WriteString("mode", Mode);
        w.WriteValue("ends", Ends, o);
        w.WriteOptional("via", Via, o);
        w.WriteOptional("width", Width, o);
        w.WriteOptional("corner", Corner, o);
        w.WriteOptional("cornerSize", CornerSize, o);
        w.WriteOptional("frames", Frames, o);
    }
}

/// <summary>通路の端: 建物。door を書けばそのドア、at を書けばその点に近い壁、どちらも無ければ自動</summary>
public sealed record LinkEnd
{
    public string Building { get; init; } = "";
    public string? Door { get; init; }
    public WorldPoint? At { get; init; }
    /// <summary>この端の開口と、そこから延びる道の幅（書かなければ、通路の幅）。ドアにつなぐ端では使わない</summary>
    public double? Width { get; init; }
    /// <summary>部屋の南の壁の開口で、部屋の床が外へ続く長さ（書かなければ、壁の高さ + 厚さ）。通路の床は、その先から始まる</summary>
    public double? Reach { get; init; }
}

public sealed record DoorRef
{
    public string Building { get; init; } = "";
    public string Door { get; init; } = "";
}

/// <summary>
/// 頂点。edge は、この頂点から次の頂点への辺の性質。
/// id（UID。v-…）と name（表示名）は任意: 名前を付けた頂点と、ほかから指されている頂点だけが UID を持つ。
/// 読んだときに UID が無かった頂点には、仮の UID を付けて Transient にする（名前を付けるか、ほかから指されたら、その UID を書く）
/// </summary>
[JsonConverter(typeof(VertexConverter))]
public sealed record Vertex
{
    public string Id { get; init; } = "";
    /// <summary>表示名（名前付きの頂点）</summary>
    public string? Name { get; init; }
    public RoomPoint At { get; init; }
    public EdgeProps? Edge { get; init; }
    /// <summary>読んだときに UID が無かった（仮の UID）。書くときは、名前か参照が無ければ UID を書かない</summary>
    [JsonIgnore] public bool Transient { get; init; }
}

public sealed record EdgeProps
{
    public Curve? Curve { get; init; }
    public double? WallHeight { get; init; }
    /// <summary>この辺の壁の作り（WallKinds）。書かなければ建物の walls.kind、マップの style.wall.kind</summary>
    public string? WallKind { get; init; }
    /// <summary>この辺の壁の厚さ。書かなければ建物の walls.thickness、マップの style.wall.thickness</summary>
    public double? WallThickness { get; init; }
    /// <summary>この辺の壁面の描き方（WallFaces）。書かなければ、部屋の中に見える壁面は内壁、外に見える壁面は外壁</summary>
    public string? WallFace { get; init; }
    /// <summary>壁なし（open）の辺に立てる柵。同じ柵の辺が続く所は 1 本につながる</summary>
    public Railing? Railing { get; init; }
    /// <summary>壁なし（open）の辺の、床の縁</summary>
    public FloorRim? FloorRim { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
}

/// <summary>壁なしの辺の、床の縁（突き出した床の周りの低い縁と、手前の側面）</summary>
public sealed record FloorRim
{
    /// <summary>床の縁のアセット（"パック/UID"。節は floorRims）。書かなければ、縁と側面を 1 色で塗る</summary>
    public string? Type { get; init; }
    /// <summary>床の外へ付ける縁の幅（書かなければアセットの値。それも無ければ縁なし）</summary>
    public double? Width { get; init; }
    /// <summary>手前に見える側面の高さ（書かなければアセットの値。それも無ければ側面なし）</summary>
    public double? Height { get; init; }
    /// <summary>縁の色（"#RRGGBB"。書かなければアセットの値。それも無ければ建物の壁の色）</summary>
    public string? Color { get; init; }
    /// <summary>スクリプトのプロパティの値（アセットの values に重ねる）</summary>
    public Dictionary<string, System.Text.Json.Nodes.JsonNode?>? Values { get; init; }
}

/// <summary>床の縁の、使う値（辺に書いた値 → アセットの値の順に決める）</summary>
/// <param name="Color">書いていなければ null（建物の壁の色）</param>
public sealed record FloorRimStyle(double Width, double Height, string? Color)
{
    /// <summary>アセットの節</summary>
    public const string Section = "floorRims";

    public static FloorRimStyle Of(MapProject project, FloorRim rim)
    {
        var def = project.Asset(Section, rim.Type)?.Item.Def;
        return new(rim.Width ?? def?["width"].Number() ?? 0, rim.Height ?? def?["height"].Number() ?? 0, rim.Color ?? def?["color"].Text());
    }
}

/// <summary>辺の曲線。bezier / arc / circle のどれか 1 つ</summary>
public sealed record Curve
{
    /// <summary>ベジエ曲線の制御点（辺の両端の間）</summary>
    public List<RoomPoint>? Bezier { get; init; }
    /// <summary>3 点を通る円弧の、間の点</summary>
    public RoomPoint? Arc { get; init; }
    public CircleCurve? Circle { get; init; }
}

public sealed record CircleCurve
{
    /// <summary>辺を弦とする円の何割（0〜1）</summary>
    public double Fraction { get; init; }
    /// <summary>out（既定。外へ膨らむ）/ in</summary>
    public string? Bulge { get; init; }
    public bool? Divider { get; init; }
}

// ---------------------------------------------------------------- 壁

/// <summary>外周の壁</summary>
public sealed record Walls
{
    public double? Height { get; init; }
    public double? Thickness { get; init; }
    /// <summary>この建物の壁の作りの標準（WallKinds）。書かなければマップの style.wall.kind</summary>
    public string? Kind { get; init; }
    /// <summary>この建物の壁の色（"#RRGGBB"。試作）。書かなければマップの style.colors.cap</summary>
    public string? Color { get; init; }
    public string? Pattern { get; init; }
    /// <summary>外壁のパターン。null なら外壁を描かない。書かなければスタイルの既定</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Maybe<string> Exterior { get; init; }
    public List<WallShadingLayer>? Shading { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
}

public sealed record VertexSpan
{
    public string From { get; init; } = "";
    public string To { get; init; } = "";
}

public sealed record WallShadingLayer
{
    public VertexSpan Along { get; init; } = new();
    /// <summary>上書きする {次元: 値}</summary>
    public Dictionary<string, string> Set { get; init; } = new();
    public double Blend { get; init; } = 1;
    public ShadingProfile Profile { get; init; } = new();
}

public sealed record ShadingProfile
{
    /// <summary>[区間の中の位置 0〜1, 上からの深さ 0〜1]</summary>
    public List<double[]> Points { get; init; } = new();
    public string? Interpolation { get; init; }
}

// ---------------------------------------------------------------- ドア

/// <summary>外壁のドアと、領域の境界のドアの、どちらにもある値</summary>
public interface IDoor
{
    string Id { get; }
    string? Name { get; }
    double At { get; }
    string Type { get; }
    bool? Functional { get; }
    string? Mechanism { get; }
    double? Distance { get; }
    string? Opening { get; }
    double? CloseSeconds { get; }
    string? Room { get; }
    string DisplayName { get; }
}

public sealed record Door : IDoor
{
    /// <summary>UID（d-…）。接続・通路の端・外壁の上書きの範囲はこれで指す</summary>
    public string Id { get; init; } = "";
    /// <summary>表示名</summary>
    public string? Name { get; init; }
    /// <summary>辺の始点の頂点の UID</summary>
    public string Edge { get; init; } = "";
    /// <summary>辺の始点からドアの中心まで</summary>
    public double At { get; init; }
    public string Type { get; init; } = "";
    /// <summary>ドアの無い通行口。壁を抜いて通れるようにするだけで、ドアは置かない（type は書かない）</summary>
    public bool? Doorless { get; init; }
    /// <summary>通行口の幅と、敷居のパターン（"パック/UID"）。ドアでは使わない</summary>
    public double? Width { get; init; }
    public string? Threshold { get; init; }
    /// <summary>機能的なドア: false なら開け閉めしない、開いたドアの絵だけを置く（書かなければ true）</summary>
    public bool? Functional { get; init; }
    /// <summary>仕組み（DoorMechanisms。書かなければドアサボタージュで閉まる）</summary>
    public string? Mechanism { get; init; }
    /// <summary>近づくと開くドアの、反応する距離</summary>
    public double? Distance { get; init; }
    /// <summary>ドアサボタージュで閉めたときのタイプ（DoorOpenings。書かなければ部屋の設定）</summary>
    public string? Opening { get; init; }
    /// <summary>封鎖時間（秒。書かなければ部屋の設定）</summary>
    public double? CloseSeconds { get; init; }
    /// <summary>このドアを閉める部屋（マップの rooms[] の UID。書かなければ、ドアの内側の領域の部屋）</summary>
    public string? Room { get; init; }
    public JsonObject? Override { get; init; }
    /// <summary>通路につなぐ開口で、床が外へ続く長さ（生成のときに、通路の端の reach から決まる）</summary>
    [JsonIgnore] public double? Reach { get; init; }

    [JsonIgnore] public string DisplayName => Name ?? Id;
}

// ---------------------------------------------------------------- 中

public sealed record Interior
{
    public List<Partition>? Partitions { get; init; }
    public Regions? Regions { get; init; }
    public List<Pillar>? Pillars { get; init; }
}

public sealed record Partition
{
    public List<RoomPoint> Points { get; init; } = new();
    /// <summary>曲線の境界（試作）。書けば points の代わりに、この点を滑らかに通る（corner の点は角）</summary>
    public List<CurvePoint>? Curve { get; init; }
    /// <summary>null なら壁の無い境界</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Maybe<PartitionWall> Wall { get; init; }
    /// <summary>通行口（壁を抜いて通れるようにする所。ドアは置かない）</summary>
    public List<Passage>? Passages { get; init; }
    /// <summary>ドア（厚い壁にだけ置ける）</summary>
    public List<PartitionDoor>? Doors { get; init; }
    /// <summary>境界の壁に付ける窓（edge は書かない。位置は、境界の折れ線の始めから）</summary>
    public List<WallWindow>? Windows { get; init; }
    /// <summary>境界に立てる柵（試作。壁の無い境界に）</summary>
    public Railing? Railing { get; init; }
    /// <summary>見通し（書かなければ、床の段だけが決める）</summary>
    public PartitionSight? Sight { get; init; }
}

/// <summary>柵（試作）: 境界の線に沿って、支柱と手すりを立てる</summary>
public sealed record Railing
{
    /// <summary>柵のアセット（"パック/UID"。節は railings）</summary>
    public string Type { get; init; } = "";
    /// <summary>高さ・支柱の間隔（書かなければアセットの値）</summary>
    public double? Height { get; init; }
    public double? Spacing { get; init; }
    /// <summary>柵のスクリプトに渡す値（アセットの values に重ねる）</summary>
    public Dictionary<string, System.Text.Json.Nodes.JsonNode?>? Values { get; init; }
    /// <summary>生成した画像の代わりに使う画像（書き出した柵のレイヤーを、外部ツールで直した物）。レイヤーの番号 → 画像</summary>
    public Dictionary<string, RailingImage>? Images { get; init; }
    /// <summary>前面マスク。ひと続きの柵の辺は、同じ物を持つ</summary>
    public FrontMask? FrontMask { get; init; }
}

/// <summary>柵のレイヤーの差し替え: 画像（プロジェクトの中のパス）と、左下の位置（建物の座標系）</summary>
public sealed record RailingImage
{
    public string Image { get; init; } = "";
    public RoomPoint At { get; init; }
    public double? Ppu { get; init; }
}

/// <summary>領域の境界のドア: 境界の折れ線の始めから At の所を中心に、ドアの種類の幅だけ壁を抜いてドアを置く</summary>
public sealed record PartitionDoor : IDoor
{
    /// <summary>UID（d-…。建物のドアと重ならない）</summary>
    public string Id { get; init; } = "";
    public string? Name { get; init; }
    /// <summary>境界の折れ線の始めからドアの中心まで</summary>
    public double At { get; init; }
    public string Type { get; init; } = "";
    /// <summary>機能的なドア: false なら開いたドアの絵だけを置く（書かなければ true）</summary>
    public bool? Functional { get; init; }
    /// <summary>仕組み（DoorMechanisms。書かなければドアサボタージュで閉まる）</summary>
    public string? Mechanism { get; init; }
    /// <summary>近づくと開くドアの、反応する距離</summary>
    public double? Distance { get; init; }
    /// <summary>ドアサボタージュで閉めたときのタイプ（書かなければ部屋の設定）</summary>
    public string? Opening { get; init; }
    /// <summary>封鎖時間（秒。書かなければ部屋の設定）</summary>
    public double? CloseSeconds { get; init; }
    /// <summary>このドアを閉める部屋（書かなければ、境界の南・西の領域の部屋）</summary>
    public string? Room { get; init; }

    [JsonIgnore] public string DisplayName => Name ?? Id;
}

/// <summary>領域の境界の壁の厚さ</summary>
public static class PartitionWallKinds
{
    /// <summary>薄い壁（thickness。既定 0.1）</summary>
    public const string Thin = "thin";
    /// <summary>厚い壁（建物の外壁と同じ厚さ。ドアを置ける）</summary>
    public const string Thick = "thick";
}

public sealed record PartitionWall
{
    /// <summary>壁の厚さの種類（PartitionWallKinds。書かなければ薄い壁）</summary>
    public string? Kind { get; init; }
    /// <summary>薄い壁の厚さ（既定 0.1。厚い壁では使わない）</summary>
    public double? Thickness { get; init; }
    public string? Pattern { get; init; }
    public bool? Minimap { get; init; }
    public JsonNode? Connect { get; init; }
}

public sealed record Passage
{
    public double At { get; init; }
    public double Width { get; init; }
    public string? Pattern { get; init; }
}

public sealed record Regions
{
    /// <summary>items に書かない領域の設定</summary>
    public RegionSettings? Default { get; init; }
    public List<RegionItem>? Items { get; init; }
}

public sealed record RegionSettings
{
    /// <summary>ゲームの部屋（マップの rooms[] の UID）。null か書かなければ、どの部屋にも属さない（アドミンに映らない）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Maybe<string> Room { get; init; }
    public FloorSpec? Floor { get; init; }
    /// <summary>床が無い（RegionItem.NoFloor と同じ）</summary>
    public bool? NoFloor { get; init; }
    public FloorSide? Side { get; init; }
    /// <summary>除染室にする（書かなければ、しない）</summary>
    public Decontamination? Decontamination { get; init; }
    /// <summary>中にいる人の見える範囲（書かなければ、変えない）</summary>
    public RegionLight? Light { get; init; }
    /// <summary>足音と環境音</summary>
    public AreaSounds? Sounds { get; init; }
}

/// <summary>
/// 除染室（Polus）: 面しているドア（2〜MaxDoors 枚）の外のボタンを押すと、そのドアが OpenSeconds 秒開き、閉まって WashSeconds 秒除染し、ほかのドアが OpenSeconds 秒開く。
/// 内のボタンを押すと、そのドアだけが開く
/// </summary>
public sealed record Decontamination
{
    public double? OpenSeconds { get; init; }
    public double? WashSeconds { get; init; }
    /// <summary>除染中に Polus の煙を出すか（書かなければ出す）</summary>
    public bool? Smoke { get; init; }

    /// <summary>ドアの開いている秒数と除染の秒数の既定（ゲームと同じ）と上限</summary>
    public const double DefaultSeconds = 3, MaxSeconds = 60;
    /// <summary>ドアの枚数。ゲームに送る状態の、使っていない 4 ビットにドアの番号を入れる</summary>
    public const int MinDoors = 2, MaxDoors = 16;
    public static bool ValidSeconds(double? s) => s is null or > 0 and <= MaxSeconds;
}

/// <summary>床の側面: 隣が低い床か床なしの所で、南を向いた縁の下に見える面</summary>
public sealed record FloorSide
{
    /// <summary>側面の高さ。書かなければ、低い床に届くまで（床なしなら下の端まで）</summary>
    public double? Height { get; init; }
    /// <summary>色。書かなければ、壁の色を暗くした色</summary>
    public string? Color { get; init; }
}

public sealed record RegionItem
{
    public string Id { get; init; } = "";
    public RoomPoint Seed { get; init; }
    /// <summary>ゲームの部屋（マップの rooms[] の UID）。書かなければ既定の設定、null ならどの部屋にも属さない</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Maybe<string> Room { get; init; }
    public FloorSpec? Floor { get; init; }
    /// <summary>領域の壁。書かない項目は建物の壁（walls.pattern / walls.exterior）</summary>
    public RegionWalls? Walls { get; init; }
    /// <summary>
    /// 床の低さ: 部屋の床より、どれだけ低いか。低い床も歩ける。高さの違う床の境は、通行口の所のほかは通れない。
    /// 高い床の南の縁の下に側面が見え、奥の内壁は、この分だけ下まで続く
    /// </summary>
    public double? Depth { get; init; }
    /// <summary>除染室にする（書かなければ、しない）</summary>
    public Decontamination? Decontamination { get; init; }
    /// <summary>中にいる人の見える範囲（書かなければ、変えない）</summary>
    public RegionLight? Light { get; init; }
    /// <summary>床が無い（歩けない）。奥の内壁か、上にある床の側面が、下の端まで続いて見える</summary>
    public bool? NoFloor { get; init; }
    public FloorSide? Side { get; init; }
    /// <summary>足音と環境音。書かない項目は、既定の領域の物</summary>
    public AreaSounds? Sounds { get; init; }
}

/// <summary>
/// 領域ごとの壁のパターン: Pattern は内壁（領域の中から見える壁面。輪郭の辺の壁面と、領域の境界の壁面）、
/// Exterior は外壁（領域を囲む輪郭の辺の、外側の壁面）。書かなければ建物の壁
/// </summary>
public sealed record RegionWalls
{
    public string? Pattern { get; init; }
    public string? Exterior { get; init; }
}

public sealed record FloorSpec
{
    public string? Pattern { get; init; }
    public Dictionary<string, string>? Variant { get; init; }
    /// <summary>床を描くスクリプトのプロパティの値（アセットの values に重ねる）</summary>
    public Dictionary<string, JsonNode?>? Values { get; init; }
}

/// <summary>柱。置き方は、at（1 本だけ）・along（区間に等しい間隔で count 本）・edge と positions（辺の上の、決めた位置）のどれか</summary>
public sealed record Pillar
{
    public string? Type { get; init; }
    public PillarShape? Shape { get; init; }
    public RoomPoint? At { get; init; }
    public VertexSpan? Along { get; init; }
    public int? Count { get; init; }
    public double? Span { get; init; }
    /// <summary>柱を立てる辺（始点の頂点）と、辺の始点からの距離（曲線の辺では、曲線に沿った長さ）</summary>
    public string? Edge { get; init; }
    public List<double>? Positions { get; init; }
    /// <summary>壁の内側・外側（PillarSides。書かなければ内側）</summary>
    public string? Side { get; init; }
    public double? Offset { get; init; }
    /// <summary>種類の値の代わり（radius・size・height・collider）</summary>
    public JsonObject? Override { get; init; }
    /// <summary>柱のスクリプトに渡す値（アセットの values に重ねる）</summary>
    public Dictionary<string, JsonNode?>? Values { get; init; }

    [JsonIgnore] public bool Outside => Side == PillarSides.Outside;
    /// <summary>壁に付く柱か</summary>
    [JsonIgnore] public bool OnWall => Along != null || Edge != null;
}

/// <summary>柱を立てる、壁の側</summary>
public static class PillarSides
{
    public const string Inside = "inside", Outside = "outside";
    public static bool Known(string? v) => v is null or Inside or Outside;
}

public sealed record PillarShape
{
    public List<RoomPoint>? Polygon { get; init; }
    public double? Circle { get; init; }
    public double[]? Rect { get; init; }
}

// ---------------------------------------------------------------- 部屋・マスク・ミニマップ

/// <summary>マスク画像の適用先</summary>
public static class MaskTargets
{
    public static readonly string[] All = { "floor", "wall", "exterior", "partition", "pillar" };
}

public sealed record Mask
{
    public string Id { get; init; } = "";
    public string Image { get; init; } = "";
    public MaskAnchor Anchor { get; init; } = new();
    public double? Ppu { get; init; }
    public List<string>? Targets { get; init; }
    public string? Layer { get; init; }
    public List<string>? Regions { get; init; }
    public JsonObject? Layers { get; init; }
}

/// <summary>
/// カスタムレイヤー。PSD のレイヤー:
///   GeneratedImage  書き出したときの生成した画像（下書き。読むときは使わない）
///   MapMask         塗った所の、生成した画像を透明にする（生成した画像の一部を隠す）
///   それ以外        描き込み（Decoration など。下から順に、最後に重ねる。MapMask は効かない）
/// 位置は at（建物の座標系での PSD の左下）と ppu（1 単位あたりの画素。書かなければ建物の画像と同じ）。
/// 建物の座標系に固定するので、頂点を動かしても描き込みは動かない（動かさなかった辺との位置関係が保たれる）。
/// 古い形の anchor（頂点からのずれ）も読む（その頂点を動かすと、描き込みも一緒に動く）
/// </summary>
public sealed record Artwork
{
    public string Image { get; init; } = "";
    public RoomPoint? At { get; init; }
    public MaskAnchor? Anchor { get; init; }
    public double? Ppu { get; init; }

    /// <summary>PSD の左下（建物の座標系）。at が無ければ anchor の頂点（今の位置）からのずれ。どちらも無いか、頂点が無ければ null</summary>
    public RoomPoint? BottomLeft(Building b)
    {
        if (At is { } at) return at;
        if (Anchor is not { } an || b.Outline.AsVertices() is not { } vo) return null;
        var v = vo.Vertices.FirstOrDefault(x => Names.Same(x.Id, an.Vertex));
        return v == null ? null : new RoomPoint(v.At.X + an.Offset.X, v.At.Y + an.Offset.Y);
    }

    public const string GeneratedLayer = "GeneratedImage", MaskLayer = "MapMask", DecorationLayer = "Decoration";
}

public sealed record MaskAnchor
{
    public string Vertex { get; init; } = "";
    public Offset Offset { get; init; }
}

public sealed record BuildingMinimap
{
    public string? Kind { get; init; }
    public bool? ExtendEnds { get; init; }
    public string? Label { get; init; }
}
