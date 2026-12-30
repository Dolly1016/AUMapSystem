# データの構造

マップの入力の構造。型は `src/AUMapSystem.Core/Map/` の record で、図のプロパティは JSON のキー。
言葉は[用語集](Glossary.md)。

## ファイル

```mermaid
flowchart LR
    subgraph input["入力（書くのは aumap-cli だけ）"]
        aumap["&lt;マップ&gt;.aumap<br/>MapDocument"]
        buildings["map/buildings/*.json<br/>Building"]
        masks["map/masks/**<br/>マスク画像（ユーザーも描く）"]
        packs["assets/packs/*.zip<br/>同梱したアセットパック"]
        local["assets/pack.json・画像<br/>ローカルアセット"]
    end
    history[".aumap-history/<br/>変更の記録（書く前の中身）"]
    held[".aumap-held/<br/>保留した編集（JSON）"]
    subgraph derived["build/（いつでも作り直せる。書くのは aumap-render だけ）"]
        output["output/<br/>ゲーム用の出力"]
        zip["&lt;マップの id&gt;.zip"]
        cache["image-cache/<br/>建物の画像のキャッシュ"]
        view["editor/whole.png・view.png<br/>エディタのビューの画像（全体・見えている所）"]
    end
    aumap -->|"buildings[].file"| buildings
    buildings -->|"masks[].image"| masks
    aumap -->|"assets.packs[]"| packs
    input --> output --> zip
    input --> cache
    input --> view
```

- 結び付けは、すべて UID（建物 `b-`・ドア `d-`・頂点 `v-`・部屋 `r-`・オブジェクト `o-`・アセット `a-`）。アセットは `パックの id/UID` で指す。
- 頂点の UID は、名前があるか、ほかから指されているときだけ書く。
- `.aumap` の `buildings[]` に無い `map/buildings/*.json` は、未配置の建物。

## マップ（`<マップ>.aumap`）

マップ全体の設定と、建物の配置・部屋・背景。`BackgroundSpec` の中身は「背景」の図。

