#nullable enable
using System;

namespace AUMapSystem.Core
{
    /// <summary>波形の種類</summary>
    public static class MotionWaves
    {
        /// <summary>2 つの値の間を、なめらかに往復する</summary>
        public const string Sine = "sine";
        /// <summary>2 つの値の間を、一定の速さで往復する</summary>
        public const string Triangle = "triangle";
        /// <summary>周期の半分ずつ、2 つの値を切り替える</summary>
        public const string Step = "step";
        /// <summary>同じ向きに回り続ける（角度だけ）</summary>
        public const string Rotate = "rotate";
        /// <summary>1 周期の中の点をつなぐ</summary>
        public const string Custom = "custom";
        public static readonly string[] All = { Sine, Triangle, Step, Rotate, Custom };
    }

    /// <summary>
    /// 周期関数 1 つ。周期の終わりは、始まりにつながる。角度だけは、終わりが始まりから 360 度の整数倍（Turns）進んでいてもよい
    /// （角度では、0 度と 360 度が同じ向きなので、0 → 360 も周期関数になる）
    /// </summary>
    public sealed class MotionWave
    {
        public string Kind = MotionWaves.Sine;
        public double From, To, Period = 1;
        /// <summary>始まりのずれ（周期に対する割合。0〜1）</summary>
        public double Phase;
        /// <summary>1 周期に回る数（左回りが正）</summary>
        public int Turns;
        /// <summary>点の時刻（周期に対する割合。小さい順）と値</summary>
        public double[] Times = Array.Empty<double>(), Values = Array.Empty<double>();
        /// <summary>点を曲線でつなぐ（しなければ直線）。曲線は、となり合う点の値を超えない</summary>
        public bool Smooth;

        double[]? _slopes;

        public double At(double time)
        {
            double u = time / Period + Phase;
            u -= Math.Floor(u);
            switch (Kind)
            {
                case MotionWaves.Triangle: return From + (To - From) * (1 - Math.Abs(2 * u - 1));
                case MotionWaves.Step: return u < 0.5 ? From : To;
                case MotionWaves.Rotate: return 360.0 * Turns * u;
                case MotionWaves.Custom: return AtPoints(u);
                default: return From + (To - From) * (0.5 - 0.5 * Math.Cos(2 * Math.PI * u));
            }
        }

        double AtPoints(double u)
        {
            int n = Times.Length;
            if (n == 0) return 0;
            int i = n - 1;
            while (i >= 0 && Times[i] > u) i--;
            // 最初の点より前は、前の周期の最後の点からの続き
            double back = 0;
            if (i < 0) (i, u, back) = (n - 1, u + 1, -360.0 * Turns);
            var (t0, v0) = (Times[i], Values[i]);
            var (t1, v1) = i + 1 < n ? (Times[i + 1], Values[i + 1]) : (Times[0] + 1, Values[0] + 360.0 * Turns);
            double h = t1 - t0;
            if (h < 1e-9) return v1 + back;
            double x = (u - t0) / h;
            if (!Smooth) return v0 + (v1 - v0) * x + back;
            _slopes ??= Slopes();
            double m0 = _slopes[i] * h, m1 = _slopes[(i + 1) % n] * h, x2 = x * x, x3 = x2 * x;
            return (2 * x3 - 3 * x2 + 1) * v0 + (x3 - 2 * x2 + x) * m0 + (3 * x2 - 2 * x3) * v1 + (x3 - x2) * m1 + back;
        }

        /// <summary>点ごとの傾き（前後の傾きの向きが違えば 0。同じなら調和平均。Fritsch–Butland）</summary>
        double[] Slopes()
        {
            int n = Times.Length;
            var (h, d, m) = (new double[n], new double[n], new double[n]);
            for (int i = 0; i < n; i++)
            {
                h[i] = (i + 1 < n ? Times[i + 1] : Times[0] + 1) - Times[i];
                d[i] = h[i] < 1e-9 ? 0 : ((i + 1 < n ? Values[i + 1] : Values[0] + 360.0 * Turns) - Values[i]) / h[i];
            }
            for (int i = 0; i < n; i++)
            {
                int p = (i + n - 1) % n;
                if (d[p] * d[i] <= 0) continue;
                double w1 = 2 * h[i] + h[p], w2 = h[i] + 2 * h[p];
                m[i] = (w1 + w2) / (w1 / d[p] + w2 / d[i]);
            }
            return m;
        }

        /// <summary>波形を足し合わせた値</summary>
        public static double Sum(MotionWave[] waves, double time)
        {
            double v = 0;
            foreach (var w in waves) v += w.At(time);
            return v;
        }
    }

    /// <summary>ある時の姿</summary>
    public struct MotionState
    {
        /// <summary>コマの番号。隠れている間は -1</summary>
        public int Frame;
        /// <summary>床の上の位置の、基準点からのずれ（Y は前後の順も変える）</summary>
        public double X, Y;
        /// <summary>上下のずれ（前後の順は変えない）</summary>
        public double Lift;
        /// <summary>基準点のまわりの角度（度。左回りが正）</summary>
        public double Angle;
        /// <summary>大きさの倍率</summary>
        public double Scale;
        public double Alpha;
    }

