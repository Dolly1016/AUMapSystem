namespace AUMapSystem.Core;

/// <summary>診断の重さ</summary>
public enum Severity { Error, Warning, Info }

/// <summary>診断の重さを決める（列挙型の値ごとに必ず付ける）</summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class DiagnosticAttribute(Severity severity) : Attribute
{
    public Severity Severity { get; } = severity;
    /// <summary>作っている途中に出るエラー（先にタスクを足して、後からコンソールを置くときなど）。編集の操作は断らず、書き出すときに断る</summary>
    public bool Unfinished { get; init; }
}

/// <summary>
/// 診断のコード。
/// 番号の上の桁は分類:
///   1xxx プロジェクト・建物のファイル・アセット
///   20xx 輪郭・頂点・参照
///   22xx 壁（壁の高さ・壁の影）
///   23xx ドア
///   24xx 建物の中（領域の境界・領域・部屋・柱）
///   25xx 通路
///   26xx 物（小物・コンソール）
///   3xxx パターン・マスク（33xx 音）
///   80xx マップ全体（マップ定義・部屋の種類）
///   81xx 建物の配置（.aumap の buildings[]。建物のファイルの中身ではなく、どの建物をどこに置くか。建物の接続・接続口も）
///   82xx タスク（.aumap の tasks）
///   83xx 背景メッシュ（.aumap の backgrounds、壁色の空間のくり抜き）
///   90xx 画面・出力
///   91xx 編集（建物エディタなどの編集の操作。断った操作と保存）
/// 文章（見出し・本文・詳しい説明）は Resources/Messages.&lt;言語&gt;.json にある（コードには書かない）。
/// </summary>
public enum DiagnosticCode
{
    // ---- 1xxx プロジェクト・建物のファイル・アセット
    [Diagnostic(Severity.Warning)] ProjectMultipleAumap = 1001,
    [Diagnostic(Severity.Error)] ProjectOpenFailed = 1002,
    [Diagnostic(Severity.Error)] FormatOld = 1003,
    [Diagnostic(Severity.Warning)] UidFormat = 1004,
    [Diagnostic(Severity.Error)] BuildingFileMissing = 1101,
    [Diagnostic(Severity.Error)] BuildingReadFailed = 1102,
    [Diagnostic(Severity.Warning)] BuildingIdMismatch = 1103,
    [Diagnostic(Severity.Error)] AssetPackMissing = 1201,
    [Diagnostic(Severity.Warning)] AssetPackHashMismatch = 1202,
    [Diagnostic(Severity.Info)] AssetPackEmbedded = 1203,
    [Diagnostic(Severity.Error)] AssetRefFormat = 1204,
    [Diagnostic(Severity.Error)] AssetPackNotListed = 1205,
    [Diagnostic(Severity.Error)] AssetTypeUnknown = 1206,
    [Diagnostic(Severity.Error)] AssetImageMissing = 1207,
    [Diagnostic(Severity.Warning)] PatternUseMismatch = 1208,
    [Diagnostic(Severity.Warning)] PatternUseUnknown = 1209,
    [Diagnostic(Severity.Error)] AssetPrivateRef = 1210,
    [Diagnostic(Severity.Error)] AssetPrivateMissing = 1211,
    [Diagnostic(Severity.Error)] AssetProjectIdInvalid = 1212,
    [Diagnostic(Severity.Error)] AssetProjectVersionInvalid = 1213,
    [Diagnostic(Severity.Error)] AssetProjectOpenFailed = 1214,
    [Diagnostic(Severity.Error)] AssetRefByName = 1215,
    [Diagnostic(Severity.Error)] AssetValueMissing = 1216,
    [Diagnostic(Severity.Error)] AssetValueInvalid = 1217,
    [Diagnostic(Severity.Warning)] AssetImageNone = 1218,
    [Diagnostic(Severity.Error)] AssetProjectIdMissing = 1219,
    [Diagnostic(Severity.Error)] AssetProjectNameMissing = 1220,
    [Diagnostic(Severity.Error)] ScriptPropertyInvalid = 1221,
    [Diagnostic(Severity.Error)] AssetSoundMissing = 1222,
    [Diagnostic(Severity.Error)] AssetFrameSize = 1223,
    [Diagnostic(Severity.Error)] GameDataMissing = 1224,
    [Diagnostic(Severity.Warning)] AssetKeyUnknown = 1225,

