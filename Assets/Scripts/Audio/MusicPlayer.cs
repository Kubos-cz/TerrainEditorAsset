using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Plays the main playlist (docs/SoundSystem.md section 9): shuffle without repeats, a random gap of silence
    /// between tracks (or an equal-power crossfade when the gap is 0), on the Music bus. Uses two AudioSources of
    /// its own, not the pool. Remembers the track and position in PlayerPrefs and resumes there. Added by the
    /// <see cref="SoundManager"/> to itself; does nothing when the playlist has no tracks.
    /// </summary>
    public class MusicPlayer : MonoBehaviour
    {
        public const string PlaylistId = "Playlist.Main";
        private const string KeyEnabled = "Sound.Music.Enabled", KeyIndex = "Sound.Music.LastIndex", KeyTime = "Sound.Music.LastTime";

        private enum Phase { Idle, Starting, Playing, Gap }

        private readonly AudioSource[] sources = new AudioSource[2];
        private readonly float[] fade = new float[2];
        private readonly float[] fadeTarget = new float[2];
        private readonly float[] fadeSpeed = { 1f, 1f };
        private readonly int[] trackOf = { -1, -1 };
        private int current;                      // index into sources of the track playing now
        private Playlist playlist;
        private Phase phase = Phase.Idle;
        private float timer;
        private float enabledFade = 1f;
        private bool musicEnabled = true;
        private readonly List<int> order = new List<int>();
        private readonly List<int> history = new List<int>();
        private int lastPlayed = -1;
        private bool crossfading;
        private float crossT;
        private float saveTimer;
        private readonly System.Random rng = new System.Random();

        /// <summary>Seconds after start before the first track (tests set it lower).</summary>
        internal float startDelay = 5f;

        public bool Shuffle
        {
            get => playlist != null && playlist.shuffle;
            set { if (playlist != null) playlist.shuffle = value; order.Clear(); }
        }
        public string CurrentTitle => Track(trackOf[current])?.title;
        public bool IsPlaying => sources[current] != null && sources[current].isPlaying;
        public bool Enabled => musicEnabled;
        public int CurrentIndex => trackOf[current];
        internal AudioSource Source(int i) => sources[i];
        internal float SourceVolume(int i) => sources[i] != null ? sources[i].volume : 0f;
        internal Playlist CurrentPlaylist => playlist;

        private void Awake()
        {
            for (int i = 0; i < 2; i++)
            {
                var go = new GameObject("Music " + (char)('A' + i));
                go.transform.SetParent(transform, false);
                var s = go.AddComponent<AudioSource>();
                s.playOnAwake = false;
                s.loop = false;
                s.spatialBlend = 0f;
                s.priority = 0;
                s.dopplerLevel = 0f;
                sources[i] = s;
            }
            musicEnabled = PlayerPrefs.GetInt(KeyEnabled, 1) != 0;
            enabledFade = musicEnabled ? 1f : 0f;
        }

        private void Start()
        {
            SoundBank bank = SoundManager.Instance != null ? SoundManager.Instance.Bank : null;
            if (playlist == null && bank != null) SetPlaylist(bank.GetPlaylist(PlaylistId), true);
        }

        /// <summary>Switches to a playlist; with resume, starts from the saved track and position.</summary>
        internal void SetPlaylist(Playlist p, bool resume)
        {
            StopSources();
            playlist = p;
            order.Clear();
            history.Clear();
            phase = Phase.Idle;
            if (p == null || p.tracks == null || p.tracks.Count == 0) return;
            phase = Phase.Starting;
            timer = startDelay;
            resumeIndex = -1;
            if (resume)
            {
                int i = PlayerPrefs.GetInt(KeyIndex, -1);
                if (i >= 0 && i < p.tracks.Count && p.tracks[i].clip != null)
                {
                    resumeIndex = i;
                    resumeTime = PlayerPrefs.GetFloat(KeyTime, 0f);
                }
            }
        }

        private int resumeIndex = -1;
        private float resumeTime;

        private Playlist.Track? Track(int i) =>
            playlist != null && i >= 0 && i < playlist.tracks.Count ? playlist.tracks[i] : (Playlist.Track?)null;

        // ---------------------------------------------------------------- API

        public void Play()
        {
            if (playlist == null || playlist.tracks.Count == 0) return;
            if (sources[current].clip != null && !sources[current].isPlaying) { sources[current].UnPause(); phase = Phase.Playing; return; }
            if (phase != Phase.Playing) StartTrack(NextIndex(), 0f, 1f, crossfade: false);
        }

        public void Pause()
        {
            foreach (AudioSource s in sources) s.Pause();
        }

        /// <summary>Crossfades into the next track now.</summary>
        public void Next()
        {
            if (playlist == null || playlist.tracks.Count == 0) return;
            StartTrack(NextIndex(), 0f, playlist.crossfadeSeconds, crossfade: true);
        }

        /// <summary>Crossfades into the track played before this one.</summary>
        public void Previous()
        {
            if (playlist == null || history.Count < 2) return;
            history.RemoveAt(history.Count - 1);
            int prev = history[history.Count - 1];
            history.RemoveAt(history.Count - 1);
            StartTrack(prev, 0f, playlist.crossfadeSeconds, crossfade: true);
        }

        /// <summary>Fades the music out (false) or in (true) and remembers the choice.</summary>
        public void SetEnabled(bool on)
        {
            musicEnabled = on;
            PlayerPrefs.SetInt(KeyEnabled, on ? 1 : 0);
            if (on && phase == Phase.Idle && playlist != null && playlist.tracks.Count > 0) { phase = Phase.Starting; timer = 0.5f; }
        }

        // ---------------------------------------------------------------- pure helpers (tested)

        /// <summary>A shuffled order of 0..n-1 that doesn't start with <paramref name="last"/> (when n > 1).</summary>
        internal static List<int> ShuffleOrder(int n, int last, System.Random rng)
        {
            var list = new List<int>(n);
            for (int i = 0; i < n; i++) list.Add(i);
            for (int i = n - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
            if (n > 1 && list[0] == last)
            {
                int j = 1 + rng.Next(n - 1);
                (list[0], list[j]) = (list[j], list[0]);
            }
            return list;
        }

        /// <summary>Equal-power crossfade at t in 0..1: (outgoing, incoming) volumes.</summary>
        internal static (float a, float b) EqualPower(float t)
        {
            t = Mathf.Clamp01(t);
            return (Mathf.Cos(t * Mathf.PI * 0.5f), Mathf.Sin(t * Mathf.PI * 0.5f));
        }

        internal static float PickGap(Vector2 range, System.Random rng)
        {
            float lo = Mathf.Min(range.x, range.y), hi = Mathf.Max(range.x, range.y);
            return lo + (float)rng.NextDouble() * (hi - lo);
        }

        // ---------------------------------------------------------------- playback

        private int NextIndex()
        {
            int n = playlist.tracks.Count;
            if (!playlist.shuffle) return (Mathf.Max(lastPlayed, -1) + 1) % n;
            if (order.Count == 0) order.AddRange(ShuffleOrder(n, lastPlayed, rng));
            int i = order[0];
            order.RemoveAt(0);
            return i;
        }

        private void StartTrack(int index, float at, float fadeIn, bool crossfade)
        {
            Playlist.Track? t = Track(index);
            if (t == null || t.Value.clip == null) return;
            int next = crossfade && sources[current].isPlaying ? 1 - current : current;
            AudioSource s = sources[next];
            s.Stop();
            s.clip = t.Value.clip;
            s.time = Mathf.Clamp(at, 0f, Mathf.Max(0f, t.Value.clip.length - 0.1f));
            s.Play();
            trackOf[next] = index;
            fade[next] = 0f;
            fadeTarget[next] = 1f;
            fadeSpeed[next] = 1f / Mathf.Max(0.05f, fadeIn);
            crossfading = next != current;
            crossT = 0f;
            if (crossfading) crossDuration = Mathf.Max(0.05f, fadeIn);
            current = next;
            lastPlayed = index;
            history.Add(index);
            phase = Phase.Playing;
        }

        private float crossDuration = 3f;
        private bool heldOff;

        private void StopSources()
        {
            for (int i = 0; i < 2; i++)
            {
                if (sources[i] != null) { sources[i].Stop(); sources[i].clip = null; }
                fade[i] = 0f;
                trackOf[i] = -1;
            }
            crossfading = false;
        }

        private void Update() => Tick(Time.unscaledDeltaTime);

        internal void Tick(float dt)
        {
            enabledFade = Mathf.MoveTowards(enabledFade, musicEnabled ? 1f : 0f, dt / 1f);
            if (playlist == null) { ApplyVolumes(); return; }
            // Switched off and faded out: hold the tracks where they are until switched on again.
            if (!musicEnabled && enabledFade <= 0f)
            {
                if (!heldOff) { heldOff = true; foreach (AudioSource src in sources) src.Pause(); }
                ApplyVolumes();
                return;
            }
            if (heldOff) { heldOff = false; foreach (AudioSource src in sources) if (src.clip != null) src.UnPause(); }

            switch (phase)
            {
                case Phase.Starting:
                    timer -= dt;
                    if (timer <= 0f && musicEnabled)
                    {
                        if (resumeIndex >= 0) { StartTrack(resumeIndex, resumeTime, 2f, false); resumeIndex = -1; }
                        else StartTrack(NextIndex(), 0f, 1f, false);
                    }
                    break;
                case Phase.Playing:
                    AudioSource s = sources[current];
                    float len = s.clip != null ? s.clip.length : 0f;
                    bool gapless = playlist.gapSeconds.y <= 0f;
                    if (gapless && !crossfading && len > 0f && s.time >= len - playlist.crossfadeSeconds)
                        StartTrack(NextIndex(), 0f, playlist.crossfadeSeconds, crossfade: true);
                    else if (!gapless && (s.clip == null || (!s.isPlaying && !AudioListener.pause) || s.time >= len - 0.02f))
                    {
                        s.Stop();
                        phase = Phase.Gap;
                        timer = PickGap(playlist.gapSeconds, rng);
                    }
                    break;
                case Phase.Gap:
                    timer -= dt;
                    if (timer <= 0f && musicEnabled) StartTrack(NextIndex(), 0f, 1f, false);
                    break;
            }

            if (crossfading)
            {
                crossT += dt / crossDuration;
                (float a, float b) = EqualPower(crossT);
                fade[1 - current] = a;
                fade[current] = b;
                if (crossT >= 1f)
                {
                    crossfading = false;
                    sources[1 - current].Stop();
                    trackOf[1 - current] = -1;
                    fade[current] = 1f;
                }
            }
            else
            {
                for (int i = 0; i < 2; i++) fade[i] = Mathf.MoveTowards(fade[i], i == current ? fadeTarget[i] : 0f, dt * fadeSpeed[i]);
            }
            ApplyVolumes();

            saveTimer += dt;
            if (saveTimer >= 5f) { saveTimer = 0f; Save(); }
        }

        private void ApplyVolumes()
        {
            float bus = SoundVolumes.Effective(SoundBus.Music) * enabledFade;
            for (int i = 0; i < 2; i++)
            {
                if (sources[i] == null) continue;
                Playlist.Track? t = Track(trackOf[i]);
                float gain = t != null ? Mathf.Pow(10f, t.Value.gainDb / 20f) : 1f;
                sources[i].volume = Mathf.Clamp01(bus * gain * fade[i]);
            }
        }

        internal void Save()
        {
            if (trackOf[current] < 0) return;
            PlayerPrefs.SetInt(KeyIndex, trackOf[current]);
            PlayerPrefs.SetFloat(KeyTime, sources[current].time);
        }

        private void OnApplicationQuit() => Save();
    }
}
