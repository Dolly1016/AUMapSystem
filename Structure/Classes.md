# クラス図

主なクラスだけを書く。`+` は外から使う物。

## 読む・書く（AUMapSystem.Core）

```mermaid
classDiagram
    direction LR
    class MapProject {
        +MapDocument Map
        +Buildings
        +Unplaced
        +Packs
        +MapLayout Layout
        +Load(aumapPath, diagnostics)$ MapProject
        +With(map, buildings, unplaced, files) MapProject
    }
    class ProjectFiles {
        +Read(relative)
        +With(changes) ProjectFiles
        +Draft(relative) IFileDraft
        +Revision(aumap) string
    }
    class ProjectStore {
        +Open(root)$ ProjectStore
        +Commit(changes, label, author, ops) ChangeRecord
        +Revert(number, label, author) ChangeRecord
        +History(root)$
        +LastUndoable(history)$ ChangeRecord
    }
    class ChangeRecord {
        +int Number
        +Time
        +string Author
        +string Label
        +int Reverts
        +Files
        +Ops
        +bool Done
    }
    class LoadedBuilding {
        +BuildingPlacement Placement
        +Building Building
        +Origin
    }
    class MapLayout {
        +Parent
        +DrawOrder
        +Connections
    }
    class AssetPack
    class DiagnosticLog {
        +Items
        +HasErrors
    }
    class ProjectValidator
    class FileCheck {
        +Add(code, pointer, values)
    }
    class MapValidator
    class BuildingValidator
    class ObjectValidator
    class DeviceValidator
    class TaskValidator {
        +Rooms(project, task, built, log)$
    }
    class TaskNeeds {
        +Needs
        +Missing(consoles) ConsoleNeed[]
        +Of(project, task, consoles)$ TaskNeeds
    }
    class ConsoleNeed {
        +Step
        +Match
        +First
        +Last
        +Room
        +Accepts(console, type)
    }
    class ConsoleUse {
        +TaskTypes
        +Steps
        +Number
        +Room
        +All(project)$ ConsoleUse[]
    }
    class AssetKind {
        <<abstract>>
        +Section
        +Fields AssetField[]
        +TextKeys
        +Template()
        +Preview(pack, def)
        +Describe(entry, into)
        +OfSection(section)$ AssetKind
    }
    class PillarType {
        +Foot
        +Of(def, over)$ PillarType
    }
    class PillarFoot {
        <<abstract>>
    }
    ProjectValidator ..> MapValidator
    ProjectValidator ..> BuildingValidator
    ProjectValidator ..> ObjectValidator
    ProjectValidator ..> DeviceValidator
    ProjectValidator ..> TaskValidator
    TaskValidator ..> TaskNeeds : タスクに必要なコンソール
    TaskNeeds ..> "*" ConsoleNeed
    ConsoleNeed ..> ConsoleUse : 受け付けるか
    MapValidator ..> FileCheck
    BuildingValidator ..> FileCheck
    ObjectValidator ..> FileCheck
    FileCheck ..> DiagnosticLog : ファイルの場所を付けて知らせる
    AssetPack ..> AssetKind : 節ごとの種類
    PillarType *-- PillarFoot
    class ObjectHost {
        +string Building
        +string File
        +Origin
        +Objects
        +All(project)$
        +Find(project, building)$ ObjectHost
    }
    ObjectHost ..> MapProject : 建物か屋外
    class PlacedTransport {
        +WorldPoint From
        +WorldPoint To
        +All(project)$
        +Usable(project)$
    }
    class TransportShapes {
        +Pieces(transport)$
        +StopAt(transport, end, other)$ WorldPoint
    }
    PlacedTransport ..> MapProject : 端をワールド座標にする
    TransportShapes ..> PlacedTransport : 描く部品の並び
    MapProject *-- ProjectFiles
    MapProject *-- "*" LoadedBuilding
    MapProject *-- "*" AssetPack
    MapProject *-- MapLayout
    MapProject ..> ProjectValidator : 読んだ後に検査
    ProjectValidator ..> DiagnosticLog
    ProjectStore ..> "*" ChangeRecord : 記録する
    ChangeRecord *-- "*" ChangedFile
```

- `MapProject` は読むだけの物。変えるのは、下の操作だけ。
- `AssetKind` は、アセットの種類（パターン・ドア・柱・音など）。種類で変わること（ひな形・検査・プレビュー・一覧に出す値）は、種類ごとのクラスに書く。新しい種類を足すときは、クラスを 1 つ足して `AssetKind.Defined` に並べる。
- 検査は、話題ごとのクラス（`MapValidator` など）に分ける。どれも `FileCheck` を通して、ファイルの中の場所を付けて知らせる。
- `ObjectHost` は、オブジェクトを置いた所（建物か屋外）。ベント・装置・コンソールを探す所は、どれもこれを使うので、屋外だけの別の処理は要らない。
- `PlacedTransport` は、端をワールド座標にした移動装置。`TransportShapes` は、その部品（画像と位置）。画像・ゲーム用の出力・エディタのつまみは、どれもこの 2 つから作る。
- `ProjectFiles` は、ファイルの上に「まだ書いていない変更」を重ねて読める。書く前の検査は、これで書いた後と同じ物を読む。編集中の画像は、書くときまで PSD にせずに `IFileDraft` のまま重ねる。
- `ProjectStore` は、入力を書くただ 1 つの窓口。開いている間はほかの処理は書けず、途中で止まった変更は、次に開いたときに書く前へ戻す。