    // ---- 20xx 輪郭・頂点・参照
    [Diagnostic(Severity.Error)] OutlineTooFewVertices = 2001,
    [Diagnostic(Severity.Warning)] VertexIdMissing = 2002,
    [Diagnostic(Severity.Error)] VertexIdDuplicate = 2003,
    [Diagnostic(Severity.Error)] CurveKind = 2004,
    [Diagnostic(Severity.Error)] CurveCircleFraction = 2005,
    [Diagnostic(Severity.Error)] RefVertexNoOutline = 2011,
    [Diagnostic(Severity.Error)] RefVertexUnknown = 2012,
    [Diagnostic(Severity.Error)] RefRoomUnknown = 2013,
    [Diagnostic(Severity.Error)] RefRegionUnknown = 2014,
    [Diagnostic(Severity.Error)] RefBuildingUnknown = 2015,
    [Diagnostic(Severity.Error)] RefDoorUnknown = 2016,

    // ---- 22xx 壁（壁の高さ・壁の影）
    [Diagnostic(Severity.Warning)] WallHeightNoBreakInner = 2203,
    [Diagnostic(Severity.Warning)] WallHeightNoBreakExterior = 2204,
    [Diagnostic(Severity.Error)] WallKindUnknown = 2205,
    [Diagnostic(Severity.Error)] WallOverrideEdge = 2206,
    [Diagnostic(Severity.Error)] WallOverrideRange = 2207,
    [Diagnostic(Severity.Error)] WallOverrideDoor = 2208,
    [Diagnostic(Severity.Error)] WallThicknessRange = 2210,
    [Diagnostic(Severity.Error)] WallFaceUnknown = 2221,
    [Diagnostic(Severity.Error)] ShadingBlendRange = 2211,
    [Diagnostic(Severity.Error)] ShadingPointsRange = 2212,
    [Diagnostic(Severity.Error)] ShadingNoDimensions = 2213,
    [Diagnostic(Severity.Error)] ShadingDimensionUnknown = 2214,
    [Diagnostic(Severity.Error)] ShadingValueUnknown = 2215,
    [Diagnostic(Severity.Error)] ShadingSetEmpty = 2216,
    [Diagnostic(Severity.Error)] ShadingInterpolation = 2217,
    [Diagnostic(Severity.Warning)] EdgeNotOpen = 2218,
    [Diagnostic(Severity.Error)] FloorRimRange = 2219,
    [Diagnostic(Severity.Error)] ScriptValueInvalid = 2220,

    // ---- 23xx ドア
    [Diagnostic(Severity.Error)] DoorIdDuplicate = 2301,
    [Diagnostic(Severity.Error)] DoorOnCurve = 2302,
    [Diagnostic(Severity.Error)] DoorEdgeNotAxis = 2303,
    [Diagnostic(Severity.Error)] DoorOverflow = 2304,
    [Diagnostic(Severity.Warning)] DoorRailLength = 2305,
    [Diagnostic(Severity.Error)] DoorWallHeight = 2307,
    [Diagnostic(Severity.Warning)] DoorKindMismatch = 2308,
    [Diagnostic(Severity.Error)] DoorOnOpenEdge = 2309,
    [Diagnostic(Severity.Error)] OpeningWidthRange = 2310,
    [Diagnostic(Severity.Error)] DoorMechanismUnknown = 2311,
    [Diagnostic(Severity.Error)] DoorMechanismPart = 2312,
    [Diagnostic(Severity.Error)] DoorDistanceRange = 2313,
    [Diagnostic(Severity.Error)] DoorMechanismConflict = 2314,
    [Diagnostic(Severity.Error)] MazeDoorSides = 2315,
    [Diagnostic(Severity.Error)] MazeUnreachable = 2316,
    [Diagnostic(Severity.Error)] MazeExitCount = 2317,
    [Diagnostic(Severity.Error)] MazeDoorLimit = 2318,
    [Diagnostic(Severity.Error)] DoorSystemLimit = 2319,

