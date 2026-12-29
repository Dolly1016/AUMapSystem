using System.Text.Json.Nodes;
using AUMapSystem.Core;

namespace AUMapSystem.Drawing;

/// <summary>背景とオブジェクトの出力の parallax: {"by": ずらす割合, "from": ずれが 0 になるカメラの位置}</summary>
static class ParallaxOutput
{
    public static JsonObject Write(Offset by, double x, double y) => new() { ["by"] = new JsonArray(by.X, by.Y), ["from"] = new JsonArray(Math.Round(x, 4), Math.Round(y, 4)) };

    public static ParallaxShift Read(JsonNode n) => new()
    {
        ByX = n["by"]![0]!.GetValue<double>(), ByY = n["by"]![1]!.GetValue<double>(), FromX = n["from"]![0]!.GetValue<double>(), FromY = n["from"]![1]!.GetValue<double>(),
    };
}
