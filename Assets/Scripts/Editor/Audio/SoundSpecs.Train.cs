namespace TerrainEditor
{
    /// <summary>A vehicle sound profile row: written to Assets/Audio/Bank/Profile_&lt;Name&gt;.asset.</summary>
    internal sealed class ProfileSpec
    {
        public string Name;
        public EngineSoundModel Model;
        public string Idle, Mid, Heavy, Start, Stop, Horn, Bell, StopSound;
        /// <summary>Engine loop pitch at idle and at full rpm.</summary>
        public float PitchLow = 0.85f, PitchHigh = 1.25f;
        /// <summary>Seconds the loops fade in under the start-up sound.</summary>
        public float StartFade = 0.5f;
        /// <summary>Steam: the chuff id and how many a second at full speed.</summary>
        public string Chuff;
        public float ChuffsAtFullSpeed = 8.7f;
    }

    internal static partial class SoundSpecs
    {
        private static SoundSpec TrainLoop(string id, string pattern, float vol, float min, float max, int inst, float spread = 0f) =>
            new SoundSpec { Id = id, Pattern = pattern, Spatial = true, Loop = true, Volume = vol, Min = min, Max = max, MaxInstances = inst, Spread = spread, Priority = 100 };

        private static SoundSpec TrainShot(string id, string pattern, float vol, float min, float max, int inst, float interval = 0.05f, float pitchJitter = 0.03f) =>
            new SoundSpec { Id = id, Pattern = pattern, Spatial = true, Volume = vol, Min = min, Max = max, MaxInstances = inst, MinInterval = interval, PitchJitter = pitchJitter };

        /// <summary>P3: train sounds (docs/SoundSystemImplementation.md section 6, task 3).</summary>
        internal static readonly SoundSpec[] Train =
        {
            TrainLoop("Train.Diesel.Idle", "Loop_Diesel_Idle", 0.9f, 4f, 70f, 6),
            TrainLoop("Train.Diesel.Mid", "Loop_Diesel_Mid", 0.9f, 4f, 70f, 6),
            TrainLoop("Train.Diesel.Heavy", "Loop_Diesel_Heavy", 0.9f, 4f, 70f, 6),
            TrainShot("Train.Diesel.Start", "Sfx_Diesel_Start_*", 1f, 4f, 70f, 3),
            TrainShot("Train.Diesel.Stop", "Sfx_Diesel_Stop_*", 1f, 4f, 70f, 3),
            TrainLoop("Train.Electric.Fan", "Loop_Electric_Fan", 0.7f, 4f, 60f, 6),
            TrainLoop("Train.Electric.Whine", "Loop_Electric_Whine", 0.7f, 4f, 60f, 6),
            TrainLoop("Train.Electric.Motor", "Loop_Electric_Motor", 0.7f, 4f, 60f, 6),
            TrainShot("Train.Electric.Start", "Sfx_Electric_Start_*", 0.8f, 4f, 60f, 3),
            TrainShot("Train.Electric.Stop", "Sfx_Electric_Stop_*", 0.8f, 4f, 60f, 3),
            TrainLoop("Train.Rumble", "Loop_Rumble", 0.8f, 5f, 60f, 8, 120f),
            TrainShot("Train.Clack", "Sfx_Clack_*", 0.7f, 3f, 35f, 12, 0.02f, 0.06f),
            TrainLoop("Train.Squeal", "Loop_Squeal", 0.5f, 4f, 45f, 4),
            TrainLoop("Train.BrakeSqueal", "Loop_BrakeSqueal", 0.6f, 4f, 50f, 4),
            TrainShot("Train.AirRelease", "Sfx_AirRelease_*", 0.7f, 3f, 70f, 4, 0.5f),
            TrainShot("Train.BrakeRelease", "Sfx_BrakeRelease_*", 0.7f, 3f, 40f, 4, 0.5f),
            TrainLoop("Train.Bell", "Loop_Bell", 0.6f, 4f, 60f, 3),
            TrainShot("Train.Doors", "Sfx_Doors_*", 0.6f, 3f, 30f, 4, 1f),
            TrainShot("Train.Horn.Diesel", "Sfx_Horn_Diesel_*", 1f, 6f, 90f, 3),
            TrainShot("Train.Horn.Electric", "Sfx_Horn_Electric_*", 1f, 6f, 90f, 3),
            TrainLoop("Train.Steam.Idle", "Loop_Steam_Idle", 0.7f, 4f, 60f, 6),
            TrainLoop("Train.Steam.Running", "Loop_Steam_Running", 0.8f, 4f, 70f, 6),
            TrainShot("Train.Steam.Chuff", "Sfx_Steam_Chuff_*", 1f, 4f, 80f, 12, 0.03f, 0.04f),
            TrainShot("Train.Steam.Start", "Sfx_Steam_Start_*", 0.9f, 4f, 60f, 3),
            TrainShot("Train.Steam.Stop", "Sfx_Steam_Stop_*", 0.9f, 4f, 60f, 3),
        };

        internal static readonly ProfileSpec[] Profiles =
        {
            new ProfileSpec { Name = "Diesel", Model = EngineSoundModel.Diesel, Idle = "Train.Diesel.Idle", Mid = "Train.Diesel.Mid", Heavy = "Train.Diesel.Heavy",
                              Start = "Train.Diesel.Start", Stop = "Train.Diesel.Stop", Horn = "Train.Horn.Diesel",
                              PitchLow = 0.95f, PitchHigh = 1.12f, StartFade = 3.5f },
            new ProfileSpec { Name = "DieselUS", Model = EngineSoundModel.Diesel, Idle = "Train.Diesel.Idle", Mid = "Train.Diesel.Mid", Heavy = "Train.Diesel.Heavy",
                              Start = "Train.Diesel.Start", Stop = "Train.Diesel.Stop", Horn = "Train.Horn.Diesel", Bell = "Train.Bell",
                              PitchLow = 0.95f, PitchHigh = 1.12f, StartFade = 3.5f },
            new ProfileSpec { Name = "Electric", Model = EngineSoundModel.Electric, Idle = "Train.Electric.Fan", Mid = "Train.Electric.Whine", Heavy = "Train.Electric.Motor",
                              Start = "Train.Electric.Start", Stop = "Train.Electric.Stop", Horn = "Train.Horn.Electric",
                              StartFade = 2.5f },
            new ProfileSpec { Name = "Steam", Model = EngineSoundModel.Steam, Idle = "Train.Steam.Idle", Mid = "Train.Steam.Running",
                              Start = "Train.Steam.Start", Stop = "Train.Steam.Stop", Chuff = "Train.Steam.Chuff",
                              ChuffsAtFullSpeed = 12.2f, StartFade = 1.5f },
            new ProfileSpec { Name = "Wagon", Model = EngineSoundModel.None },
            new ProfileSpec { Name = "Coach", Model = EngineSoundModel.None, StopSound = "Train.Doors" },
        };
    }
}
