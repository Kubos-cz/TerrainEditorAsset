using UnityEngine;

namespace TerrainEditor
{
    public static partial class SoundSelfTest
    {
        private static void RunTrainChecks()
        {
            Check("Profiles: every vehicle prefab gets one, US engines ring", TestProfiles);
            Check("Diesel driver: notches climb with load and fall back", TestDieselDriver);
            Check("Electric driver: whine pitch rises with speed", TestElectricDriver);
            Check("Steam driver: chuff rate follows speed, louder under load", TestSteamDriver);
        }

        private static string TestProfiles()
        {
            SoundBank bank = LoadBank();
            if (bank == null || bank.profiles == null || bank.profiles.Count < 5) return "bank has no profiles";
            int n = 0;
            foreach (string guid in UnityEditor.AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
            {
                var go = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid));
                var rs = go != null ? go.GetComponent<RollingStock>() : null;
                if (rs == null) continue;
                n++;
                VehicleSoundProfile p = SoundProfiles.For(rs, bank);
                if (p == null) return $"no profile for {go.name}";
                bool us = System.Array.Exists(SoundProfiles.USEngines, u => go.name.StartsWith(u));
                if (rs.kind == RollingStockKind.Engine && us != !string.IsNullOrEmpty(p.bell)) return $"{go.name}: bell {p.bell}";
                if (rs.kind == RollingStockKind.Engine && p.model == EngineSoundModel.None) return $"{go.name}: no engine model";
                foreach (string id in new[] { p.idle, p.mid, p.heavy, p.startUp, p.shutDown, p.bell, p.stopSound, p.rumble, p.clack })
                    if (!string.IsNullOrEmpty(id) && !bank.Has(id)) return $"{p.name}: '{id}' not in the bank";
            }
            return n > 0 ? null : "no rolling stock prefabs";
        }

        private static string TestDieselDriver()
        {
            VehicleSoundProfile p = SoundProfiles.Find(LoadBank(), "Diesel");
            if (p == null) return "no Diesel profile";
            var d = new EngineSoundDriver(p, null, null);
            float dt = 0.05f, t = 0f, reachedAt = -1f;
            int last = 0;
            for (; t < 10f; t += dt)
            {
                d.Update(0f, 1f, true, dt);
                if (d.Notch < last) return $"notch fell at {t:0.00} s while loaded";
                last = d.Notch;
                if (reachedAt < 0f && d.Notch == p.notches) reachedAt = t;
            }
            float want = p.notches * p.rpmRise;
            if (reachedAt < 0f || Mathf.Abs(reachedAt - want) > 0.5f) return $"notch {p.notches} at {reachedAt:0.00} s, want about {want:0.0}";
            if (!(d.Volume(2) > d.Volume(1) && d.Volume(2) > d.Volume(0))) return $"heavy not dominant: {d.Volume(0):0.00} {d.Volume(1):0.00} {d.Volume(2):0.00}";
            for (t = 0f; t < 6f; t += dt) d.Update(0f, 0f, true, dt);
            if (d.Notch != 0) return $"notch {d.Notch} after unloading";
            if (!(d.Volume(0) > 0.9f)) return $"idle {d.Volume(0):0.00} after unloading";
            for (t = 0f; t < 1f; t += dt) d.Update(0f, 0f, false, dt);
            return d.Volume(0) < 0.01f ? null : "still audible after stopping";
        }

        private static string TestElectricDriver()
        {
            VehicleSoundProfile p = SoundProfiles.Find(LoadBank(), "Electric");
            if (p == null) return "no Electric profile";
            var d = new EngineSoundDriver(p, null, null);
            float last = 0f;
            for (int i = 0; i <= 20; i++)
            {
                d.Update(i / 20f, 0.5f, true, 0.6f);
                if (d.Pitch(1) <= last) return $"whine pitch {d.Pitch(1)} not above {last} at speed {i / 20f}";
                last = d.Pitch(1);
            }
            return null;
        }

        private static string TestSteamDriver()
        {
            VehicleSoundProfile p = SoundProfiles.Find(LoadBank(), "Steam");
            if (p == null) return "no Steam profile";
            if (p.model != EngineSoundModel.Steam || string.IsNullOrEmpty(p.chuff)) return "Steam profile has no chuff";
            var d = new EngineSoundDriver(p, null, null);
            const float dt = 1f / 60f;
            for (float t = 0f; t < 3f; t += dt) d.Update(0f, 0f, true, dt);
            if (d.Chuffs != 0) return $"{d.Chuffs} chuffs while standing";
            if (!(d.Volume(0) > 0.5f)) return $"standing hiss {d.Volume(0):0.00}";
            int Count(float speed, float load)
            {
                int before = d.Chuffs;
                for (float t = 0f; t < 10f; t += dt) d.Update(speed, load, true, dt);
                return d.Chuffs - before;
            }
            int slow = Count(0.25f, 0.4f), fast = Count(1f, 0.4f);
            float want = p.chuffsAtFullSpeed * 10f;
            if (Mathf.Abs(fast - want) > 2f) return $"{fast} chuffs in 10 s at full speed, want about {want:0}";
            if (Mathf.Abs(slow - want / 4f) > 2f) return $"{slow} chuffs in 10 s at quarter speed, want about {want / 4f:0}";
            Count(0.5f, 1f);
            float hard = d.LastChuff;
            Count(0.5f, 0f);
            if (!(hard > d.LastChuff + 0.3f)) return $"chuff under load {hard:0.00}, coasting {d.LastChuff:0.00}";
            return null;
        }
    }
}