    // ---- 232x 窓
    [Diagnostic(Severity.Error)] WindowTypeMissing = 2321,
    [Diagnostic(Severity.Error)] WindowOverflow = 2322,
    [Diagnostic(Severity.Error)] WindowHeightRange = 2323,
    [Diagnostic(Severity.Error)] WindowOnOpenEdge = 2324,
    [Diagnostic(Severity.Warning)] WindowOverlap = 2325,
    [Diagnostic(Severity.Warning)] WindowNoEffect = 2326,
    [Diagnostic(Severity.Error)] WindowRowRange = 2327,
    [Diagnostic(Severity.Error)] WindowOnNoWall = 2328,
    [Diagnostic(Severity.Error)] WindowFloorRange = 2329,

    // ---- 233x 曲線の天井
    [Diagnostic(Severity.Error)] CeilingRange = 2331,
    [Diagnostic(Severity.Error)] CeilingLineBack = 2332,
    [Diagnostic(Severity.Error)] CeilingBelowWall = 2333,
    [Diagnostic(Severity.Error)] CeilingOnOpenEdge = 2334,
    [Diagnostic(Severity.Error)] CeilingDoor = 2335,
    [Diagnostic(Severity.Error)] CeilingOverlap = 2336,
    [Diagnostic(Severity.Warning)] CeilingNoEffect = 2337,
    [Diagnostic(Severity.Warning)] CeilingOverRoom = 2338,

    // ---- 24xx 建物の中（領域の境界・領域・部屋・柱）
    [Diagnostic(Severity.Error)] PartitionPassageNotStraight = 2401,
    [Diagnostic(Severity.Error)] PartitionPassageOverflow = 2402,
    [Diagnostic(Severity.Error)] PartitionDoorNotThick = 2403,
    [Diagnostic(Severity.Error)] PartitionDoorNotAxis = 2404,
    [Diagnostic(Severity.Error)] PartitionDoorOverflow = 2405,
    [Diagnostic(Severity.Error)] RegionIdDuplicate = 2411,
    [Diagnostic(Severity.Error)] RegionSeedOutside = 2412,
    [Diagnostic(Severity.Warning)] RegionDuplicate = 2413,
    [Diagnostic(Severity.Error)] FloorDepthRange = 2414,
    [Diagnostic(Severity.Error)] DecontaminationSeconds = 2415,
    [Diagnostic(Severity.Error)] DecontaminationDoors = 2416,
    [Diagnostic(Severity.Error)] DecontaminationOpen = 2417,
    [Diagnostic(Severity.Error)] RegionViewRange = 2418,
    [Diagnostic(Severity.Error)] PartitionSightFrom = 2419,
    [Diagnostic(Severity.Error)] RoomIdDuplicate = 2421,
    [Diagnostic(Severity.Warning)] RoomNoRegions = 2422,
    [Diagnostic(Severity.Error)] PillarTypeOrShape = 2431,
    [Diagnostic(Severity.Error)] PillarPlacement = 2432,
    [Diagnostic(Severity.Warning)] PillarOutsideFloor = 2433,
    [Diagnostic(Severity.Warning)] PillarOverDoor = 2434,
    [Diagnostic(Severity.Warning)] PillarOutsideEdge = 2435,
    [Diagnostic(Severity.Error)] PillarSideUnknown = 2436,

    // ---- 25xx 通路
    [Diagnostic(Severity.Error)] CorridorTooFewEnds = 2512,
    [Diagnostic(Severity.Error)] CorridorEndNotRoom = 2513,
    [Diagnostic(Severity.Error)] CorridorNoRoute = 2514,
    [Diagnostic(Severity.Error)] CorridorOverlap = 2515,
    [Diagnostic(Severity.Error)] CorridorValueRange = 2516,
    [Diagnostic(Severity.Error)] CorridorFrameTypeMissing = 2517,
    [Diagnostic(Severity.Warning)] CorridorEndValueUnused = 2518,

