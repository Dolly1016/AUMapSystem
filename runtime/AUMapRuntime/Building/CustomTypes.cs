using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace AUMapRuntime
{
    /// <summary>
    /// マップ定義（MapDefinition.json）で足した SystemTypes / TaskTypes。
    /// 遊ぶマップを選んだときに、そのマップの定義だけを読み、足す種類に、実行中のゲームの enum の最大値の次から値を割り当てる
    /// （全員が同じマップの zip を持つので、全員で同じ値になる。手元にあるほかのマップの定義は混ぜない）
    /// （SystemTypes / TaskTypes は SystemTypeHelpers / TaskTypesHelpers.AllTypes、StringNames は enum の値の最大値の次から）。
    ///
    /// 翻訳: TranslationController.GetString(SystemTypes) は SystemTypesToStringNames[(int)room] で StringNames を引き、
    /// GetString(StringNames) が id.ToString() の文字列で GetString(string id, string defaultStr, params) を呼ぶ。
    /// そこで SystemTypesToStringNames / TaskTypesToStringNames を伸ばして、足した種類に enum に無い StringNames の値を入れ、
    /// その値を ToString() した文字列（IL2CPP では数値の文字列。実測）を GetString(string, ...) のパッチで受けて、足した名前の訳を返す。
    /// </summary>
    internal static class CustomTypes
    {
        internal sealed class Entry
        {
            internal string Kind, Name, Map;
            internal int Value, StringValue;
            internal Dictionary<string, string> Text = new();
        }

        internal const string DefinitionFile = "MapDefinition.json";
        static readonly Dictionary<string, Entry> _systems = new(), _tasks = new();
        static readonly Dictionary<string, Entry> _byStringId = new();
        static readonly HashSet<string> _logged = new();
        static bool _initialized;
        static StringNames[] _origSystemNames, _origTaskNames;
        /// <summary>いま足しているマップの zip の sha256（同じマップなら割り当て直さない）</summary>
        static string _applied;
        internal static int SystemBase, TaskBase, StringBase;
        /// <summary>デバッグ用: true にすると、次に GetString(string, ...) へ来た id をログに出す</summary>
        internal static bool ProbeNext;

        internal static IEnumerable<Entry> Systems => _systems.Values;
        internal static IEnumerable<Entry> Tasks => _tasks.Values;

        static float F(object v) => (float)(double)v;

        /// <summary>
        /// マップの定義（zip の MapDefinition.json）を読み、値を割り当て、翻訳の表を伸ばす。前に足したマップの種類は消す。
        /// pkg が null なら、足した種類をすべて消す
        /// </summary>
        internal static void Apply(MapPackage pkg)
        {
            if (pkg?.Sha256 == _applied) return;
            if (!_initialized)
            {
                _initialized = true;
                SystemTypes[] sys = SystemTypeHelpers.AllTypes;
                TaskTypes[] tasks = TaskTypesHelpers.AllTypes;
                SystemBase = sys.Max(t => (int)t) + 1;
                TaskBase = tasks.Max(t => (int)t) + 1;
                StringBase = Enum.GetValues(typeof(StringNames)).Cast<int>().Max() + 1;
                _origSystemNames = TranslationController.SystemTypesToStringNames;
                _origTaskNames = TranslationController.TaskTypesToStringNames;
                Log.LogInfo($"types: ゲームの最大値の次 SystemTypes={SystemBase} TaskTypes={TaskBase} StringNames={StringBase}");
            }
            _systems.Clear();
            _tasks.Clear();
            _byStringId.Clear();
            TranslationController.SystemTypesToStringNames = _origSystemNames;
            TranslationController.TaskTypesToStringNames = _origTaskNames;
            _applied = pkg?.Sha256;
            if (pkg == null) return;
            try
            {
                var prev = MapFiles.Current;
                MapFiles.Current = pkg;
                try
                {
                    if (!MapFiles.Exists(DefinitionFile)) return;
                    var d = (Dictionary<string, object>)MiniJson.Parse(MapFiles.ReadText(DefinitionFile));
                    var map = d.TryGetValue("name", out var n) ? (string)n : pkg.FileName;
                    int nextString = StringBase;
                    Add(d, "systemTypes", "SystemTypes", map, _systems, SystemBase, s => Enum.TryParse(s, out SystemTypes _), ref nextString);
                    Add(d, "taskTypes", "TaskTypes", map, _tasks, TaskBase, s => Enum.TryParse(s, out TaskTypes _), ref nextString);
                    Log.LogInfo($"types: マップ定義 {map} ({pkg.FileName})");
                }
                finally { MapFiles.Current = prev; }
                Extend();
            }
            catch (Exception e) { Log.LogError($"types: マップ定義を読めません: {e}"); }
        }

        static void Add(Dictionary<string, object> d, string key, string kind, string map, Dictionary<string, Entry> into, int baseValue,
                        Func<string, bool> builtIn, ref int nextString)
        {
            if (!d.TryGetValue(key, out var list)) return;
            foreach (Dictionary<string, object> t in (List<object>)list)
            {
                var name = (string)t["name"];
                if (builtIn(name)) { Log.LogWarning($"types: {map} の {kind} {name} はゲームにある名前です（ゲームの値を使います）"); continue; }
                if (into.TryGetValue(name, out var old)) { Log.LogWarning($"types: {kind} {name} は {old.Map} でも足されています（先のものを使います）"); continue; }
                int value = baseValue + into.Count;
                if (value > 255) { Log.LogError($"types: {kind} {name}: 値 {value} が 255 を超えます（ゲームは byte で扱う）"); continue; }
                var e = new Entry { Kind = kind, Name = name, Map = map, Value = value, StringValue = nextString++ };
                if (t.TryGetValue("text", out var text))
                    foreach (var kv in (Dictionary<string, object>)text) e.Text[kv.Key] = (string)kv.Value;
                into[name] = e;
                _byStringId[e.StringValue.ToString(CultureInfo.InvariantCulture)] = e;
                Log.LogInfo($"types: {kind} {name} = {value}（StringNames {e.StringValue}）");
            }
        }

        /// <summary>TranslationController.SystemTypesToStringNames / TaskTypesToStringNames を、足した種類の値まで伸ばす</summary>
        static void Extend()
        {
            if (_systems.Count > 0)
            {
                StringNames[] old = TranslationController.SystemTypesToStringNames;
                var arr = new StringNames[Math.Max(old.Length, _systems.Values.Max(e => e.Value) + 1)];
                Array.Copy(old, arr, old.Length);
                foreach (var e in _systems.Values) arr[e.Value] = (StringNames)e.StringValue;
                TranslationController.SystemTypesToStringNames = arr;
                Log.LogInfo($"types: SystemTypesToStringNames {old.Length} -> {arr.Length}");
            }
            if (_tasks.Count > 0)
            {
                StringNames[] old = TranslationController.TaskTypesToStringNames;
                var arr = new StringNames[Math.Max(old.Length, _tasks.Values.Max(e => e.Value) + 1)];
                Array.Copy(old, arr, old.Length);
                foreach (var e in _tasks.Values) arr[e.Value] = (StringNames)e.StringValue;
                TranslationController.TaskTypesToStringNames = arr;
                Log.LogInfo($"types: TaskTypesToStringNames {old.Length} -> {arr.Length}");
            }
        }

        /// <summary>SystemTypes の名前（ゲームにある名前か、マップ定義で足した名前）から値を得る</summary>
        internal static bool TryParseSystemType(string name, out SystemTypes type)
        {
            if (!string.IsNullOrEmpty(name))
            {
                if (Enum.TryParse(name, out type)) return true;
                if (_systems.TryGetValue(name, out var e)) { type = (SystemTypes)(byte)e.Value; return true; }
            }
            type = default;
            return false;
        }

        /// <summary>TaskTypes の名前（ゲームにある名前か、マップ定義で足した名前）から値を得る</summary>
        internal static bool TryParseTaskType(string name, out TaskTypes type)
        {
            if (!string.IsNullOrEmpty(name))
            {
                if (Enum.TryParse(name, out type)) return true;
                if (_tasks.TryGetValue(name, out var e)) { type = (TaskTypes)e.Value; return true; }
            }
            type = default;
            return false;
        }

        /// <summary>GetString(string id, ...) に来た id が足した種類の文字列なら、今の言語の訳を返す</summary>
        internal static bool TryTranslate(TranslationController tc, string id, out string text)
        {
            if (ProbeNext) { ProbeNext = false; Log.LogInfo($"types: GetString に来た id = \"{id}\""); }
            text = null;
            if (id == null || !_byStringId.TryGetValue(id, out var e)) return false;
            var lang = tc.currentLanguage != null ? tc.currentLanguage.languageID.ToString() : "English";
            if (!e.Text.TryGetValue(lang, out text) && !e.Text.TryGetValue("English", out text)) text = e.Name;
            if (_logged.Add(id + lang)) Log.LogInfo($"types: 訳 {e.Kind} {e.Name}（id \"{id}\"、{lang}）= {text}");
            return true;
        }
    }

    /// <summary>足した SystemTypes / TaskTypes の名前を訳す（GetString(StringNames) は id.ToString() でここへ来る）</summary>
    [HarmonyPatch(typeof(TranslationController), nameof(TranslationController.GetString),
        new[] { typeof(string), typeof(string), typeof(Il2CppReferenceArray<Il2CppSystem.Object>) })]
    internal static class TranslationGetStringPatch
    {
        static bool Prefix(TranslationController __instance, string id, ref string __result)
        {
            if (!CustomTypes.TryTranslate(__instance, id, out var text)) return true;
            __result = text;
            return false;
        }
    }
}
