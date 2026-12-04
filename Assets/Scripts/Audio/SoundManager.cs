using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Assembly-CSharp-Editor")]

namespace TerrainEditor
{
    /// <summary>One entry of the manager's debug log: what was asked for and what happened.</summary>
    public struct SoundLogEntry
    {
        public int frame;
        public float time;
        public string id;
        public Vector3 pos;
        public string result;   // played, merged, cooldown, culled, inaudible, limit, pool, missing, suppressed
        public float volume;
        public override string ToString() => $"{frame} {id} {result} v={volume:0.000} at {pos}";
    }

    /// <summary>
    /// The one sound manager of a scene (docs/SoundSystem.md section 2). Owns a pool of AudioSources, the voice
    /// limits, cooldowns and distance culling, the loops (real or virtual) and the listener. Gameplay never talks
    /// to it directly: it goes through <see cref="GameSound"/>. The manager adds itself at scene load when a
    /// SoundBank exists in Resources and the scene has a VoxelWorld, so no scene change is needed.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public class SoundManager : MonoBehaviour
    {
        public const int PoolSize = 48;
        public const float AudibleThreshold = 0.01f;
        // Bus caps in SoundBus order: Music, Effects, Ambience, UI.
        private static readonly int[] BusCaps = { 2, 32, 8, 4 };

        public static SoundManager Instance { get; private set; }
        /// <summary>When true, losing the window focus doesn't pause the sound (for CLI tests).</summary>
        public static bool IgnoreFocusForTests;
        /// <summary>Raised once a manager has started (the audio observers hook in here).</summary>
        public static event System.Action<SoundManager> Started;

        [SerializeField] private SoundBank bank;
        [Tooltip("Draws the live voices in the top right corner in Play mode.")]
        [SerializeField] private bool showVoices;

        public SoundBank Bank => bank;
        public Transform Listener => listener;
        public ListenerMeter Meter => meter;

        private sealed class Voice
        {
            public AudioSource source;
            public AudioLowPassFilter lowPass;
            public SoundDef def;
            public Object owner;
            public bool hasOwner;
            public LoopHandle loop;
            public float startTime;
            public int startFrame;
            public float baseVolume;     // def volume × jitter × intensity curve (one-shots) or the def volume (loops)
            public float basePitch;
            public float score;
            public bool Busy => def != null;
        }

        private Voice[] voices;
        private readonly List<LoopHandle> loops = new List<LoopHandle>();
        private readonly Dictionary<SoundDef, int> lastClip = new Dictionary<SoundDef, int>();
        private readonly Dictionary<string, float> lastPlay = new Dictionary<string, float>();
        private readonly Dictionary<(string, Object), float> lastPlayOwner = new Dictionary<(string, Object), float>();
        private readonly HashSet<string> warned = new HashSet<string>();
        private readonly HashSet<string> suppressed = new HashSet<string>();
        private int suppressFrame = -1;
        private readonly System.Random rng = new System.Random(12345);

        private const int LogSize = 256;
        private readonly SoundLogEntry[] log = new SoundLogEntry[LogSize];
        private int logStart, logCount;

        private Transform listener;
        private ListenerMeter meter;
        private VoxelRTSCamera rtsCamera;
        private AudioListener cameraListener;

        private bool testClock;
        private int testFrame;
        private float testTime;

        internal int CurrentFrame => testClock ? testFrame : Time.frameCount;
        internal float Now => testClock ? testTime : Time.unscaledTime;
        internal System.Random Rng => rng;

        // ---------------------------------------------------------------- bootstrap

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (Instance != null) return;
            SoundBank b = Resources.Load<SoundBank>(SoundBank.ResourcePath);
            if (b == null || FindAnyObjectByType<VoxelWorld>() == null) return;
            Create(b);
        }

        /// <summary>Makes a manager on a new "Sound" object (also used by tests in edit mode).</summary>
        public static SoundManager Create(SoundBank bank)
        {
            var go = new GameObject("Sound");
            go.SetActive(false);
            var m = go.AddComponent<SoundManager>();
            m.bank = bank;
            go.SetActive(true);
            if (!Application.isPlaying) m.Init();
            return m;
        }

        private void Awake() => Init();

