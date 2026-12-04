using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// One sound: its clips and how they play. Written by Tools > Voxel Terrain > Create Sound Bank from the spec
    /// table (SoundSpecs.cs); don't edit the assets by hand, change the spec and rebuild.
    /// </summary>
    public class SoundDef : ScriptableObject
    {
        public string id;
        public AudioClip[] clips = new AudioClip[0];
        public float volume = 1f;
        public float volumeJitter = 0f;
        public float pitch = 1f;
        public float pitchJitter = 0f;
        public SoundBus bus = SoundBus.Effects;
        public bool spatial;
        public float minDistance = 2f;
        public float maxDistance = 40f;
        public AudioRolloffMode rolloff = AudioRolloffMode.Logarithmic;
        public bool loop;
        public int priority = 128;
        public int maxInstances = 4;
        public bool stealOldest = true;
        public float minInterval = 0f;
        public AnimationCurve intensityToVolume = AnimationCurve.Linear(0f, 0f, 1f, 1f);
        public AnimationCurve intensityToPitch = AnimationCurve.Constant(0f, 1f, 1f);
        public float lowPassHz = 0f;
        public float spread = 0f;

        /// <summary>A random clip, never the last one when there are two or more.</summary>
        public AudioClip Pick(System.Random rng, ref int lastIndex)
        {
            if (clips == null || clips.Length == 0) return null;
            if (clips.Length == 1) { lastIndex = 0; return clips[0]; }
            int i;
            if (lastIndex < 0 || lastIndex >= clips.Length) i = rng.Next(clips.Length);
            else { i = rng.Next(clips.Length - 1); if (i >= lastIndex) i++; }
            lastIndex = i;
            return clips[i];
        }

        /// <summary>Volume at the listener estimated from the distance (1 inside minDistance).</summary>
        public float Attenuation(float d)
        {
            if (!spatial || d <= minDistance) return 1f;
            if (d >= maxDistance) return rolloff == AudioRolloffMode.Logarithmic ? minDistance / d : 0f;
            if (rolloff == AudioRolloffMode.Linear)
                return 1f - (d - minDistance) / Mathf.Max(0.001f, maxDistance - minDistance);
            return minDistance / d;
        }
    }
}
