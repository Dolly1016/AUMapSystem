using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// tools/room_builder.py が出力した部屋（&lt;name&gt;.json + &lt;name&gt;.png）を読み込んで、空っぽのマップに置く。
    /// 画像は左下をワールド座標 min に合わせたスプライト、当たり判定は
    /// walls → Ship レイヤの EdgeCollider2D（移動を止める）、shadows → Shadow レイヤの EdgeCollider2D（視界を遮る）。
    /// </summary>
    internal static class RoomLoader
    {
        /// <summary>床（z = 1）より手前、プレイヤー（z ≒ y/1000）より奥</summary>
        const float RoomZ = 0.99f;

        /// <summary>
        /// 目録（MapManifest.json）に書かれた部屋・通路を、書かれた順に読む。dir は zip の中のフォルダー（ふつうは ""）
        /// </summary>
        internal static void LoadAll(Transform map, string dir, MapManifest manifest)
        {
            if (manifest == null) return;
            foreach (var path in manifest.Objects.Select(f => Path.Combine(dir, f)))
            {
                try { Load(map, path); }
                catch (Exception e) { Log.LogError($"rooms: {Path.GetFileName(path)} を読めません: {e.Message}"); }
            }
            if (manifest.Colliders != null) LoadColliders(map, Path.Combine(dir, manifest.Colliders));
        }

        static float F(object v) => (float)(double)v;
        static Vector2 V(object v) { var l = (List<object>)v; return new Vector2(F(l[0]), F(l[1])); }

        static void Load(Transform map, string path)
        {
            var d = (Dictionary<string, object>)MiniJson.Parse(MapFiles.ReadText(path));
            if (d.TryGetValue("mesh", out var isMesh) && isMesh is bool mb && mb) { MeshLoader.Load(map, path, d); return; }   // 背景メッシュ
            if (d.TryGetValue("outdoor", out var isOutdoor) && isOutdoor is bool ob && ob) { LoadOutdoor(map, path, d); return; }
            if (!d.ContainsKey("image") || !d.ContainsKey("walls")) return; // 部屋の出力ではない JSON は無視
            var name = (string)d["name"];
            float ppu = F(d["ppu"]);
            var min = V(d["min"]);

            var root = new GameObject("Room_" + name).transform;
            root.SetParent(map, false);
            root.localPosition = Vector3.zero;

            // 画像
            var bytes = MapFiles.ReadBytes(Path.Combine(Path.GetDirectoryName(path), (string)d["image"]));
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = name };
            ImageConversion.LoadImage(tex, bytes);
            tex.wrapMode = TextureWrapMode.Clamp;
            var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), Vector2.zero, ppu);
            sprite.name = name;
            var img = new GameObject("Image") { layer = ShipBuilder.ShipLayer }; // 暗闇が掛かるように Ship レイヤ + マスク用マテリアル（ShipBuilder.NewShipMaterial 参照）
            img.transform.SetParent(root, false);
            // 前後関係: map_builder が決めた z（南の部屋ほど手前。通路は両端の部屋の間）。無ければ既定
            float z = d.TryGetValue("z", out var zv) ? F(zv) : RoomZ;
            img.transform.localPosition = new Vector3(min.x, min.y, z);
            // 柵のレイヤーの z は、プレイヤー（z = y / 1000）と比べるワールドの z。map は船の z（SkeldShip は 8）にあるので、足されないようにする
            if (d.TryGetValue("overlay", out var isOverlay) && isOverlay is bool over && over)
            {
                var p = img.transform.position;
                img.transform.position = new Vector3(p.x, p.y, z);
            }
            var sr = img.AddComponent<SpriteRenderer>();
            sr.sharedMaterial = ShipBuilder.NewShipMaterial(); // 暗闇を受けるマスク用マテリアル
            sr.sprite = sprite;

            int walls = AddEdges(root, "Wall", LayerMask.NameToLayer("Ship"), d["walls"]);
            int shadows = AddEdges(root, "Shadow", LayerMask.NameToLayer("Shadow"), d["shadows"]);
            if (d.TryGetValue("doors", out var doors) && ((List<object>)doors).Count > 0)
                DoorPlacer.PlaceAll(root, (List<object>)doors, F(d["wallHeight"]), F(d["wallThickness"]));
            if (d.TryGetValue("lights", out var lights)) RegionLights.Add(root, (List<object>)lights);
            if (d.TryGetValue("objects", out var objs) && objs is List<object> ol && ol.Count > 0)
                Log.LogInfo($"rooms: {name} objects={ObjectLoader.PlaceAll(root, Path.GetDirectoryName(path), ol)}");   // 小物・コンソール
            Log.LogInfo($"rooms: {name} {tex.width}x{tex.height}px at {min} z={img.transform.position.z:F6} walls={walls} shadows={shadows} ({d.GetValueOrDefault("colliders")})");
        }

        /// <summary>マップ全体の当たり判定と影の線（{"walls", "shadows"}）</summary>
        static void LoadColliders(Transform map, string path)
        {
            var d = (Dictionary<string, object>)MiniJson.Parse(MapFiles.ReadText(path));
            var root = new GameObject("Colliders").transform;
            root.SetParent(map, false);
            int walls = AddEdges(root, "Wall", LayerMask.NameToLayer("Ship"), d["walls"]);
            int shadows = AddEdges(root, "Shadow", LayerMask.NameToLayer("Shadow"), d["shadows"]);
            Log.LogInfo($"rooms: colliders walls={walls} shadows={shadows}");
        }

        /// <summary>屋外のオブジェクト（{"outdoor": true, "objects", "walls", "shadows"}。画像の無い部屋と同じ形）</summary>
        static void LoadOutdoor(Transform map, string path, Dictionary<string, object> d)
        {
            var root = new GameObject("Outdoor").transform;
            root.SetParent(map, false);
            int walls = AddEdges(root, "Wall", LayerMask.NameToLayer("Ship"), d["walls"]);
            int shadows = AddEdges(root, "Shadow", LayerMask.NameToLayer("Shadow"), d["shadows"]);
            int objects = ObjectLoader.PlaceAll(root, Path.GetDirectoryName(path), (List<object>)d["objects"]);
            Log.LogInfo($"rooms: outdoor objects={objects} walls={walls} shadows={shadows}");
        }

        internal static int AddEdges(Transform root, string prefix, int layer, object list)
        {
            int n = 0;
            foreach (Dictionary<string, object> e in (List<object>)list)
            {
                var pts = ((List<object>)e["points"]).Select(V).ToArray();
                if (pts.Length < 2) continue;
                var go = new GameObject($"{prefix}_{n}") { layer = layer };
                go.transform.SetParent(root, false);
                go.AddComponent<EdgeCollider2D>().points = pts;
                if (e.ContainsKey("oneWay") || e.ContainsKey("ignoreImpostors")) AddOneWay(go, e.GetValueOrDefault("oneWay") as List<object>, e.GetValueOrDefault("ignoreImpostors") is true);
                n++;
            }
            return n;
        }

        /// <summary>
        /// 見る人で変わる影: inside（輪の並び）の中にいる人と、ignoreImpostors ならインポスターには、この線の影を付けない（Airship の LedgeShadow と同じ）。
        /// ゲームは RoomCollider が無いと止まるので、inside が無ければ、使わない範囲を付ける
        /// </summary>
        static void AddOneWay(GameObject line, List<object> inside, bool ignoreImpostors)
        {
            var area = Area("OneWayArea", line.transform, inside ?? new List<object>());
            if (inside == null) area.enabled = false;
            var shadow = line.AddComponent<OneWayShadows>();
            shadow.RoomCollider = area;
            shadow.IgnoreImpostor = ignoreImpostors;
        }

        /// <summary>人の位置を調べる範囲（輪の並び。重なる輪は穴）</summary>
        internal static PolygonCollider2D Area(string name, Transform parent, List<object> rings)
        {
            var area = new GameObject(name) { layer = LayerMask.NameToLayer("Ignore Raycast") };
            area.transform.SetParent(parent, false);
            var polygon = area.AddComponent<PolygonCollider2D>();
            polygon.isTrigger = true;
            if (rings.Count > 0) polygon.pathCount = rings.Count;
            for (int i = 0; i < rings.Count; i++) polygon.SetPath(i, new Il2CppStructArray<Vector2>(((List<object>)rings[i]).Select(V).ToArray()));
            return polygon;
        }
    }
}