    // ---- 26xx オブジェクト（装飾・コンソール）
    [Diagnostic(Severity.Error)] ObjectIdDuplicate = 2601,
    [Diagnostic(Severity.Error)] ConsoleTaskTypeUnknown = 2602,
    [Diagnostic(Severity.Warning)] ConsoleNoTasks = 2603,
    [Diagnostic(Severity.Error)] ConsoleRoomUnknown = 2604,
    [Diagnostic(Severity.Warning)] ConsoleNoRoom = 2605,
    [Diagnostic(Severity.Error)] ObjectImageInvalid = 2606,
    [Diagnostic(Severity.Error)] ObjectLayerUnknown = 2607,
    [Diagnostic(Severity.Error)] ObjectLayerUnderInBuilding = 2608,
    [Diagnostic(Severity.Error)] ObjectShapeInvalid = 2609,
    [Diagnostic(Severity.Error)] ObjectShapeUseUnknown = 2610,
    [Diagnostic(Severity.Warning)] ObjectShapeSelfIntersecting = 2611,
    [Diagnostic(Severity.Error)] DeviceUnknown = 2612,
    [Diagnostic(Severity.Error)] FrontMaskUseUnknown = 2615,
    [Diagnostic(Severity.Error)] FrontMaskImageInvalid = 2616,
    [Diagnostic(Severity.Error)] FrontMaskDepthInvalid = 2617,
    [Diagnostic(Severity.Error)] ObjectAnimationInvalid = 2618,
    [Diagnostic(Severity.Error)] DecontaminatingObjectUsed = 2619,
    [Diagnostic(Severity.Error)] DecontaminatingObjectAlone = 2620,
    [Diagnostic(Severity.Error)] DeviceWithConsole = 2613,
    [Diagnostic(Severity.Error)] DeviceSettingInvalid = 2614,
    [Diagnostic(Severity.Info)] EmergencyButtonMissing = 2621,
    [Diagnostic(Severity.Error)] EmergencyButtonDuplicate = 2622,
    [Diagnostic(Severity.Error)] MonitorNoCamera = 2623,
    [Diagnostic(Severity.Error)] MonitorTooManyCameras = 2624,
    [Diagnostic(Severity.Warning)] CameraNoMonitor = 2625,
    [Diagnostic(Severity.Warning)] ObjectModelMissing = 2626,
    [Diagnostic(Severity.Info)] ObjectModelUnfinished = 2627,
    [Diagnostic(Severity.Warning)] ConsoleTaskUnused = 2628,

    // ---- 27xx ベント
    [Diagnostic(Severity.Error)] VentStyleUnknown = 2701,
    [Diagnostic(Severity.Error)] VentLinkMissing = 2702,
    [Diagnostic(Severity.Error)] VentLinkDuplicate = 2703,
    [Diagnostic(Severity.Error)] VentTooManyLinks = 2704,
    [Diagnostic(Severity.Warning)] VentOutsideFloor = 2705,
    [Diagnostic(Severity.Warning)] OutdoorVentUnreachable = 2706,

    // ---- 29xx 移動装置（はしご・ジップライン・移動足場）
    [Diagnostic(Severity.Error)] TransportIdDuplicate = 2901,
    [Diagnostic(Severity.Error)] TransportKindUnknown = 2902,
    [Diagnostic(Severity.Error)] TransportStyleUnknown = 2903,
    [Diagnostic(Severity.Error)] TransportSettingInvalid = 2904,
    [Diagnostic(Severity.Error)] TransportBuildingUnknown = 2905,
    [Diagnostic(Severity.Warning)] TransportBuildingUnplaced = 2906,
    [Diagnostic(Severity.Error)] LadderNotVertical = 2907,
    [Diagnostic(Severity.Error)] TransportTooShort = 2908,
    [Diagnostic(Severity.Error)] LadderTooMany = 2909,
    [Diagnostic(Severity.Warning)] TransportEndOutsideFloor = 2910,