## 操作（AUMapSystem.Operations）

```mermaid
classDiagram
    direction LR
    class Changes {
        +Apply(aumapPath, request, dryRun, allowErrors)$ ChangeResult
        +Revert(aumapPath, number, author)$ ChangeRecord
        +Preview(project, ops, diagnostics)$
        +Run(draft, ops, aliases)$
    }
    class ChangeRequest {
        +Ops
        +string Author
        +string Label
        +string Expect
        +Parse(json)$ ChangeRequest
    }
    class ChangeResult {
        +MapProject Project
        +Diagnostics
        +NewErrors
        +Change
        +Added
        +Files
    }
    class OperationCatalog {
        +Parse(name, arguments)$ Operation
        +Matching(name)$
        +Summary(names)$
        +Describe(names)$
    }
    class MemberText {
        +Of(member)$ string
    }
    class Operation {
        <<abstract>>
        +Apply(draft) string
        +Label(draft) string
    }
    class BuildingOperation {
        <<abstract>>
        +string Building
    }
    class MapDraft {
        +MapDocument Map
        +MapProject Project
        +Building(selector)
        +Door(building, selector)
        +Host(building) ObjectHost
        +SetObjects(host, objects)
        +Vertex(building, selector)
        +Asset(section, selector)
        +MaskImage(mask) MaskImage
        +Set(building)
        +SetImage(file, image)
        +Changes()
    }
    class Patch {
        +Has(key)
        +Apply(value, clear)
    }
    class ModelShape {
        +Check(type, node, path)$
        +Describe(type, types)$
    }
    class RoomLayout {
        +Rooms
        +SystemTypes
        +Buildings
        +Of(project)$ RoomLayout
    }
    ReplaceRooms ..> RoomLayout : 部屋割りの全体
    class Translations {
        +Keys(map)$
        +Of(map, key)$
    }
    class AssetDraft {
        +Info
        +Pack
        +Asset(selector)
        +Put(section, uid, def)
        +Remove(item)
        +SetMedia(path, bytes)
        +MoveMedia(from, to)
        +Changes
    }
    MapDraft *-- AssetDraft : ローカルアセット・アセットプロジェクト
    Operation <|-- AssetOperation
    AssetOperation <|-- AddAsset
    AssetOperation ..> AssetDraft : 変える
    class TranslationKey {
        +Kind
        +Name
    }
    Operation <|-- SetTranslation
    SetTranslation ..> Translations
    Translations ..> TranslationKey
    Operation <|-- ReplaceRooms
    Changes ..> ChangeRequest
    Changes ..> ChangeResult
    Changes ..> OperationCatalog
    Changes ..> MapDraft
    Changes ..> ProjectStore
    OperationCatalog ..> Operation : 作る
    OperationCatalog ..> ModelShape : 引数の検査と説明
    ModelShape ..> MemberText : 項目の説明（コードのコメント）
    Operation <|-- BuildingOperation
    Operation <|-- SetMap
    Operation <|-- AddRoom
    class ObjectOperation {
        <<abstract>>
        +string Building
    }
    Operation <|-- ObjectOperation
    ObjectOperation <|-- AddObject
    ObjectOperation <|-- TransferObject
    ObjectOperation <|-- AddVent
    ObjectOperation ..> ObjectHost : 建物を書かなければ屋外
    class TransportOperation {
        <<abstract>>
        +string Transport
    }
    Operation <|-- AddTransport
    Operation <|-- TransportOperation
    TransportOperation <|-- SetTransport
    TransportOperation <|-- RemoveTransport
    TransportOperation <|-- DuplicateTransport
    BuildingOperation <|-- MoveBuilding
    BuildingOperation <|-- AddDoor
    BuildingOperation <|-- MaskOperation
    MaskOperation <|-- PaintMaskLayer
    Operation <|-- FrontMaskOperation
    FrontMaskOperation ..> FrontMaskOwner
    Operation ..> MapDraft : 変える
    Operation ..> Patch : 引数 set
```

- 操作は 1 つが 1 つの型（図は一部）。`[Operation("building.move", …)]` を付けると、`aumap-cli ops` と `apply` の両方に出る。
- `Changes.Preview` は、書かずに、適用した後の姿だけを作る（`aumap-render building --ops`・`regions --ops`）。
- 建物・ドアなどは、UID・表示名・その回に付けた別名（`"as": "$名前"`）で指せる。探すのは `MapDraft`。

