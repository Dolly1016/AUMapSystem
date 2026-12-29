using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AUMapSystem.Core;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// 景色（目録の scenery: 雲・星・雪）と、背景・オブジェクトのパララックス（出力の parallax）。
    ///   景色  1 つを 1 枚のメッシュで描き、毎フレーム、カメラに見えている所の粒だけを並べる。粒の位置の計算は、エディタと同じ SceneryField。
    ///         暗闇を受けない（ゲームの星・雲と同じ Sprites/Default、レイヤー Default）。
    ///         プレイヤーの手前の物は、HUD と同じ z に置く（ゲームの雪と同じ。暗闇より手前、ボタンより奥）。
    ///         hideIndoors の物は、プレイヤーが建物（indoors）の中にいる間、消していく
    ///   パララックス  カメラの位置に合わせて、置いた物をずらす。動く画像は MotionPlayer がずらす
    /// </summary>
    internal static class SceneryLoader
    {
        /// <summary>建物に出入りしたとき、消えたり出たりする速さ（1 秒あたり）</summary>
        const float FadeSpeed = 2f;
        /// <summary>1 つのメッシュの粒の数（頂点の番号が 16 ビットに収まる数）</summary>
        const int MaxItems = 16000;

        sealed class Layer
        {
            internal GameObject Go;
            internal Mesh Mesh;
            internal SceneryField Field;
            /// <summary>粒の画像の範囲（左・下・右・上の割合）と、幅・高さ</summary>
            internal (Rect Uv, float W, float H)[] Cells;
            internal Color[] Colors;
            internal bool Front, HideIndoors;
            internal float Shown = 1f;
            /// <summary>メッシュに入る粒の数</summary>
            internal int Room;
            internal Il2CppStructArray<Vector3> Verts;
            internal Il2CppStructArray<Vector2> Uvs;
            internal Il2CppStructArray<Color> Tints;
        }

        sealed class Shifted
        {
            internal Transform Target;
            internal Vector3 At;
            internal ParallaxShift Parallax;
        }

        static readonly List<Layer> _layers = new();
        static readonly List<Shifted> _shifted = new();
        static readonly List<SceneryItem> _items = new();
        static List<double[]> _indoors = new();

        static float F(object v) => (float)(double)v;
        static double[] Numbers(object v) => ((List<object>)v).Select(x => (double)x).ToArray();

        /// <summary>マップ生成の始めに呼ぶ</summary>
        internal static void Clear()
        {
            _layers.Clear();
            _shifted.Clear();
            _indoors = new();
        }

        internal static ParallaxShift Parallax(Dictionary<string, object> output)
        {
            if (!output.TryGetValue("parallax", out var v) || v is not Dictionary<string, object> d) return null;
            var (by, from) = (Numbers(d["by"]), Numbers(d["from"]));
            return new ParallaxShift { ByX = by[0], ByY = by[1], FromX = from[0], FromY = from[1] };
        }

        /// <summary>置いた物（今の位置が、ずれの無いときの位置）を、カメラに合わせてずらす</summary>
        internal static void Shift(Transform target, ParallaxShift parallax)
        {
            if (parallax != null) _shifted.Add(new Shifted { Target = target, At = target.position, Parallax = parallax });
        }

        internal static void Apply(ShipStatus ship, Transform map, MapManifest manifest)
        {
            if (manifest?.BackgroundColor is { } text)
            {
                ship.CameraColor = ShipBuilder.ParseColor(text, ship.CameraColor);   // OnEnable が、カメラに入れる
                if (Camera.main != null) Camera.main.backgroundColor = ship.CameraColor;
            }
            if (manifest?.Scenery is not { } d) return;
            if (d.TryGetValue("indoors", out var rings) && rings is List<object> list) _indoors = list.Select(Numbers).ToList();
            foreach (Dictionary<string, object> o in (List<object>)d["items"])
            {
                try { _layers.Add(Make(map, o)); }
                catch (Exception e) { Log.LogError($"scenery: {o["name"]} を置けません: {e.Message}"); }
            }
            Log.LogInfo($"scenery: layers={_layers.Count} parallax={_shifted.Count} color={manifest.BackgroundColor ?? "-"}");
        }

        static Layer Make(Transform map, Dictionary<string, object> o)
        {
            var cells = ((List<object>)o["cells"]).Select(Numbers).ToArray();
            var colors = ((List<object>)o["colors"]).Cast<string>().Select(c => ShipBuilder.ParseColor(c, Color.white)).ToArray();
            var (size, speed, parallax) = (Numbers(o["size"]), Numbers(o["speed"]), Numbers(o["parallax"]));
            var go = new GameObject("Scenery_" + o["name"]);
            go.transform.SetParent(map, false);
            go.transform.position = new Vector3(0f, 0f, F(o["z"]));
            var mesh = new Mesh { name = go.name };
            mesh.MarkDynamic();
            go.AddComponent<MeshFilter>().mesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = new Material(Shader.Find("Sprites/Default")) { mainTexture = ObjectLoader.Texture((string)o["image"]) };
            return new Layer
            {
                Go = go, Mesh = mesh, Front = (string)o["place"] == "front", HideIndoors = o.ContainsKey("hideIndoors"), Colors = colors,
                Cells = cells.Select(c => (Rect.MinMaxRect((float)c[0], 1f - (float)c[3], (float)c[2], 1f - (float)c[1]), (float)c[4], (float)c[5])).ToArray(),
                Field = new SceneryField
                {
                    Seed = (int)(double)o["seed"], Amount = (double)o["amount"], SizeMin = size[0], SizeMax = size[1], SpeedX = speed[0], SpeedY = speed[1],
                    Variation = (double)o["variation"], BySize = o.ContainsKey("bySize"), Sway = (double)o["sway"], Twinkle = (double)o["twinkle"], Opacity = (double)o["opacity"],
                    Flip = o.ContainsKey("flip"), Images = cells.Length, Colors = colors.Length, ParallaxX = parallax[0], ParallaxY = parallax[1], Area = o.TryGetValue("area", out var a) ? Numbers(a) : null,
                },
            };
        }

        /// <summary>カメラが動いた後（LateUpdate）に呼ぶ</summary>
        internal static void Tick()
        {
            if (_layers.Count == 0 && _shifted.Count == 0) return;
            var camera = Camera.main;
            if (camera == null) return;
            Vector2 at = camera.transform.position;
            for (int i = _shifted.Count - 1; i >= 0; i--)
            {
                var x = _shifted[i];
                if (x.Target == null) { _shifted.RemoveAt(i); continue; }   // マップが終わった
                x.Target.position = x.At + new Vector3((float)x.Parallax.X(at.x), (float)x.Parallax.Y(at.y), 0f);
            }
            float h = camera.orthographicSize, w = h * camera.aspect;
            for (int i = _layers.Count - 1; i >= 0; i--)
            {
                var l = _layers[i];
                if (l.Go == null) { _layers.RemoveAt(i); continue; }
                if (l.HideIndoors && PlayerControl.LocalPlayer != null)
                {
                    Vector2 p = PlayerControl.LocalPlayer.GetTruePosition();
                    l.Shown = Mathf.MoveTowards(l.Shown, SceneryField.Inside(_indoors, p.x, p.y) ? 0f : 1f, FadeSpeed * Time.deltaTime);
                }
                if (l.Front && HudManager.Instance != null) l.Go.transform.position = new Vector3(0f, 0f, HudManager.Instance.transform.position.z);
                if (l.Shown <= 0f) _items.Clear();
                else l.Field.Place(Time.time, at.x, at.y, at.x - w, at.y - h, at.x + w, at.y + h, _items);
                Fill(l);
            }
        }

        static void Fill(Layer l)
        {
            int n = Mathf.Min(_items.Count, MaxItems);
            if (n > l.Room)
            {
                l.Room = Mathf.Min(MaxItems, n + n / 2 + 16);
                (l.Verts, l.Uvs, l.Tints) = (new Il2CppStructArray<Vector3>(l.Room * 4), new Il2CppStructArray<Vector2>(l.Room * 4), new Il2CppStructArray<Color>(l.Room * 4));
                var triangles = new int[l.Room * 6];
                for (int i = 0; i < l.Room; i++)
                {
                    int t = i * 6, v = i * 4;
                    (triangles[t], triangles[t + 1], triangles[t + 2], triangles[t + 3], triangles[t + 4], triangles[t + 5]) = (v, v + 2, v + 1, v + 2, v + 3, v + 1);
                }
                l.Mesh.Clear();
                l.Mesh.vertices = l.Verts;
                l.Mesh.triangles = triangles;
                l.Mesh.bounds = new Bounds(Vector3.zero, new Vector3(1e5f, 1e5f, 10f));   // いつも描く
            }
            if (l.Room == 0) return;
            for (int i = 0; i < l.Room; i++)
            {
                int v = i * 4;
                if (i >= n) { l.Verts[v] = l.Verts[v + 1] = l.Verts[v + 2] = l.Verts[v + 3] = Vector3.zero; continue; }   // 使わない粒は、大きさ 0
                var x = _items[i];
                var (uv, cw, ch) = l.Cells[x.Image];
                float w = cw * (float)x.Size / 2f, h = ch * (float)x.Size / 2f, px = (float)x.X, py = (float)x.Y;
                var (u0, u1) = x.FlipX ? (uv.xMax, uv.xMin) : (uv.xMin, uv.xMax);
                var c = l.Colors[x.Color];
                c.a *= (float)x.Alpha * l.Shown;
                l.Verts[v] = new Vector3(px - w, py - h, 0f); l.Verts[v + 1] = new Vector3(px + w, py - h, 0f);
                l.Verts[v + 2] = new Vector3(px - w, py + h, 0f); l.Verts[v + 3] = new Vector3(px + w, py + h, 0f);
                l.Uvs[v] = new Vector2(u0, uv.yMin); l.Uvs[v + 1] = new Vector2(u1, uv.yMin); l.Uvs[v + 2] = new Vector2(u0, uv.yMax); l.Uvs[v + 3] = new Vector2(u1, uv.yMax);
                l.Tints[v] = l.Tints[v + 1] = l.Tints[v + 2] = l.Tints[v + 3] = c;
            }
            l.Mesh.vertices = l.Verts;
            l.Mesh.uv = l.Uvs;
            l.Mesh.colors = l.Tints;
        }
    }
}