    // ---- 28xx サボタージュ・ミニゲーム
    [Diagnostic(Severity.Error)] SabotageKindUnknown = 2801,
    [Diagnostic(Severity.Error)] SabotageKindDuplicate = 2802,
    [Diagnostic(Severity.Error)] SabotageSecondsInvalid = 2803,
    [Diagnostic(Severity.Error)] SabotageFixUnknown = 2804,
    [Diagnostic(Severity.Error)] SabotageConsoleCount = 2805,
    [Diagnostic(Severity.Warning)] SabotageConsoleUnused = 2806,
    [Diagnostic(Severity.Error)] SabotageConsoleNumber = 2807,
    [Diagnostic(Severity.Error)] MinigameInvalid = 2811,
    [Diagnostic(Severity.Error)] MinigameMismatch = 2812,
    [Diagnostic(Severity.Error)] TaskTypeFixed = 2813,

    // ---- 3xxx パターン・マスク
    [Diagnostic(Severity.Error)] PatternWallMissing = 3001,
    [Diagnostic(Severity.Error)] PatternFloorMissing = 3002,
    [Diagnostic(Severity.Error)] ScriptFailed = 3030,
    [Diagnostic(Severity.Error)] PatternUnknown = 3003,
    [Diagnostic(Severity.Error)] PatternRefNoPack = 3004,
    [Diagnostic(Severity.Error)] PatternValueUnknown = 3005,
    [Diagnostic(Severity.Error)] PatternDimensionUnknown = 3006,
    [Diagnostic(Severity.Error)] PatternNameEmpty = 3007,
    [Diagnostic(Severity.Error)] PatternDimensionDuplicate = 3008,
    [Diagnostic(Severity.Error)] PatternNoTextures = 3009,
    [Diagnostic(Severity.Error)] PatternCoordinateTooLong = 3010,
    [Diagnostic(Severity.Error)] PatternSizeMismatch = 3011,
    [Diagnostic(Severity.Error)] PatternCoordinateDuplicate = 3012,
    [Diagnostic(Severity.Error)] PatternDefault = 3013,
    [Diagnostic(Severity.Error)] PatternNoTexture = 3014,
    [Diagnostic(Severity.Error)] MaskImageMissing = 3101,
    [Diagnostic(Severity.Error)] MaskReadFailed = 3102,
    [Diagnostic(Severity.Error)] MaskTargetUnknown = 3103,
    [Diagnostic(Severity.Error)] MaskRegionUnknown = 3104,
    [Diagnostic(Severity.Error)] MaskLayerConfig = 3105,
    [Diagnostic(Severity.Error)] MaskLayerNotFound = 3106,
    [Diagnostic(Severity.Error)] MaskLayerName = 3107,
    [Diagnostic(Severity.Error)] MaskLayerMissing = 3108,
    [Diagnostic(Severity.Error)] MaskValueUnknown = 3109,
    [Diagnostic(Severity.Error)] MaskLayerUnused = 3110,
    [Diagnostic(Severity.Error)] ArtworkImageMissing = 3201,
    [Diagnostic(Severity.Error)] ArtworkReadFailed = 3202,
    [Diagnostic(Severity.Warning)] ArtworkNoMask = 3203,

    // ---- 33xx 音
    [Diagnostic(Severity.Error)] SoundReadFailed = 3301,

    // ---- 80xx マップ全体（マップ定義・部屋の種類）
    [Diagnostic(Severity.Warning)] MapSystemTypeBuiltin = 8001,
    [Diagnostic(Severity.Warning)] MapSystemTypeUnknown = 8002,
    [Diagnostic(Severity.Error)] MapColorInvalid = 8003,
    [Diagnostic(Severity.Error)] MapRoomTypeDuplicate = 8004,
    [Diagnostic(Severity.Error)] DoorOpeningUnknown = 8005,
    [Diagnostic(Severity.Error)] DoorCloseSecondsInvalid = 8006,
    [Diagnostic(Severity.Warning)] SpawnOutsideGround = 8007,
    [Diagnostic(Severity.Error)] SpawnRadiusInvalid = 8008,
    [Diagnostic(Severity.Error)] AmbientValueInvalid = 8009,

