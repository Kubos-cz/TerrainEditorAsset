using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Tools > Voxel Terrain > Create Sound Bank: writes Assets/Audio/Resources/SoundBank.asset and one
    /// Assets/Audio/Bank/SoundDef_&lt;id&gt;.asset per row of <see cref="SoundSpecs"/>, in place (existing assets are
    /// updated, not replaced, so references stay). Clips are found by file-name pattern under Assets/Audio.
    /// </summary>
    public static partial class SoundBankBuilder
    {
        public const string BankPath = "Assets/Audio/Resources/SoundBank.asset";
        public const string BankFolder = "Assets/Audio/Bank";

        [MenuItem("Tools/Voxel Terrain/Create Sound Bank")]
        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[SoundBank] Run it with Play mode stopped.");
                return;
            }
            EnsureFolder("Assets/Audio");
            EnsureFolder("Assets/Audio/Resources");
            EnsureFolder(BankFolder);

            SoundBank bank = AssetDatabase.LoadAssetAtPath<SoundBank>(BankPath);
            if (bank == null)
            {
                bank = ScriptableObject.CreateInstance<SoundBank>();
                AssetDatabase.CreateAsset(bank, BankPath);
            }

            List<(string name, AudioClip clip)> clips = AllClips();
            int created = 0;
            var empty = new List<string>();
            var ids = new HashSet<string>();
            var defs = new List<SoundDef>();
            foreach (SoundSpec spec in SoundSpecs.All)
            {
                ids.Add(spec.Id);
                string path = $"{BankFolder}/SoundDef_{spec.Id.Replace('.', '_')}.asset";
                SoundDef def = AssetDatabase.LoadAssetAtPath<SoundDef>(path);
                if (def == null)
                {
                    def = ScriptableObject.CreateInstance<SoundDef>();
                    AssetDatabase.CreateAsset(def, path);
                    created++;
                }
                Copy(spec, def, Match(clips, spec.Pattern));
                if (def.clips.Length == 0) empty.Add(spec.Id);
                EditorUtility.SetDirty(def);
                defs.Add(def);
            }
            foreach (SoundDef old in bank.sounds)
                if (old != null && !ids.Contains(old.id))
                    Debug.Log($"[SoundBank] '{old.id}' is no longer in the specs; removed from the bank (asset kept).");
            bank.sounds = defs;
            BuildExtras(bank, clips);
            bank.Rebuild();
            EditorUtility.SetDirty(bank);

            SetAudioManager();
            AssetDatabase.SaveAssets();
            Debug.Log($"[SoundBank] {defs.Count} sounds ({created} created), {empty.Count} with no clips: {string.Join(", ", empty)}");
        }

        /// <summary>Profiles and playlists (later phases fill this in).</summary>
        static partial void BuildExtras(SoundBank bank, List<(string name, AudioClip clip)> clips);

        private static void Copy(SoundSpec s, SoundDef d, AudioClip[] clips)
        {
            d.id = s.Id;
            d.clips = clips;
            d.volume = s.Volume;
            d.volumeJitter = s.VolumeJitter;
            d.pitch = s.Pitch;
            d.pitchJitter = s.PitchJitter;
            d.bus = s.Bus;
            d.spatial = s.Spatial;
            d.minDistance = s.Min;
            d.maxDistance = s.Max;
            d.rolloff = s.Rolloff;
            d.loop = s.Loop;
            d.priority = s.Priority;
            d.maxInstances = s.MaxInstances;
            d.stealOldest = s.Steal;
            d.minInterval = s.MinInterval;
            d.intensityToVolume = s.IntensityToVolume != null ? new AnimationCurve(s.IntensityToVolume.keys) : AnimationCurve.Linear(0f, 0f, 1f, 1f);
            d.intensityToPitch = s.IntensityToPitch != null ? new AnimationCurve(s.IntensityToPitch.keys) : AnimationCurve.Constant(0f, 1f, 1f);
            d.lowPassHz = s.LowPassHz;
            d.spread = s.Spread;
        }

        /// <summary>Folder of licensed recordings kept out of git; a clip here replaces the stand-in of the same name.</summary>
        internal const string LicensedFolder = "Assets/Audio/Licensed/";

        internal static List<(string name, AudioClip clip)> AllClips()
        {
            var byName = new Dictionary<string, (AudioClip clip, bool licensed)>();
            foreach (string guid in AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/Audio" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                if (clip == null) continue;
                string name = Path.GetFileNameWithoutExtension(path);
                bool licensed = path.Replace('\\', '/').StartsWith(LicensedFolder);
                if (byName.TryGetValue(name, out var have) && have.licensed && !licensed) continue;
                byName[name] = (clip, licensed);
            }
            return byName.Select(kv => (kv.Key, kv.Value.clip)).ToList();
        }

        /// <summary>Clips whose file name (without extension) matches the pattern, sorted by name.</summary>
        internal static AudioClip[] Match(List<(string name, AudioClip clip)> clips, string pattern)
        {
            var rx = new Regex("^" + Regex.Escape(pattern).Replace("\\*", ".*") + "$");
            return clips.Where(c => rx.IsMatch(c.name)).OrderBy(c => c.name, System.StringComparer.Ordinal)
                        .Select(c => c.clip).ToArray();
        }

        private static void SetAudioManager()
        {
            Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/AudioManager.asset");
            if (assets == null || assets.Length == 0) return;
            var so = new SerializedObject(assets[0]);
            bool changed = false;
            SerializedProperty voices = so.FindProperty("m_RealVoiceCount");
            if (voices != null && voices.intValue != 64) { voices.intValue = 64; changed = true; }
            SerializedProperty doppler = so.FindProperty("m_DopplerFactor");
            if (doppler != null && doppler.floatValue != 0f) { doppler.floatValue = 0f; changed = true; }
            if (changed)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssets();
                Debug.Log("[SoundBank] AudioManager: 64 real voices, Doppler 0.");
            }
        }

        internal static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
