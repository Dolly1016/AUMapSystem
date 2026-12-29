using System.Collections.Generic;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// 中にいる人の見える範囲を変える領域（部屋の出力の lights: area・view・ignoreImpostors）。
    /// ゲームでは Airship だけが同じ仕組み（LightAffector）を使うので、追加マップの船では自分で掛ける
    /// </summary>
    internal static class RegionLights
    {
        static readonly List<(PolygonCollider2D Area, float View, bool IgnoreImpostors)> _lights = new();

        internal static void Clear() => _lights.Clear();

        internal static void Add(Transform root, List<object> lights)
        {
            foreach (Dictionary<string, object> l in lights)
                _lights.Add((RoomLoader.Area("LightArea", root, (List<object>)l["area"]), (float)(double)l["view"], l["ignoreImpostors"] is true));
        }

        /// <summary>この人の見える範囲に掛ける数</summary>
        internal static float Of(NetworkedPlayerInfo player)
        {
            if (_lights.Count == 0 || player == null || player.IsDead || player.Object == null) return 1;
            Vector2 at = player.Object.GetTruePosition();
            float view = 1;
            foreach (var l in _lights)
                if (l.Area != null && !(l.IgnoreImpostors && player.Role != null && player.Role.IsImpostor) && l.Area.OverlapPoint(at)) view *= l.View;
            return view;
        }
    }
}