```mermaid
classDiagram
    direction LR
    class MapDocument {
        string format
        string id
        MapDefinitionSpec definition
        AssetRefs assets
        MapStyle style
        GroundSpec ground
        SpawnSpec spawn
        BuildingPlacement[] buildings
        MapRoom[] rooms
        string backgroundColor
        ScenerySpec[] scenery
        BackgroundSpec[] backgrounds
        UnderlaySpec[] underlays
        PlacedObject[] objects
        TransportSpec[] transports
        string doorOpening
        number doorCloseSeconds
        VentSpec vents
        SabotageSpec[] sabotages
        MapTasks tasks
        MapSounds sounds
        MinimapSpec minimap
    }
    class MapDefinitionSpec {
        map displayName
        TypeDef[] systemTypes
        TypeDef[] taskTypes
    }
    class TypeDef {
        string name
        map text
    }
    class AssetRefs {
        PackRef[] packs
        bool embed
    }
    class PackRef {
        string id
        string version
        string sha256
    }
    class MapStyle {
        ThemeRefs themes
        WallStyle wall
        PatternStyle patterns
        ColorStyle colors
        number lineWidth
        number ppu
        number patternPpu
        number curveTolerancePx
        number colliderTolerancePx
    }
    class ThemeRefs {
        string map
        string building
    }
    class WallStyle {
        number height
        number thickness
        string kind
    }
    class PatternStyle {
        string floor
        string wall
        string exterior
        string passage
    }
    class ColorStyle {
        string cap
        string line
    }
    class GroundSpec {
        number[] rect
        GroundFloor floor
        GroundWall wall
    }
    class GroundFloor {
        string[] colors
        number tile
    }
    class GroundWall {
        string color
        number thickness
    }
    class SpawnSpec {
        point center
        number radius
        point meeting
    }
    class BuildingPlacement {
        string id
        string file
        point position
        DoorAttach attach
    }
    class DoorAttach {
        string door
        DoorRef to
    }
    class DoorRef {
        string building
        string door
    }
    class MapRoom {
        string id
        string name
        string systemType
        RoomMinimap minimap
        string doorOpening
        number doorCloseSeconds
    }
    class RoomMinimap {
        point labelAt
        point countAt
        point doorAt
    }
    class VentSpec {
        string style
        VentLink[] links
    }
    class VentLink {
        ObjectRef from
        ObjectRef to
    }
    class ObjectRef {
        string building
        string object
    }
    class SabotageSpec {
        string kind
        number seconds
        string fix
        string minigame
        point buttonAt
    }
    class MapTasks {
        TaskRef[] common
        TaskRef[] long
        TaskRef[] short
    }
    class TaskRef {
        string task
        string startAt
        string minigame
        string taskType
    }
    class MinimapSpec {
        number padding
        number lineWidthPx
    }
    class MapSounds {
        string footstep
        string outdoorFootstep
        AmbientUse[] ambients
        AmbientUse[] outdoorAmbients
        string alarm
        string ventEnter
        string ventExit
        string[] ventMove
    }
    class AmbientUse {
        string type
        number volume
        number distance
    }
    MapDocument *-- MapSounds : sounds
    MapSounds *-- "*" AmbientUse : ambients
    MapDocument *-- MapDefinitionSpec : definition
    MapDocument *-- AssetRefs : assets
    MapDocument *-- MapStyle : style
    MapDocument *-- GroundSpec : ground
    MapDocument *-- SpawnSpec : spawn
    MapDocument *-- "*" BuildingPlacement : buildings
    MapDocument *-- "*" MapRoom : rooms
    MapDocument *-- "*" BackgroundSpec : backgrounds
    class UnderlaySpec {
        string id
        string image
        point at
        number width
        number opacity
    }
    MapDocument *-- "*" UnderlaySpec : underlays
    class ScenerySpec {
        string id
        string name
        string kind
        string place
        string shape
        string[] images
        string[] colors
        number amount
        number[] size
        point speed
        number variation
        number sway
        number twinkle
        number opacity
        point parallax
        number[] area
        bool indoors
    }
    MapDocument *-- "*" ScenerySpec : scenery
    class TransportSpec {
        string id
        string name
        string kind
        string style
        TransportEnd from
        TransportEnd to
        number upSeconds
        number downSeconds
        number stopDistance
    }
    class TransportEnd {
        string building
        point at
    }
    MapDocument *-- "*" TransportSpec : transports
    TransportSpec *-- TransportEnd : from
    TransportSpec *-- TransportEnd : to
    MapDocument *-- "*" PlacedObject : objects
    MapDocument *-- VentSpec : vents
    MapDocument *-- "*" SabotageSpec : sabotages
    MapDocument *-- MapTasks : tasks
    VentSpec *-- "*" VentLink : links
    VentLink *-- ObjectRef : from
    VentLink *-- ObjectRef : to
    MapDocument *-- MinimapSpec : minimap
    MapDefinitionSpec *-- "*" TypeDef : systemTypes
    MapDefinitionSpec *-- "*" TypeDef : taskTypes
    AssetRefs *-- "*" PackRef : packs
    MapStyle *-- ThemeRefs : themes
    MapStyle *-- WallStyle : wall
    MapStyle *-- PatternStyle : patterns
    MapStyle *-- ColorStyle : colors
    GroundSpec *-- GroundFloor : floor
    GroundSpec *-- GroundWall : wall
    BuildingPlacement *-- DoorAttach : attach
    DoorAttach *-- DoorRef : to
    MapRoom *-- RoomMinimap : minimap
    MapTasks *-- "*" TaskRef : common
    MapTasks *-- "*" TaskRef : long
    MapTasks *-- "*" TaskRef : short
```

## 背景（`.aumap` の `backgrounds[]`）

`shape`・`holes`・`paint` の座標は、どれもワールド座標。

