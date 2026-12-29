using System.Text.Json.Nodes;
using AUMapSystem.Geometry;
using AUMapSystem.Core;
using NetTopologySuite.Geometries;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>ドア 1 つの生成の結果</summary>
public sealed record DoorInfo(string Kind, string Side, int Edge, Coordinate Center, double Width, string Type, string Template,
    double? ScaleX, double? ZOffset, double[] Opening, double[] Floor, (double[] Rect, bool Vertical)? Rail, double[]? Jamb,
    AssetPack? Pack = null, string? WallPattern = null, string? RailImage = null, string? DoorId = null, bool Functional = true, double? ColliderFrom = null,
    Coordinate? Inside = null, string? OpeningOverride = null, string? RoomOverride = null, double? CloseOverride = null)
{
    /// <summary>ドアの付く壁の厚さ</summary>
    public double Thickness { get; init; }
    /// <summary>ドアの種類の定義</summary>
    public JsonObject? Def { get; init; }
    /// <summary>ドアの付く壁の高さ。開口は、いつも壁の上端まで抜く</summary>
    public double Height { get; init; }
    /// <summary>ドアの無い通行口（ゲームにはドアを渡さない）と、敷居のパターン</summary>
    public bool Doorless { get; init; }
    public string? Threshold { get; init; }
    /// <summary>仕組み（DoorMechanisms）と、近づくと開くドアの反応する距離</summary>
    public string? Mechanism { get; init; }
    public double? Distance { get; init; }
    /// <summary>ドアの反対側の、壁のすぐ向こうの点（Inside の向かい）</summary>
    public Coordinate? Outside { get; init; }
}

/// <summary>柱 1 本</summary>
public sealed record PillarPart(G V, G Cap, List<Shapes.Face> Faces, bool Collider, G? Top, double Height, string? Pattern = null, AssetPack? Pack = null);

/// <summary>領域の境界の壁の部分 1 つ</summary>
public sealed record ThinWall(G V, G Cap, List<Shapes.Face> Faces, PartitionWall? Wall, bool Minimap, WallEnd[] Ends, List<Coordinate>?[] AttachLines, List<Coordinate> Foot, G Base)
{
    public double Thickness { get; init; }
    /// <summary>壁の全体に広げた窓（半透明な壁）</summary>
    public PartitionGlass? Glass { get; init; }
}

/// <summary>部屋の建物の生成の結果。途中の形も持つ（画面の重ね表示、次の段階の描画で使う）</summary>
public sealed class RoomBuildResult
{
    public required string Id { get; init; }
    public required G F { get; init; }
    public required G R { get; init; }
    public required G Bfull { get; init; }
    public required G B { get; init; }
    public required G O { get; init; }
    public required List<Shapes.Face> InnerFaces { get; init; }
    public required List<Shapes.Face> ExteriorFaces { get; init; }
    public required List<DoorInfo> Doors { get; init; }
    public required List<PillarPart> Pillars { get; init; }
    public required List<ThinWall> ThinWalls { get; init; }
    public required List<(G Shape, RegionItem? Item)> Regions { get; init; }
    /// <summary>壁なしの辺</summary>
    public List<LineString> OpenEdges { get; init; } = [];
    public required List<(LineString Line, double T, string? Pattern)> Passages { get; init; }
    /// <summary>曲線を折れ線にした輪郭（閉じない）と、それを閉じた線</summary>
    public required List<RoomPoint> Ring { get; init; }
    public required LineString Loop { get; init; }
    /// <summary>頂点の位置（置いた後）</summary>
    public required List<RoomPoint> Vertices { get; init; }
    public required Func<Coordinate, Coordinate, double> EdgeHeight { get; init; }
    public required double H { get; init; }
    public required double T { get; init; }
    public required double Ppu { get; init; }
    public required double PatternPpu { get; init; }
    /// <summary>画像の範囲（余白を含む）</summary>
    public required RoomCanvas Canvas { get; init; }
    /// <summary>ゲーム用の出力</summary>
    public required JsonObject Output { get; init; }
    /// <summary>辺の設定（edge.wallFace）で、もとと逆の側（内壁なら外壁、外壁なら内壁）として描く壁面</summary>
    public IReadOnlyCollection<Shapes.Face> ChangedFaces { get; init; } = [];
    /// <summary>外周の壁の壁面（ExteriorFaces・InnerFaces の順）と、その描き方</summary>
    public List<WallFace> WallFaces => wallFaces ??= FacesOf(this);
    public required Func<RoomBuildResult, List<WallFace>> FacesOf { get; init; }
    List<WallFace>? wallFaces;
    /// <summary>(x, y) に一番近い領域の設定</summary>
    public RegionItem? RegionNear(double x, double y)
    {
        if (Regions.Count == 0) return null;
        var pt = Shapes.F.CreatePoint(new Coordinate(x, y));
        return Regions.MinBy(r => r.Shape.Distance(pt)).Item;
    }
    /// <summary>この建物の画像で、外壁と上面の外側の輪郭線を描かない所（埋め込みの辺の外のうち、上面の中ほどから外）</summary>
    public G Hidden { get; init; } = Shapes.Empty;
    /// <summary>外壁を描かない所（埋め込みの Hidden と、枠線の辺の外）</summary>
    public G HiddenFaces { get; init; } = Shapes.Empty;
    public List<RailingLine> Railings { get; init; } = new();
    /// <summary>スクリプトで描く柱。部屋の画像には入れず、別のレイヤーにする（PillarLayers）</summary>
    public List<PillarStand> Stands { get; init; } = new();
    /// <summary>壁に付ける窓</summary>
    public List<WindowShape> Windows { get; init; } = new();
    /// <summary>壁の全体に広げた窓（半透明な壁）。外周の壁と、領域の境界の壁</summary>
    internal List<GlassWall> Glass { get; init; } = new();
    internal List<GlassWall> InnerGlass { get; init; } = new();
    /// <summary>半透明な外周の壁の、上面と壁面</summary>
    internal G GlassCap { get; init; } = Shapes.Empty;
    internal IReadOnlySet<Shapes.Face> GlassFaces { get; init; } = new HashSet<Shapes.Face>();
    /// <summary>半透明な手前の壁の後ろに見える床</summary>
    internal G GlassFloor { get; init; } = Shapes.Empty;
    /// <summary>曲線の天井</summary>
    internal List<CeilingShape> Ceilings { get; init; } = new();
    /// <summary>床の高さ</summary>
    public required FloorLevels Levels { get; init; }
    /// <summary>外周の壁・領域の境界の壁・柱を、足元の形と高さで</summary>
    public required Func<List<WallSolid>> Solids { get; init; }
    /// <summary>壁なしの辺の、床の縁</summary>
    public List<FloorRimShape> Rims { get; init; } = new();
    /// <summary>一番近い辺の壁の厚さ</summary>
    public required Func<Coordinate, Coordinate, double> EdgeThickness { get; init; }
}
