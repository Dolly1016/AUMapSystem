using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace AUMapSystem.Core;

// プロジェクトのファイル（<名前>.aumap）。DataModel.md の 5.1。
// プロパティの順が、書き出すときのキーの順。型に無い項目は Extra に持って書き戻す。

public sealed record MapDocument
{
    public const string FormatName = "aumap.map/3";
    public string Format { get; init; } = FormatName;
    /// <summary>マップの id（英数字）</summary>
    public string Id { get; init; } = "";
    /// <summary>マップの表示名と、追加する種類</summary>
    public MapDefinitionSpec? Definition { get; init; }
    public AssetRefs? Assets { get; init; }
    /// <summary>壁・パターン・色などの既定</summary>
    public MapStyle? Style { get; init; }
    /// <summary>地面。書かなければ、床も囲いも作らない</summary>
    public GroundSpec? Ground { get; init; }
    /// <summary>スポーン地点</summary>
    public SpawnSpec? Spawn { get; init; }
    public List<BuildingPlacement> Buildings { get; init; } = new();
    /// <summary>ゲームの部屋（マップ全体）。建物の領域・通路・コンソールが UID で指す。1 つの部屋が、いくつかの建物にまたがってよい</summary>
    public List<MapRoom>? Rooms { get; init; }
    /// <summary>背景メッシュ（部屋・通路より奥。上ほど手前）</summary>
    public List<BackgroundSpec>? Backgrounds { get; init; }
    /// <summary>何も無い所の色。書かなければ、土台の船の色</summary>
    [ColorValue]
    public string? BackgroundColor { get; init; }
    /// <summary>景色: 雲・星・雪（先の物ほど手前）</summary>
    public List<ScenerySpec>? Scenery { get; init; }
    /// <summary>参考画像: なぞるために、エディタの画面にだけ重ねる画像。出力には入らない</summary>
    public List<UnderlaySpec>? Underlays { get; init; }
    /// <summary>屋外（建物の外）に置いたオブジェクト。位置はワールド座標</summary>
    public List<PlacedObject>? Objects { get; init; }
    /// <summary>ドアの既定。ドアサボタージュで閉めたドアの開き方。auto = 封鎖時間が過ぎると開く、minigame = ミニゲームで開ける。書かなければ minigame</summary>
    [Choices("auto", "minigame")]
    public string? DoorOpening { get; init; }
    /// <summary>auto のドアを封鎖する秒数の既定（書かなければ 10）</summary>
    public double? DoorCloseSeconds { get; init; }
    /// <summary>マップのベントの種類と、つながり</summary>
    public VentSpec? Vents { get; init; }
    /// <summary>はしご・ジップライン・移動足場</summary>
    public List<TransportSpec>? Transports { get; init; }
    /// <summary>マップで起こせるサボタージュ（ドアサボタージュは、ドアの設定で決まる）</summary>
    public List<SabotageSpec>? Sabotages { get; init; }
    /// <summary>マップのタスク（ゲームの ShipStatus の CommonTasks / LongTasks / ShortTasks）</summary>
    public MapTasks? Tasks { get; init; }
    /// <summary>足音・環境音・サボタージュの警報・ベントの音</summary>
    public MapSounds? Sounds { get; init; }
    /// <summary>ミニマップの描き方</summary>
    public MinimapSpec? Minimap { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
}

/// <summary>参考画像 1 枚。at は画像の左下（ワールド座標）。高さは、画像の縦横比で決まる</summary>
public sealed record UnderlaySpec
{
    /// <summary>参考画像の id</summary>
    public string Id { get; init; } = "";
    /// <summary>画像（プロジェクトの中のパス）</summary>
    public string Image { get; init; } = "";
    /// <summary>画像の左下（ワールド座標）</summary>
    public WorldPoint At { get; init; }
    /// <summary>幅（既定 20）。高さは画像の縦横比で決まる</summary>
    public double? Width { get; init; }
    /// <summary>不透明度（0〜1。既定 0.5）</summary>
    public double? Opacity { get; init; }
    public const double DefaultWidth = 20, DefaultOpacity = 0.5;
}

/// <summary>
/// マップのタスク。共通（common）・長い（long）・短い（short）の 3 つの表。どの表に入れたかで、ゲームでの長さが決まる
/// （ShipStatus.Begin は表ごとに長さを付け直す）。項目はアセットのタスク（"パック/名前"。パックの tasks）
/// </summary>
public sealed record MapTasks
{
    /// <summary>共通のタスク</summary>
    public List<TaskRef>? Common { get; init; }
    /// <summary>長いタスク</summary>
    public List<TaskRef>? Long { get; init; }
    /// <summary>短いタスク</summary>
    public List<TaskRef>? Short { get; init; }
}

/// <summary>
/// タスク 1 つ。JSON では "パック/名前" か {"task": "パック/名前", "startAt": SystemTypes の名前}。
/// startAt はタスクの一覧に出る部屋（書かなければ、そのタスクを受け付けるコンソールの部屋）
/// </summary>
[JsonConverter(typeof(TaskRefConverter))]
public sealed record TaskRef
{
    public string Task { get; init; } = "";
    public string? StartAt { get; init; }
    /// <summary>ミニゲーム（アセット。書かなければ、タスクの物）</summary>
    public string? Minigame { get; init; }
    /// <summary>タスクの種類（書かなければ、アセットのタスクの物）。マップで追加した種類（definition.taskTypes）にすると、同じ中身の別のタスクになる</summary>
    public string? TaskType { get; init; }
}

/// <summary>マップの表示名と、このマップで追加する種類</summary>
public sealed record MapDefinitionSpec
{
    /// <summary>マップの表示名（言語 → 文章。例: {"ja": "宇宙船"}）</summary>
    public Dictionary<string, string>? DisplayName { get; init; }
    /// <summary>このマップで追加する部屋の種類</summary>
    public List<TypeDef>? SystemTypes { get; init; }
    /// <summary>このマップで追加するタスクの種類</summary>
    public List<TypeDef>? TaskTypes { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
}

public sealed record TypeDef
{
    /// <summary>種類の名前（英数字）</summary>
    public string Name { get; init; } = "";
    /// <summary>表示名（言語 → 文章。例: {"ja": "展望室", "en": "Observatory"}）</summary>
    public Dictionary<string, string>? Text { get; init; }
}

/// <summary>使うアセットパック（DataModel.md の 4.3）</summary>
public sealed record AssetRefs
{
    public List<PackRef> Packs { get; init; } = new();
    public bool Embed { get; init; }
}

public sealed record PackRef
{
    public string Id { get; init; } = "";
    public string Version { get; init; } = "";
    public string? Sha256 { get; init; }
}

/// <summary>マップのスタイル（建物で書かなかった値の既定）</summary>
public sealed record MapStyle
{
    /// <summary>アセットテーマ。書かなかったパターン・ドア・色の既定</summary>
    public ThemeRefs? Themes { get; init; }
    /// <summary>壁の既定</summary>
    public WallStyle? Wall { get; init; }
    /// <summary>パターンの既定。アセットテーマより優先する</summary>
    public PatternStyle? Patterns { get; init; }
    /// <summary>色の既定。アセットテーマより優先する</summary>
    public ColorStyle? Colors { get; init; }
    /// <summary>輪郭線の太さ（既定 0.03）</summary>
    public double? LineWidth { get; init; }
    /// <summary>出力する画像の、1 単位の画素数（既定 100）</summary>
    public double? Ppu { get; init; }
    /// <summary>パターンの画像の、1 単位の画素数（既定 100）</summary>
    public double? PatternPpu { get; init; }
    /// <summary>曲線を折れ線にするときの、画像での誤差（画素。既定 0.25）</summary>
    public double? CurveTolerancePx { get; init; }
    /// <summary>当たり判定の曲線を折れ線にするときの誤差（画素。既定 1）</summary>
    public double? ColliderTolerancePx { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
}

/// <summary>マップの style.themes</summary>
public sealed record ThemeRefs
{
    /// <summary>マップのアセットテーマ（"パック/UID"）。壁の上面と輪郭線の色</summary>
    public string? Map { get; init; }
    /// <summary>建物のアセットテーマ（"パック/UID"）。床・内壁・外壁のパターンと、追加するドアの種類</summary>
    public string? Building { get; init; }
}

public sealed record WallStyle
{
    /// <summary>壁の高さ（既定 0.7。ドアの高さと同じ）</summary>
    public double Height { get; init; } = 0.7;
    /// <summary>壁の厚さ（既定 0.3）</summary>
    public double Thickness { get; init; } = 0.3;
    /// <summary>壁の見た目。shell = 建物の外から見た壁（南の辺に外壁を描く）、embedded = 広い壁の中に部屋をくり抜いた形（外壁を描かない）、line = 内と外の両方に線を引く、open = 壁なし（歩いて出ることはできない）。書かなければ shell。建物と辺で変えられる</summary>
    [Choices("shell", "embedded", "line", "open")]
    public string? Kind { get; init; }
}

/// <summary>
/// 壁の作り（辺ごと）:
///   shell     殻（今まで）。厚さ T の上面の外に、南を向いた辺は外壁を描く。建物の外から見た建物
///   embedded  埋め込み（Airship のような）。壁色の広い空間に部屋をくり抜いた形。外壁を描かず、上面の外側の輪郭線も引かない。
///             辺の外は描かない（要る所は、上面の色の背景メッシュで塗る）
///   open      壁なし。天井・壁面・外壁を作らない。歩いて出ることはできないが、影は落とさない。柵（edge.railing）と床の縁（edge.floorRim）を付けられる
///   line      枠線（試作。Skeld のような）。外壁を描かず、上面（厚さ T の帯）の内と外の両方に線を引く。帯の色は建物の walls.color
/// 当たり判定・影・ドアの開口・建物の接続の位置は、壁なしのほかはどれでも同じ
/// </summary>
public static class WallKinds
{
    public const string Shell = "shell";
    public const string Embedded = "embedded";
    public const string Line = "line";
    /// <summary>壁なし（辺と建物にだけ書ける。辺の一部だけの上書きには書けない）</summary>
    public const string Open = "open";
    public static bool Known(string? kind) => kind is null or Shell or Embedded or Line or Open;
    /// <summary>辺の一部だけの上書き（outline.wallOverrides）に書ける物</summary>
    public static bool KnownOverride(string? kind) => kind is Shell or Embedded or Line;
}

/// <summary>壁面の描き方（edge.wallFace）</summary>
public static class WallFaces
{
    public const string Inner = "inner";
    public const string Outer = "outer";
    public static bool Known(string? face) => face is null or Inner or Outer;
}

public sealed record PatternStyle
{
    /// <summary>床</summary>
    public string? Floor { get; init; }
    /// <summary>内壁</summary>
    public string? Wall { get; init; }
    /// <summary>外壁</summary>
    public string? Exterior { get; init; }
    /// <summary>通行口の床</summary>
    public string? Passage { get; init; }
}

public sealed record ColorStyle
{
    /// <summary>壁の上面の色。書かなければマップのアセットテーマの色</summary>
    [ColorValue]
    public string? Cap { get; init; }
    /// <summary>輪郭線の色。書かなければマップのアセットテーマの色</summary>
    [ColorValue]
    public string? Line { get; init; }
}

/// <summary>
/// 地面（プラグインが作る、マップの一番奥の床と、その周りの壁）。書いたマップにだけ作る。rect を書くと、その外へは出られない。
/// floor / wall を書かなければプラグインの設定の色、null なら描かない（当たり判定は残る）
/// </summary>
public sealed record GroundSpec
{
    /// <summary>地面の範囲 [左, 下, 右, 上]（ワールド座標）。この外へは出られない。書かなければ囲いを作らず、床だけをマップ全体に描く</summary>
    public double[]? Rect { get; init; }
    /// <summary>床の見た目。null なら描かない。書かなければ、rect があるときだけ既定の市松</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Maybe<GroundFloor> Floor { get; init; }
    /// <summary>周りの壁の見た目（rect があるときだけ）。null なら描かない（通れないのは同じ）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Maybe<GroundWall> Wall { get; init; }
}

/// <summary>地面の床: 2 色の市松パターン（colors。1 色なら無地）、1 枡の大きさ tile（ワールド単位）</summary>
public sealed record GroundFloor
{
    /// <summary>市松の 2 色。1 色なら無地</summary>
    public List<string>? Colors { get; init; }
    /// <summary>1 枡の大きさ。書かなければ 1</summary>
    public double? Tile { get; init; }
    /// <summary>書かなかったときに、ゲームのプラグインが描く床</summary>
    public static GroundFloor Usual => new() { Colors = ["#5A6273", "#4E5566"], Tile = 1 };
}

/// <summary>地面の周りの壁（rect の外の帯）の色と厚さ</summary>
public sealed record GroundWall
{
    /// <summary>色</summary>
    [ColorValue]
    public string? Color { get; init; }
    /// <summary>厚さ</summary>
    public double? Thickness { get; init; }
}

/// <summary>
/// 背景メッシュ 1 つ。形（shape）から穴（holes）をくり抜いた面を、色（color）かパターン（pattern。ワールド座標に固定して繰り返す）で塗る。
/// outline を書くと縁を線で引く（{} なら線の色と太さはマップのスタイル）。出力は三角形に分けたメッシュ（画像にしない）
/// </summary>
public sealed record BackgroundSpec
{
    /// <summary>背景の id</summary>
    public string Id { get; init; } = "";
    /// <summary>背景の形（ワールド座標）</summary>
    public ShapeSpec Shape { get; init; } = new();
    /// <summary>くり抜く形</summary>
    public List<ShapeSpec>? Holes { get; init; }
    /// <summary>塗る色</summary>
    [ColorValue]
    public string? Color { get; init; }
    /// <summary>縁の線。{} なら、色と太さはマップのスタイルの値。書かなければ線なし</summary>
    public OutlineSpec? Outline { get; init; }
    /// <summary>
    /// 屋外。書けば、ミニマップで屋外として塗り、面の縁（建物と重なる所を除く）を壁にする。書かなければ屋外ではない
    /// </summary>
    public OutdoorSpec? Outdoor { get; init; }
    /// <summary>パララックス: カメラの動きに合わせて、背景をずらす割合（−1〜1）。カメラが背景の中央にあるとき、置いた位置に見える。屋外の背景には使えない</summary>
    public Offset? Parallax { get; init; }
    /// <summary>この背景の上の、足音と環境音（建物の中を除く）</summary>
    public AreaSounds? Sounds { get; init; }
    /// <summary>描き込み（上から順に手前）。描いた所は下の色を置き換え、面の外には出ない</summary>
    public List<PaintSpec>? Paint { get; init; }
}

/// <summary>
/// 描き込み 1 つ。kind:
///   area     形（shape）を色で塗る。rim を書けば、縁の内側に帯を描く
///   path     点（points）を通る曲線を中心に、幅（width）の道を描く。端は丸い。rim を書けば、縁の内側に帯を描く
///   scatter  散布ブラシ（brush。"パック/UID"）の絵を、範囲にばらまく。範囲は within（ほかの描き込みの id）を書けばその描いた所、書かなければまだ何も描いていない地。
///            mask を書けば、ブラシで塗った所（2 値にした物）とも重ねる。
///            density（1 平方単位あたりの数）、size（[最小, 最大] の大きさ）、colors（どれかを選ぶ。書かなければ color）、seed（並びを決める数）、
///            angle（基準の角度。度、既定 0）・angleJitter（振れ幅。度、既定 180。基準 ± 振れ幅の中で決める）
///   stamp    メッシュスタンプ（stamp。"パック/UID"）の絵を、at に angle（度）・scale（既定 1）で置く
/// </summary>
public sealed record PaintSpec
{
    /// <summary>描き込みの id</summary>
    public string? Id { get; init; }
    /// <summary>種類。area = 形を塗る、path = 道、scatter = 散布ブラシ、stamp = メッシュスタンプ</summary>
    [Choices("area", "path", "scatter", "stamp")]
    public string Kind { get; init; } = "area";
    /// <summary>色。scatter では colors の代わり</summary>
    [ColorValue]
    public string? Color { get; init; }
    /// <summary>塗る形（area）</summary>
    public ShapeSpec? Shape { get; init; }
    /// <summary>道が通る点（path。2 つ以上）</summary>
    public List<CurvePoint>? Points { get; init; }
    /// <summary>道の幅（path）</summary>
    public double? Width { get; init; }
    /// <summary>縁の内側の帯（area・path・scatter）</summary>
    public RimSpec? Rim { get; init; }
    /// <summary>散布の範囲にする、ほかの描き込みの id（scatter）。書かなければ、まだ何も描いていない所</summary>
    public string? Within { get; init; }
    /// <summary>1 平方単位あたりの数（scatter）</summary>
    public double? Density { get; init; }
    /// <summary>大きさ [最小, 最大]（scatter）</summary>
    public double[]? Size { get; init; }
    /// <summary>色。1 つごとに、どれかになる（scatter）</summary>
    public List<string>? Colors { get; init; }
    /// <summary>並びを決める数（scatter）</summary>
    public int? Seed { get; init; }
    /// <summary>散布ブラシのアセット（scatter。"パック/UID"）</summary>
    public string? Brush { get; init; }
    /// <summary>基準の角度（度。scatter・stamp）</summary>
    public double? Angle { get; init; }
    /// <summary>角度の振れ幅（度。0〜180、既定 180。scatter）</summary>
    public double? AngleJitter { get; init; }
    /// <summary>散布の範囲のマスク（scatter）</summary>
    public PaintMaskSpec? Mask { get; init; }
    /// <summary>メッシュスタンプのアセット（stamp。"パック/UID"）</summary>
    public string? Stamp { get; init; }
    /// <summary>スタンプを置く所（stamp。スタンプの原点）</summary>
    public WorldPoint? At { get; init; }
    /// <summary>大きさの倍率（既定 1。stamp）</summary>
    public double? Scale { get; init; }
    /// <summary>表示しない（生成でも描かない）</summary>
    public bool? Hidden { get; init; }