## 画像（AUMapSystem.Imaging）

```mermaid
classDiagram
    direction LR
    class MaskImage {
        +Layers
        +Open(bytes, name)$ MaskImage
        +Create(width, height, reference)$ MaskImage
        +Add(name) MaskImage
        +Paint(key, pixels) MaskImage
        +Move(key, target, above) MaskImage
        +ToBytes()
    }
    class PixelTiles {
        +Tile(column, row)
        +ToRgba()
    }
    class MaskStroke {
        +LineTo(x, y)
        +Pixels
    }
    class Brush {
        +double Size
        +double Hardness
        +double Opacity
        +bool Erase
    }
    class ArtworkImage {
        +Export(image, at, ppu, current, name)$
    }
    class PsdLayers {
        +Open(bytes, path)$
        +ToBytes(psd)$
    }
    class LayeredImage {
        +Read(files, path)$
    }
    MaskImage ..|> IFileDraft
    MaskImage ..> PixelTiles : レイヤーの画素
    MaskImage ..> PsdLayers
    MaskStroke ..> PixelTiles : 塗る前と後
    MaskStroke ..> Brush
    ArtworkImage ..> PsdLayers
    LayeredImage ..> PsdLayers
```

- `MaskImage` と `PixelTiles` の中身は変えず、編集した物を新しく作る。変わっていない所は前の物と共有するので、元に戻すための姿をいくつも持てる。
- `aumap-cli` の操作も、エディタの画面で塗っている途中も、同じ `MaskStroke` を使うので、同じ画素になる。

## 生成（AUMapSystem.Drawing）

```mermaid
classDiagram
    direction LR
    class MapBuilder {
        +Run(project, diagnostics, images, cache)$ MapBuildResult
    }
    class MapBuildResult {
        +Objects
        +Minimap
        +Manifest
        +Definition
        +RoomsOutput
    }
    class BuiltObject {
        +string Id
        +string Kind
        +Output
        +Image
    }
    class OutputFiles {
        +Write(result, dir)$
    }
    class ColliderBuilder {
        +Output()
    }
    class ColliderNetwork {
        +Faces
        +Borders(keep)
        +Simplify(line, tolerance)$
        +Split(line, size)$
    }
    ColliderBuilder ..> ColliderNetwork : 区画に分けて、人が入れる区画の縁だけを残す
    MapBuilder ..> ColliderBuilder : ゲーム用の当たり判定と影の線（書くときに計算する）
    class SoundBuilder {
        +Build(project, rooms, ground, diagnostics)$
    }
    class SoundData {
        +Read(bytes)$ SoundData
        +ToWav(volume)
        +Peaks(count)
    }
    MapBuilder ..> SoundBuilder : 足音・環境音・効果音
    SoundBuilder ..> SoundData
    class GameZip
    class BuildCache
    class MapImage {
        +Draw(project, result, game, view, ppu, overlays)$ Rgba8Image
        +DefaultView(project, result)$ WorldRect
    }
    MapBuilder ..> RoomBuilder : 部屋の形
    MapBuilder ..> RoomRenderer : 部屋の画像
    MapBuilder ..> LinkCorridors : 通路を部屋の形にする
    class WallFace {
        +bool South
        +bool Outer
        +string Pattern
    }
    class WallJoins {
        +Parts
        +Seams
        +Of(room, others)$ WallJoins
    }
    class CeilingLines {
        +Of(outline, along)$ CeilingLines
        +Line(ceiling, tolerance)
        +Split(ceiling, index, tolerance)
        +Usual(height)$
    }
    class PlacedCurve {
        +Line()
        +Move(index, to)
        +Split(index)
    }
    class GlassEdges {
        +Caps
        +Build
    }
    class GlassRuns {
        +Of(project, building)$ GlassRun
    }
    class ScriptCurve {
        +path
        +region
        +points
    }
    ScriptCurve ..> PlacedCurve : 描いた線の形
    GlassEdges ..> GlassRuns : 続いた半透明な壁
    class CeilingShape {
        +HeightAt
    }
    class RoomOutline {
        +Vertices
        +Ring
        +Segments
        +HeightOf(edge)
        +ThicknessOf(edge)
        +IsOpen(edge)
    }
    class RoomShell {
        +F
        +R
        +Bfull
        +B
        +InnerFaces
        +ExteriorFaces
    }
    class HiddenWalls {
        +All
        +Faces
    }
    class RoomDoors
    class RoomPillars
    class PartitionWalls {
        +Walls
        +Passages
        +Dividers
        +Doors
    }
    class RoomCollision {
        +Walls()
        +Shadows()
    }
    class MinimapShape {
        +Fill
        +Lines
        +Center
    }
    class RoomCanvas {
        +Bounds
        +Min
        +Size
    }
    class RoomOutput {
        +ToJson()
    }
    RoomBuilder ..> RoomOutline : 1. 輪郭
    RoomBuilder ..> RoomShell : 2. 外周の壁
    RoomBuilder ..> RoomDoors : 3. ドアと通行口
    RoomBuilder ..> RoomPillars : 4. 柱
    RoomBuilder ..> PartitionWalls : 5. 領域の境界の壁
    RoomBuilder ..> RoomCollision : 6. 当たり判定と影
    RoomBuilder ..> MinimapShape : 7. ミニマップに描く形
    RoomBuilder ..> RoomOutput : 8. ゲーム用の出力
    RoomShell *-- HiddenWalls : 埋め込みと枠線の壁
    RoomShell ..> CeilingShape : 曲線の天井の形
    RoomShell ..> GlassEdges : 半透明な壁
    PartitionWalls ..> RoomDoors : ドアの形
    RoomOutput *-- RoomCanvas
    RoomOutput *-- MinimapShape
    CeilingShape ..> CeilingLines : 天井の線
    RoomShell ..> WallFace : 内壁・外壁の決定
    WallJoins ..> WallFace : ほかの建物と続く所
    RoomRenderer ..> WallJoins : 継ぎ目なく描く
    MapBuilder ..> MeshBuilder : 背景
    MapBuilder ..> ObjectsBuilder : オブジェクト
    MapBuilder ..> TransportBuilder : 移動装置
    MapBuilder ..> DoorSystemBuilder : 除染室と迷路
    RoomBuilder ..> SightLines : 見通しの影の線
    MapImage ..> Viewer : 1 人から見える範囲
    MapImage ..> TransportPictures : 移動装置の画像
    MapBuilder ..> MinimapBuilder : ミニマップ
    MapBuilder ..> MinimapRooms : 部屋ごとのミニマップ
    MapBuilder ..> MapRooms : 部屋割り
    MapBuilder ..> BuildCache
    MapBuilder ..> MapBuildResult
    MapBuildResult *-- "*" BuiltObject
    OutputFiles ..> MapBuildResult : build/output に書く
    GameZip ..> OutputFiles : 出力を 1 つにまとめる
    MapImage ..> MapBuildResult : 1 枚の画像にする
    MapImage ..> DoorSprites
    class MinimapPicture {
        +Rect
        +Ppu
        +Draw(map, names) Rgba8Image
    }
    MinimapPicture ..> MapBuildResult : 見て確かめる画像にする
```

