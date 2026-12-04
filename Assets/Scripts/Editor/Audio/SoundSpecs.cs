using UnityEngine;

namespace TerrainEditor
{
    /// <summary>One row of the sound spec table: an id, its clips (by file-name pattern) and how it plays.</summary>
    internal sealed class SoundSpec
    {
        public string Id, Pattern;              // Pattern: file name with * under Assets/Audio, e.g. "UI_Click_*"
        public SoundBus Bus = SoundBus.Effects;
        public bool Spatial, Loop;
        public float Volume = 1f, VolumeJitter, Pitch = 1f, PitchJitter, Min = 2f, Max = 40f, MinInterval, LowPassHz, Spread;
        public int Priority = 128, MaxInstances = 4;
        public bool Steal = true;
        public AudioRolloffMode Rolloff = AudioRolloffMode.Logarithmic;
        public AnimationCurve IntensityToVolume, IntensityToPitch;   // null = linear 0..1 / constant 1
    }

    /// <summary>
    /// The sound spec table. Tools > Voxel Terrain > Create Sound Bank turns every row into a SoundDef asset.
    /// To add a sound: make its WAV (Tools/AudioGen), add a row here, rebuild the bank.
    /// </summary>
    internal static partial class SoundSpecs
    {
        /// <summary>Every row, in table order.</summary>
        internal static SoundSpec[] All
        {
            get
            {
                var list = new System.Collections.Generic.List<SoundSpec>();
                list.AddRange(Core);
                list.AddRange(Placement);
                list.AddRange(Train);
                list.AddRange(Crashes);
                list.AddRange(Ambience);
                return list.ToArray();
            }
        }

        internal static readonly SoundSpec[] Core =
        {
            new SoundSpec { Id = SoundIds.TestTone, Pattern = "Sfx_TestTone*", Bus = SoundBus.Effects, Spatial = true, Max = 60f },
        };
    }
}
