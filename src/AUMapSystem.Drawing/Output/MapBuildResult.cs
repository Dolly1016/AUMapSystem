using System.Text.Json.Nodes;
using AUMapSystem.Core;
using G = NetTopologySuite.Geometries.Geometry;

namespace AUMapSystem.Drawing;

/// <summary>
/// 出力の 1 つ（部屋・通路・壁の重ね描き・屋外のオブジェクト・背景）。Png は画像を PNG にした物（キャッシュにあれば。書くときに作り直さない）、
/// Cached はキャッシュの画像を使ったか
/// </summary>
public sealed record BuiltObject(string Id, string Kind, JsonObject Output, Rgba8Image? Image, double Seconds, byte[]? Png = null, bool Cached = false)
{
    public const string Room = "room", Overlay = "overlay", Mesh = "mesh", Outdoor = "outdoor";

    /// <summary>出力の画像のファイル（部屋・通路は image、背景はパターンの texture。無ければ null）</summary>
    public string? ImageFile => (Output["image"] ?? Output["texture"])?.GetValue<string>();
}

/// <summary>マップ全体の生成の結果（ゲーム用の出力一式。まだ書いていない）。Colliders は、ファイルに書くときに初めて計算する</summary>
public sealed record MapBuildResult(
    List<BuiltObject> Objects,
    MinimapBuilder.Result Minimap,
    MinimapRooms.Result MinimapRooms,
    JsonObject? Definition,
    JsonObject Manifest,
    JsonObject RoomsOutput,
    IReadOnlyDictionary<string, RoomBuildResult> Rooms,
    IReadOnlyList<RoomPiece> RoomPieces,
    IReadOnlyList<RoomShape> RoomShapes,
    IReadOnlyDictionary<string, ObjectImage> ObjectImages,
    IReadOnlyDictionary<string, byte[]> SoundFiles,
    IReadOnlyDictionary<string, Rgba8Image> SceneryImages,
    IReadOnlyDictionary<string, Rgba8Image> SceneryFiles,
    IReadOnlyList<(SabotageKind Kind, WorldPoint? At, bool Default)> SabotageButtons,
    IReadOnlyList<BuiltDoor> Doors,
    Lazy<JsonObject> Colliders);
