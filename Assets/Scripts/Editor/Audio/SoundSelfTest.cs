using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace TerrainEditor
{
    /// <summary>
    /// Tools > Voxel Terrain > Sound Self-Test: checks the sound bank, the import settings and the manager's
    /// limits, cooldowns, culling, loops and buses in a temporary scene (closed again afterwards). Logs one
    /// "[SoundSelfTest] PASS/FAIL name" line per check and "[SoundSelfTest] N of M passed". Run it with Play mode
    /// stopped. Sound PlayerPrefs are restored afterwards.
    /// </summary>
    public static partial class SoundSelfTest
    {
        private static int passed, failed;
        private static readonly List<Object> temps = new List<Object>();

        [MenuItem("Tools/Voxel Terrain/Sound Self-Test")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[SoundSelfTest] Run it with Play mode stopped.");
                return;
            }
            passed = failed = 0;
            Dictionary<string, object> prefs = SavePrefs();
            Scene previous = SceneManager.GetActiveScene();
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                SceneManager.SetActiveScene(scene);
                SoundVolumes.ResetToDefaults();

                Check("Bank loads and has every SoundIds id with clips", TestBankIds);
                Check("Clips under Assets/Audio have their prefix's import settings", TestImportSettings);
                Check("GameSound with no manager does nothing", TestNoManager);
                Check("200 plays in one frame merge into one", () => WithManager(TestMerge));
                Check("200 plays round the listener stay within the limits", () => WithManager(TestLimits));
                Check("Cooldown refuses the second play", () => WithManager(TestCooldown));
                Check("Beyond max distance is culled", () => WithManager(TestCull));
                Check("Loops: nearest are real, the rest virtual", () => WithManager(TestLoops));
                Check("Volumes: defaults and PlayerPrefs", TestVolumes);
                Check("Duck lowers the bus and comes back", TestDuck);
                RunLaterPhases();
            }
            finally
            {
                foreach (Object o in temps) if (o != null) Object.DestroyImmediate(o);
                temps.Clear();
                if (SoundManager.Instance != null) Object.DestroyImmediate(SoundManager.Instance.gameObject);
                if (previous.IsValid()) SceneManager.SetActiveScene(previous);
                EditorSceneManager.CloseScene(scene, true);
                RestorePrefs(prefs);
                SoundVolumes.Reload();
            }
            string line = $"[SoundSelfTest] {passed} of {passed + failed} passed";
            if (failed == 0) Debug.Log(line); else Debug.LogError(line);
        }

        /// <summary>Checks added by later phases.</summary>
        static partial void RunLaterPhases();

        private static void Check(string name, Func<string> test)
        {
            string problem;
            try { problem = test(); }
            catch (Exception e) { problem = e.ToString(); }
            if (problem == null)
            {
                passed++;
                Debug.Log($"[SoundSelfTest] PASS {name}");
            }
            else
            {
                failed++;
                Debug.LogError($"[SoundSelfTest] FAIL {name}: {problem}");
            }
        }

        // ---------------------------------------------------------------- helpers

        internal static SoundBank LoadBank() => Resources.Load<SoundBank>(SoundBank.ResourcePath);

        /// <summary>A def made in memory for a test, using the test tone's clips.</summary>
        internal static SoundDef TempDef(string id, Action<SoundDef> setup)
        {
            SoundDef tone = LoadBank()?.Get(SoundIds.TestTone);
            var d = ScriptableObject.CreateInstance<SoundDef>();
            d.id = id;
            d.clips = tone != null ? tone.clips : new AudioClip[0];
            d.spatial = true;
            d.maxDistance = 60f;
            setup?.Invoke(d);
            temps.Add(d);
            return d;
        }

        /// <summary>Runs a test with a fresh manager on a test clock, with a bank of in-memory defs.</summary>
        internal static string WithManager(Func<SoundManager, string> test)
        {
            var bank = ScriptableObject.CreateInstance<SoundBank>();
            temps.Add(bank);
            SoundBank real = LoadBank();
            if (real != null) bank.sounds.AddRange(real.sounds);
            SoundManager m = SoundManager.Create(bank);
            m.UseTestClock();
            try { return test(m); }
            finally { Object.DestroyImmediate(m.gameObject); }
        }

        internal static void AddDef(SoundManager m, SoundDef d)
        {
            m.Bank.sounds.RemoveAll(s => s != null && s.id == d.id);
            m.Bank.sounds.Add(d);
            m.Bank.Rebuild();
        }

        internal static int Count(SoundManager m, string id, string result) =>
            m.Log.Count(e => e.id == id && e.result == result);

        internal static GameObject TempObject(string name)
        {
            var go = new GameObject(name);
            temps.Add(go);
            return go;
        }

        private static readonly string[] PrefKeys =
        {
            "Sound.Volume.Master", "Sound.Volume.Music", "Sound.Volume.Effects", "Sound.Volume.Ambience", "Sound.Volume.UI",
            "Sound.Mute.Music", "Sound.Mute.Effects", "Sound.Mute.Ambience", "Sound.Mute.UI",
            "Sound.Music.Enabled", "Sound.Music.LastIndex", "Sound.Music.LastTime",
        };

        private static Dictionary<string, object> SavePrefs()
        {
            var d = new Dictionary<string, object>();
            foreach (string k in PrefKeys)
            {
                if (!PlayerPrefs.HasKey(k)) { d[k] = null; continue; }
                if (k.StartsWith("Sound.Mute") || k.EndsWith("Enabled") || k.EndsWith("LastIndex")) d[k] = PlayerPrefs.GetInt(k);
                else d[k] = PlayerPrefs.GetFloat(k);
            }
            return d;
        }

        private static void RestorePrefs(Dictionary<string, object> d)
        {
            foreach (KeyValuePair<string, object> p in d)
            {
                if (p.Value == null) PlayerPrefs.DeleteKey(p.Key);
                else if (p.Value is int i) PlayerPrefs.SetInt(p.Key, i);
                else PlayerPrefs.SetFloat(p.Key, (float)p.Value);
            }
            PlayerPrefs.Save();
        }

        // ---------------------------------------------------------------- P1 checks

        private static string TestBankIds()
        {
            SoundBank bank = LoadBank();
            if (bank == null) return "no SoundBank in Resources (run Create Sound Bank)";
            var missing = new List<string>();
            foreach (FieldInfo f in typeof(SoundIds).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (!f.IsLiteral || f.FieldType != typeof(string)) continue;
                string id = (string)f.GetRawConstantValue();
                if (id.EndsWith(".")) continue;   // prefixes
                SoundDef d = bank.Get(id);
                if (d == null || d.clips == null || d.clips.Any(c => c == null)) missing.Add(id);
                // Train sounds without a real recording are left silent on purpose (generated stand-ins removed).
                else if (d.clips.Length == 0 && !id.StartsWith("Train.")) missing.Add(id);
            }
            return missing.Count == 0 ? null : "missing or without clips: " + string.Join(", ", missing);
        }

        private static string TestImportSettings()
        {
            var bad = new List<string>();
            int n = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/Audio" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var imp = AssetImporter.GetAtPath(path) as AudioImporter;
                if (imp == null) continue;
                n++;
                if (!AudioClipImporter.Matches(imp, System.IO.Path.GetFileName(path), out string problem))
                    bad.Add($"{path}: {problem}");
            }
            if (n == 0) return "no clips under Assets/Audio";
            return bad.Count == 0 ? null : string.Join("; ", bad.Take(10));
        }

        private static string TestNoManager()
        {
            if (SoundManager.Instance != null) return "a manager already exists";
            if (GameSound.Play(SoundIds.TestTone, Vector3.zero)) return "Play returned true";
            if (GameSound.PlayUI(SoundIds.TestTone)) return "PlayUI returned true";
            if (GameSound.StartLoop(SoundIds.TestTone, null) != null) return "StartLoop returned a handle";
            if (GameSound.Lookup(SoundIds.TestTone) != null) return "Lookup returned an id";
            if (GameSound.Available) return "Available is true";
            return null;
        }

        private static string TestMerge(SoundManager m)
        {
            m.Advance(0.02f);
            m.ClearLog();
            for (int i = 0; i < 200; i++) GameSound.Play(SoundIds.TestTone, new Vector3(1f, 0f, 0f));
            int played = Count(m, SoundIds.TestTone, "played"), merged = Count(m, SoundIds.TestTone, "merged");
            return played == 1 && merged == 199 ? null : $"played {played}, merged {merged}";
        }

        private static string TestLimits(SoundManager m)
        {
            m.Advance(0.02f);
            m.ClearLog();
            SoundDef def = m.Bank.Get(SoundIds.TestTone);
            for (int i = 0; i < 200; i++)
            {
                float a = i * Mathf.PI * 2f / 200f;
                GameObject owner = TempObject("Owner " + i);
                GameSound.Play(SoundIds.TestTone, new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (3f + i % 20), 1f, owner);
            }
            int ofDef = m.LiveVoiceCountOf(SoundIds.TestTone);
            int bus = m.BusVoiceCount(SoundBus.Effects);
            int total = m.LiveVoiceCount;
            if (ofDef > def.maxInstances) return $"{ofDef} voices of the def, limit {def.maxInstances}";
            if (bus > 32 || total > SoundManager.PoolSize) return $"bus {bus}, total {total}";
            if (ofDef == 0) return "nothing played";
            return null;
        }

        private static string TestCooldown(SoundManager m)
        {
            AddDef(m, TempDef("Test.Cooldown", d => d.minInterval = 1f));
            m.Advance(0.02f);
            m.ClearLog();
            GameSound.Play("Test.Cooldown", new Vector3(1, 0, 0));
            m.Advance(0.1f);
            GameSound.Play("Test.Cooldown", new Vector3(1, 0, 0));
            m.Advance(1.0f);
            GameSound.Play("Test.Cooldown", new Vector3(1, 0, 0));
            string r = string.Join(",", m.Log.Where(e => e.id == "Test.Cooldown").Select(e => e.result));
            return r == "played,cooldown,played" ? null : r;
        }

        private static string TestCull(SoundManager m)
        {
            SoundDef def = m.Bank.Get(SoundIds.TestTone);
            m.Advance(0.02f);
            m.ClearLog();
            Vector3 lp = m.Listener.position;
            GameSound.Play(SoundIds.TestTone, lp + new Vector3(def.maxDistance + 1f, 0f, 0f));
            return Count(m, SoundIds.TestTone, "culled") == 1 ? null : string.Join(",", m.Log.Select(e => e.result));
        }

        private static string TestLoops(SoundManager m)
        {
            AddDef(m, TempDef("Test.Loop", d => { d.loop = true; d.maxInstances = 3; d.minDistance = 1f; }));
            Vector3 lp = m.Listener.position;
            var handles = new List<LoopHandle>();
            for (int i = 0; i < 10; i++)
            {
                LoopHandle h = GameSound.StartLoop("Test.Loop", null);
                if (h == null) return "StartLoop returned null";
                h.Position = lp + new Vector3(2f + i * 2f, 0f, 0f);
                handles.Add(h);
            }
            m.Advance(0.3f);
            int real = m.RealLoopCount("Test.Loop");
            if (real != 3) return $"{real} real after one update";
            for (int i = 0; i < 3; i++) if (handles[i].IsVirtual) return $"handle {i} (near) is virtual";
            LoopHandle far = handles[9];
            far.Position = lp + new Vector3(0.5f, 0f, 0f);
            m.Advance(0.3f);
            real = m.RealLoopCount("Test.Loop");
            if (far.IsVirtual) return "moved handle is still virtual";
            if (real != 3) return $"{real} real after the move";
            if (!handles[2].IsVirtual) return "the third nearest should have become virtual";
            foreach (LoopHandle h in handles) h.Stop(0.1f);
            m.Advance(0.2f);
            m.Advance(0.02f);
            return m.LoopCount == 0 ? null : $"{m.LoopCount} loops left after Stop";
        }

        private static string TestVolumes()
        {
            SoundVolumes.Set(SoundBus.Effects, 0.1f);
            SoundVolumes.Master = 0.2f;
            SoundVolumes.ResetToDefaults();
            if (!Mathf.Approximately(SoundVolumes.Master, 0.8f)) return $"master {SoundVolumes.Master}";
            float[] want = { 0.5f, 0.8f, 0.6f, 0.7f };
            for (int i = 0; i < 4; i++)
                if (!Mathf.Approximately(SoundVolumes.Get((SoundBus)i), want[i])) return $"{(SoundBus)i} {SoundVolumes.Get((SoundBus)i)}";
            SoundVolumes.Set(SoundBus.Music, 0.3f);
            if (!Mathf.Approximately(PlayerPrefs.GetFloat("Sound.Volume.Music", -1f), 0.3f)) return "Music not saved";
            SoundVolumes.SetMuted(SoundBus.UI, true);
            if (SoundVolumes.Effective(SoundBus.UI) != 0f) return "muted UI not 0";
            SoundVolumes.Reload();
            if (!Mathf.Approximately(SoundVolumes.Get(SoundBus.Music), 0.3f) || !SoundVolumes.IsMuted(SoundBus.UI))
                return "not loaded back from PlayerPrefs";
            SoundVolumes.ResetToDefaults();
            return null;
        }

        private static string TestDuck()
        {
            SoundVolumes.ResetToDefaults();
            float baseMusic = SoundVolumes.Effective(SoundBus.Music);
            SoundVolumes.Duck(SoundBus.Music, 0.4f, 1f);
            for (int i = 0; i < 10; i++) SoundVolumes.Tick(0.02f);
            float ducked = SoundVolumes.Effective(SoundBus.Music);
            if (Mathf.Abs(ducked - 0.6f * baseMusic) > 0.01f) return $"after 0.2 s {ducked}, want {0.6f * baseMusic}";
            for (int i = 0; i < 150; i++) SoundVolumes.Tick(0.02f);
            float back = SoundVolumes.Effective(SoundBus.Music);
            SoundVolumes.ResetToDefaults();
            return Mathf.Abs(back - baseMusic) < 0.01f ? null : $"after 3.2 s {back}, want {baseMusic}";
        }
    }
}