        private void Init()
        {
            if (voices != null) return;
            if (Instance == null || Instance == this) Instance = this;
            voices = new Voice[PoolSize];
            for (int i = 0; i < PoolSize; i++)
            {
                var go = new GameObject($"Voice {i:00}");
                go.transform.SetParent(transform, false);
                var src = go.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.dopplerLevel = 0f;
                var lp = go.AddComponent<AudioLowPassFilter>();
                lp.enabled = false;
                voices[i] = new Voice { source = src, lowPass = lp };
            }
            listener = SoundListenerRig.CreateListener(transform, out meter);
        }

        private void Start()
        {
            if (!Application.isPlaying) return;
            rtsCamera = FindAnyObjectByType<VoxelRTSCamera>();
            cameraListener = SoundListenerRig.DisableCameraListener();
            gameObject.AddComponent<UIAudio>();
            gameObject.AddComponent<PlacementAudio>();
            gameObject.AddComponent<CrashAudioRunner>();
            gameObject.AddComponent<AmbienceController>();
            gameObject.AddComponent<MusicPlayer>();
            Started?.Invoke(this);
        }

        private void OnDestroy()
        {
            foreach (LoopHandle h in loops) h.removed = true;
            loops.Clear();
            if (cameraListener != null) cameraListener.enabled = true;
            if (Instance == this) Instance = null;
        }

        private void OnApplicationFocus(bool focus)
        {
            if (!IgnoreFocusForTests) AudioListener.pause = !focus;
        }

        // ---------------------------------------------------------------- test clock

        /// <summary>Tests: time and frames come from <see cref="Advance"/> instead of Unity.</summary>
        internal void UseTestClock() { testClock = true; testFrame = 1; testTime = 100f; }

        /// <summary>Tests: next frame, then one manager update with this time step.</summary>
        internal void Advance(float dt)
        {
            testFrame++;
            testTime += dt;
            Tick(dt);
        }

        // ---------------------------------------------------------------- one-shots

        /// <summary>Ignores this id for the rest of the frame (e.g. the click under a tool toggle).</summary>
        public void SuppressThisFrame(string id)
        {
            if (suppressFrame != CurrentFrame) { suppressed.Clear(); suppressFrame = CurrentFrame; }
            suppressed.Add(id);
            // Also stop a voice of it that already started this frame.
            foreach (Voice v in voices)
                if (v.Busy && v.loop == null && v.startFrame == CurrentFrame && v.def.id == id) Release(v);
            for (int i = 0; i < logCount; i++)
            {
                int k = (logStart + i) % LogSize;
                if (log[k].frame == CurrentFrame && log[k].id == id) log[k].result = "suppressed";
            }
        }

