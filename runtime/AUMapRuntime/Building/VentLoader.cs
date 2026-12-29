using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// マップのベント（目録の vents）。マップで決めたタイプの船（Skeld / Polus）のプレハブのベントを 1 つ複製して置き、番号・つながり・部屋を付け直す。
    /// 画像・アニメーション・矢印のボタン・掃除のコンソール（VentCleaningConsole）は、もとのベントの物をそのまま使う。
    /// 矢印は、ゲームが相手のベントの方に出す。左右の矢印が重なるときだけ、出力の spread で離す
    /// </summary>
    internal static class VentLoader
    {
        static float F(object v) => (float)(double)v;

        static string Name(AudioClip c) => c == null ? "-" : c.name;

        /// <summary>TaskLoader.Apply（AllConsoles を集める）より前に呼ぶ</summary>
        internal static void Apply(ShipStatus ship, Transform map, Dictionary<string, object> vents)
        {
            ship.AllVents = new Il2CppReferenceArray<Vent>(0);
            if (vents == null) return;
            var style = (string)vents["style"];
            var src = VanillaShips.Get(style == "polus" ? 2 : 0);
            var template = src == null ? null : src.GetComponentsInChildren<Vent>(true).FirstOrDefault();
            if (template == null) { Log.LogError($"vents: {style} のベントがありません"); return; }

            // 音はベントではなく船が持っている。土台の船（Skeld）の音のままにならないように、同じ船の物にそろえる
            ship.VentEnterSound = src.VentEnterSound;
            ship.VentMoveSounds = src.VentMoveSounds;
            ship.VentExitSound = src.VentExitSound;

            var holder = new GameObject("AUMapRuntime_Vents").transform;
            holder.SetParent(map, false);
            var scale = template.transform.lossyScale;
            var items = ((List<object>)vents["items"]).Cast<Dictionary<string, object>>().ToList();
            var placed = new List<Vent>();
            foreach (var v in items)
            {
                var at = (List<object>)v["at"];
                var vent = UnityEngine.Object.Instantiate(template, holder);
                vent.name = "Vent_" + (string)v["name"];
                vent.transform.position = new Vector3(F(at[0]), F(at[1]), F(v["z"]));
                vent.transform.rotation = Quaternion.identity;
                var p = holder.lossyScale;
                vent.transform.localScale = new Vector3(scale.x / p.x, scale.y / p.y, 1f);
                vent.Id = (int)(double)v["id"];
                vent.spreadAmount = F(v["spread"]);
                vent.spreadShift = 0f;
                vent.Left = vent.Right = vent.Center = null;
                var console = vent.GetComponent<VentCleaningConsole>();
                if (console != null)
                {
                    console.ConsoleId = vent.Id;
                    if (CustomTypes.TryParseSystemType((string)v["room"], out SystemTypes room)) console.Room = room;
                }
                vent.gameObject.SetActive(true);
                placed.Add(vent);
            }
            Vent Of(object id) => id is double n && n >= 0 && n < placed.Count ? placed[(int)n] : null;
            for (int i = 0; i < placed.Count; i++)
            {
                placed[i].Left = Of(items[i]["left"]);
                placed[i].Right = Of(items[i]["right"]);
                placed[i].Center = Of(items[i]["center"]);
            }
            ship.AllVents = new Il2CppReferenceArray<Vent>(placed.ToArray());
            Log.LogInfo($"vents: style={style} {placed.Count} enter={Name(ship.VentEnterSound)} move={string.Join("/", ship.VentMoveSounds?.Select(Name) ?? new string[0])} exit={Name(ship.VentExitSound)}");
        }
    }
}
