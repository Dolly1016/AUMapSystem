using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using AUMapSystem.Core;
using SkiaSharp;

namespace AUMapSystem.Drawing;

/// <summary>
/// ミニマップを、見て確かめるための画像にする。ゲーム用の画像は赤と明るさの画像（ゲームが色を付ける）なので、ゲームの見え方に近い青と白にする。
/// 画素の位置は (x − Rect.X0) × Ppu、(Rect.Y1 − y) × Ppu（ワールド座標）
/// </summary>
public sealed class MinimapPicture
{
    static readonly (int R, int G, int B) Dark = (40, 70, 130);
    /// <summary>部屋名の文字の大きさと、部屋名からの人数・ボタンの大きさ（画素）</summary>
    const float NameSize = 22, Dot = 7, Button = 30;

    readonly MapBuildResult result;
    readonly HashSet<string> doorRooms;

    /// <summary>ワールド座標での範囲と、1 単位の画素</summary>
    public WorldRect Rect { get; }
    public double Ppu { get; }

    public MinimapPicture(MapBuildResult result)
    {
        this.result = result;
        Ppu = result.Minimap.PixelsPerUnit;
        double left = -result.Minimap.Origin.X / Ppu, top = result.Minimap.Origin.Y / Ppu;
        Rect = new WorldRect(left, top - result.Minimap.Image.Height / Ppu, left + result.Minimap.Image.Width / Ppu, top);
        doorRooms = (result.Minimap.Output["doorButtons"]?.AsArray() ?? []).Select(b => (string)b!["systemType"]!).ToHashSet();
    }

    /// <summary>ドアサボタージュのボタンを出す部屋か（種類があって、機能的なドアを持つ）</summary>
    public bool HasDoorButton(MapRoom room) => room.SystemType is { } type && doorRooms.Contains(type);

    /// <summary>names なら、部屋名・人数・ドアのボタンを重ねる</summary>
    public Rgba8Image Draw(MapDocument map, bool names)
    {
        var image = Tint(result.Minimap.Image);
        if (!names) return image;
        var info = new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var surface = SKSurface.Create(info.WithAlphaType(SKAlphaType.Premul));
        var pin = GCHandle.Alloc(image.Data, GCHandleType.Pinned);
        try
        {
            using (var picture = SKImage.FromPixelCopy(info, pin.AddrOfPinnedObject())) surface.Canvas.DrawImage(picture, 0, 0);
            foreach (var room in result.RoomShapes) DrawRoom(surface.Canvas, map, room);
            foreach (var b in result.SabotageButtons)
                if (b.At is { } at) SabotageIcons.Draw(surface.Canvas, b.Kind.Id, At(at), Button);
            surface.ReadPixels(info, pin.AddrOfPinnedObject(), info.RowBytes, 0, 0);
        }
        finally { pin.Free(); }
        return image;
    }

    static Rgba8Image Tint(Rgba8Image from)
    {
        var to = new Rgba8Image(from.Width, from.Height);
        for (int i = 0; i < from.Data.Length; i += 4)
        {
            double light = from.Data[i + 1] / 255.0;
            byte Mix(int dark) => (byte)(dark + (255 - dark) * light);
            (to.Data[i], to.Data[i + 1], to.Data[i + 2], to.Data[i + 3]) = (Mix(Dark.R), Mix(Dark.G), Mix(Dark.B), from.Data[i + 3]);
        }
        return to;
    }

    SKPoint At(WorldPoint p) => new((float)((p.X - Rect.X0) * Ppu), (float)((Rect.Y1 - p.Y) * Ppu));

    void DrawRoom(SKCanvas canvas, MapDocument map, RoomShape room)
    {
        using var line = new SKPaint { Color = SKColors.Black, IsStroke = true, StrokeWidth = 1, IsAntialias = true };
        using var fill = new SKPaint { Color = new SKColor(0xF5, 0xE0, 0x3C), IsAntialias = true };
        var count = At(room.CountAt);
        foreach (int side in new[] { -1, 1 })
        {
            canvas.DrawCircle(count.X + side * Dot, count.Y, Dot, fill);
            canvas.DrawCircle(count.X + side * Dot, count.Y, Dot, line);
        }
        if (HasDoorButton(room.Room))
        {
            var door = At(room.DoorAt);
            var box = new SKRect(door.X - Button / 2, door.Y - Button / 2, door.X + Button / 2, door.Y + Button / 2);
            fill.Color = new SKColor(170, 30, 30);
            canvas.DrawRoundRect(box, 5, 5, fill);
            canvas.DrawRoundRect(box, 5, 5, line);
        }
        MapImage.Label(canvas, Named.GameRoom(map, room.Room), At(room.LabelAt), NameSize, SKColors.White);
    }
}