        internal bool PlayOneShot(string id, Vector3? position, float intensity, Object owner, out string reason)
        {
            Vector3 pos = position ?? (listener != null ? listener.position : Vector3.zero);
            SoundDef def = bank != null ? bank.Get(id) : null;
            if (def == null)
            {
                if (warned.Add(id)) Debug.LogWarning($"[Sound] No sound '{id}' in the bank.");
                return Result(id, pos, "missing", 0f, out reason);
            }
            if (def.clips == null || def.clips.Length == 0) return Result(id, pos, "missing", 0f, out reason);
            if (suppressFrame == CurrentFrame && suppressed.Contains(id)) return Result(id, pos, "suppressed", 0f, out reason);

            float now = Now;

            if (def.minInterval > 0f)
            {
                if (owner == null && lastPlay.TryGetValue(id, out float t) && now - t < def.minInterval)
                    return Result(id, pos, "cooldown", 0f, out reason);
                if (owner != null && lastPlayOwner.TryGetValue((id, owner), out float to) && now - to < def.minInterval)
                    return Result(id, pos, "cooldown", 0f, out reason);
            }

            float jitter = def.volumeJitter > 0f ? 1f + ((float)rng.NextDouble() * 2f - 1f) * def.volumeJitter : 1f;
            float baseVol = Mathf.Max(0f, def.volume * jitter * def.intensityToVolume.Evaluate(Mathf.Clamp01(intensity)));

            // Same id started this frame by the same owner (or both without one): merge into it.
            foreach (Voice v in voices)
            {
                if (!v.Busy || v.loop != null || v.def != def || v.startFrame != CurrentFrame) continue;
                if (v.hasOwner != (owner != null) || (owner != null && v.owner != owner)) continue;
                if (baseVol > v.baseVolume) { v.baseVolume = baseVol; ApplyVolume(v); }
                return Result(id, pos, "merged", baseVol, out reason);
            }

            bool spatial = def.spatial && position.HasValue;
            float d = spatial && listener != null ? Vector3.Distance(pos, listener.position) : 0f;
            if (spatial && d > def.maxDistance) return Result(id, pos, "culled", 0f, out reason);

            float atListener = baseVol * BusGain(def, spatial) * (spatial ? def.Attenuation(d) : 1f);
            if (atListener < AudibleThreshold) return Result(id, pos, "inaudible", atListener, out reason);
            float score = (256 - def.priority) * atListener;

            // Per-def limit.
            if (CountVoices(def) >= def.maxInstances)
            {
                if (!def.stealOldest) return Result(id, pos, "limit", atListener, out reason);
                Voice oldest = Oldest(v => v.def == def && v.loop == null);
                if (oldest == null) return Result(id, pos, "limit", atListener, out reason);
                Release(oldest);
            }
            // Bus cap.
            if (CountBus(def.bus) >= BusCaps[(int)def.bus])
            {
                Voice oldest = def.stealOldest ? Oldest(v => v.def.bus == def.bus && v.loop == null) : null;
                if (oldest == null) return Result(id, pos, "limit", atListener, out reason);
                Release(oldest);
            }
            Voice voice = FreeVoice();
            if (voice == null)
            {
                Voice lowest = Lowest(v => v.loop == null);
                if (lowest == null || lowest.score >= score) return Result(id, pos, "pool", atListener, out reason);
                Release(lowest);
                voice = lowest;
            }

            if (!lastClip.TryGetValue(def, out int last)) last = -1;
            AudioClip clip = def.Pick(rng, ref last);
            lastClip[def] = last;

            float pj = def.pitchJitter > 0f ? 1f + ((float)rng.NextDouble() * 2f - 1f) * def.pitchJitter : 1f;
            voice.def = def;
            voice.owner = owner;
            voice.hasOwner = owner != null;
            voice.loop = null;
            voice.startTime = now;
            voice.startFrame = CurrentFrame;
            voice.baseVolume = baseVol;
            voice.basePitch = def.pitch * pj * def.intensityToPitch.Evaluate(Mathf.Clamp01(intensity));
            voice.score = score;
            Setup(voice, clip, spatial, pos, false);
            voice.source.Play();

            lastPlay[id] = now;
            if (owner != null) lastPlayOwner[(id, owner)] = now;
            return Result(id, pos, "played", atListener, out reason);
        }

        private bool Result(string id, Vector3 pos, string result, float volume, out string reason)
        {
            reason = result;
            int i = (logStart + logCount) % LogSize;
            if (logCount == LogSize) logStart = (logStart + 1) % LogSize; else logCount++;
            log[i] = new SoundLogEntry { frame = CurrentFrame, time = Now, id = id, pos = pos, result = result, volume = volume };
            return result == "played" || result == "merged";
        }

        private void Setup(Voice v, AudioClip clip, bool spatial, Vector3 pos, bool loop)
        {
            SoundDef def = v.def;
            AudioSource s = v.source;
            s.clip = clip;
            s.loop = loop;
            s.spatialBlend = spatial ? 1f : 0f;
            s.minDistance = def.minDistance;
            s.maxDistance = def.maxDistance;
            s.rolloffMode = def.rolloff;
            s.spread = def.spread;
            s.priority = Mathf.Clamp(def.priority, 0, 256);
            s.pitch = v.basePitch;
            s.transform.position = pos;
            v.lowPass.enabled = def.lowPassHz > 0f;
            if (def.lowPassHz > 0f) v.lowPass.cutoffFrequency = def.lowPassHz;
            ApplyVolume(v);
        }

        private float BusGain(SoundDef def, bool spatial)
        {
            float g = SoundVolumes.Effective(def.bus);
            if (spatial && def.bus == SoundBus.Effects) g *= SoundListenerRig.ZoomGain;
            return g;
        }

        private void ApplyVolume(Voice v)
        {
            float g = BusGain(v.def, v.source.spatialBlend > 0.5f);
            float loopFactor = v.loop != null ? Mathf.Clamp01(v.loop.Volume) * v.loop.fade : 1f;
            v.source.volume = Mathf.Clamp01(v.baseVolume * loopFactor * g);
        }

        private void Release(Voice v)
        {
            if (v.loop != null) { v.loop.voice = -1; v.loop.fade = 0f; }
            v.source.Stop();
            v.source.clip = null;
            v.def = null;
            v.owner = null;
            v.hasOwner = false;
            v.loop = null;
        }