```mermaid
classDiagram
    direction LR
    class BackgroundSpec {
        string id
        ShapeSpec shape
        ShapeSpec[] holes
        string color
        OutlineSpec outline
        OutdoorSpec outdoor
        PaintSpec[] paint
        AreaSounds sounds
        point parallax
    }
    class ShapeSpec {
        point[] polygon
        number[] rect
        CircleShape circle
        CurvePoint[] curve
    }
    class CircleShape {
        point center
        number radius
    }
    class CurvePoint {
        point at
        bool corner
    }
    class OutlineSpec {
        string color
        number width
    }
    class OutdoorSpec {
        bool shadow
    }
    class PaintSpec {
        string id
        string kind
        string color
        ShapeSpec shape
        CurvePoint[] points
        number width
        RimSpec rim
        string within
        number density
        number[] size
        string[] colors
        int seed
        string brush
        number angle
        number angleJitter
        PaintMaskSpec mask
        string stamp
        point at
        number scale
        bool hidden
    }
    class PaintMaskSpec {
        string image
        point origin
        number ppu
    }
    class RimSpec {
        number width
        string color
    }
    class AreaSounds {
        string footstep
        AmbientUse[] ambients
    }
    BackgroundSpec *-- AreaSounds : sounds
    BackgroundSpec *-- ShapeSpec : shape
    BackgroundSpec *-- "*" ShapeSpec : holes
    BackgroundSpec *-- OutlineSpec : outline
    BackgroundSpec *-- OutdoorSpec : outdoor
    BackgroundSpec *-- "*" PaintSpec : paint
    ShapeSpec *-- CircleShape : circle
    ShapeSpec *-- "*" CurvePoint : curve
    PaintSpec *-- ShapeSpec : shape
    PaintSpec *-- "*" CurvePoint : points
    PaintSpec *-- RimSpec : rim
    PaintSpec *-- PaintMaskSpec : mask
```

## 建物（`map/buildings/<名前>.json`）

`outline` は、部屋の建物なら `VertexOutline`（頂点の並び）、通路なら `LinkOutline`（つなぐ建物。道は自動で決まる）。部屋か通路か、どの建物・ドアにつながるかは、`Outline` の `IsRoom`・`LinkedTo`・`Waypoints` に聞く（種類を調べるのは、その種類だけの値を使うとき）。`interior`・`objects` の中身は「建物の内部」の図。座標は建物の座標（置く位置が原点）。