    /// <summary>
    /// 動く画像の、時刻から姿を決める計算。エディタ・画像の出力・プラグイン（AUMapRuntime が同じファイルをビルドに入れる）で共通なので、
    /// ほかの型を使わない。始まりのずれ・待つ時間・出る位置は Seed で決まり、同じ物はどこで見ても同じ動きになる
    /// </summary>
    public sealed class MotionClock
    {
        /// <summary>コマの数（1 なら、画像は変わらない）</summary>
        public int Frames = 1;
        /// <summary>1 秒のコマ数</summary>
        public double Fps = 24;
        /// <summary>1 回終わってから、次を始めるまでの秒数（最短と最長）</summary>
        public double WaitMin, WaitMax;
        /// <summary>待っている間は隠す（しなければ、最後のコマのまま）</summary>
        public bool Hide;
        /// <summary>始まりをずらさない</summary>
        public bool Together;
        /// <summary>1 回ごとに位置を変える範囲（基準点を中心にした幅と高さ）</summary>
        public double ScatterWidth, ScatterHeight;
        /// <summary>足し合わせる波形。無い項目は変わらない</summary>
        public MotionWave[] X = None, Y = None, Lift = None, Angle = None, Scale = None, Alpha = None;
        static readonly MotionWave[] None = Array.Empty<MotionWave>();
        public int Seed;

        // 待つ時間がある物の、今の回と、その始まり
        long _turn = -1;
        double _begin;

        /// <summary>1 回の秒数</summary>
        public double Length => Math.Max(1, Frames) / Math.Max(0.001, Fps);
        bool Waits => WaitMax > 0;

        public MotionState At(double time)
        {
            var s = new MotionState { Scale = 1, Alpha = 1 };
            long turn;
            double since;
            if (!Waits)
            {
                double t = time + (Together ? 0 : Random(0, 0) * Length);
                turn = (long)Math.Floor(t / Length);
                since = t - turn * Length;
            }
            else
            {
                if (_turn < 0 || time < _begin) (_turn, _begin) = (0, Together ? 0 : -Random(0, 0) * (Length + WaitMax));   // 前の時刻に戻ったら、始めから数える
                for (double next; time >= (next = _begin + Length + Wait(_turn)); _turn++) _begin = next;
                turn = _turn;
                since = time - _begin;
            }
            // 1 コマに足りない端数で、次のコマにならないようにする
            int frame = (int)Math.Floor(since * Fps + 1e-6);
            s.Frame = frame < Frames ? Math.Max(0, frame) : Waits ? Hide ? -1 : Frames - 1 : 0;
            if (ScatterWidth > 0 || ScatterHeight > 0)
            {
                s.X = (Random(turn, 1) - 0.5) * ScatterWidth;
                s.Y = (Random(turn, 2) - 0.5) * ScatterHeight;
            }
            // 波形どうしの関係（円を描く x と y など）が崩れないように、全部を同じ時間だけずらす
            double at = time + Shift;
            s.X += MotionWave.Sum(X, at);
            s.Y += MotionWave.Sum(Y, at);
            s.Lift = MotionWave.Sum(Lift, at);
            s.Angle = MotionWave.Sum(Angle, at);
            if (Scale.Length > 0) s.Scale = Math.Max(0, MotionWave.Sum(Scale, at));
            if (Alpha.Length > 0) s.Alpha = Math.Min(1, Math.Max(0, MotionWave.Sum(Alpha, at)));
            return s;
        }

        /// <summary>波形の始まりのずれ（秒）。いちばん長い周期の中で、置いた物ごとに変わる</summary>
        public double Shift
        {
            get
            {
                if (Together) return 0;
                double longest = 0;
                foreach (var waves in new[] { X, Y, Lift, Angle, Scale, Alpha })
                    foreach (var w in waves) longest = Math.Max(longest, w.Period);
                return longest * Random(0, 3);
            }
        }

        double Wait(long turn) => WaitMin + (WaitMax - WaitMin) * Random(turn, 6);

        /// <summary>0 以上 1 未満の、Seed・回・用途で決まる値</summary>
        double Random(long turn, int kind)
        {
            unchecked
            {
                ulong x = (ulong)(uint)Seed * 0x9E3779B97F4A7C15UL + (ulong)turn * 0xD1B54A32D192ED03UL + (ulong)(uint)kind * 0x94D049BB133111EBUL;
                x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
                x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
                x ^= x >> 31;
                return (x >> 11) / (double)(1UL << 53);
            }
        }

        /// <summary>名前から決まる Seed</summary>
        public static int SeedOf(string name)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char c in name) h = (h ^ c) * 16777619;
                return (int)h;
            }
        }
    }
}
