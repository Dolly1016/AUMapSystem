using System.Collections.Generic;
using AUMapSystem.Core;
using UnityEngine;

namespace AUMapRuntime
{
    /// <summary>
    /// ほかの船のドアの画像から、描いてある壁（マップの色の所）を除いた画像を作る。範囲は ShipDoors.cs にある。
    /// 動く画像のドアは、ゲームのアニメーションがコマを入れるたびに、除いた画像に替える
    /// </summary>
    internal static class DoorPictures
    {
        static readonly Dictionary<int, Sprite> _made = new();
        static readonly List<(SpriteRenderer Image, ShipDoor Part)> _watched = new();

        internal static void Clear() => _watched.Clear();

        /// <param name="range">左・上・右・下（左上からの画素）。空なら、もとの画像のまま</param>
        internal static Sprite Cut(Sprite s, int[] range, double pivotY)
        {
            if (s == null || range.Length == 0) return s;
            int id = s.GetInstanceID();
            if (_made.TryGetValue(id, out var made) && made != null) return made;
            var all = s.rect;
            made = Sprite.Create(s.texture, new Rect(all.x + range[0], all.yMax - range[3], range[2] - range[0], range[3] - range[1]), new Vector2(0.5f, (float)pivotY), s.pixelsPerUnit, 0, SpriteMeshType.FullRect);
            made.name = s.name;
            _made[id] = made;
            _made[made.GetInstanceID()] = made;   // 除いた画像を、もう一度は切らない
            return made;
        }

        internal static void Watch(SpriteRenderer image, ShipDoor part)
        {
            if (part.Open.Length > 0) _watched.Add((image, part));
        }

        /// <summary>アニメーションの後（LateUpdate）に呼ぶ</summary>
        internal static void Tick()
        {
            foreach (var (image, part) in _watched)
            {
                if (image == null || image.sprite == null) continue;
                var cut = Cut(image.sprite, part.Open, part.PivotY);
                if (cut != image.sprite) image.sprite = cut;
            }
        }
    }
}