```mermaid
classDiagram
    direction LR
    class Building {
        string format
        string id
        string name
        string theme
        Outline outline
        Walls walls
        Door[] doors
        Interior interior
        Mask[] masks
        Artwork artwork
        PlacedObject[] objects
        WallWindow[] windows
        WallCeiling[] ceilings
        BuildingMinimap minimap
    }
    class WallWindow {
        string edge
        number at
        int count
        number spacing
        number[] positions
        bool full
        number floor
        bool innerLines
        string type
        number width
        number height
        number bottom
        bool shadow
        map values
    }
    class WallCeiling {
        VertexSpan along
        LinePoint[] line
        string pattern
        string window
        number ledge
        map values
        bool cap
    }
    class LinePoint {
        point at
        Curve curve
    }
    class DrawnCurve {
        LinePoint[] points
        bool closed
    }
    class VertexOutline {
        string mode
        Vertex[] vertices
        WallOverride[] wallOverrides
        bool doorSideLines
        WallTopOverlay wallTopOverlay
    }
    class Vertex {
        string id
        string name
        point at
        EdgeProps edge
    }
    class EdgeProps {
        Curve curve
        number wallHeight
        string wallKind
        number wallThickness
        string wallFace
        Railing railing
        FloorRim floorRim
    }
    class FloorRim {
        string type
        number width
        number height
        string color
        map values
    }
    class Curve {
        point[] bezier
        point arc
        CircleCurve circle
    }
    class CircleCurve {
        number fraction
        string bulge
        bool divider
    }
    class WallOverride {
        string edge
        RangePoint[] range
        string kind
    }
    class WallTopOverlay {
        number z
    }
    class LinkOutline {
        LinkEnd[] ends
        point[] via
        number width
        string corner
        number cornerSize
        CorridorFrames frames
    }
    class LinkEnd {
        string building
        string door
        point at
        number width
        number reach
    }
    class CorridorFrames {
        string type
        number spacing
        bool ends
        bool branches
        map values
    }
    class Walls {
        number height
        number thickness
        string kind
        string color
        string pattern
        string exterior
        WallShadingLayer[] shading
    }
    class WallShadingLayer {
        VertexSpan along
        map set
        number blend
        ShadingProfile profile
    }
    class ShadingProfile {
        number[][] points
        string interpolation
    }
    class VertexSpan {
        string from
        string to
    }
    class Door {
        string id
        string name
        string edge
        number at
        string type
        bool functional
        string mechanism
        number distance
        string opening
        number closeSeconds
        string room
        object override
        bool doorless
        number width
        string threshold
    }
    class Mask {
        string id
        string image
        MaskAnchor anchor
        number ppu
        string[] targets
        string layer
        string[] regions
        object layers
    }
    class MaskAnchor {
        string vertex
        Offset offset
    }
    class Artwork {
        string image
        point at
        MaskAnchor anchor
        number ppu
    }
    class BuildingMinimap {
        string kind
        bool extendEnds
    }
    Building *-- Outline : outline
    Building *-- Walls : walls
    Building *-- "*" Door : doors
    Building *-- Interior : interior
    Building *-- "*" Mask : masks
    Building *-- Artwork : artwork
    Building *-- "*" PlacedObject : objects
    Building *-- "*" WallWindow : windows
    Building *-- "*" WallCeiling : ceilings
    WallCeiling *-- VertexSpan : along
    WallCeiling *-- "*" LinePoint : line
    LinePoint *-- Curve : curve
    DrawnCurve *-- "*" LinePoint : points
    WallWindow ..> DrawnCurve : values の線と点
    Building *-- BuildingMinimap : minimap
    VertexOutline *-- "*" Vertex : vertices
    VertexOutline *-- "*" WallOverride : wallOverrides
    VertexOutline *-- WallTopOverlay : wallTopOverlay
    Vertex *-- EdgeProps : edge
    EdgeProps *-- Curve : curve
    EdgeProps *-- Railing : railing
    EdgeProps *-- FloorRim : floorRim
    Curve *-- CircleCurve : circle
    Walls *-- "*" WallShadingLayer : shading
    WallShadingLayer *-- VertexSpan : along
    WallShadingLayer *-- ShadingProfile : profile
    Mask *-- MaskAnchor : anchor
    Artwork *-- MaskAnchor : anchor
    Outline <|-- VertexOutline
    Outline <|-- LinkOutline
    LinkOutline *-- "*" LinkEnd : ends
    LinkOutline *-- CorridorFrames : frames
```

## 建物の内部（建物の `interior`・`objects[]`）