## エディタ（AUMapSystem.Editor）

```mermaid
classDiagram
    direction LR
    class MainWindow
    class MapSession {
        +MapProject Project
        +Diagnostics
        +MapPicture Picture
        +Apply(label, ops)
        +Undo()
        +Redo()
        +MapPicture Picture
        +MapPicture Detail
        +Look(visible, ppu, show)
        +Reload()
        +Try(op)
        +Add(label, op) string
        +SetHidden(key, hide)
    }
    class Tools {
        +Cli(input, args)$ ToolResult
        +Render(args)$ ToolResult
        +Game(progress, cancel, args)$ ToolResult
    }
    class ToolResult {
        +int ExitCode
        +Output
        +Diagnostics(key)
    }
    class WorldCanvas {
        <<abstract>>
    }
    class MapCanvas {
        +Picked
        +BuildingMoved
        +SpawnMoved
        +ObjectChanged
        +TransportMoved
    }
    class TransportHandles {
        +Hit(transport, screen, world) bool
        +Press(transport, screen)
        +Draw(ctx, transport, moving)
    }
    MapCanvas *-- TransportHandles : 移動装置の端のつまみ
    class ObjectHandles {
        +Press(project, o, screen, at) ObjectGrab
        +RemovePoint(o, screen)
        +Draw(ctx, project, o)
    }
    class ObjectFields {
        +Show()
    }
    MapCanvas *-- ObjectHandles : 屋外のオブジェクトのつまみ
    BuildingCanvas *-- ObjectHandles
    InspectorPanel ..> ObjectFields : 屋外のオブジェクトの設定
    BuildingPanel ..> ObjectFields
    class BuildingSpot {
        <<static>>
        +Find(project, width, depth, visible)$ WorldPoint
    }
    class MapTree {
        +Picked
        +Requested
        +EditRequested
        +MeshRequested
    }
    class SystemTree {
        +Picked
        +OpenRequested
        +SettingsRequested
    }
    MainWindow *-- SystemTree
    SystemTree *-- SortableTree
    SystemTree ..> MapSystems : マップの中のシステムの一覧
    class MapPlay {
        +Read()
        +Draw()
    }
    MapSession *-- MapPlay : 動かして見る画像
    MapPlay ..> SceneryField : 粒の位置（ゲームと同じ計算）
    MainWindow *-- MapSession
    MainWindow ..> BuildingWindow : 開く
    MainWindow ..> RoomAssignWindow : 開く
    MainWindow ..> MinimapWindow : 開く
    MainWindow ..> MeshWindow : 開く
    MainWindow ..> TranslationWindow : 開く
    MainWindow ..> AssetWindow : 開く
    MainWindow *-- MapCanvas
    MainWindow *-- MapTree
    MainWindow *-- InspectorPanel
    MainWindow ..> AddDialog : 建物・背景の追加
    MainWindow ..> BuildingSpot : 追加する建物を置く所
    InspectorPanel *-- PropertySheet
    InspectorPanel ..> FieldEdit : 欄を 1 つ変えた
    FieldEdit ..> MapSession : 書く
    FieldEdit ..> ExternalChange : 同じ値が外部で変わったとき
    MainWindow *-- ErrorListPanel
    MainWindow *-- StatusBar
    MapCanvas --|> WorldCanvas
    MapTree *-- SortableTree
    MapSession ..> Tools
    MapSession *-- MapPicture
    Tools ..> ToolResult
```

