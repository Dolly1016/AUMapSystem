using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// 部屋・屋外の出力の objects（建物と屋外に置いたオブジェクト。装飾・コンソール。AUMapEditor の ObjectsBuilder）を置く。
    ///   絵        出力の PNG を、pivot（左下からの割合）と ppu（1 ワールド単位あたりの画素）でスプライトにする
    ///   前後関係  出力の z（描く位置 layer から決めた物。背面は部屋の画像のすぐ手前、ジャストは y / 1000、前面は −1）。
    ///             z の無い古い出力は z 厳格（ZStrict。絵の中心の y でプレイヤーと前後する）
    ///   当たり判定・影  部屋の出力の walls・shadows に入っている（RoomLoader が置く）
    ///   コンソール ゲームの Console を付ける。見た目と拾われ方はゲームのコンソールに合わせる:
    ///             レイヤー ShortObjects、強調表示のマテリアル（土台の船のコンソールの物を使う）、トリガーの BoxCollider2D（絵の大きさ）。
    ///             使えるかの判定は Console.CanUse（距離・部屋・壁）。プレイヤーは Ship / UI 以外のレイヤーの当たり判定から拾う
    ///   装置      調べる装置（InvestigationDevices）。近づいて使う物は、コンソールと同じレイヤー・マテリアル・当たり判定
    ///   動き      motion があれば、コマ・位置・角度・大きさ・不透明度を MotionPlayer が毎フレーム変える
    ///   装飾・カメラ  絵だけ（Ship レイヤー + 暗闇を受けるマテリアル。部屋の絵と同じ）
    /// </summary>
    internal static class ObjectLoader
    {
        static readonly Dictionary<string, Texture2D> _textures = new();
        static Material _highlight;
        static int _shortObjects = -1;

        static float F(object v) => (float)(double)v;

        /// <summary>前のマップの絵を忘れる（zip の中のパスで覚えているので、マップを替えると同じパスが別の絵になる）</summary>
        internal static void Clear() => _textures.Clear();

        /// <summary>土台の船のコンソールの強調表示のマテリアル（ゲームでは HighlightMat）</summary>
        static Material Highlight(ShipStatus ship)
        {
            if (_highlight != null) return _highlight;
            foreach (var c in ship.GetComponentsInChildren<Console>(true))
                if (c.Image != null && c.Image.sharedMaterial != null) { _highlight = c.Image.sharedMaterial; break; }
            return _highlight;
        }

        internal static Texture2D Texture(string path)
        {
            if (_textures.TryGetValue(path, out var t) && t != null) return t;
            t = GameSprites.Make(path);
            if (t == null)
            {
                t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                ImageConversion.LoadImage(t, MapFiles.ReadBytes(path));
            }
            t.name = Path.GetFileNameWithoutExtension(path);
            t.wrapMode = TextureWrapMode.Clamp;
            return _textures[path] = t;
        }

        internal static int PlaceAll(Transform root, string dir, List<object> objects)
        {
            var ship = ShipBuilder.Current;
            if (_shortObjects < 0) _shortObjects = LayerMask.NameToLayer("ShortObjects");
            int n = 0;
            foreach (Dictionary<string, object> o in objects)
            {
                var id = (string)o["id"];
                try
                {
                    if (o.TryGetValue("particles", out var ps)) { PlaceParticles(root, o, (Dictionary<string, object>)ps, id); n++; continue; }
                    var tex = Texture(Path.Combine(dir, (string)o["image"]));
                    var pv = (List<object>)o["pivot"];
                    var at = (List<object>)o["at"];
                    Sprite Make(Texture2D t)
                    {
                        var s = Sprite.Create(t, new Rect(0, 0, t.width, t.height), new Vector2(F(pv[0]), F(pv[1])), F(o["ppu"]));
                        s.name = t.name;
                        return s;
                    }
                    var sprite = Make(tex);
                    bool isConsole = o.TryGetValue("console", out var cv) && cv is Dictionary<string, object>;
                    var device = o.TryGetValue("device", out var dv) ? dv as Dictionary<string, object> : null;
                    bool isUsable = isConsole || device != null && (string)device["kind"] != "camera";   // 近づいて使う物
                    var go = new GameObject((isUsable ? "Console_" : "Object_") + id) { layer = isUsable ? _shortObjects : ShipBuilder.ShipLayer };
                    go.transform.SetParent(root, false);
                    bool hasZ = o.TryGetValue("z", out var zv);
                    go.transform.position = new Vector3(F(at[0]), F(at[1]), hasZ ? F(zv) : 0f);
                    var motion = o.TryGetValue("motion", out var mv) ? mv as Dictionary<string, object> : null;
                    // 近づいて使う物と装置は、画像だけを動かす（使える範囲・カメラの位置は動かさない）
                    var picture = go;
                    if (motion != null && (isConsole || device != null))
                    {
                        picture = new GameObject("Image") { layer = go.layer };
                        picture.transform.SetParent(go.transform, false);
                    }
                    var sr = picture.AddComponent<SpriteRenderer>();
                    sr.sprite = sprite;
                    if (isUsable)
                    {
                        if (Highlight(ship) != null) sr.sharedMaterial = Highlight(ship);
                        var box = go.AddComponent<BoxCollider2D>();
                        box.isTrigger = true;
                        box.size = sprite.bounds.size;
                        box.offset = sprite.bounds.center;
                        if (isConsole) AddConsole(go, sr, (Dictionary<string, object>)cv, id);
                    }
                    else sr.sharedMaterial = ShipBuilder.NewShipMaterial();   // 暗闇を受ける
                    if (device != null) InvestigationDevices.Add(go, sr, device, dir, id);
                    if (motion != null)
                        MotionPlayer.Add(picture, sr, motion, motion.TryGetValue("frames", out var fv) ? ((List<object>)fv).Select(f => Make(Texture(Path.Combine(dir, (string)f)))).ToArray() : Array.Empty<Sprite>(), SceneryLoader.Parallax(o));
                    else SceneryLoader.Shift(go.transform, SceneryLoader.Parallax(o));
                    if (!hasZ) ZStrict.Register(go.transform);
                    if (o.TryGetValue("decontaminating", out var wash)) DoorSystems.AddWashingObject(go, (string)wash);
                    n++;
                }
                catch (Exception e) { Log.LogError($"objects: {id} を置けません: {e.Message}"); }
            }
            return n;
        }

        /// <summary>煙など: ゲームの船の部品を複製して、出し続ける</summary>
        static void PlaceParticles(Transform root, Dictionary<string, object> o, Dictionary<string, object> particles, string id)
        {
            var ship = GameSprites.Ship((string)particles["map"]);
            var part = ship == null ? null : ship.transform.Find((string)particles["path"]);
            if (part == null || part.GetComponent<ParticleSystem>() == null) throw new InvalidDataException($"{particles["map"]} に {particles["path"]} がありません");
            var at = (List<object>)o["at"];
            var go = new GameObject("Object_" + id) { layer = ShipBuilder.ShipLayer };
            go.SetActive(false);   // 値を入れ終わるまで動かさない
            go.transform.SetParent(root, false);
            go.transform.position = new Vector3(F(at[0]), F(at[1]), F(o["z"]));
            var copy = UnityEngine.Object.Instantiate(part.gameObject, go.transform);
            copy.transform.localPosition = Vector3.zero;
            var main = copy.GetComponent<ParticleSystem>().main;
            (main.loop, main.playOnAwake) = (true, true);
            copy.SetActive(true);
            go.SetActive(true);
            SceneryLoader.Shift(go.transform, SceneryLoader.Parallax(o));
            if (o.TryGetValue("decontaminating", out var wash)) DoorSystems.AddWashingObject(go, (string)wash);
        }

        static void AddConsole(GameObject go, SpriteRenderer sr, Dictionary<string, object> c, string id)
        {
            var con = go.AddComponent<Console>();
            con.Image = sr;
            con.ConsoleId = (int)(double)c["consoleId"];
            con.usableDistance = F(c["usableDistance"]);
            con.checkWalls = (bool)c["checkWalls"];
            con.onlyFromBelow = (bool)c["onlyFromBelow"];
            con.onlySameRoom = (bool)c["onlySameRoom"];
            // サボタージュの復旧のコンソールは、インポスターも使え、幽霊は使えない（ゲームの復旧のコンソールと同じ）
            con.AllowImpostor = con.GhostsIgnored = c.TryGetValue("fixesSabotage", out var fs) && fs is true;
            if (CustomTypes.TryParseSystemType((string)c["room"], out SystemTypes room)) con.Room = room;
            else Log.LogWarning($"objects: {id} の部屋 {c["room"]} がありません");
            var types = new List<TaskTypes>();
            foreach (string t in (List<object>)c["taskTypes"])
                if (CustomTypes.TryParseTaskType(t, out TaskTypes tt)) types.Add(tt);
                else Log.LogWarning($"objects: {id} のタスクの種類 {t} がありません");
            con.TaskTypes = new Il2CppStructArray<TaskTypes>(types.ToArray());
            var sets = new List<TaskSet>();
            foreach (Dictionary<string, object> v in (List<object>)c["validTasks"])
            {
                if (!CustomTypes.TryParseTaskType((string)v["taskType"], out TaskTypes tt)) { Log.LogWarning($"objects: {id} のタスクの種類 {v["taskType"]} がありません"); continue; }
                sets.Add(new TaskSet { taskType = tt, taskStep = new IntRange((int)(double)v["min"], (int)(double)v["max"]) });
            }
            con.ValidTasks = new Il2CppReferenceArray<TaskSet>(sets.ToArray());
        }
    }
}
