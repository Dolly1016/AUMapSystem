#nullable enable
using System;
using System.Collections.Generic;

namespace AUMapSystem.Core
{
    /// <summary>粒 1 つの姿（位置はワールド座標の中心。Size は、いちばん幅の広い画像の幅）</summary>
    public struct SceneryItem
    {
        public double X, Y, Size, Alpha;
        public int Image, Color;
        public bool FlipX;
    }

    /// <summary>カメラの動きに合わせてずれる背景。カメラが From にあるとき、置いた位置に見える。By が 1 なら画面に付いて動き、0 なら動かない。負なら、カメラと逆に動く</summary>
    public sealed class ParallaxShift
    {
        public double ByX, ByY, FromX, FromY;
        public double X(double camera) => (camera - FromX) * ByX;
        public double Y(double camera) => (camera - FromY) * ByY;
    }

    /// <summary>
    /// 景色（雲・星・雪）の粒の、時刻とカメラの位置から姿を決める計算。エディタ・画像の出力・プラグイン（AUMapRuntime が同じファイルをビルドに入れる）で
    /// 共通なので、ほかの型を使わない。覚えている物は無く、粒の位置は Seed と番号で決まる。
    /// 粒は、区画（範囲を決めなければ 32 × 20）ごとに同じ数だけあり、区画ごと動く。見えている所の区画だけを数えるので、マップの広さに関係なく同じ重さになる
    /// </summary>
    public sealed class SceneryField
    {
        /// <summary>ゲームの画面の広さ（既定のカメラ。16:9 で縦 6）</summary>
        public const double ScreenWidth = 32.0 / 3, ScreenHeight = 6;
        const double TileWidth = 32, TileHeight = 20;

        public int Seed;
        /// <summary>ゲームの 1 画面に見える数</summary>
        public double Amount = 10;
        public double SizeMin = 1, SizeMax = 1;
        /// <summary>いちばん速い粒の速さ（1 秒に動く距離）</summary>
        public double SpeedX, SpeedY;
        /// <summary>速さのばらつき（0〜1。1 なら、止まりかけの粒もある）</summary>
        public double Variation;
        /// <summary>小さい粒ほど遅い</summary>
        public bool BySize;
        /// <summary>左右に揺れる幅</summary>
        public double Sway;
        /// <summary>またたきの強さ（0〜1）</summary>
        public double Twinkle;
        public double Opacity = 1;
        /// <summary>画像を左右に反転した粒も混ぜる</summary>
        public bool Flip;
        public int Images = 1, Colors = 1;
        public double ParallaxX, ParallaxY;
        /// <summary>出す範囲（x0, y0, x1, y1）。無ければ、どこまでも</summary>
        public double[]? Area;

        /// <summary>見えている範囲（x0〜y1）の粒を、items に入れる</summary>
        public void Place(double time, double cameraX, double cameraY, double x0, double y0, double x1, double y1, List<SceneryItem> items)
        {
            items.Clear();
            double w = TileWidth, h = TileHeight, left = 0, bottom = 0, margin = SizeMax + Math.Abs(Sway), fade = 0;
            // 区画の並びの中での、見る範囲
            double u0 = x0 - margin, v0 = y0 - margin, u1 = x1 + margin, v1 = y1 + margin;
            double shiftX = cameraX * ParallaxX, shiftY = cameraY * ParallaxY;
            if (Area != null)
            {
                (w, h) = (Area[2] - Area[0], Area[3] - Area[1]);
                if (w <= 0 || h <= 0) return;
                left = Area[0] + (cameraX - (Area[0] + Area[2]) / 2) * ParallaxX;
                bottom = Area[1] + (cameraY - (Area[1] + Area[3]) / 2) * ParallaxY;
                (u0, v0, u1, v1, shiftX, shiftY) = (0, 0, w, h, 0, 0);
                fade = Math.Min(SizeMax, Math.Min(w, h) / 4);
            }
            int count = (int)Math.Round(Amount * w * h / (ScreenWidth * ScreenHeight));
            for (int i = 0; i < count; i++)
            {
                double size = SizeMin + (SizeMax - SizeMin) * Random(i, 0, 0, 0), rate = 1 - Variation * Random(i, 0, 0, 1);
                if (BySize) rate *= size / SizeMax;
                double dx = SpeedX * rate * time + shiftX, dy = SpeedY * rate * time + shiftY;
                for (int m = (int)Math.Floor((u0 - dx) / w) - 1, mEnd = (int)Math.Floor((u1 - dx) / w); m <= mEnd; m++)
                    for (int n = (int)Math.Floor((v0 - dy) / h) - 1, nEnd = (int)Math.Floor((v1 - dy) / h); n <= nEnd; n++)
                    {
                        double u = dx + (m + Random(i, m, n, 2)) * w, v = dy + (n + Random(i, m, n, 3)) * h;
                        if (u < u0 || u > u1 || v < v0 || v > v1) continue;
                        double alpha = Opacity;
                        // 範囲の端で、急に出たり消えたりしないように
                        if (Area != null && SpeedX != 0) alpha *= Math.Min(1, Math.Min(u, w - u) / fade);
                        if (Area != null && SpeedY != 0) alpha *= Math.Min(1, Math.Min(v, h - v) / fade);
                        if (Twinkle > 0) alpha *= 1 - Twinkle * (0.5 + 0.5 * Math.Sin(2 * Math.PI * (time / (1.5 + 3 * Random(i, m, n, 4)) + Random(i, m, n, 5))));
                        if (Sway != 0) u += Sway * Math.Sin(2 * Math.PI * (time / (3 + 2 * Random(i, m, n, 6)) + Random(i, m, n, 7)));
                        var item = new SceneryItem
                        {
                            X = left + u, Y = bottom + v, Size = size, Alpha = alpha, FlipX = Flip && Random(i, m, n, 8) < 0.5,
                            Image = (int)(Random(i, m, n, 9) * Images), Color = (int)(Random(i, m, n, 10) * Colors),
                        };
                        if (item.X >= x0 - margin && item.X <= x1 + margin && item.Y >= y0 - margin && item.Y <= y1 + margin) items.Add(item);
                    }
            }
        }

        /// <summary>輪の並び（中に入っている輪は穴）の中か。輪は x, y の順に並べた数</summary>
        public static bool Inside(IEnumerable<double[]> rings, double x, double y)
        {
            bool inside = false;
            foreach (var r in rings)
                for (int i = 0, j = r.Length - 2; i + 1 < r.Length; j = i, i += 2)
                    if (r[i + 1] > y != r[j + 1] > y && x < (r[j] - r[i]) * (y - r[i + 1]) / (r[j + 1] - r[i + 1]) + r[i]) inside = !inside;
            return inside;
        }

        /// <summary>0 以上 1 未満の、Seed・粒・区画・用途で決まる値</summary>
        double Random(int i, int m, int n, int kind)
        {
            unchecked
            {
                ulong x = (ulong)(uint)Seed * 0x9E3779B97F4A7C15UL + (ulong)(uint)i * 0xD1B54A32D192ED03UL + (ulong)(uint)m * 0xA24BAED4963EE407UL
                    + (ulong)(uint)n * 0x9FB21C651E98DF25UL + (ulong)(uint)kind * 0x94D049BB133111EBUL;
                x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
                x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
                x ^= x >> 31;
                return (x >> 11) / (double)(1UL << 53);
            }
        }
    }
}
