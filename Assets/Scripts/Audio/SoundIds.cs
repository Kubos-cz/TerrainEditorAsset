namespace TerrainEditor
{
    /// <summary>
    /// Sound ids used by code. The bank must contain every one of them (the Sound Self-Test checks it).
    /// Naming: Group.Name[.Variant]. Ids built by convention (Place.&lt;Prefab&gt;, Place.&lt;Category&gt;) are not here.
    /// </summary>
    public static class SoundIds
    {
        // P1
        public const string TestTone = "Test.Tone";

        // P2: UI
        public const string UIClick = "UI.Click";
        public const string UIToolOn = "UI.ToolOn";
        public const string UIToolOff = "UI.ToolOff";
        public const string UIWindowOpen = "UI.WindowOpen";
        public const string UIWindowClose = "UI.WindowClose";
        public const string UIArm = "UI.Arm";
        public const string UIConfirm = "UI.Confirm";
        public const string UIRefuse = "UI.Refuse";

        // P2: placement (category ids such as Place.Track are built by code from these prefixes)
        public const string PlacePrefix = "Place.";
        public const string RemovePrefix = "Remove.";
        public const string PlaceDefault = "Place.Default";
        public const string RemoveDefault = "Remove.Default";
        public const string TrackPoints = "Track.Points";
        public const string TrackSignalArm = "Track.SignalArm";
        public const string TrainCouple = "Train.Couple";
        public const string TrainUncouple = "Train.Uncouple";
        public const string BrushRaise = "Brush.Raise";
        public const string BrushLower = "Brush.Lower";
        public const string BrushWater = "Brush.Water";
        public const string BrushLoop = "Brush.Loop";

        // P3: trains (most are named by the vehicle sound profiles)
        public const string DieselIdle = "Train.Diesel.Idle", DieselMid = "Train.Diesel.Mid", DieselHeavy = "Train.Diesel.Heavy";
        public const string DieselStart = "Train.Diesel.Start", DieselStop = "Train.Diesel.Stop";
        public const string ElectricFan = "Train.Electric.Fan", ElectricWhine = "Train.Electric.Whine", ElectricMotor = "Train.Electric.Motor";
        public const string ElectricStart = "Train.Electric.Start", ElectricStop = "Train.Electric.Stop";
        public const string TrainRumble = "Train.Rumble", TrainClack = "Train.Clack", TrainSqueal = "Train.Squeal";
        public const string TrainBrakeSqueal = "Train.BrakeSqueal", TrainAirRelease = "Train.AirRelease", TrainBrakeRelease = "Train.BrakeRelease";
        public const string TrainBell = "Train.Bell", TrainDoors = "Train.Doors";
        public const string HornDiesel = "Train.Horn.Diesel", HornElectric = "Train.Horn.Electric";
        public const string SteamIdle = "Train.Steam.Idle", SteamRunning = "Train.Steam.Running", SteamChuff = "Train.Steam.Chuff";
        public const string SteamStart = "Train.Steam.Start", SteamStop = "Train.Steam.Stop";

        // P4: crashes
        public const string CrashImpact = "Crash.Impact", CrashCrush = "Crash.Crush", CrashDerail = "Crash.Derail";
        public const string CrashKink = "Crash.Kink", CrashCouplerSnap = "Crash.CouplerSnap", CrashSettle = "Crash.Settle";
        public const string CrashGroundThud = "Crash.GroundThud", CrashMetalHit = "Crash.MetalHit";
        public const string CrashDebris = "Crash.Debris", CrashScrape = "Crash.Scrape";

        // P5: ambience
        public const string AmbWind = "Amb.Wind", AmbWindHigh = "Amb.WindHigh", AmbMeadow = "Amb.Meadow", AmbForest = "Amb.Forest";
        public const string AmbWater = "Amb.Water", AmbBird = "Amb.Bird", AmbSplash = "Amb.Splash", AmbGust = "Amb.Gust";
    }
}
