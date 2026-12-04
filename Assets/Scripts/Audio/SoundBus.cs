using UnityEngine;

namespace TerrainEditor
{
    /// <summary>Volume groups. Master is separate and multiplies all of them.</summary>
    public enum SoundBus { Music, Effects, Ambience, UI }

    /// <summary>
    /// Volume, mute and duck state of the buses (code buses, no AudioMixer asset). Volumes and mutes are saved to
    /// PlayerPrefs ("Sound.Volume.Master", "Sound.Volume.&lt;Bus&gt;", "Sound.Mute.&lt;Bus&gt;") and loaded on first use.
    /// </summary>
    public static class SoundVolumes
    {
        public const int BusCount = 4;
        public const float DefaultMaster = 0.8f;
        private static readonly float[] Defaults = { 0.5f, 0.8f, 0.6f, 0.7f };

        private static bool loaded;
        private static float master;
        private static readonly float[] volumes = new float[BusCount];
        private static readonly bool[] muted = new bool[BusCount];

        // Duck state per bus: the current factor, the target depth and the time left at full depth.
        private static readonly float[] duckFactor = { 1f, 1f, 1f, 1f };
        private static readonly float[] duckDepth = new float[BusCount];
        private static readonly float[] duckHold = new float[BusCount];

        public static event System.Action Changed;

        public static float Master
        {
            get { Load(); return master; }
            set { Load(); master = Mathf.Clamp01(value); PlayerPrefs.SetFloat("Sound.Volume.Master", master); Changed?.Invoke(); }
        }

        public static float Get(SoundBus bus) { Load(); return volumes[(int)bus]; }

        public static void Set(SoundBus bus, float v)
        {
            Load();
            volumes[(int)bus] = Mathf.Clamp01(v);
            PlayerPrefs.SetFloat("Sound.Volume." + bus, volumes[(int)bus]);
            Changed?.Invoke();
        }

        public static bool IsMuted(SoundBus bus) { Load(); return muted[(int)bus]; }

        public static void SetMuted(SoundBus bus, bool m)
        {
            Load();
            muted[(int)bus] = m;
            PlayerPrefs.SetInt("Sound.Mute." + bus, m ? 1 : 0);
            Changed?.Invoke();
        }

        /// <summary>The factor a voice on this bus is multiplied with: master × bus × mute × duck.</summary>
        public static float Effective(SoundBus bus)
        {
            Load();
            int i = (int)bus;
            return muted[i] ? 0f : master * volumes[i] * duckFactor[i];
        }

        /// <summary>The current duck factor of a bus (1 = not ducked).</summary>
        public static float DuckFactor(SoundBus bus) => duckFactor[(int)bus];

        /// <summary>
        /// Makes a bus quieter for a while: the factor goes to 1 - amount within 0.1 s, holds for the given seconds
        /// and comes back to 1 over 1 s. Several ducks take the deepest.
        /// </summary>
        public static void Duck(SoundBus bus, float amount, float seconds)
        {
            int i = (int)bus;
            amount = Mathf.Clamp01(amount);
            duckDepth[i] = duckHold[i] > 0f ? Mathf.Max(duckDepth[i], amount) : amount;
            duckHold[i] = Mathf.Max(duckHold[i], seconds);
        }

        /// <summary>Moves the duck factors; called once per frame by the manager with unscaled time.</summary>
        internal static void Tick(float dt)
        {
            for (int i = 0; i < BusCount; i++)
            {
                if (duckHold[i] > 0f)
                {
                    float target = 1f - duckDepth[i];
                    duckFactor[i] = Mathf.MoveTowards(duckFactor[i], target, dt / 0.1f);
                    duckHold[i] -= dt;
                    if (duckHold[i] <= 0f) duckDepth[i] = 0f;
                }
                else
                {
                    duckFactor[i] = Mathf.MoveTowards(duckFactor[i], 1f, dt);
                }
            }
        }

        /// <summary>Sets every bus back to its default (and saves that). Used by tests.</summary>
        public static void ResetToDefaults()
        {
            loaded = true;
            master = DefaultMaster;
            PlayerPrefs.SetFloat("Sound.Volume.Master", master);
            for (int i = 0; i < BusCount; i++)
            {
                volumes[i] = Defaults[i];
                muted[i] = false;
                duckFactor[i] = 1f;
                duckDepth[i] = 0f;
                duckHold[i] = 0f;
                PlayerPrefs.SetFloat("Sound.Volume." + (SoundBus)i, volumes[i]);
                PlayerPrefs.SetInt("Sound.Mute." + (SoundBus)i, 0);
            }
            Changed?.Invoke();
        }

        /// <summary>Forgets the loaded values, so the next read loads PlayerPrefs again. Used by tests.</summary>
        internal static void Reload() { loaded = false; Load(); }

        private static void Load()
        {
            if (loaded) return;
            loaded = true;
            master = Mathf.Clamp01(PlayerPrefs.GetFloat("Sound.Volume.Master", DefaultMaster));
            for (int i = 0; i < BusCount; i++)
            {
                volumes[i] = Mathf.Clamp01(PlayerPrefs.GetFloat("Sound.Volume." + (SoundBus)i, Defaults[i]));
                muted[i] = PlayerPrefs.GetInt("Sound.Mute." + (SoundBus)i, 0) != 0;
            }
        }
    }
}
