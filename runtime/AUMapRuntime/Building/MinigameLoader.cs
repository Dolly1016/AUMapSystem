using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// マップで決めたミニゲーム（目録のタスクとサボタージュの minigame）。
    ///   source  もとになるミニゲーム（mapId の船の、task のミニゲーム）のプレハブを複製して使う
    ///   plugin  ほかのプラグインが足した型（class の名前で探す。Il2Cpp に登録してある Minigame の型）
    ///   images  スプライトの名前 → 置き換える画像。ミニゲームは途中でもスプライトを替えるので、開いている間、毎フレーム置き換える
    /// 種類を付け直したタスク（original のあるタスク）は、もとの種類で準備をしてから、付け直した種類に戻す
    /// </summary>
    internal static class MinigameLoader
    {
        const string Prefix = "AUMapMinigame_";
        /// <summary>複製したプレハブの名前 → 置き換える画像</summary>
        static readonly Dictionary<string, Dictionary<string, Texture2D>> _images = new();
        static readonly Dictionary<string, Sprite> _sprites = new();
        static int _count;

        /// <summary>付け直した種類 → もとの種類</summary>
        static readonly Dictionary<TaskTypes, TaskTypes> _original = new();
        static TaskTypes? _initializing;

        internal static void Clear() { _images.Clear(); _sprites.Clear(); _original.Clear(); _initializing = null; }

        internal static void Rename(TaskTypes type, TaskTypes original) => _original[type] = original;

        /// <summary>出力の minigame からプレハブを作る。無ければ null（もとのミニゲームのまま）</summary>
        internal static Minigame Create(Transform holder, Dictionary<string, object> g, string label)
        {
            if (g == null) return null;
            Minigame made;
            var name = Prefix + _count++;
            if (g.TryGetValue("plugin", out var pl) && pl is true)
            {
                var type = AppDomain.CurrentDomain.GetAssemblies().SelectMany(Types).FirstOrDefault(t => (t.Name == (string)g["class"] || t.FullName == (string)g["class"]) && typeof(Minigame).IsAssignableFrom(t));
                if (type == null) { Log.LogError($"minigame: {label}: プラグインの型 {g["class"]} がありません"); return null; }
                var go = new GameObject(name);
                go.transform.SetParent(holder, false);
                made = go.AddComponent(Il2CppType.From(type)).Cast<Minigame>();
            }
            else
            {
                var s = (Dictionary<string, object>)g["source"];
                var ship = VanillaShips.Get((int)(double)s["mapId"]);
                var task = ship == null ? null : ship.CommonTasks.Concat(ship.LongTasks).Concat(ship.ShortTasks).Select(t => (PlayerTask)t).Concat(ship.SpecialTasks).FirstOrDefault(t => t != null && t.name == (string)s["task"]);
                if (task == null || task.MinigamePrefab == null) { Log.LogError($"minigame: {label}: {s["map"]} に {s["task"]} のミニゲームがありません"); return null; }
                made = UnityEngine.Object.Instantiate(task.MinigamePrefab, holder);
                made.name = name;
            }
            if (g.TryGetValue("images", out var im) && im is Dictionary<string, object> images && images.Count > 0)
            {
                _images[name] = images.ToDictionary(kv => kv.Key, kv => ObjectLoader.Texture((string)kv.Value));
                made.gameObject.AddComponent<MinigameImages>();
            }
            Log.LogInfo($"minigame: {label} = {g["class"]}");
            return made;
        }

        static IEnumerable<Type> Types(System.Reflection.Assembly a)
        {
            try { return a.GetTypes(); }
            catch (System.Reflection.ReflectionTypeLoadException e) { return e.Types.Where(t => t != null); }
            catch { return Type.EmptyTypes; }
        }

        /// <summary>開いているミニゲームの画像を置き換える。大きさ（ワールド単位）と基準点は、もとのスプライトのまま</summary>
        internal static void Swap(GameObject root)
        {
            if (!_images.TryGetValue(root.name.Replace("(Clone)", ""), out var images)) return;
            foreach (var r in root.GetComponentsInChildren<SpriteRenderer>(true))
            {
                var old = r.sprite;
                if (old == null || !images.TryGetValue(old.name, out var tex)) continue;
                var key = tex.GetInstanceID() + "/" + old.name;
                if (!_sprites.TryGetValue(key, out var s) || s == null)
                {
                    var (rect, pivot, border) = (old.rect, old.pivot, old.border);
                    float k = tex.width / rect.width;
                    s = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(pivot.x / rect.width, pivot.y / rect.height), old.pixelsPerUnit * k, 0, SpriteMeshType.FullRect, border * k);
                    s.name = "AUMap_" + old.name;   // もう置き換えないように、別の名前にする
                    _sprites[key] = s;
                }
                r.sprite = s;
            }
        }

        [HarmonyPatch(typeof(NormalPlayerTask), nameof(NormalPlayerTask.Initialize))]
        static class InitializePatch
        {
            static void Prefix(NormalPlayerTask __instance)
            {
                _initializing = null;
                if (!MapRegistry.IsActive || !_original.TryGetValue(__instance.TaskType, out var original)) return;
                _initializing = __instance.TaskType;
                __instance.TaskType = original;
            }

            static void Finalizer(NormalPlayerTask __instance)
            {
                if (_initializing is { } own) __instance.TaskType = own;
                _initializing = null;
            }
        }
    }

    /// <summary>画像を置き換えたミニゲームに付ける部品</summary>
    public class MinigameImages : MonoBehaviour
    {
        public MinigameImages(IntPtr ptr) : base(ptr) { }
        void LateUpdate() => MinigameLoader.Swap(gameObject);
    }
}
