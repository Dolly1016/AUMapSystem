using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>粒 1 つの姿（オブジェクトの位置からの差。Angle は左回りの度）</summary>
public readonly record struct ParticleItem(double X, double Y, double Size, double Angle);

/// <summary>
/// ゲームのパーティクル（アセットの particles）。値はゲームの ParticleSystem の設定のまま。ゲームでは、もとの部品を複製して使うので、
/// この計算はエディタの表示だけに使う。粒は、円周の一部（arc 度、direction 度から左回り）の半径 0〜radius の点から外向きに出る。
/// 出方は乱数なので、粒の並びはゲームと同じにならない
/// </summary>
public sealed record ParticleSpec(double Rate, int Max, double Lifetime, double[] Speed, double Size, double[] SizeCurve, bool SizeBySpeed, double[] Rotation,
    double[] Force, double Radius, double Arc, double Direction)
{
    public const string Key = "particles";
    /// <summary>動かさないときに見せる時刻</summary>
    public const double StillTime = 1;

    public static ParticleSpec? Of(JsonObject? def)
    {
        if (def?[Key] is not JsonObject p) return null;
        double N(string k) => p[k]!.GetValue<double>();
        double[] L(string k) => p[k]!.AsArray().Select(v => v!.GetValue<double>()).ToArray();
        return new(N("rate"), (int)N("max"), N("lifetime"), L("speed"), N("size"), L("sizeCurve"), p["sizeBySpeed"]?.GetValue<bool>() == true, L("rotation"), L("force"), N("radius"), N("arc"), N("direction"));
    }

    /// <summary>始まりから time 秒後の粒（出し続ける）</summary>
    public List<ParticleItem> At(double time)
    {
        var items = new List<ParticleItem>();
        double rate = Math.Min(Rate, Max / Lifetime);   // 同時に出る数の上限
        for (int i = Math.Max(0, (int)Math.Ceiling((time - Lifetime) * rate)); i <= time * rate; i++)
        {
            double born = i / rate, age = time - born;
            if (age < 0 || age >= Lifetime) continue;
            double R(int k) { double x = Math.Sin(i * 127.1 + k * 311.7) * 43758.5453; return x - Math.Floor(x); }
            double a = (Direction + R(0) * Arc) * Math.PI / 180, r = Radius * Math.Sqrt(R(1)), v = Between(Speed, R(2)), t = age / Lifetime;
            double vx = Math.Cos(a) * v + Force[0] * age, vy = Math.Sin(a) * v + Force[1] * age;
            double k = SizeBySpeed ? Math.Clamp(Math.Sqrt(vx * vx + vy * vy) / 4, 0, 1) : t;
            items.Add(new(Math.Cos(a) * (r + v * age) + Force[0] * age * age / 2, Math.Sin(a) * (r + v * age) + Force[1] * age * age / 2,
                Size * Between(SizeCurve, k), Between(Rotation, R(3)) * 180 / Math.PI));
        }
        return items;
    }

    static double Between(double[] range, double t) => range[0] + (range[1] - range[0]) * t;
}
