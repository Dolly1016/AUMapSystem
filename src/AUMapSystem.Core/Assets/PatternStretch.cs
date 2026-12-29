using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>
/// 壁のパターンの、引き延ばす範囲（patterns の stretch: {"from", "to", "height"}）。
/// 壁が本来の高さより高いとき、範囲だけを縦に引き延ばし、範囲の外と横は本来の大きさのままにする。低い壁では、全体を縮める。
/// 書かなければ、壁の高さに合わせて全体を拡大・縮小する
/// </summary>
/// <param name="From">範囲の下端（画像の下が 0、上が 1）</param>
/// <param name="To">範囲の上端</param>
/// <param name="Height">本来の高さ（書かなければ、画像の高さ ÷ PixelsPerUnit）</param>
public sealed record PatternStretch(double From, double To, double? Height = null)
{
    public const string Key = "stretch";
    public const double PixelsPerUnit = 100;

    /// <summary>初めて範囲を決めるときの値</summary>
    public static readonly PatternStretch Start = new(0.5, 0.9);

    public static double UsualHeight(int pixels) => pixels / PixelsPerUnit;

    /// <summary>アセットの定義の値（書いていないか、正しくなければ null）</summary>
    public static PatternStretch? Of(JsonObject? def)
    {
        if (def?[Key] is not JsonObject o) return null;
        return o["from"].Number() is { } from && o["to"].Number() is { } to && from >= 0 && from < to && to <= 1 && (o["height"] == null || o["height"].Number() is > 0)
            ? new(from, to, o["height"].Number()) : null;
    }

    public JsonObject Written()
    {
        var o = new JsonObject { ["from"] = From, ["to"] = To };
        if (Height is { } h) o["height"] = h;
        return o;
    }

    /// <summary>高さ height の壁の、足元から t（0〜1）の所に来る、画像の下からの割合。usual は本来の高さ</summary>
    public double At(double t, double height, double usual)
    {
        if (height <= usual) return t;
        double y = t * height, low = From * usual, high = height - (1 - To) * usual;   // 範囲が来る所の下端と上端
        return y < low ? y / usual : y > high ? 1 - (height - y) / usual : From + (y - low) / (high - low) * (To - From);
    }
}
