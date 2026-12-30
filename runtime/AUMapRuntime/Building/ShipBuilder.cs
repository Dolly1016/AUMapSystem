using System;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// 土台マップの船を、マップの zip の中身（建物・通路・扉・部屋・タスク・ミニマップ・スポーン地点）に作り替える。
    /// 土台の子オブジェクトは消さずに非アクティブにする（ShipStatus や各システムが参照を握っているので、
    /// Destroy すると null 参照で落ちる箇所が出る。非アクティブなら見えず・当たらず・使えない）。
    /// </summary>
    internal static class ShipBuilder
    {
        internal const string RootName = "AUMapRuntime_Map";

        /// <summary>作り替えた船（MapRegistry.IsActive の判定用）</summary>
        internal static ShipStatus Current;

        /// <summary>船の見た目を置くレイヤ（バニラの部屋の絵と同じ）</summary>
        internal static int ShipLayer => LayerMask.NameToLayer("Ship");

        /// <summary>目録に地面が無いときの床の大きさ・色、スポーンの半径（以前のプラグインの設定の既定値）</summary>
        const float DefaultWidth = 30f, DefaultHeight = 20f, DefaultTile = 1f, DefaultSpawnRadius = 1.6f;
        const string DefaultFloorA = "#5A6273", DefaultFloorB = "#4E5566", DefaultWall = "#262A35";

        /// <summary>土台の船を、マップの zip（pkg）の中身に作り替える</summary>
        internal static void Build(ShipStatus ship, MapPackage pkg)
        {
            Current = ship;
            MapFiles.Current = pkg;
            ObjectLoader.Clear();
            MotionPlayer.Clear();
            InvestigationDevices.Clear();
            MinigameLoader.Clear();
            TransportLoader.Clear();
            var root = ship.transform;
            Log.LogInfo($"build empty map on {ship.name} ({ship.GetIl2CppType().Name}) pos={root.position} scale={root.localScale}");

            _maskMaterial = FindMaskMaterial(ship);
            ZStrict.Clear();
            AdminRooms.Clear();
            RegionLights.Clear();
            DoorPlacer.Clear();
            DoorSystems.Clear();
            SceneryLoader.Clear();
            for (int i = 0; i < root.childCount; i++) root.GetChild(i).gameObject.SetActive(false);

            // 船の拡大縮小を打ち消し、ワールド座標そのままで置ける親を作る
            var map = new GameObject(RootName).transform;
            map.SetParent(root, false);
            map.position = new Vector3(0f, 0f, root.position.z);
            var s = root.lossyScale;
            map.localScale = new Vector3(1f / s.x, 1f / s.y, 1f);

            const string roomsDir = "";   // zip の中の目録の場所（MapFiles が zip の中のフォルダーを足す）
            var manifest = MapManifest.Load(roomsDir);
            if (manifest == null) Log.LogError($"build: {pkg.FileName} の目録を読めません。空のマップにします");

            GameSprites.Prepare(manifest?.GameImages);
            float w = DefaultWidth, h = DefaultHeight;
            var ground = manifest?.Ground ?? new Rect(-w / 2f, -h / 2f, w, h);
            // 目録に地面が無ければ、床も囲いも作らない。目録そのものが無い（空のマップ）ときは既定の広さ
            if (manifest == null || manifest.Ground != null)
            {
                CreateFloor(map, ground, manifest);
                if (manifest?.GroundOpen != true) CreateWalls(map, ground, manifest);
            }
            SoundLoader.Prepare(manifest?.Sounds);   // 音の表（ドアを置くときにも使う）
            RoomLoader.LoadAll(map, roomsDir, manifest);
            DoorSabotage.Register(ship);   // 扉のサボタージュ: 置いた扉を ShipStatus に並べ、扉の仕組みを替える
            DoorSystems.Apply(map, manifest?.DoorSystems);   // 除染室と迷路（番号は OnEnable の後に登録する）
            if (manifest?.Rooms != null) AdminRooms.LoadMap(map, System.IO.Path.Combine(roomsDir, manifest.Rooms), ship);   // ゲームの部屋（マップ全体）
            AdminRooms.Register(ship);
            VentLoader.Apply(ship, map, manifest?.Vents);   // ベント（掃除のコンソールを含むので、タスクより前）
            TransportLoader.Apply(ship, map, manifest?.Transports);   // はしご・ジップライン・移動足場
            SoundLoader.Apply(ship, map, manifest?.Sounds);   // 足音・環境音・警報・ベントの音
            TaskLoader.Apply(ship, map, manifest);   // タスクとコンソール
            SabotageLoader.Apply(ship, manifest?.Sabotages);   // 復旧のタスク（仕組みは OnEnable の後）
            MinimapLoader.Load(ship, roomsDir, manifest?.Minimap);

            SceneryLoader.Apply(ship, map, manifest);   // 背景色と、雲・星・雪

            // スポーン地点（目録の spawn。無ければ原点）。会議後は spawn.meeting（無ければ初期と同じ）。
            // MeetingSpawnCenter2 は土台が Polus のときだけ使われる（2 列目）。同じ所にしておく
            var spawn = manifest?.SpawnCenter ?? Vector2.zero;
            var meeting = manifest?.MeetingCenter ?? spawn;
            ship.InitialSpawnCenter = spawn;
            ship.MeetingSpawnCenter = meeting;
            ship.MeetingSpawnCenter2 = meeting;
            ship.SpawnRadius = manifest?.SpawnRadius ?? DefaultSpawnRadius;

            if (!InvestigationDevices.Register(ship)) MoveEmergencyButton(ship, map);   // 緊急ボタンを置いていないマップでは原点

            // z 厳格な物（南北の扉、緊急ボタンなど）のワールド z を、置き終わってから y に合わせて直す
            ZStrict.ApplyAll();
        }

        internal static Color ParseColor(string s, Color fallback)
        {
            return ColorUtility.TryParseHtmlString(s, out var c) ? c : fallback;
        }

        /// <summary>土台の船の床などに使われている、暗闇を受けるためのマテリアル（Unlit/MaskShader）</summary>
        static Material _maskMaterial;

        /// <summary>
        /// 暗幕（Main Camera/ShadowQuad、Unlit/ShadowShader）はマスクが書かれた画素にだけ暗闇を描く。
        /// マスクを書くのは船の床などに使われている Unlit/MaskShader のマテリアル（バニラでは "MaskingShader"）で、
        /// Sprites/Default で描いた物は視界の外でも暗くならない（実測）。土台の船から拾って複製して使う。
        /// </summary>
        static Material FindMaskMaterial(ShipStatus ship)
        {
            foreach (var r in ship.GetComponentsInChildren<Renderer>(true))
            {
                var m = r.sharedMaterial;
                if (m != null && m.shader != null && m.shader.name == "Unlit/MaskShader") return m;
            }
            Log.LogWarning("土台の船に Unlit/MaskShader のマテリアルが見つかりません。視界の外が暗くなりません");
            return null;
        }

        /// <summary>船の見た目用のマテリアル（暗闇を受ける）。tex を省くとスプライト用（テクスチャはスプライトから入る）</summary>
        internal static Material NewShipMaterial(Texture tex = null, Color? color = null)
        {
            var mat = _maskMaterial != null ? new Material(_maskMaterial) : new Material(Shader.Find("Sprites/Default"));
            if (tex != null) mat.mainTexture = tex;
            mat.color = color ?? Color.white;
            return mat;
        }

        static Texture2D _white;

        /// <summary>単色の面用の 1×1 の白いテクスチャ（マスク用のシェーダーはテクスチャの色を掛けるので、無いと黒くなりうる）</summary>
        internal static Texture2D White
        {
            get
            {
                if (_white != null) return _white;
                _white = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                _white.SetPixel(0, 0, Color.white);
                _white.Apply();
                return _white;
            }
        }

        /// <summary>中心 (0,0)、w×h の矩形メッシュを作る。uv は uvScale 倍して繰り返し模様にする。</summary>
        static GameObject CreateQuad(string name, Transform parent, Rect r, float z, Material mat, Vector2 uvScale, Color color)
        {
            // 見た目は Ship レイヤに置き、マテリアルは NewShipMaterial（マスク用）を使う。
            // 影カメラ（ShadowCamera）は Ship などのレイヤだけを ShadowTexture に描き、暗幕はマスクの書かれた画素にだけ暗闇を描く
            var go = new GameObject(name) { layer = ShipLayer };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, 0f, z);
            var mesh = new Mesh { name = name };
            mesh.vertices = new Vector3[]
            {
                new(r.xMin, r.yMin, 0f), new(r.xMax, r.yMin, 0f), new(r.xMin, r.yMax, 0f), new(r.xMax, r.yMax, 0f),
            };
            mesh.uv = new Vector2[] { new(0f, 0f), new(uvScale.x, 0f), new(0f, uvScale.y), new(uvScale.x, uvScale.y) };
            mesh.colors = new Color[] { color, color, color, color };
            mesh.triangles = new int[] { 0, 2, 1, 2, 3, 1 };
            mesh.RecalculateBounds();
            go.AddComponent<MeshFilter>().mesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        static void CreateFloor(Transform map, Rect g, MapManifest manifest)
        {
            // 目録の ground.floor（マップで決めた色）。null なら床を描かない
            if (manifest != null && manifest.GroundFloorSet && manifest.GroundFloorColors == null) return;
            // 2×2 画素の市松模様を繰り返して床にする（動いていることが分かるように）
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
            };
            var a = ParseColor(DefaultFloorA, new Color(0.35f, 0.38f, 0.45f));
            var b = ParseColor(DefaultFloorB, new Color(0.31f, 0.33f, 0.40f));
            float tile = DefaultTile;
            if (manifest != null && manifest.GroundFloorSet)
            {
                var cs = manifest.GroundFloorColors;
                if (cs.Count > 0) a = ParseColor(cs[0], a);
                b = cs.Count > 1 ? ParseColor(cs[1], b) : a;   // 1 色なら無地
                tile = Mathf.Max(0.05f, manifest.GroundTile);
            }
            tex.SetPixels(new Color[] { a, b, b, a });
            tex.Apply();
            // 背景より手前・プレイヤー（z ≒ y/1000）より奥
            CreateQuad("Floor", map, g, 1f, NewShipMaterial(tex),
                new Vector2(g.width / tile / 2f, g.height / tile / 2f), Color.white);
        }

        static void CreateWalls(Transform map, Rect g, MapManifest manifest)
        {
            float t = 0.5f; // 見た目の壁の厚み（当たり判定は内側の縁）
            var c = ParseColor(DefaultWall, new Color(0.15f, 0.16f, 0.2f));
            // 目録の ground.wall（マップで決めた色と厚さ）。null なら見た目を描かない（当たり判定は残す）
            bool draw = !(manifest != null && manifest.GroundWallSet && manifest.GroundWallColor == null);
            if (manifest != null && manifest.GroundWallSet && manifest.GroundWallColor != null)
            {
                c = ParseColor(manifest.GroundWallColor, c);
                t = Mathf.Max(0.01f, manifest.GroundWallThickness);
            }
            var mat = NewShipMaterial(White, c);
            float x0 = g.xMin, y0 = g.yMin, x1 = g.xMax, y1 = g.yMax, w = g.width, h = g.height;
            if (draw)
            {
            CreateQuad("WallTop", map, new Rect(x0 - t, y1, w + 2 * t, t), 0.9f, mat, Vector2.one, c);
            CreateQuad("WallBottom", map, new Rect(x0 - t, y0 - t, w + 2 * t, t), 0.9f, mat, Vector2.one, c);
            CreateQuad("WallLeft", map, new Rect(x0 - t, y0, t, h), 0.9f, mat, Vector2.one, c);
            CreateQuad("WallRight", map, new Rect(x1, y0, t, h), 0.9f, mat, Vector2.one, c);
            }

            var loop = new[] { new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x1, y1), new Vector2(x0, y1), new Vector2(x0, y0) };
            // Ship レイヤ = 移動の当たり判定、Shadow レイヤ = 視界を遮る影
            AddEdge("Walls", map, LayerMask.NameToLayer("Ship"), loop);
            AddEdge("Shadows", map, LayerMask.NameToLayer("Shadow"), loop);
        }

        static void AddEdge(string name, Transform parent, int layer, Vector2[] points)
        {
            var go = new GameObject(name) { layer = layer };
            go.transform.SetParent(parent, false);
            var edge = go.AddComponent<EdgeCollider2D>();
            edge.points = points;
        }

        /// <summary>土台マップの緊急会議ボタンを中央へ持ってくる</summary>
        static void MoveEmergencyButton(ShipStatus ship, Transform map)
        {
            var button = ship.EmergencyButton;
            if (button == null) { Log.LogWarning("EmergencyButton が見つかりません"); return; }
            var t = button.transform;
            t.SetParent(map, true);
            t.localPosition = Vector3.zero;
            button.gameObject.SetActive(true);
            ZStrict.Register(t);
            Log.LogInfo($"emergency button '{button.name}' moved to center");
        }
    }
}