### 始めるとき

```mermaid
classDiagram
    direction LR
    class AppWindows {
        <<static>>
        +Open(path)$ string
        +OpenAssetProject(path)$ AssetWindow
        +Start()$ StartWindow
        +GameDataChanged()$
    }
    class NewProjectWindow {
        +Result
    }
    class SetupWindow {
        +Completed
    }
    class GameImportProgress {
        +Run(folder) bool
        +Cancel()
    }
    class FoundGames {
        +Chosen
        +Ask()
    }
    App ..> AppWindows
    App ..> SetupWindow : 初めてのとき
    AppWindows ..> StartWindow : 開く
    AppWindows ..> MainWindow : 開く
    AppWindows ..> AssetWindow : 開く
    StartWindow ..> NewProjectWindow : 開く
    NewProjectWindow ..> Tools : new
    MainWindow ..> GameImportWindow : 開く
    MainWindow ..> PackWindow : 開く
    PackWindow ..> AssetStore : 手元の一覧
    PackWindow ..> MapSession : pack.add・pack.remove
    PackWindow ..> Tools : packs --import
    PackWindow *-- AssetListPanel
    MainWindow *-- AssetListPanel : 下のタブ
    SetupWindow *-- GameImportProgress
    GameImportWindow *-- GameImportProgress
    SetupWindow *-- FoundGames
    GameImportWindow *-- FoundGames
    FoundGames ..> Tools : find
    GameImportProgress ..> Tools : import
```

- アセットパックのウィンドウは、編集を溜めない。押すたびに 1 つの変更として書くので、主な画面で元に戻せる。
- 抽出を終えたら、開いているマップとアセットプロジェクトを読み直す（`AppWindows.GameDataChanged`）。起動したときは、指定してある Among Us が変わっていれば、裏で抽出し直す（`AppWindows.UpdateGameData`）。

### 編集を溜めるウィンドウの土台

```mermaid
classDiagram
    direction LR
    class EditWindow {
        <<abstract>>
        +Save() bool
        +CloseAsking() bool
        +Gone
    }
    class PendingEdit {
        <<abstract>>
        +Project
        +Dirty
        +Version
        +Pending
        +Apply(label, ops)
        +Preview(ops) bool
        +Undo()
        +Redo()
        +Reset(project)
        +Exists(project) bool
        +Conflicts(project) bool
        +Rebase(project) bool
        +Overwrite(project) bool
        +Held(project, changes) HeldEdit
    }
    class ExternalChange {
        +Ask(owner, title, changes)$ ExternalChangeChoice
        +Write(project, held)$ string
        +ShowHeld(owner, title, path)$
    }
    class LatestTask {
        +Request()
        +Busy
        +Started
        +Failed
    }
    EditWindow *-- PendingEdit
    EditWindow *-- ErrorListPanel
    EditWindow *-- StatusBar
    EditWindow ..> MapSession : 保存
    EditWindow ..> ExternalChange : 外部で変更されたとき
    ExternalChange ..> HeldEdit : 書き出す
    PendingEdit ..> Changes : 画面の中で適用
    BuildingWindow --|> EditWindow
    RoomsWindow --|> EditWindow
    TranslationWindow --|> EditWindow
    BuildingEdit --|> PendingEdit
    RoomsEdit --|> PendingEdit
    TranslationEdit --|> PendingEdit
```

- `PendingEdit` は、`aumap-cli` と同じ操作を画面の中だけで適用して、保存するまで溜める。書くのは `aumap-cli`。
- 編集を溜めるウィンドウを増やすときは、`EditWindow` と `PendingEdit` から作る。保存・元に戻す・外部の変更との調整は土台がする。派生が決めるのは、編集する範囲（`Conflicts`・`Restore`・`Held`）だけ。
- `LatestTask` は、編集に合わせて `aumap-render` を動かす。動いている間に変わったら、終わってからもう 1 度だけ動かす。

