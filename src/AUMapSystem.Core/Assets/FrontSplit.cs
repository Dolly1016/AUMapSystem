#nullable enable
using System;

namespace AUMapSystem.Core
{
    /// <summary>前面マスクで、画像を残りと前面の 2 枚に分ける。このファイルは、ゲームのプラグイン（AUMapRuntime）も使う</summary>
    public static class FrontSplit
    {
        const int Overlap = 2;

        /// <summary>
        /// 間に何も無ければ、重ねると元の画像に戻る: 前面の不透明度を a × m にして、残りを a(1 − m) / (1 − am) にする。
        /// 不透明な画素は残りにも残るので、塗った所の境目にすき間が出ない。塗った所の内側（境目から Overlap 画素より中）は、残りから除く
        /// （重なったままだと、拡大・縮小したときに縁が二重に混ざって濃くなる）
        /// </summary>
        /// <param name="rgba">画像（RGBA、アルファは乗算していない）</param>
        /// <param name="mask">画素 (x, y) の濃さ</param>
        /// <param name="whole">残りの、塗った所の内側も除かない（近づいたときに縁取りを出す物）</param>
        public static byte[] Part(byte[] rgba, int width, int height, Func<int, int, double> mask, bool front, bool whole)
        {
            // 境目までの近さ: 塗り切っていない画素から、Overlap 画素以内か（横・縦の順に広げる）
            bool[]? near = null;
            if (!front && !whole)
            {
                near = new bool[width * height];
                for (int i = 0; i < near.Length; i++) near[i] = mask(i % width, i / width) < 1;
                near = Spread(Spread(near, width, 1), width, width);
            }
            var outp = (byte[])rgba.Clone();
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int i = (y * width + x) * 4 + 3;
                    if (rgba[i] == 0) continue;
                    if (near != null && !near[y * width + x]) { outp[i] = 0; continue; }
                    double a = rgba[i] / 255.0, m = mask(x, y), over = Math.Round(a * m * 255) / 255;   // 残りは、丸めた後の前面に合わせる
                    outp[i] = (byte)Math.Round(255 * (front ? over : a >= 1 ? 1 : Math.Clamp((a - over) / (1 - over), 0, 1)));
                }
            return outp;
        }

        /// <summary>印を、step の向き（横なら 1、縦なら width）へ Overlap 画素だけ広げる</summary>
        static bool[] Spread(bool[] marks, int width, int step)
        {
            var o = (bool[])marks.Clone();
            for (int i = 0; i < marks.Length; i++)
                for (int k = -Overlap; k <= Overlap && !o[i]; k++)
                    if (i + k * step is var j && j >= 0 && j < marks.Length && (step != 1 || j / width == i / width)) o[i] = marks[j];
            return o;
        }
    }
}