    /// <summary>描き込みの書き方の誤り（無ければ null）。before は、この描き込みより前の描き込みの id</summary>
    public string? Problem(IReadOnlyCollection<string> before)
    {
        if (Rim is { Width: <= 0 }) return UiText.T("ProjectValidator.PaintCheck.width");
        if (Shape?.Problem() is { } err) return err;
        switch (Kind)
        {
            case "area":
                if (Shape == null) return UiText.T("ProjectValidator.PaintCheck.shape");
                return null;
            case "path":
                if (Points is not { Count: >= 2 }) return UiText.T("ProjectValidator.PaintCheck.points");
                if (Width is not > 0) return UiText.T("ProjectValidator.PaintCheck.width");
                return null;
            case "scatter":
                if (Density is not > 0 || Size is not { Length: 2 } sz || sz[0] <= 0 || sz[0] > sz[1]) return UiText.T("ProjectValidator.PaintCheck.scatter");
                if (Brush == null) return UiText.T("ProjectValidator.PaintCheck.brush");
                if (AngleJitter is < 0 or > 180) return UiText.T("ProjectValidator.PaintCheck.angleJitter");
                if (Mask is { } m && (m.Image.Trim().Length == 0 || m.Ppu is <= 0)) return UiText.T("ProjectValidator.PaintCheck.mask");
                if (Within != null && !before.Any(b => Names.Same(b, Within))) return UiText.T("ProjectValidator.PaintCheck.within", new { id = Within });
                return null;
            case "stamp":
                if (Stamp == null || At == null) return UiText.T("ProjectValidator.PaintCheck.stamp");
                if (Scale is <= 0) return UiText.T("ProjectValidator.PaintCheck.scale");
                return null;
            default:
                return UiText.T("ProjectValidator.PaintCheck.kind");
        }
    }
}

/// <summary>
/// 散布の範囲のマスク: ブラシで塗った画像（image。プロジェクトのディレクトリからのパス。PNG）。
/// 明るさ（不透明度を掛けた物）が半分以上の画素を範囲にする（2 値にする）。
/// origin は画像の左下の角のワールド座標、ppu は 1 単位の画素の数（既定 8）。画像の上の行がワールドの上（y の大きい方）
/// </summary>
public sealed record PaintMaskSpec
{
    /// <summary>PNG（プロジェクトの中のパス）</summary>
    public string Image { get; init; } = "";
    /// <summary>画像の左下のワールド座標</summary>
    public WorldPoint Origin { get; init; }
    /// <summary>1 単位の画素数（既定 8）</summary>
    public double? Ppu { get; init; }
}

/// <summary>縁の帯（描き込みの縁の内側）。width の既定は 0.06</summary>
public sealed record RimSpec
{
    /// <summary>width を書かないときの幅</summary>
    public const double DefaultWidth = 0.06;
    /// <summary>幅（既定 0.06）</summary>
    public double? Width { get; init; }
    /// <summary>色</summary>
    [ColorValue]
    public string? Color { get; init; }
}

/// <summary>曲線の点。曲線は点を滑らかに通る。corner を true にした点は角にする</summary>
public sealed record CurvePoint
{
    /// <summary>位置</summary>
    public WorldPoint At { get; init; }
    /// <summary>角にする。書かなければ滑らかに通る</summary>
    public bool? Corner { get; init; }
}

/// <summary>屋外の設定。shadow: 縁の壁で視界を遮るか（書かなければ遮る）</summary>
public sealed record OutdoorSpec
{
    /// <summary>縁の壁で視界を遮るか。書かなければ遮る</summary>
    public bool? Shadow { get; init; }
}

/// <summary>形（ワールド座標）。polygon（点の並び）・rect（[x0, y0, x1, y1]）・circle（{center, radius}）のどれか 1 つ</summary>
public sealed record ShapeSpec
{
    /// <summary>多角形の点の並び</summary>
    public List<WorldPoint>? Polygon { get; init; }
    /// <summary>四角 [左, 下, 右, 上]</summary>
    public double[]? Rect { get; init; }
    /// <summary>円</summary>
    public CircleShape? Circle { get; init; }
    /// <summary>滑らかに閉じた曲線が通る点</summary>
    public List<CurvePoint>? Curve { get; init; }

