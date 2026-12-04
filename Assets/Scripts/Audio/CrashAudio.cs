using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Crash sounds in time with the crash timeline (docs/SoundSystem.md section 6). CrashPlayback.Fire and
    /// WreckContact call in here; the manager's voice limits and the defs' cooldowns keep a big crash from
    /// stacking dozens of copies. Nothing here changes the crash.
    /// </summary>
    public static class CrashAudio
    {
        private sealed class CrashState
        {
            public bool impactPlayed;
            public int crushCount;
            public float lastEventTime;
            public Vector3 lastPosition;
        }

        private sealed class Scrape
        {
            public LoopHandle loop;
            public RollingStock vehicle;
            public Vector3 lastPos;
            public float slowFor, age;
        }

        private static readonly Dictionary<object, CrashState> crashes = new Dictionary<object, CrashState>();
        private static readonly List<Scrape> scrapes = new List<Scrape>();
        private static readonly List<(float time, Vector3 at)> settles = new List<(float, Vector3)>();
        private static readonly Dictionary<RollingStock, float> lastThud = new Dictionary<RollingStock, float>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            crashes.Clear();
            scrapes.Clear();
            settles.Clear();
            lastThud.Clear();
        }

        /// <summary>Time used for the settle queue and cooldowns (tests can drive it).</summary>
        internal static System.Func<float> Clock = () => Time.time;

        internal static int ScrapeCount => scrapes.Count;
        internal static int PendingSettles => settles.Count;

        public static void OnRunEvent(object playback, RunEvent e, RollingStock vehicle)
        {
            if (!GameSound.Available || playback == null) return;
            float now = Clock();
            if (!crashes.TryGetValue(playback, out CrashState s)) crashes[playback] = s = new CrashState();
            Vector3 at = vehicle != null ? vehicle.transform.position : s.lastPosition;
            s.lastPosition = at;
            s.lastEventTime = now;

            switch (e.Kind)
            {
                case RunEventKind.Crush:
                    if (!s.impactPlayed)
                    {
                        s.impactPlayed = true;
                        GameSound.Play(SoundIds.CrashImpact, at, Mathf.Clamp01(e.Speed / 15f), vehicle);
                        SoundVolumes.Duck(SoundBus.Music, 0.4f, 1.5f);
                        SoundVolumes.Duck(SoundBus.Ambience, 0.4f, 1.5f);
                    }
                    else
                    {
                        s.crushCount++;
                        GameSound.Play(SoundIds.CrashCrush, at, Mathf.Clamp01(e.Speed / 15f) * Mathf.Clamp01(e.Value / 6f), vehicle);
                    }
                    break;
                case RunEventKind.Derail:
                    GameSound.Play(SoundIds.CrashDerail, at, Mathf.Clamp01(Mathf.Abs(e.Speed) / 12f), vehicle);
                    if (vehicle != null) StartScrape(vehicle);
                    break;
                case RunEventKind.Kink:
                    GameSound.Play(SoundIds.CrashKink, at, 0.7f, vehicle);
                    break;
                case RunEventKind.Break:
                    GameSound.Play(SoundIds.CrashCouplerSnap, at, 0.8f, vehicle);
                    break;
                case RunEventKind.Rest:
                    settles.Add((now + 1.5f, at));
                    break;
            }
        }

        public static void OnGroundHit(RollingStock vehicle, Vector3 point, float speed)
        {
            if (!GameSound.Available || vehicle == null) return;
            float now = Clock();
            if (lastThud.TryGetValue(vehicle, out float t) && now - t < 0.25f) return;
            lastThud[vehicle] = now;
            GameSound.Play(SoundIds.CrashGroundThud, point, Mathf.Clamp01(speed / 8f), vehicle);
            GameSound.Play(SoundIds.CrashDebris, point, 0.5f);
        }

        public static void OnVehicleHit(RollingStock vehicle, Vector3 point, float speed)
        {
            if (!GameSound.Available || vehicle == null) return;
            GameSound.Play(SoundIds.CrashMetalHit, point, Mathf.Clamp01(speed / 8f), vehicle);
        }

        public static void OnDebris(Vector3 point, int pieces)
        {
            if (!GameSound.Available) return;
            GameSound.Play(SoundIds.CrashDebris, point, Mathf.Clamp01(pieces / 6f));
        }

        private static void StartScrape(RollingStock vehicle)
        {
            foreach (Scrape s in scrapes) if (s.vehicle == vehicle) return;
            LoopHandle h = GameSound.StartLoop(SoundIds.CrashScrape, vehicle);
            if (h == null) return;
            h.Follow = vehicle.transform;
            h.Volume = 0.6f;
            scrapes.Add(new Scrape { loop = h, vehicle = vehicle, lastPos = vehicle.transform.position });
        }

        /// <summary>Per frame: scrape volumes from how fast the vehicles slide, the delayed settle sounds, cleanup.</summary>
        internal static void Tick(float dt)
        {
            if (dt <= 0f) return;
            float now = Clock();
            for (int i = scrapes.Count - 1; i >= 0; i--)
            {
                Scrape s = scrapes[i];
                s.age += dt;
                if (s.vehicle == null || s.loop == null || s.loop.IsStopped)
                {
                    s.loop?.Stop(0.5f);
                    scrapes.RemoveAt(i);
                    continue;
                }
                Vector3 p = s.vehicle.transform.position;
                float speed = (p - s.lastPos).magnitude / dt;
                s.lastPos = p;
                s.loop.Volume = Mathf.MoveTowards(s.loop.Volume, Mathf.Clamp01(speed / 8f), dt / 0.15f);
                s.slowFor = speed < 0.3f ? s.slowFor + dt : 0f;
                if (s.slowFor > 0.5f || s.age > 12f)
                {
                    s.loop.Stop(0.4f);
                    scrapes.RemoveAt(i);
                }
            }
            for (int i = settles.Count - 1; i >= 0; i--)
            {
                if (now < settles[i].time) continue;
                GameSound.Play(SoundIds.CrashSettle, settles[i].at);
                settles.RemoveAt(i);
            }
            if (crashes.Count > 0)
            {
                var old = new List<object>();
                foreach (KeyValuePair<object, CrashState> kv in crashes)
                    if (now - kv.Value.lastEventTime > 10f) old.Add(kv.Key);
                foreach (object k in old) crashes.Remove(k);
            }
        }
    }
}
