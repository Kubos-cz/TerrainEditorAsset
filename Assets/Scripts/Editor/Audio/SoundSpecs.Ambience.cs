using UnityEngine;

namespace TerrainEditor
{
    internal static partial class SoundSpecs
    {
        private static SoundSpec Bed(string id, string pattern, float vol) =>
            new SoundSpec { Id = id, Pattern = pattern, Bus = SoundBus.Ambience, Loop = true, Volume = vol, MaxInstances = 1, Priority = 160 };

        /// <summary>P5: ambience (docs/SoundSystemImplementation.md section 8, task 1).</summary>
        internal static readonly SoundSpec[] Ambience =
        {
            Bed(SoundIds.AmbWind, "Amb_Wind", 0.6f),
            Bed(SoundIds.AmbWindHigh, "Amb_WindHigh", 0.6f),
            Bed(SoundIds.AmbMeadow, "Amb_Meadow", 0.5f),
            Bed(SoundIds.AmbForest, "Amb_Forest", 0.5f),
            new SoundSpec { Id = SoundIds.AmbWater, Pattern = "Amb_Water", Bus = SoundBus.Ambience, Spatial = true, Loop = true, Volume = 0.6f,
                            Spread = 180f, Min = 6f, Max = 50f, MaxInstances = 1, Priority = 150 },
            new SoundSpec { Id = SoundIds.AmbBird, Pattern = "Amb_Bird_*", Bus = SoundBus.Ambience, Spatial = true, Volume = 0.5f, Min = 4f, Max = 40f,
                            MaxInstances = 2, MinInterval = 1.5f, Rolloff = AudioRolloffMode.Linear, PitchJitter = 0.05f, Priority = 180 },
            new SoundSpec { Id = SoundIds.AmbSplash, Pattern = "Amb_Splash_*", Bus = SoundBus.Ambience, Spatial = true, Volume = 0.4f, Max = 40f,
                            MaxInstances = 1, MinInterval = 6f, Rolloff = AudioRolloffMode.Linear, PitchJitter = 0.08f, Priority = 190 },
            new SoundSpec { Id = SoundIds.AmbGust, Pattern = "Amb_Gust_*", Bus = SoundBus.Ambience, Volume = 0.5f, MaxInstances = 1, MinInterval = 8f, Priority = 190 },
        };

        /// <summary>P6: music playlists.</summary>
        internal static readonly PlaylistSpec[] Playlists =
        {
            new PlaylistSpec { Id = MusicPlayer.PlaylistId, Pattern = "Music_*", Shuffle = true, Gap = new Vector2(30f, 90f), Crossfade = 3f },
        };
    }

    internal sealed class PlaylistSpec
    {
        public string Id, Pattern;
        public bool Shuffle = true;
        public Vector2 Gap = new Vector2(30f, 90f);
        public float Crossfade = 3f;
    }
}