    /// <summary>形の書き方の誤り（無ければ null）</summary>
    public string? Problem()
    {
        int kinds = (Polygon != null ? 1 : 0) + (Rect != null ? 1 : 0) + (Circle != null ? 1 : 0) + (Curve != null ? 1 : 0);
        if (kinds != 1) return UiText.T("ProjectValidator.ShapeCheck.1");
        if (Curve is { } cv && cv.Count < 3) return UiText.T("ProjectValidator.ShapeCheck.5");
        if (Polygon is { } pg && pg.Count < 3) return UiText.T("ProjectValidator.ShapeCheck.2");
        if (Rect is { } r && (r.Length != 4 || r[0] >= r[2] || r[1] >= r[3])) return UiText.T("ProjectValidator.ShapeCheck.3");
        if (Circle is { } c && c.Radius <= 0) return UiText.T("ProjectValidator.ShapeCheck.4");
        return null;
    }
}

public sealed record CircleShape
{
    /// <summary>中心</summary>
    public WorldPoint Center { get; init; }
    /// <summary>半径</summary>
    public double Radius { get; init; }
}

public sealed record OutlineSpec
{
    /// <summary>線の色</summary>
    [ColorValue]
    public string? Color { get; init; }
    /// <summary>線の太さ</summary>
    public double? Width { get; init; }
}

/// <summary>
/// スポーン地点（ゲームの ShipStatus の InitialSpawnCenter・MeetingSpawnCenter・SpawnRadius）。
/// プレイヤーは、中心から半径 radius の円の上に、人数で等分して並ぶ（Spawns.Positions）
/// </summary>
public sealed record SpawnSpec
{
    /// <summary>初期スポーン地点（ゲームを始めたとき）</summary>
    public WorldPoint Center { get; init; }
    /// <summary>並ぶ円の半径（既定 1.6）</summary>
    public double Radius { get; init; } = Spawns.DefaultRadius;
    /// <summary>会議後のスポーン地点（会議を始めたときに集め、会議の後はここから動く）。書かなければ初期スポーン地点と同じ</summary>
    public WorldPoint? Meeting { get; init; }
}

/// <summary>
/// スポーン地点の並び方（ゲームの ShipStatus.SpawnPlayer と同じ）。
///   位置 = 中心 + (0, 1) を ((PlayerId - 1) × 360 / 人数) 度だけ左回りに回して半径を掛けた物 + (0, 0.3636)
/// 人数は、始めるときも会議のときも、ゲームにいるプレイヤーの数（死んだ人も入る）
/// </summary>
public static class Spawns
{
    public const double DefaultRadius = 1.6;
    /// <summary>位置を上にずらす量（ゲームの値）</summary>
    public const double FootOffset = 0.3636;
    /// <summary>一番多いプレイヤーの数</summary>
    public const int MaxPlayers = 15;
    /// <summary>画面で使う鍵（ヒエラルキー・プレビューの選択）</summary>
    public const string InitialKey = "spawn:initial", MeetingKey = "spawn:meeting";