### 建物エディタ

```mermaid
classDiagram
    direction LR
    class BuildingWindow {
        +SetMode(mode)
    }
    class BuildingEdit {
        +Building
        +Image(mask) MaskImage
        +FrontMasks
        +Renewed
    }
    class BuildingCanvas {
        +Mode
        +PaintBrush
        +PaintLayer
        +Playing
        +SelectionChanged
        +Show(picture)
    }
    class MotionClock {
        +At(time) MotionState
    }
    class MotionWave {
        +At(time)
        +Sum(waves, time)
    }
    class AnimationTimer {
        +Running
    }
    class BuildingPanel {
        +Refresh()
    }
    class BuildingDrawer {
        +Request()
        +Plain()
        +Drawn
        +Failed
    }
    BuildingWindow *-- BuildingEdit
    BuildingWindow *-- BuildingCanvas
    BuildingWindow *-- BuildingPanel
    BuildingWindow *-- BuildingDrawer
    class PaintTools {
        +LayerPanel
        +BrushPanel
        +SetEraser(erase)
        +PaintFront(key, target)
        +Refresh()
    }
    class FrontMaskOwner {
        +Label(project)
        +Mask
        +DepthY
        +Selector
        +Place(project, width, height) MaskPlacement
    }
    BuildingEdit ..> FrontMaskOwner : 前面マスクを塗る物
    BuildingWindow *-- PaintTools
    PaintTools *-- SortableTree
    PaintTools ..> BuildingEdit : 操作を適用
    PaintTools ..> BuildingCanvas : 塗るレイヤーとブラシ
    PaintTools ..> BuildingDrawer : カスタムレイヤーに書き出す画像
    PaintTools ..> MaskLayerWindow : 調整レイヤーの設定
    BuildingCanvas --|> WorldCanvas
    BuildingCanvas ..> MotionClock : 動く画像の姿
    BuildingCanvas *-- AnimationTimer
    MotionClock *-- "*" MotionWave : 項目ごとに足し合わせる
    BuildingCanvas ..> BuildingEdit : 操作を適用
    BuildingPanel ..> BuildingEdit : 操作を適用
    BuildingPanel ..> BuildingCanvas : 選択
    BuildingPanel *-- PropertySheet
    BuildingDrawer *-- LatestTask
    BuildingDrawer ..> Tools
    BuildingDrawer ..> BuildingPicture
```

### 部屋割りとミニマップ

```mermaid
classDiagram
    direction LR
    class RoomsWindow {
        <<abstract>>
        +Edit
        +List
    }
    class RoomAssignWindow
    class MinimapWindow
    class DevicesWindow
    class DevicesEdit {
        +Vents
        +Links
        +Sabotages
        +Tasks(list)
        +Consoles(type)
        +Link(from, to)
        +SetSabotage(kind, set)
        +SetTasks(label, list, tasks)
        +Remove(selection)
    }
    class DevicesCanvas
    class DevicesPanel
    class RoomsEdit {
        +Rooms
        +CustomTypes
        +Areas
        +RoomOf(area)
        +Assign(area, room)
        +AddRoom(area)
        +RemoveRoom(id)
        +NewTypeFor(room)
        +PlacesOf(room) MinimapPlaces
        +ResetPlaces()
        +Renewed
    }
    class RoomArea {
        +Building
        +Corridor
        +Index
        +Shape
        +Region
    }
    class RoomsCanvas {
        <<abstract>>
        +Picked
        +Message
        +FitAll()
    }
    class RoomAssignCanvas {
        +Brush
    }
    class MinimapCanvas {
        +Selected
        +Show(picture)
    }
    class RoomListPanel {
        +Selected
        +SelectionChanged
    }
    class RoomSettingsPanel {
        +Show(room)
    }
    RoomAssignWindow --|> RoomsWindow
    MinimapWindow --|> RoomsWindow
    DevicesWindow --|> EditWindow
    DevicesWindow *-- DevicesEdit
    DevicesWindow *-- DevicesCanvas
    DevicesWindow *-- DevicesPanel
    DevicesEdit --|> PendingEdit
    DevicesEdit ..> DeviceLayout : 外部の変更と比べる範囲
    RoomsWindow *-- RoomsEdit
    RoomsWindow *-- RoomsCanvas
    RoomsWindow *-- RoomListPanel
    RoomsWindow *-- RoomSettingsPanel
    RoomsWindow *-- LatestTask
    RoomAssignWindow ..> Tools : 領域の形と診断
    MinimapWindow ..> Tools : ミニマップの画像・領域の形・診断
    RoomsEdit *-- "*" RoomArea
    RoomsEdit ..> RoomLayout : 外部の変更と比べる範囲
    RoomsEdit ..> MinimapPlaces
    RoomsCanvas --|> WorldCanvas
    RoomAssignCanvas --|> RoomsCanvas
    MinimapCanvas --|> RoomsCanvas
    RoomsCanvas ..> RoomsEdit : 操作を適用
    RoomListPanel ..> RoomsEdit : 操作を適用
    RoomSettingsPanel ..> RoomsEdit : 操作を適用
    RoomSettingsPanel *-- PropertySheet
```

