using UnityEngine;

namespace TerrainEditor
{
    internal static partial class SoundSpecs
    {
        // Bigger hits are louder (ease-in from 0.25) and lower.
        private static AnimationCurve CrashVolume => new AnimationCurve(new Keyframe(0f, 0.25f, 0f, 0f), new Keyframe(1f, 1f, 1.5f, 0f));
        private static AnimationCurve CrashPitch => AnimationCurve.Linear(0f, 1.08f, 1f, 0.92f);

        private static SoundSpec Crash(string id, string pattern, float vol, float min, float max, int inst, float interval, int priority, bool loop = false) =>
            new SoundSpec
            {
                Id = id, Pattern = pattern, Spatial = true, Loop = loop, Volume = vol, Min = min, Max = max, MaxInstances = inst,
                MinInterval = interval, Priority = priority, PitchJitter = 0.04f, IntensityToVolume = CrashVolume, IntensityToPitch = CrashPitch,
            };

        /// <summary>P4: crash sounds (docs/SoundSystemImplementation.md section 7, task 1).</summary>
        internal static readonly SoundSpec[] Crashes =
        {
            Crash(SoundIds.CrashImpact, "Sfx_Crash_Impact_*", 1f, 8f, 120f, 2, 0.3f, 0),
            Crash(SoundIds.CrashCrush, "Sfx_Crash_Crush_*", 0.9f, 6f, 100f, 4, 0.05f, 20),
            Crash(SoundIds.CrashDerail, "Sfx_Crash_Derail_*", 0.9f, 6f, 100f, 3, 0.1f, 30),
            Crash(SoundIds.CrashKink, "Sfx_Crash_Kink_*", 0.6f, 4f, 60f, 2, 0.2f, 60),
            Crash(SoundIds.CrashCouplerSnap, "Sfx_Crash_Snap_*", 0.8f, 4f, 70f, 2, 0.1f, 40),
            Crash(SoundIds.CrashSettle, "Sfx_Crash_Settle_*", 0.6f, 4f, 60f, 1, 2f, 80),
            Crash(SoundIds.CrashGroundThud, "Sfx_Crash_Thud_*", 0.8f, 5f, 80f, 6, 0.05f, 50),
            Crash(SoundIds.CrashMetalHit, "Sfx_Crash_MetalHit_*", 0.8f, 5f, 80f, 4, 0.05f, 50),
            Crash(SoundIds.CrashDebris, "Sfx_Crash_Debris_*", 0.6f, 4f, 60f, 2, 0.2f, 90),
            Crash(SoundIds.CrashScrape, "Loop_Crash_Scrape", 0.7f, 5f, 70f, 3, 0f, 40, true),
        };
    }
}