```mermaid
classDiagram
    direction LR
    class Interior {
        Partition[] partitions
        Regions regions
        Pillar[] pillars
    }
    class Partition {
        point[] points
        CurvePoint[] curve
        PartitionWall wall
        Passage[] passages
        PartitionDoor[] doors
        WallWindow[] windows
        Railing railing
        PartitionSight sight
    }
    class PartitionSight {
        string from
        bool ignoreImpostors
    }
    class Railing {
        string type
        number height
        number spacing
        map values
        map images
        FrontMask frontMask
    }
    class FrontMask {
        string use
        string image
        point at
        number ppu
        string depth
        number y
    }
    class RailingImage {
        string image
        point at
        number ppu
    }
    class PartitionWall {
        string kind
        number thickness
        string pattern
        bool minimap
        object connect
    }
    class Passage {
        number at
        number width
        string pattern
    }
    class PartitionDoor {
        string id
        string name
        number at
        string type
        bool functional
        string mechanism
        number distance
        string opening
        number closeSeconds
        string room
    }
    class Regions {
        RegionSettings default
        RegionItem[] items
    }
    class RegionSettings {
        string room
        FloorSpec floor
        bool noFloor
        FloorSide side
        Decontamination decontamination
        RegionLight light
        AreaSounds sounds
    }
    class RegionItem {
        string id
        point seed
        string room
        FloorSpec floor
        RegionWalls walls
        number depth
        bool noFloor
        FloorSide side
        Decontamination decontamination
        RegionLight light
        AreaSounds sounds
    }
    class RegionLight {
        number view
        bool ignoreImpostors
    }
    class Decontamination {
        number openSeconds
        number washSeconds
        bool smoke
    }
    class FloorSide {
        number height
        string color
    }
    class RegionWalls {
        string pattern
        string exterior
    }
    class FloorSpec {
        string pattern
        map variant
        map values
    }
    class Pillar {
        string type
        PillarShape shape
        point at
        VertexSpan along
        int count
        number span
        string edge
        number[] positions
        string side
        number offset
        object override
        map values
    }
    class PillarShape {
        point[] polygon
        number circle
        number[] rect
    }
    class PlacedObject {
        string id
        string name
        string object
        ObjectModel model
        string device
        DeviceSpec deviceSettings
        bool flipX
        point at
        string layer
        ObjectShapeSpec collider
        ObjectShapeSpec shadow
        FrontMask frontMask
        ConsoleSpec console
        AmbientUse[] ambients
        ObjectAnimation animation
        bool decontaminating
        point parallax
    }
    class ObjectModel {
        string file
        number turn
        number down
        number forward
        number left
        number height
        string picture
        point pivot
    }
    class ObjectAnimation {
        string[] frames
        bool still
        number fps
        number[] wait
        bool hide
        bool together
        number[] scatter
        AnimationWave[] x
        AnimationWave[] y
        AnimationWave[] lift
        AnimationWave[] angle
        AnimationWave[] scale
        AnimationWave[] alpha
    }
    class AnimationWave {
        string wave
        number from
        number to
        number period
        number phase
        int turns
        number[][] points
        bool smooth
    }
    class DeviceSpec {
        number usableDistance
        bool onlyFromBelow
        string screen
        point viewOffset
        number viewSize
    }
    class ObjectShapeSpec {
        string use
        point[] points
    }
    class ConsoleSpec {
        string[] taskTypes
        ValidTaskSpec[] validTasks
        int consoleId
        string room
        number usableDistance
        bool checkWalls
        bool onlyFromBelow
        bool onlySameRoom
    }
    class ValidTaskSpec {
        string taskType
        int[] steps
    }
    Interior *-- "*" Partition : partitions
    Interior *-- Regions : regions
    Interior *-- "*" Pillar : pillars
    Partition *-- PartitionWall : wall
    Partition *-- Railing : railing
    Railing *-- RailingImage : images
    Railing *-- FrontMask : frontMask
    Partition *-- "*" Passage : passages
    Partition *-- "*" PartitionDoor : doors
    Partition *-- "*" WallWindow : windows
    Regions *-- RegionSettings : default
    Regions *-- "*" RegionItem : items
    RegionSettings *-- FloorSpec : floor
    RegionSettings *-- AreaSounds : sounds
    RegionItem *-- AreaSounds : sounds
    PlacedObject *-- "*" AmbientUse : ambients
    RegionSettings *-- FloorSide : side
    RegionSettings *-- Decontamination : decontamination
    RegionSettings *-- RegionLight : light
    RegionItem *-- RegionLight : light
    Partition *-- PartitionSight : sight
    RegionItem *-- FloorSide : side
    RegionItem *-- FloorSpec : floor
    RegionItem *-- RegionWalls : walls
    Pillar *-- PillarShape : shape
    Pillar *-- VertexSpan : along
    PlacedObject *-- ObjectShapeSpec : collider
    PlacedObject *-- ObjectShapeSpec : shadow
    PlacedObject *-- ObjectModel : model
    PlacedObject *-- ConsoleSpec : console
    PlacedObject *-- ObjectAnimation : animation
    ObjectAnimation *-- "*" AnimationWave : x, y, lift, angle, scale, alpha
    PlacedObject *-- DeviceSpec : deviceSettings
    ConsoleSpec *-- "*" ValidTaskSpec : validTasks
```