- 領域の形は `aumap-render regions` から。割り当てを変えても形は変わらないので、色はすぐに変わり、診断は後から届く。
- `DevicesWindow`（ベント・サボタージュ・タスク）は、マップ全体で決める物だけを編集する。ベントとコンソールを置くのは建物エディタ、サボタージュのボタンを動かすのはミニマップのウィンドウ。
- 部屋割りとミニマップは、どちらも `RoomsEdit` を使うが、ウィンドウごとに別の編集。片方で保存すると、もう片方には外部の変更として届く。
- ミニマップの画像と縮尺は `aumap-render minimap` から。書いていない位置の決め方は、生成と同じ `MinimapPlaces`（Core）。
- 外部の変更との重なりは、部屋の設定・部屋名の位置・人数の位置・ドアのボタンの位置を、別々に見る。

### メッシュエディタ

```mermaid
classDiagram
    direction LR
    class MeshWindow
    class MeshEdit {
        +Background
    }
    class MeshModel {
        <<abstract>>
        +Edit
        +Geometry
        +SetShape(index, shape)
        +SetHoles(holes)
        +SetPaint(k, set)
        +AddPaint(paint)
        +RemovePaint(k)
        +OrderPaint(k, target, front)
    }
    class BackgroundMesh
    class MeshGeometry {
        +Shape
        +Holes
        +Paint
    }
    class MeshCanvas {
        +Active
        +SelectedVertex
        +Show(faces)
        +ShowMap(behindMesh, aboveMesh)
    }
    class MeshList
    class MeshPanel
    MeshWindow --|> EditWindow
    MeshWindow *-- MeshEdit
    MeshWindow *-- MeshCanvas
    MeshWindow *-- MeshList
    MeshWindow *-- MeshPanel
    MeshWindow *-- "2" LatestTask
    MeshWindow ..> Tools : 塗り分けた面・マップのプレビュー
    MeshEdit --|> PendingEdit
    MeshEdit ..> ScatterMask : 散布の範囲の画像を重ねて持つ
    BackgroundMesh --|> MeshModel
    BackgroundMesh ..> MeshEdit
    MeshModel ..> MeshGeometry
    MeshCanvas --|> WorldCanvas
    MeshCanvas ..> MeshModel : 操作を適用
    MeshCanvas ..> ShapeEdits
    MeshCanvas ..> ScatterStroke : 塗っている間の範囲
    MeshList ..> MeshModel : 操作を適用
    MeshList *-- SortableTree
    MeshPanel ..> MeshModel : 操作を適用
    MeshPanel *-- PropertySheet
```

- ウィンドウは背景ごとに 1 つ。背景の色など、ほかの設定は主な画面の物。
- 面の塗り分けは、生成と同じ物を `aumap-render background` から受け取る。ドラッグの間は線だけを動かし、離してから塗り分け直す。
- 散布の範囲は、塗っている間は `ScatterStroke` で描き、離すと同じ座標を `scatter.paint` にする。
- 外部の変更との重なりは、輪郭・くり抜き・描き込み・この編集で塗った範囲の画像を、別々に見る。

### アセット

```mermaid
classDiagram
    direction LR
    class AssetWindow {
        +OpenRequested
    }
    class AssetEdit {
        +Pack
        +Info
        +Entries
        +Validate()
        +Import(source, path)
        +Replace(media, source)
    }
    class AssetTree {
        +Current
        +Select(key)
        +Refresh(validated)
    }
    class AssetSheet {
        +Refresh()
    }
    class ScenePreview {
        +ClosedDoors
        +ShadowOn
        +Light
        +Show(scene)
    }
    class ImagePickerWindow {
        +Result
        +Import
    }
    class FormDialog
    class AssetMeshWindow
    class AssetMesh
    AssetWindow --|> EditWindow
    AssetWindow *-- AssetEdit
    AssetWindow *-- AssetTree
    AssetWindow *-- AssetSheet
    AssetWindow *-- "0..*" AssetMeshWindow : メッシュエディタを開く
    AssetWindow ..> Tools : 書き出し
    AssetEdit --|> PendingEdit
    AssetSheet *-- PropertySheet
    AssetSheet *-- ScenePreview : ドア・窓・柱・柵・床の縁・スクリプトのあるパターン
    AssetSheet ..> ScriptFields : スクリプトのプロパティの欄
    AssetSheet *-- LatestTask
    AssetSheet *-- ReorderPanel : パターンの表・コマの並び
    AssetSheet ..> AnimationFields : 動きの欄（置いたオブジェクトと共通）
    AnimationFields ..> WaveGraph : 足した値のグラフ
    AnimationFields ..> WavePointsPlan : 自由定義の点
    AssetSheet *-- AnimationPreview : 動く画像のプレビュー
    AssetSheet ..> ImagePickerWindow
    AssetSheet ..> FormDialog : バリエーションの名前と値
    AssetMeshWindow *-- AssetMesh
    AssetMeshWindow *-- MeshCanvas
    AssetMeshWindow *-- MeshList
    AssetMeshWindow *-- MeshPanel
    AssetMesh --|> MeshModel
    AssetMesh ..> AssetEdit
```