    public static bool IsKey(string? key) => key is InitialKey or MeetingKey;

    public static WorldPoint Initial(MapDocument map) => map.Spawn?.Center ?? default;
    public static WorldPoint Meeting(MapDocument map) => map.Spawn?.Meeting ?? Initial(map);
    public static double Radius(MapDocument map) => map.Spawn?.Radius ?? DefaultRadius;
    public static WorldPoint CenterOf(MapDocument map, string key) => key == MeetingKey ? Meeting(map) : Initial(map);

    /// <summary>人数 players のときの、PlayerId 0 から players - 1 の人の位置</summary>
    public static List<WorldPoint> Positions(WorldPoint center, double radius, int players)
    {
        var outp = new List<WorldPoint>();
        for (int id = 0; id < players; id++)
        {
            double rad = (id - 1) * (360.0 / players) * Math.PI / 180;
            // (0, 1) を左回りに回す: (-sin, cos)
            outp.Add(new WorldPoint(center.X - Math.Sin(rad) * radius, center.Y + Math.Cos(rad) * radius + FootOffset));
        }
        return outp;
    }

    /// <summary>key のスポーン地点を at に動かしたマップ（座標は 4 桁に丸める）</summary>
    public static MapDocument MoveTo(MapDocument map, string key, WorldPoint at)
    {
        var p = new WorldPoint(Math.Round(at.X, 4), Math.Round(at.Y, 4));
        var s = map.Spawn ?? new SpawnSpec();
        return map with { Spawn = key == MeetingKey ? s with { Meeting = p } : s with { Center = p } };
    }
}

/// <summary>
/// 建物の配置。通路（path）は位置を持たない。
/// attach を書いた建物（依存する側）は、自分のドアを、依存される側の建物のドアにつないで置く（位置はドアから決まるので position は要らない）。
/// buildings[] の並びが、描く前後関係（ヒエラルキー。上ほど手前。依存する側は依存される側の下）
/// </summary>
public sealed record BuildingPlacement
{
    /// <summary>建物の UID（建物のファイルの id と同じ）</summary>
    public string Id { get; init; } = "";
    public string File { get; init; } = "";
    public WorldPoint? Position { get; init; }
    public DoorAttach? Attach { get; init; }
}

/// <summary>
/// ゲームの部屋 1 つ（マップ全体）。領域を割り当てた所が、その部屋（アドミンに映る所）。どの部屋にも割り当てない所は、アドミンに映らない
/// </summary>
public sealed record MapRoom
{
    /// <summary>UID（r-…）</summary>
    public string Id { get; init; } = "";
    /// <summary>表示名（エディタ）</summary>
    public string? Name { get; init; }
    /// <summary>ゲームの部屋の種類（SystemTypes の名前か、マップ定義で足した物）。ゲームの中の部屋名は、この種類の訳</summary>
    public string? SystemType { get; init; }
    /// <summary>ミニマップでの部屋名と人数の位置（書かなければ、部屋の重心から決める）</summary>
    public RoomMinimap? Minimap { get; init; }
    /// <summary>この部屋のドアの既定。ドアサボタージュで閉めたドアの開き方。auto = 封鎖時間が過ぎると開く、minigame = ミニゲームで開ける。書かなければマップの値</summary>
    [Choices("auto", "minigame")]
    public string? DoorOpening { get; init; }
    /// <summary>この部屋のドアの封鎖時間（秒）。書かなければマップの値</summary>
    public double? DoorCloseSeconds { get; init; }

