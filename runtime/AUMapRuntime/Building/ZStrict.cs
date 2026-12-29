using System.Collections.Generic;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// 「z 厳格」なオブジェクト。プレイヤー（z ≒ y / 1000）との前後関係を y 座標で決めたい物を登録しておき、
    /// マップ生成の最後（<see cref="ApplyAll"/>）にワールド z を z = (基準の y + yOffset) / 1000 に直す。
    /// 基準の y は描画の範囲（Renderer.bounds、子も含む）の中心。描画が無ければ transform の y。
    /// 基準より少しでも下（手前）にいるプレイヤーはこの物より手前に、上（奥）にいるプレイヤーは奥に描かれる。
    /// </summary>
    internal static class ZStrict
    {
        struct Entry
        {
            public Transform Target;
            public float YOffset;
        }

        static readonly List<Entry> _entries = new();

        /// <summary>マップ生成の始めに呼ぶ（前のマップの登録を捨てる）</summary>
        internal static void Clear() => _entries.Clear();

        /// <summary>z 厳格にする。yOffset で基準の y をずらす（正なら基準が上 = この物が奥に回りやすくなる）</summary>
        internal static void Register(Transform target, float yOffset = 0f)
        {
            if (target != null) _entries.Add(new Entry { Target = target, YOffset = yOffset });
        }

        internal static void ApplyAll()
        {
            foreach (var e in _entries)
            {
                if (e.Target == null) continue;
                float y = ReferenceY(e.Target) + e.YOffset;
                var p = e.Target.position;
                e.Target.position = new Vector3(p.x, p.y, y / 1000f);
                Log.LogInfo($"zstrict: {e.Target.name} refY={y:F3} z={y / 1000f:F5}");
            }
        }

        static float ReferenceY(Transform t)
        {
            var renderers = t.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return t.position.y;
            var b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
            return b.center.y;
        }
    }
}