- マップのローカルアセットと、アセットプロジェクトで、同じウィンドウを使う。アセットプロジェクトは、マップとは別の `MapSession` を持つ。
- `AssetMeshWindow` の編集は `AssetEdit` で、保存・元に戻す・外部の変更との調整も、開いたウィンドウがする。
- 外部の変更との重なりは、アセット 1 つずつ・画像のファイル 1 つずつ・アセットパックの情報を、別々に見る。

### 翻訳

```mermaid
classDiagram
    direction LR
    class TranslationWindow
    class RoomTranslationWindow
    class TranslationEdit
    class TranslationView {
        +List
        +Fields
        +Selected
        +Select(key)
        +Commit()
    }
    TranslationWindow *-- TranslationEdit
    TranslationWindow *-- TranslationView
    RoomTranslationWindow *-- TranslationView
    RoomsWindow *-- "0..1" RoomTranslationWindow : 翻訳を編集
    TranslationView ..> PendingEdit : 操作を適用
    TranslationView ..> Translations
    TranslationView *-- GroupedList
    TranslationView *-- PropertySheet
```

- `TranslationWindow` は主な画面から開く。編集は、このウィンドウだけの物。
- `RoomTranslationWindow` は部屋割りとミニマップのウィンドウから開く。編集は `RoomsEdit` で、保存・元に戻す・外部の変更との調整も、開いたウィンドウがする。部屋の種類の翻訳だけを出す。

- 画面の部品は、したいことを知らせるだけ。`MainWindow` が操作にして `MapSession` に渡す。
- 色と大きさは `DesignTokens`、文章は `Ui.ja.json`（`UiText`）から。

## Among Us のアセット（AUMapSystem.Core・AUMapSystem.Game）

```mermaid
classDiagram
    direction LR
    class GameAssets {
        <<static>>
        +Read(id, version)$ AssetPack
        +Extracted$
        +MediaDir$
        +Baked(project)$ IEnumerable~string~
    }
    class GameImage {
        +Sprite
        +Width
        +Height
        +Map
    }
    class Unavailable {
        <<static>>
        +Png(width, height)$ byte[]
    }
    class ParticleSpec {
        +At(time) List~ParticleItem~
    }
    class GameImages {
        <<static>>
        +Of(image)$ JsonObject
    }
    class GameLibraries {
        <<static>>
        +Find()$
    }
    class GameFiles {
        +Find(root)$ GameFiles
        +Detect()$ string
    }
    class GameImporter {
        <<static>>
        +Read(files, log)$ GameContent
        +Extract(files, dir, log)$ void
    }
    class GameMedia {
        +Image(inner, image, sprite, map) void
        +Sound(inner, data) void
    }
    GameAssets ..> GameImage : 実行時の探し方
    GameAssets ..> Unavailable : 抽出していないとき
    GameAssets ..> ParticleSpec : 煙
    GameImages ..> GameImage : 目録の gameImages に書く
    GameImporter ..> GameFiles
    GameFiles ..> GameLibraries : 場所を書かないとき
    GameImporter ..> GameMedia : 画像と音
    GameImporter ..> GameEnums : 番号と名前
    GameImporter ..> ShipReader : タスク・コンソール・ドア・煙
    GameImporter ..> RoomSprites : 部屋の画像
    GameImporter ..> ConsolePack
    GameImporter ..> DevicePack : 緊急ボタン・アドミン・カメラなど
    GameImporter ..> MinigamePack
    GameImporter ..> SoundPack
    GameImporter ..> ParticlePack
    GameImporter ..> SurfacePack
    GameImporter ..> GameDataReader : 訳・人数の印・部品
    SurfacePack ..> SurfaceTiles : 床・壁を切り出す
    ShipReader ..> BundleAssets
    RoomSprites ..> BundleAssets
```

- 一覧（`GameAssets/pack.json`）は、`aumap-game list` で作ってツールに入れる。名前・大きさ・ゲームの中の探し方だけで、画像と音は入っていない。
- `GameAssets` は、一覧と、抽出した画像と音を、1 つのアセットパック（`AssetPack`）に見せる。ほかの部分は、ゲームのアセットかどうかを気にしない。気にするのは、出力（`GameImages`）と検査だけ。