        private int CountVoices(SoundDef def)
        {
            int n = 0;
            foreach (Voice v in voices) if (v.def == def) n++;
            return n;
        }

        private int CountBus(SoundBus bus)
        {
            int n = 0;
            foreach (Voice v in voices) if (v.Busy && v.def.bus == bus) n++;
            return n;
        }

        private Voice FreeVoice()
        {
            foreach (Voice v in voices) if (!v.Busy) return v;
            return null;
        }

        private Voice Oldest(System.Func<Voice, bool> match)
        {
            Voice best = null;
            foreach (Voice v in voices)
                if (v.Busy && match(v) && (best == null || v.startTime < best.startTime)) best = v;
            return best;
        }

        private Voice Lowest(System.Func<Voice, bool> match)
        {
            Voice best = null;
            foreach (Voice v in voices)
                if (v.Busy && match(v) && (best == null || v.score < best.score)) best = v;
            return best;
        }

        // ---------------------------------------------------------------- loops

        internal LoopHandle StartLoop(string id, Object owner)
        {
            SoundDef def = bank != null ? bank.Get(id) : null;
            if (def == null || def.clips == null || def.clips.Length == 0)
            {
                if (warned.Add(id)) Debug.LogWarning($"[Sound] No loop '{id}' in the bank.");
                return null;
            }
            var h = new LoopHandle(def, owner);
            if (listener != null) h.Position = listener.position;
            loops.Add(h);
            return h;
        }

        private readonly Dictionary<SoundDef, List<LoopHandle>> byDef = new Dictionary<SoundDef, List<LoopHandle>>();

        private void UpdateLoops(float dt)
        {
            Vector3 lp = listener != null ? listener.position : Vector3.zero;
            foreach (List<LoopHandle> list in byDef.Values) list.Clear();

            for (int i = loops.Count - 1; i >= 0; i--)
            {
                LoopHandle h = loops[i];
                if (h.IsStopped && h.voice < 0)
                {
                    h.removed = true;
                    loops.RemoveAt(i);
                    continue;
                }
                SoundDef def = h.Def;
                float d = def.spatial ? Vector3.Distance(h.CurrentPosition, lp) : 0f;
                bool inRange = !def.spatial || d <= def.maxDistance;
                h.listenerVolume = inRange && !h.IsStopped
                    ? def.volume * Mathf.Clamp01(h.Volume) * BusGain(def, def.spatial) * def.Attenuation(d)
                    : 0f;
                if (!byDef.TryGetValue(def, out List<LoopHandle> list)) byDef[def] = list = new List<LoopHandle>();
                list.Add(h);
            }

            foreach (KeyValuePair<SoundDef, List<LoopHandle>> pair in byDef)
            {
                List<LoopHandle> list = pair.Value;
                if (list.Count == 0) continue;
                list.Sort((a, b) => b.listenerVolume.CompareTo(a.listenerVolume));
                int real = 0;
                foreach (LoopHandle h in list)
                {
                    bool want = !h.IsStopped && h.listenerVolume >= AudibleThreshold && real < pair.Key.maxInstances;
                    if (want) real++;
                    UpdateLoop(h, want, dt);
                }
            }
        }

        private void UpdateLoop(LoopHandle h, bool want, float dt)
        {
            if (want && h.voice < 0)
            {
                Voice v = AcquireForLoop(h);
                if (v == null) return;
                if (!lastClip.TryGetValue(h.Def, out int last)) last = -1;
                AudioClip clip = h.Def.Pick(rng, ref last);
                lastClip[h.Def] = last;
                v.def = h.Def;
                v.owner = h.Owner;
                v.hasOwner = h.Owner != null;
                v.loop = h;
                v.startTime = Now;
                v.startFrame = CurrentFrame;
                v.baseVolume = h.Def.volume;
                v.basePitch = h.Def.pitch;
                v.score = (256 - h.Def.priority) * h.listenerVolume;
                h.voice = System.Array.IndexOf(voices, v);
                h.fade = 0f;
                Setup(v, clip, h.Def.spatial, h.CurrentPosition, true);
                if (clip != null && clip.length > 0.1f) v.source.time = (float)rng.NextDouble() * clip.length * 0.95f;
                v.source.Play();
            }
            if (h.voice < 0) return;

            Voice voice = voices[h.voice];
            float fadeTime = h.IsStopped ? h.stopFade : 0.2f;
            h.fade = Mathf.MoveTowards(h.fade, want ? 1f : 0f, dt / Mathf.Max(0.01f, fadeTime));
            if (!want && h.fade <= 0f)
            {
                Release(voice);
                return;
            }
            voice.source.transform.position = h.CurrentPosition;
            voice.source.pitch = h.Def.pitch * Mathf.Max(0.01f, h.Pitch);
            voice.score = (256 - h.Def.priority) * h.listenerVolume;
            ApplyVolume(voice);
        }