    // ---- 81xx 建物の配置
    [Diagnostic(Severity.Error)] PlacementIdDuplicate = 8101,
    [Diagnostic(Severity.Error)] PlacementPositionMissing = 8102,
    [Diagnostic(Severity.Error)] PlacementBuildingTwice = 8103,
    [Diagnostic(Severity.Warning)] PlacementPositionIgnored = 8104,
    [Diagnostic(Severity.Error)] AttachBuildingUnknown = 8105,
    [Diagnostic(Severity.Error)] AttachDoorUnknown = 8106,
    [Diagnostic(Severity.Error)] AttachNotRoom = 8107,
    [Diagnostic(Severity.Error)] AttachCycle = 8108,
    [Diagnostic(Severity.Error)] AttachSideMismatch = 8109,
    [Diagnostic(Severity.Warning)] AttachDoorWidthMismatch = 8111,
    [Diagnostic(Severity.Error)] AttachDoorUsedTwice = 8112,
    [Diagnostic(Severity.Info)] AttachPositionIgnored = 8113,
    [Diagnostic(Severity.Error)] AttachDoorUsedByCorridor = 8114,
    [Diagnostic(Severity.Error)] AttachWallHeightMismatch = 8115,

    // ---- 82xx タスク
    [Diagnostic(Severity.Warning)] TaskDuplicate = 8201,
    [Diagnostic(Severity.Error)] TaskStartAtUnknown = 8202,
    [Diagnostic(Severity.Error, Unfinished = true)] TaskNoConsole = 8203,
    [Diagnostic(Severity.Error, Unfinished = true)] TaskTooFewConsoles = 8204,
    [Diagnostic(Severity.Error)] TaskDefinitionInvalid = 8205,
    [Diagnostic(Severity.Warning)] TaskListEmpty = 8206,
    [Diagnostic(Severity.Error, Unfinished = true)] TaskConsoleMismatch = 8207,

    // ---- 83xx 背景メッシュ（.aumap の backgrounds と style.wall.massHoles）
    [Diagnostic(Severity.Error)] BackgroundIdDuplicate = 8301,
    [Diagnostic(Severity.Error)] ShapeInvalid = 8302,
    [Diagnostic(Severity.Warning)] BackgroundEmpty = 8303,
    [Diagnostic(Severity.Error)] PaintInvalid = 8304,
    [Diagnostic(Severity.Warning)] PaintTooMany = 8305,
    [Diagnostic(Severity.Warning)] PaintMaskMissing = 8306,

    // ---- 84xx 景色・パララックス
    [Diagnostic(Severity.Error)] SceneryInvalid = 8401,
    [Diagnostic(Severity.Error)] SceneryIdDuplicate = 8402,
    [Diagnostic(Severity.Error)] ParallaxInvalid = 8403,
    [Diagnostic(Severity.Error)] ParallaxNotAllowed = 8404,

    // ---- 90xx 画面・出力
    [Diagnostic(Severity.Error)] OutputReadFailed = 9001,
    [Diagnostic(Severity.Error)] BuildFailed = 9002,

    // ---- 91xx 編集
    [Diagnostic(Severity.Error)] EditVertexReferenced = 9101,
    [Diagnostic(Severity.Error)] EditInsertOnCurve = 9102,
    [Diagnostic(Severity.Error)] EditTooFewVertices = 9103,
    [Diagnostic(Severity.Error)] EditMaskNotEditable = 9105,
    [Diagnostic(Severity.Error)] EditSaveFailed = 9106,
    [Diagnostic(Severity.Info)] EditSaved = 9107,
    [Diagnostic(Severity.Error)] EditTooFewPartitionPoints = 9108,
    [Diagnostic(Severity.Error)] EditAssetNameTaken = 9109,
    [Diagnostic(Severity.Error)] EditAssetNameInvalid = 9110,
    [Diagnostic(Severity.Error)] EditAssetExportFailed = 9111,
    [Diagnostic(Severity.Info)] EditAssetExported = 9112,
}
