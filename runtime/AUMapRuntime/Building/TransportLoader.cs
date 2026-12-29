using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// マップのはしご・ジップライン・移動足場（目録の transports）。Airship と Fungle のプレハブを複製して置き、位置と行き先を付け直す。
    /// はしごはゲームの番号（ShipStatus.Ladders）で何本でも使える。ジップラインと移動足場は、ゲームが 1 つしか扱わないので、何番目かを Transports の RPC で送る
    /// </summary>
    internal static class TransportLoader
    {
        internal static readonly List<ZiplineBehaviour> Ziplines = new();
        internal static readonly List<MovingPlatformBehaviour> Platforms = new();

        static float F(object v) => (float)(double)v;
        static Dictionary<string, object> Map(object v) => (Dictionary<string, object>)v;
        static Vector3 At(Dictionary<string, object> o, string key, float z)
        {
            var p = (List<object>)o[key];
            return new Vector3(F(p[0]), F(p[1]), z);
        }

        internal static void Clear()
        {
            Ziplines.Clear();
            Platforms.Clear();
        }

        internal static void Apply(ShipStatus ship, Transform map, Dictionary<string, object> transports)
        {
            ship.Ladders = new Il2CppReferenceArray<Ladder>(0);
            if (transports == null) return;
            // ジップラインは、着く位置に自分の変換を掛ける（ZiplineBehaviour.CoAlightPlayerFromZipline）ので、親も原点・等倍にする
            var holder = new GameObject("AUMapRuntime_Transports").transform;
            holder.SetParent(map, false);
            holder.position = Vector3.zero;
            var s = holder.lossyScale;
            holder.localScale = new Vector3(1f / s.x, 1f / s.y, 1f / s.z);

            var ladders = new List<Ladder>();
            Each(transports, "ladders", o => AddLadder(holder, o, ladders));
            ship.Ladders = new Il2CppReferenceArray<Ladder>(ladders.ToArray());
            Each(transports, "ziplines", o => AddZipline(holder, o));
            Each(transports, "platforms", o => AddPlatform(holder, o));
            Log.LogInfo($"transports: ladders={ladders.Count / 2} ziplines={Ziplines.Count} platforms={Platforms.Count}");
        }

        /// <summary>1 つが作れなくても、残りは置く</summary>
        static void Each(Dictionary<string, object> transports, string key, Action<Dictionary<string, object>> add)
        {
            if (!transports.TryGetValue(key, out var v) || v is not List<object> items) return;
            foreach (var o in items.Cast<Dictionary<string, object>>())
                try { add(o); }
                catch (Exception e) { Log.LogError($"transports: {key} {o["name"]}: {e}"); }
        }

        static GameObject Clone(Component template, Transform holder, object name)
        {
            var scale = template.transform.lossyScale;
            var go = UnityEngine.Object.Instantiate(template.gameObject, holder);
            go.name = (string)name;
            go.transform.localScale = scale;
            go.transform.rotation = Quaternion.identity;
            go.SetActive(true);
            return go;
        }

        // ---------------------------------------------------------------- はしご

        static void AddLadder(Transform holder, Dictionary<string, object> o, List<Ladder> ladders)
        {
            var style = (string)o["style"];
            var (mapId, prefab) = style switch { "airshipGold" => (4, "ladder_meeting"), "fungle" => (5, "BottomLeftLadder"), _ => (4, "ladder_gap") };
            var src = VanillaShips.Get(mapId);
            var template = src == null ? null : src.GetComponentsInChildren<Ladder>(true).Select(l => l.transform.parent).FirstOrDefault(p => p != null && p.name == prefab);
            if (template == null) { Log.LogError($"transports: はしご {prefab} がありません"); return; }
            var root = Clone(template, holder, o["name"]);
            var both = root.GetComponentsInChildren<Ladder>(true);
            Ladder top = both.First(l => l.IsTop), bottom = both.First(l => !l.IsTop);

            // 画像は、複製の親そのものか、その子。先に親を置き、子は後からワールド座標で置く
            var picture = Map(o["picture"]);
            float z = F(o["z"]);
            root.transform.position = At(picture, "at", z);
            var image = top.Image;
            image.transform.position = At(picture, "at", z);
            image.sprite = Compose(image.sprite, (List<object>)picture["rows"]);
            var scale = image.transform.localScale;
            image.transform.localScale = new Vector3(scale.x, scale.y * F(picture["scaleY"]), scale.z);

            Vector3 up = At(o, "top", z), down = At(o, "bottom", z);
            top.transform.position = up;
            bottom.transform.position = down;
            top.Id = (byte)ladders.Count;
            bottom.Id = (byte)(ladders.Count + 1);
            top.Destination = bottom;
            bottom.Destination = top;
            top.CoolDown = bottom.CoolDown = 0f;
            ladders.Add(top);
            ladders.Add(bottom);

            // 押す範囲。1 つなら全体、上下に分かれていれば半分ずつ
            var clicks = root.GetComponentsInChildren<PassiveButton>(true);
            foreach (var click in clicks)
            {
                var box = click.GetComponent<BoxCollider2D>();
                if (box == null) continue;
                bool isTop = click.name.Contains("Top");
                var (from, to) = clicks.Length == 1 ? (down, up) : isTop ? ((up + down) / 2f, up) : (down, (up + down) / 2f);
                click.transform.position = (from + to) / 2f;
                box.offset = Vector2.zero;
                box.size = new Vector2(box.size.x, (to.y - from.y) / Mathf.Abs(click.transform.lossyScale.y));
            }
        }

        /// <summary>元の画像の行（上から [始め, 数]）をつないだ画像。ゲームのテクスチャは読めないので、RenderTexture に写してから行ごとに読む</summary>
        static Sprite Compose(Sprite source, List<object> rows)
        {
            var r = source.rect;
            var tex = source.texture;
            int width = (int)r.width, height = rows.Cast<List<object>>().Sum(x => (int)F(x[1]));
            var rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32);
            var before = RenderTexture.active;
            Graphics.Blit(tex, rt);
            RenderTexture.active = rt;
            var made = new Texture2D(width, height, TextureFormat.RGBA32, false) { filterMode = tex.filterMode, wrapMode = TextureWrapMode.Clamp };
            int y = height;
            foreach (var row in rows.Cast<List<object>>())
            {
                int from = (int)F(row[0]), count = (int)F(row[1]);
                y -= count;
                made.ReadPixels(new Rect(r.x, r.yMax - from - count, width, count), 0, y);
            }
            made.Apply();
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(rt);
            return Sprite.Create(made, new Rect(0f, 0f, width, height), new Vector2(source.pivot.x / r.width, 0f), source.pixelsPerUnit);
        }

        // ---------------------------------------------------------------- ジップライン

        static void AddZipline(Transform holder, Dictionary<string, object> o)
        {
            var src = VanillaShips.Get(5);
            var template = src == null ? null : src.GetComponentsInChildren<ZiplineBehaviour>(true).FirstOrDefault();
            if (template == null) { Log.LogError("transports: ジップラインがありません"); return; }
            var root = Clone(template, holder, o["name"]);
            root.transform.position = Vector3.zero;
            root.transform.localScale = Vector3.one;
            var zipline = root.GetComponent<ZiplineBehaviour>();
            float side = F(o["side"]);
            Dictionary<string, object> top = Map(o["top"]), bottom = Map(o["bottom"]);

            void Put(Transform t, Dictionary<string, object> end, string key) => t.position = At(end, key, t.position.z);
            foreach (var (end, handle, landing, drop, hand) in new[]
            {
                (top, zipline.handleTop, zipline.landingPositionTop, zipline.dropPositionTop, zipline.upHandPosition),
                (bottom, zipline.handleBottom, zipline.landingPositionBottom, zipline.dropPositionBottom, zipline.downHandPosition),
            })
            {
                Put(handle, end, "handle");
                Put(landing, end, "landing");
                Put(drop, end, "drop");
                Put(hand, end, "hand");
            }
            foreach (var console in root.GetComponentsInChildren<ZiplineConsole>(true))
            {
                var end = console.atTop ? top : bottom;
                var post = console.transform.parent;   // 柱。コンソール・旗・ボタンは、その子
                float z = F(end["postZ"]);
                post.position = At(end, "post", z);
                post.localScale = new Vector3(side, 1f, 1f);
                console.transform.position = At(end, "console", z);
                console.CoolDown = 0f;
                var flag = post.Find("FlagPole");
                if (flag != null) flag.position = new Vector3(flag.position.x, flag.position.y, z - 1e-5f);
            }
            var cable = root.transform.Find("ZiplineCable").GetComponent<SpriteRenderer>();
            float cableZ = F(o["cableZ"]);
            Vector3 a = At(bottom, "cable", cableZ), b = At(top, "cable", cableZ);
            cable.transform.position = (a + b) / 2f;
            cable.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg);
            cable.size = new Vector2(Vector2.Distance(a, b), cable.size.y);

            zipline.upTravelTime = F(o["upSeconds"]);
            zipline.downTravelTime = F(o["downSeconds"]);
            // 左向きの線では、つかまる手も反転する。手は等倍の親の下で作られるので、作ってから親を反転する
            if (side < 0f)
            {
                zipline.handPool.InitPool(zipline.handPool.Prefab);
                zipline.handPool.transform.localScale = new Vector3(-1f, 1f, 1f);
            }
            Ziplines.Add(zipline);
        }

        // ---------------------------------------------------------------- 移動足場

        static void AddPlatform(Transform holder, Dictionary<string, object> o)
        {
            var src = VanillaShips.Get(4);
            var template = src == null ? null : src.GetComponentsInChildren<MovingPlatformBehaviour>(true).FirstOrDefault();
            var consoles = src == null ? null : src.GetComponentsInChildren<PlatformConsole>(true);
            var pressable = src == null ? null : src.GetComponentsInChildren<PassiveButton>(true).FirstOrDefault(b => b.name == "PlatformLeftClick");
            if (template == null || consoles.Length == 0 || pressable == null) { Log.LogError("transports: 移動足場がありません"); return; }
            float z = F(o["z"]);
            Dictionary<string, object> from = Map(o["from"]), to = Map(o["to"]);
            var platform = Clone(template, holder, o["name"]).GetComponent<MovingPlatformBehaviour>();
            // 位置は親の座標。はじめは「左」にある（Start）
            platform.LeftPosition = At(from, "stop", z);
            platform.RightPosition = At(to, "stop", z);
            platform.LeftUsePosition = At(from, "at", 0f);
            platform.RightUsePosition = At(to, "at", 0f);
            platform.DisabledPosition = Vector3.zero;   // かくれんぼでも動く
            platform.transform.localPosition = platform.LeftPosition;
            var fan = platform.transform.Find("Fan");
            if (fan != null) fan.position = new Vector3(fan.position.x, fan.position.y, z + 1e-5f);

            foreach (var (end, name) in new[] { (from, "from"), (to, "to") })
            {
                var console = Clone(consoles[0], holder, o["name"] + "_" + name).GetComponent<PlatformConsole>();
                console.transform.position = At(end, "at", z);
                console.Platform = platform;
                console.Image = platform.GetComponent<SpriteRenderer>();
                // 押す範囲（ゲームでは別のオブジェクト）。足場の止まる所に置き、押したときのコンソールを替える
                var click = Clone(pressable, holder, console.name + "_Click").GetComponent<PassiveButton>();
                click.transform.position = At(end, "stop", z);
                var box = click.GetComponent<BoxCollider2D>();
                if (box != null) box.offset = Vector2.zero;
                click.OnClick = new UnityEngine.UI.Button.ButtonClickedEvent();
                click.OnClick.AddListener((Action)console.Use);
            }
            Platforms.Add(platform);
        }
    }
}
