#nullable enable
using System;

namespace AUMapSystem.Core
{
    /// <summary>
    /// 動く画像で開け閉めする（PlainDoor。どの仕組みにも使える）・開いた画像と閉じた画像を切り替える（StaticDoor。迷路だけ）・
    /// 左右 2 枚が横に開く（SensorDoor。近づくと開くドアだけ）
    /// </summary>
    public enum ShipDoorKind { Animated, Switched, Sliding }

    /// <summary>
    /// Polus のほかの船のドアの部品。ドアの種類の template に Key を書く。部品ごとに、使える仕組みが違う。
    /// このファイルは、ゲームのプラグイン（AUMapRuntime）も使う
    /// </summary>
    public sealed class ShipDoor
    {
        public string Key { get; }
        /// <summary>船の番号と名前、船からの道のり</summary>
        public int Ship { get; }
        public string ShipName { get; }
        public string Path { get; }
        public ShipDoorKind Kind { get; }
        /// <summary>画像から使う範囲（左・上・右・下。左上からの画素）。描いてある壁（マップの色の所）を除く。動くドアは、どのコマも同じ範囲。空なら全体</summary>
        public int[] Open { get; }
        public int[] Closed { get; }
        /// <summary>切った後の基準点の y（下からの割合）</summary>
        public double PivotY { get; }

        ShipDoor(string key, ShipDoorKind kind, int ship, string shipName, string path, int[] open, int[] closed, double pivotY)
        {
            Key = key; Kind = kind; Ship = ship; ShipName = shipName; Path = path; Open = open; Closed = closed; PivotY = pivotY;
        }

        public const string AirshipFront = "Airship:HallwayL/Door_HortOpen", AirshipSide = "Airship:HallwayL/Door_VertOpen",
            AirshipElectricalFront = "Airship:Electrical/TopLeftHort", AirshipElectricalSide = "Airship:Electrical/TopLeftVert", MiraGlass = "Mira:Cafe/LeftSlidingDoor";

        public static readonly ShipDoor[] All =
        {
            new ShipDoor(AirshipFront, ShipDoorKind.Animated, 4, "Airship", "HallwayL/Door_HortOpen", Array.Empty<int>(), Array.Empty<int>(), 0.5),
            new ShipDoor(AirshipSide, ShipDoorKind.Animated, 4, "Airship", "HallwayL/Door_VertOpen", new[] { 0, 23, 51, 248 }, new[] { 0, 23, 51, 248 }, 0.5),
            new ShipDoor(AirshipElectricalFront, ShipDoorKind.Switched, 4, "Airship", "Electrical/TopLeftHort", new[] { 58, 3, 242, 174 }, new[] { 58, 3, 242, 174 }, 0.5),
            new ShipDoor(AirshipElectricalSide, ShipDoorKind.Switched, 4, "Airship", "Electrical/TopLeftVert", new[] { 0, 34, 73, 242 }, new[] { 0, 34, 73, 243 }, 1),
            new ShipDoor(MiraGlass, ShipDoorKind.Sliding, 1, "MiraShip", "Cafe/LeftSlidingDoor", Array.Empty<int>(), Array.Empty<int>(), 0.5),
        };

        /// <summary>template の部品。Polus の部品なら null</summary>
        public static ShipDoor? Of(string? template) => Array.Find(All, p => p.Key == template);

        /// <summary>
        /// template の部品を、仕組み mechanism（null はドアサボタージュ）に使えるか。Polus の部品と、動く画像のドアは、どれにも使える。
        /// 画像を切り替えるドアには開け閉めの動きが無いので迷路だけ、左右に開くドアには当たり判定が無いので、近づくと開くドアだけ
        /// </summary>
        public static bool Supports(string? template, string? mechanism) =>
            Of(template)?.Kind switch
            {
                ShipDoorKind.Sliding => mechanism == DoorMechanisms.Sensor,
                ShipDoorKind.Switched => mechanism == DoorMechanisms.Maze || mechanism == DoorMechanisms.MazeExit,
                _ => true,
            };
    }

    /// <summary>ドアの仕組み。書かなければ、ドアサボタージュで閉まる</summary>
    public static class DoorMechanisms
    {
        /// <summary>近づくと開く（MIRA HQ のカフェ）</summary>
        public const string Sensor = "sensor";
        /// <summary>試合ごとに、どの小部屋へも行けるように開くドアが決まる（Airship の電気室）。出口は、そのうち 1 枚だけが開く</summary>
        public const string Maze = "maze", MazeExit = "mazeExit";
        /// <summary>除染室のドア。領域の設定から決まるので、ドアには書かない</summary>
        public const string Decontamination = "decontamination";

        public static bool Known(string? v) => v == null || v == Sensor || v == Maze || v == MazeExit;

        /// <summary>近づくと開くドアの、反応する距離（MIRA HQ と同じ）と、その上限</summary>
        public const double DefaultDistance = 1, MaxDistance = 10;
        public static bool ValidDistance(double? d) => d == null || d > 0 && d <= MaxDistance;
    }
}
