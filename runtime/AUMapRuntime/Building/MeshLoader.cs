using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// 背景メッシュ（AUMapEditor の MeshBuilder の出力。{"mesh": true, "z", "parts": [...]}）を置く。
    /// 部分（part）ごとに MeshRenderer を作る: 頂点・三角形はそのまま、色は "#RRGGBBAA"、
    /// 模様（texture）は PNG を繰り返し（Repeat）にして、UV = ワールド座標 / tile。
    /// 部屋の画像と同じく Ship レイヤ + 暗闇を受けるマテリアル。縁（outline）は塗り（fill）のわずかに手前に置く。
    /// 屋外の背景は walls・shadows（部屋の出力と同じ形）を持つ
    /// </summary>
    internal static class MeshLoader
    {
        static float F(object v) => (float)(double)v;

        internal static void Load(Transform map, string path, Dictionary<string, object> d)
        {
            var name = (string)d["name"];
            float z = F(d["z"]);
            var root = new GameObject("Mesh_" + name).transform;
            root.SetParent(map, false);
            int k = 0, tris = 0;
            foreach (Dictionary<string, object> part in (List<object>)d["parts"])
            {
                var verts = ((List<object>)part["vertices"]).Cast<List<object>>().Select(v => new Vector3(F(v[0]), F(v[1]), 0f)).ToArray();
                var idx = ((List<object>)part["triangles"]).Select(i => (int)(double)i).ToArray();
                if (verts.Length < 3 || idx.Length < 3) continue;
                var color = ShipBuilder.ParseColor((string)part["color"], Color.white);
                Texture tex = ShipBuilder.White;
                var uv = new Vector2[verts.Length];
                if (part.TryGetValue("texture", out var tn) && tn is string texName)
                {
                    var t = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = texName, wrapMode = TextureWrapMode.Repeat };
                    ImageConversion.LoadImage(t, MapFiles.ReadBytes(Path.Combine(Path.GetDirectoryName(path), texName)));
                    t.wrapMode = TextureWrapMode.Repeat;
                    tex = t;
                    var tile = (List<object>)part["tile"];
                    float tw = F(tile[0]), th = F(tile[1]);
                    for (int i = 0; i < verts.Length; i++) uv[i] = new Vector2(verts[i].x / tw, verts[i].y / th);
                }
                var go = new GameObject($"{part["role"]}_{k}") { layer = ShipBuilder.ShipLayer };
                go.transform.SetParent(root, false);
                go.transform.localPosition = new Vector3(0f, 0f, z - k * 1e-5f);   // 後の部分（縁）ほどわずかに手前
                var mesh = new Mesh { name = name + "_" + k };
                if (verts.Length > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.vertices = verts;
                mesh.uv = uv;
                mesh.colors = Enumerable.Repeat(color, verts.Length).ToArray();
                mesh.triangles = idx;
                mesh.RecalculateBounds();
                go.AddComponent<MeshFilter>().mesh = mesh;
                // 色は頂点の色で付ける（マテリアルの色は白。模様はテクスチャ）
                go.AddComponent<MeshRenderer>().sharedMaterial = ShipBuilder.NewShipMaterial(tex, Color.white);
                k++;
                tris += idx.Length / 3;
            }
            if (SceneryLoader.Parallax(d) is { } parallax) SceneryLoader.Shift(root, parallax);
            // 屋外の背景: 縁の壁（建物と重なる所は無い）。walls → 移動を止める、shadows → 視界を遮る
            int walls = 0, shadows = 0;
            if (d.TryGetValue("walls", out var wl) && wl is List<object>) walls = RoomLoader.AddEdges(root, "Wall", LayerMask.NameToLayer("Ship"), wl);
            if (d.TryGetValue("shadows", out var sl) && sl is List<object>) shadows = RoomLoader.AddEdges(root, "Shadow", LayerMask.NameToLayer("Shadow"), sl);
            Log.LogInfo($"meshes: {name} parts={k} triangles={tris} z={z} walls={walls} shadows={shadows}");
        }
    }
}