    /// <summary>表示名（エディタ）。ゲームの中の部屋名は、種類（SystemType）の訳だけで決まる</summary>
    [JsonIgnore] public string DisplayName => Name ?? Id;
}

/// <summary>ミニマップでの位置（ワールド座標）。書かなければ既定（部屋名は重心、人数はその下）</summary>
public sealed record RoomMinimap
{
    /// <summary>部屋名の位置。書かなければ部屋の重心</summary>
    public WorldPoint? LabelAt { get; init; }
    /// <summary>アドミンの人数の位置。書かなければ部屋名の下</summary>
    public WorldPoint? CountAt { get; init; }
    /// <summary>ドアのサボタージュのボタンの位置（書かなければ人数の下。機能的なドアのある部屋にだけ出す）</summary>
    public WorldPoint? DoorAt { get; init; }

    /// <summary>どの位置も書いていなければ null</summary>
    public static RoomMinimap? OrNull(RoomMinimap? m) => m is { LabelAt: null, CountAt: null, DoorAt: null } ? null : m;
}

/// <summary>ミニマップで実際に出す位置（ワールド座標）: 部屋名・人数・ドアサボタージュのボタン</summary>
public readonly record struct MinimapPlaces(WorldPoint Label, WorldPoint Count, WorldPoint Door)
{
    /// <summary>既定の、部屋名から人数まで・人数からドアのボタンまでのずれ（ミニマップの単位）</summary>
    const double Below = -0.28;

    /// <summary>書いていない位置は既定: 部屋名は部屋の重心 center、人数は部屋名の下、ドアのボタンは人数の下。mapScale はミニマップの縮尺</summary>
    public static MinimapPlaces Of(RoomMinimap? written, WorldPoint center, double mapScale)
    {
        WorldPoint Under(WorldPoint p) => new(p.X, Math.Round(p.Y + Below * mapScale, 4));
        var label = written?.LabelAt ?? center;
        var count = written?.CountAt ?? Under(label);
        return new MinimapPlaces(label, count, written?.DoorAt ?? Under(count));
    }
}

/// <summary>ドアのサボタージュで閉めたドアの開け方</summary>
public static class DoorOpenings
{
    /// <summary>指定時間だけ封鎖（封鎖時間が過ぎると開く。既定は The Skeld と同じ 10 秒）</summary>
    public const string Auto = "auto";
    /// <summary>ミニゲーム（ドアの所のミニゲームで開ける。Polus と同じ）</summary>
    public const string Minigame = "minigame";
    /// <summary>ドア・部屋・マップのどこにも書いていないときの開け方。使えるドアは Polus と Airship の物で、ゲームでもミニゲームで開ける</summary>
    public const string Usual = Minigame;
    public static bool Known(string? v) => v is null or Auto or Minigame;

    /// <summary>封鎖時間の既定（秒。The Skeld の AutoOpenDoor と同じ）</summary>
    public const double DefaultCloseSeconds = 10;

    /// <summary>封鎖時間として使えるか（書かないか、0 より大きい）</summary>
    public static bool ValidSeconds(double? s) => s is null or > 0;
}

/// <summary>建物の接続: 自分のドア door を、建物 to.building のドア to.door につなぐ</summary>
public sealed record DoorAttach
{
    public string Door { get; init; } = "";
    public DoorRef To { get; init; } = new();
}

public sealed record MinimapSpec
{
    /// <summary>マップの周りの余白（ミニマップの単位。既定 0.6）</summary>
    public double? Padding { get; init; }
    /// <summary>線の太さ（画素。既定 3）</summary>
    public double? LineWidthPx { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }
}
