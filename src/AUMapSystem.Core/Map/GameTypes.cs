namespace AUMapSystem.Core;

/// <summary>ゲームの SystemTypes / TaskTypes の名前</summary>
public static class GameTypes
{
    /// <summary>段階の数だけ、別々のコンソールを選ぶタスク</summary>
    public const string FixWiring = "FixWiring", VentCleaning = "VentCleaning";

    public static readonly HashSet<string> SystemTypes = new()
    {
        "Hallway", "Storage", "Cafeteria", "Reactor", "UpperEngine", "Nav", "Admin", "Electrical", "LifeSupp", "Shields", "MedBay",
        "Security", "Weapons", "LowerEngine", "Comms", "ShipTasks", "Doors", "Sabotage", "Decontamination", "Launchpad", "LockerRoom",
        "Laboratory", "Balcony", "Office", "Greenhouse", "Dropship", "Decontamination2", "Outside", "Specimens", "BoilerRoom", "VaultRoom",
        "Cockpit", "Armory", "Kitchen", "ViewingDeck", "HallOfPortraits", "CargoBay", "Ventilation", "Showers", "Engine", "Brig",
        "MeetingRoom", "Records", "Lounge", "GapRoom", "MainHall", "Medical", "Decontamination3", "Zipline", "MiningPit", "FishingDock",
        "RecRoom", "Lookout", "Beach", "Highlands", "Jungle", "SleepingQuarters", "MushroomMixupSabotage", "HeliSabotage",
    };

    /// <summary>ゲームが、コンソールや進み方を種類で決めているタスク（NormalPlayerTask.ValidConsole など）。別の種類を付けられない</summary>
    public static readonly HashSet<string> FixedTaskTypes = new()
    {
        "ResetBreakers", "SortRecords", "CleanToilet", "EmptyGarbage", "EmptyChute", "ReplaceParts", "CrankGenerator", "CollectShells", "CollectSamples", "HelpCritter",
        "FixWiring", "VentCleaning", "AlignEngineOutput", "FuelEngines", "ExtractFuel", "RecordTemperature", "CatchFish", "RoastMarshmallow",
        "PickUpTowels", "DivertPower", "UploadData", "OpenWaterways", "FixWeatherNode",
    };

    public static readonly HashSet<string> TaskTypes = new()
    {
        "SubmitScan", "PrimeShields", "FuelEngines", "ChartCourse", "StartReactor", "SwipeCard", "ClearAsteroids", "UploadData",
        "InspectSample", "EmptyChute", "EmptyGarbage", "AlignEngineOutput", "FixWiring", "CalibrateDistributor", "DivertPower",
        "UnlockManifolds", "ResetReactor", "FixLights", "CleanO2Filter", "FixComms", "RestoreOxy", "StabilizeSteering", "AssembleArtifact",
        "SortSamples", "MeasureWeather", "EnterIdCode", "BuyBeverage", "ProcessData", "RunDiagnostics", "WaterPlants", "MonitorOxygen",
        "StoreArtifacts", "FillCanisters", "FixWeatherNode", "InsertKeys", "ResetSeismic", "ScanBoardingPass", "OpenWaterways",
        "ReplaceWaterJug", "RepairDrill", "AlignTelescope", "RecordTemperature", "RebootWifi", "PolishRuby", "ResetBreakers",
        "Decontaminate", "MakeBurger", "UnlockSafe", "SortRecords", "PutAwayPistols", "FixShower", "CleanToilet", "DressMannequin",
        "PickUpTowels", "RewindTapes", "StartFans", "DevelopPhotos", "GetBiggolSword", "PutAwayRifles", "StopCharles", "VentCleaning",
        "None", "BuildSandcastle", "CatchFish", "CollectShells", "LiftWeights", "RoastMarshmallow", "TestFrisbee", "CollectSamples",
        "CollectVegetables", "HoistSupplies", "MineOres", "PolishGem", "ReplaceParts", "HelpCritter", "CrankGenerator", "FixAntenna",
        "TuneRadio", "MushroomMixupSabotage", "ExtractFuel", "MonitorMushroom", "PlayVideogame",
    };
}
