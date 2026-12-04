using UnityEngine;

namespace TerrainEditor
{
    public enum EngineSoundModel { None, Diesel, Electric, Steam }

    /// <summary>
    /// The sound ids of a kind of vehicle: engine loops, start and stop, horn, bell, wheels and brakes. Written by
    /// Create Sound Bank (Assets/Audio/Bank/Profile_&lt;Name&gt;.asset). New engines of an existing kind reuse one.
    /// </summary>
    public class VehicleSoundProfile : ScriptableObject
    {
        public EngineSoundModel model;
        [Tooltip("Diesel: idle, mid, heavy loops. Electric: fan, whine, motor in the same slots. Steam: hiss, running, none.")]
        public string idle, mid, heavy;
        public string startUp, shutDown;
        [Tooltip("Kept for later: no horn is played for now.")]
        public string horn;
        [Tooltip("Empty = no bell.")]
        public string bell;
        public string rumble = "Train.Rumble", clack = "Train.Clack", squeal = "Train.Squeal";
        public string brakeSqueal = "Train.BrakeSqueal", airRelease = "Train.AirRelease", brakeRelease = "Train.BrakeRelease";
        [Tooltip("Played at a stop (doors for coaches).")]
        public string stopSound;
        public int notches = 8;
        [Tooltip("Seconds per notch change up / down.")]
        public float rpmRise = 0.8f, rpmFall = 0.4f;
        public float pitchLow = 0.85f, pitchHigh = 1.25f;
        [Tooltip("Seconds the engine loops take to fade in after the start-up sound begins.")]
        public float startFade = 0.5f;
        [Tooltip("Steam: the exhaust beat, played once per chuff.")]
        public string chuff;
        [Tooltip("Steam: chuffs per second at the train's top speed (4 per driver turn).")]
        public float chuffsAtFullSpeed = 12.2f;
    }

    /// <summary>Finds the sound profile of a vehicle (docs/SoundSystemImplementation.md section 6, task 2).</summary>
    public static class SoundProfiles
    {
        /// <summary>Engines with a bell (US style).</summary>
        public static readonly string[] USEngines = { "Engine_Diesel_BNSF", "Engine_Diesel_RS1" };

        public static VehicleSoundProfile Find(SoundBank bank, string name)
        {
            if (bank == null || bank.profiles == null) return null;
            foreach (VehicleSoundProfile p in bank.profiles)
                if (p != null && p.name == "Profile_" + name) return p;
            return null;
        }

        public static VehicleSoundProfile For(RollingStock v, SoundBank bank)
        {
            if (v == null) return null;
            if (v.soundProfile != null) return v.soundProfile;
            string name = v.gameObject.name.Replace("(Clone)", "").Trim();
            if (v.kind == RollingStockKind.Engine)
            {
                foreach (string us in USEngines)
                    if (name.StartsWith(us)) return Find(bank, "DieselUS");
                return Find(bank, v.traction == TractionKind.Electric ? "Electric" : v.traction == TractionKind.Steam ? "Steam" : "Diesel");
            }
            return Find(bank, v.cargoType == "Passengers" ? "Coach" : "Wagon");
        }
    }
}
