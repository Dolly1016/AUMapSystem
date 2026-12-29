using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AUMapSystem.Core;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// ゲームの画像を使う、マップの画像（目録の gameImages）。zip に画像は入っていないので、控えた船（VanillaShips）のスプライトから、
    /// 同じ大きさの画像を作る。ほかの所は、zip の PNG と同じように使える（ObjectLoader.Texture）
    /// </summary>
    internal static class GameSprites
    {
        static Dictionary<string, object> _images;
        /// <summary>名前ごとの、読み込まれているスプライトとテクスチャ</summary>
        static ILookup<string, Sprite> _sprites;
        static readonly Dictionary<string, ILookup<string, Sprite>> _ships = new();
        static ILookup<string, Texture2D> _textures;
        static Material _copy;

        /// <summary>マップ生成の始めに呼ぶ</summary>
        internal static void Prepare(Dictionary<string, object> images)
        {
            _images = images;
            _sprites = null;
            _ships.Clear();
            _textures = null;
        }

        static int N(object v) => (int)(double)v;
        static int[] Numbers(object v) => ((List<object>)v).Select(N).ToArray();

        /// <summary>path がゲームの画像を使う物なら、その画像を作る。違えば null</summary>
        internal static Texture2D Make(string path)
        {
            var name = Path.GetFileName(path);
            if (_images == null || !_images.TryGetValue(name, out var v)) return null;
            var d = (Dictionary<string, object>)v;
            var size = Numbers(d["size"]);
            int w = size[0], h = size[1];

            var target = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            var before = RenderTexture.active;
            RenderTexture.active = target;
            GL.Clear(true, true, Color.clear);
            foreach (Dictionary<string, object> piece in (List<object>)d["pieces"]) Draw(piece, w, h);
            var made = new Texture2D(w, h, TextureFormat.RGBA32, false);
            made.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(target);

            // 上の行からの並びにして、乗算したアルファを戻す
            var read = made.GetPixels32();
            var rgba = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var c = read[(h - 1 - y) * w + x];
                    int i = (y * w + x) * 4;
                    byte Plain(byte part) => c.a == 0 ? (byte)0 : (byte)Math.Min(255, (part * 255 + c.a / 2) / c.a);
                    (rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]) = (Plain(c.r), Plain(c.g), Plain(c.b), c.a);
                }
            if (d.ContainsKey("base")) Over(rgba, Pixels(path, w, h));
            if (d.TryGetValue("mask", out var mask))
            {
                var m = Pixels((string)mask, w, h);
                rgba = FrontSplit.Part(rgba, w, h, (x, y) => m[(y * w + x) * 4 + 3] / 255.0, d.ContainsKey("front"), d.ContainsKey("whole"));
            }
            bool flip = d.ContainsKey("flipX");
            var pixels = new Il2CppStructArray<Color32>(w * h);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + (flip ? w - 1 - x : x)) * 4;
                    pixels[(h - 1 - y) * w + x] = new Color32(rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]);
                }
            made.SetPixels32(pixels);
            made.Apply(false, false);
            return made;
        }

        /// <summary>zip の PNG（RGBA。上の行から）</summary>
        static byte[] Pixels(string file, int w, int h)
        {
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            ImageConversion.LoadImage(t, MapFiles.ReadBytes(file));
            if (t.width != w || t.height != h) throw new InvalidDataException($"{file}: {t.width}x{t.height} != {w}x{h}");
            var read = t.GetPixels32();
            var o = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var c = read[(h - 1 - y) * w + x];
                    int i = (y * w + x) * 4;
                    (o[i], o[i + 1], o[i + 2], o[i + 3]) = (c.r, c.g, c.b, c.a);
                }
            UnityEngine.Object.Destroy(t);
            return o;
        }

        /// <summary>rgba の透明な所に、other の画素を入れる（並べた画像どうしは重ならない）</summary>
        static void Over(byte[] rgba, byte[] other)
        {
            for (int i = 0; i < rgba.Length; i += 4)
                if (rgba[i + 3] == 0) Buffer.BlockCopy(other, i, rgba, i, 4);
        }

        /// <summary>1 枚を、画像の中の四角に描く</summary>
        static void Draw(Dictionary<string, object> piece, int w, int h)
        {
            var name = (string)piece["sprite"];
            var (native, rect) = (Numbers(piece["native"]), Numbers(piece["rect"]));
            _copy ??= new Material(Shader.Find("Sprites/Default")) { hideFlags = HideFlags.DontUnloadUnusedAsset };
            GL.PushMatrix();
            GL.LoadPixelMatrix(0, w, h, 0);   // 左上が原点
            try
            {
                if (Find((string)piece["map"], name, native) is { } s)
                {
                    // アトラスの中では、回したり余白を切ったりしてあるので、スプライトの形（頂点と UV）で描く
                    _copy.mainTexture = s.texture;
                    _copy.SetPass(0);
                    var (vertices, uv, triangles, pivot) = (s.vertices, s.uv, s.triangles, s.pivot);
                    float sx = (float)rect[2] / native[0], sy = (float)rect[3] / native[1];
                    GL.Begin(GL.TRIANGLES);
                    GL.Color(Color.white);
                    foreach (var k in triangles)
                    {
                        GL.TexCoord2(uv[k].x, uv[k].y);
                        GL.Vertex3(rect[0] + (vertices[k].x * s.pixelsPerUnit + pivot.x) * sx, rect[1] + rect[3] - (vertices[k].y * s.pixelsPerUnit + pivot.y) * sy, 0f);
                    }
                    GL.End();
                }
                else if (Texture(name, native) is { } t) Graphics.DrawTexture(new Rect(rect[0], rect[1], rect[2], rect[3]), t, _copy);
                else Log.LogError($"images: ゲームの画像 {name}（{native[0]}x{native[1]}）がありません");
            }
            finally { GL.PopMatrix(); }
        }

        static bool Same(Sprite s, int[] native) => Mathf.Abs(s.rect.width - native[0]) < 1.5f && Mathf.Abs(s.rect.height - native[1]) < 1.5f;

        internal static ShipStatus Ship(string map) => VanillaShips.Get(map switch { "Skeld" => 0, "Mira" => 1, "Polus" => 2, "Airship" => 4, _ => 5 });

        /// <summary>そのマップの船で使っているスプライト。無ければ（コンソールの切り替える画像など）、読み込まれている物から</summary>
        static Sprite Find(string map, string name, int[] native)
        {
            if (!_ships.TryGetValue(map, out var own))
            {
                var ship = Ship(map);
                _ships[map] = own = (ship == null ? Enumerable.Empty<Sprite>() : ship.GetComponentsInChildren<SpriteRenderer>(true).Select(r => r.sprite).Where(s => s != null)).ToLookup(s => s.name);
            }
            if (own[name].FirstOrDefault(s => Same(s, native)) is { } found) return found;
            _sprites ??= Resources.FindObjectsOfTypeAll(Il2CppType.Of<Sprite>()).Select(o => o.Cast<Sprite>()).ToLookup(s => s.name);
            return _sprites[name].FirstOrDefault(s => Same(s, native));
        }

        static Texture2D Texture(string name, int[] native)
        {
            _textures ??= Resources.FindObjectsOfTypeAll(Il2CppType.Of<Texture2D>()).Select(o => o.Cast<Texture2D>()).ToLookup(t => t.name);
            return _textures[name].FirstOrDefault(t => t.width == native[0] && t.height == native[1]);
        }
    }
}
