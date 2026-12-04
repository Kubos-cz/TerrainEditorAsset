using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TerrainEditor
{
    public static partial class SoundSelfTest
    {
        private static void RunCrashChecks()
        {
            Check("Crash timeline: one impact, then crushes in order, within limits", () => WithManager(TestCrashRun));
        }

        private static string TestCrashRun(SoundManager m)
        {
            RunInput input = CrashRunSamples.HeadOn(5);
            RunResult run = CrashRun.Run(input);
            if (run.Events.Count == 0) return "the sample run has no events";
            int bodies = run.Events.Max(e => e.Body) + 1;
            var vehicles = new List<RollingStock>();
            for (int i = 0; i < bodies; i++)
            {
                GameObject go = TempObject("Body " + i);
                go.transform.position = m.Listener.position + new Vector3(i * 2.25f - bodies, 0f, 6f);
                vehicles.Add(go.AddComponent<RollingStock>());
            }
            var playback = new object();
            System.Func<float> oldClock = CrashAudio.Clock;
            CrashAudio.Clock = () => m.Now;
            try
            {
                SoundVolumes.ResetToDefaults();
                m.Advance(0.02f);
                m.ClearLog();
                float t = 0f;
                int maxCrush = 0, maxImpact = 0;
                foreach (RunEvent e in run.Events)
                {
                    while (t + 0.02f <= e.Time) { m.Advance(0.02f); t += 0.02f; }
                    RollingStock rs = e.Kind == RunEventKind.Rest ? null : vehicles[Mathf.Clamp(e.Body, 0, bodies - 1)];
                    CrashAudio.OnRunEvent(playback, e, rs);
                    maxCrush = Mathf.Max(maxCrush, m.LiveVoiceCountOf(SoundIds.CrashCrush));
                    maxImpact = Mathf.Max(maxImpact, m.LiveVoiceCountOf(SoundIds.CrashImpact));
                }
                float musicAfterImpact = SoundVolumes.DuckFactor(SoundBus.Music);
                for (int i = 0; i < 150; i++) { m.Advance(0.02f); CrashAudio.Tick(0.02f); }

                List<SoundLogEntry> log = m.Log.ToList();
                int impacts = log.Count(e => e.id == SoundIds.CrashImpact && e.result == "played");
                if (impacts != 1) return $"{impacts} impacts played";
                int firstImpact = log.FindIndex(e => e.id == SoundIds.CrashImpact);
                int firstOther = log.FindIndex(e => e.id.StartsWith("Crash.") && e.id != SoundIds.CrashImpact);
                if (firstOther >= 0 && firstOther < firstImpact) return $"{log[firstOther].id} came before the impact";
                if (maxCrush > 4 || maxImpact > 2) return $"live voices: crush {maxCrush}, impact {maxImpact}";
                bool hasRest = run.Events.Any(e => e.Kind == RunEventKind.Rest);
                if (hasRest && !log.Any(e => e.id == SoundIds.CrashSettle)) return "no settle after the rest";
                if (CrashAudio.PendingSettles != 0) return "settle still queued";
                string kinds = string.Join(", ", log.Where(e => e.id.StartsWith("Crash.")).GroupBy(e => e.id + ":" + e.result).Select(g => $"{g.Key} x{g.Count()}"));
                Debug.Log($"[SoundSelfTest] crash run sounds: {kinds}; music duck after events {musicAfterImpact:0.00}");
                return null;
            }
            finally
            {
                CrashAudio.Clock = oldClock;
                SoundVolumes.ResetToDefaults();
            }
        }
    }
}