        private Voice AcquireForLoop(LoopHandle h)
        {
            float score = (256 - h.Def.priority) * h.listenerVolume;
            if (CountBus(h.Def.bus) >= BusCaps[(int)h.Def.bus])
            {
                Voice same = Lowest(v => v.loop == null && v.def.bus == h.Def.bus);
                if (same == null || same.score >= score) return null;
                Release(same);
                return same;
            }
            Voice free = FreeVoice();
            if (free != null) return free;
            Voice lowest = Lowest(v => v.loop == null);
            if (lowest == null || lowest.score >= score) return null;
            Release(lowest);
            return lowest;
        }

        // ---------------------------------------------------------------- frame

        private float nextAttach;

        private void Update()
        {
            // Observers that ride on game objects: a TrainAudio on every train.
            if (Time.unscaledTime < nextAttach) return;
            nextAttach = Time.unscaledTime + 1f;
            TrainAudio.AttachAll();
        }

        private void LateUpdate()
        {
            if (testClock) return;
            Tick(Time.unscaledDeltaTime);
        }

        private void Tick(float dt)
        {
            SoundVolumes.Tick(dt);
            if (listener != null) SoundListenerRig.Place(listener, rtsCamera);

            float now = Now;
            foreach (Voice v in voices)
            {
                if (!v.Busy || v.loop != null) continue;
                bool finished = v.source.clip == null ||
                                now - v.startTime > v.source.clip.length / Mathf.Max(0.05f, Mathf.Abs(v.source.pitch)) + 0.1f ||
                                (!testClock && !v.source.isPlaying && now - v.startTime > 0.05f);
                if (finished) Release(v);
                else ApplyVolume(v);
            }
            UpdateLoops(dt);
        }

        // ---------------------------------------------------------------- queries (tests and overlay)

        internal int LiveVoiceCount
        {
            get { int n = 0; foreach (Voice v in voices) if (v.Busy) n++; return n; }
        }

        internal int LiveVoiceCountOf(string id)
        {
            int n = 0;
            foreach (Voice v in voices) if (v.Busy && v.def.id == id) n++;
            return n;
        }

        internal int BusVoiceCount(SoundBus bus) => CountBus(bus);

        internal int RealLoopCount(string id)
        {
            int n = 0;
            foreach (LoopHandle h in loops) if (h.Def.id == id && h.voice >= 0) n++;
            return n;
        }

        internal int LoopCount => loops.Count;

        internal IReadOnlyList<SoundLogEntry> Log
        {
            get
            {
                var list = new List<SoundLogEntry>(logCount);
                for (int i = 0; i < logCount; i++) list.Add(log[(logStart + i) % LogSize]);
                return list;
            }
        }

        internal void ClearLog() { logStart = 0; logCount = 0; }

        /// <summary>The source volume of a loop's voice (0 when virtual).</summary>
        internal float LoopSourceVolume(LoopHandle h) => h != null && h.voice >= 0 ? voices[h.voice].source.volume : 0f;

        private void OnGUI()
        {
            if (!showVoices || voices == null) return;
            var lines = new System.Text.StringBuilder();
            Vector3 lp = listener != null ? listener.position : Vector3.zero;
            foreach (Voice v in voices)
            {
                if (!v.Busy) continue;
                float d = v.source.spatialBlend > 0.5f ? Vector3.Distance(v.source.transform.position, lp) : 0f;
                lines.AppendLine($"{v.def.id}{(v.loop != null ? " (loop)" : "")}  d {d:0}  v {v.source.volume:0.00}");
            }
            lines.AppendLine($"loops {loops.Count}, voices {LiveVoiceCount}/{PoolSize}");
            GUI.Label(new Rect(Screen.width - 330, 10, 320, Screen.height - 20), lines.ToString());
        }
    }
}
