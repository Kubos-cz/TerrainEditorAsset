using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor
{
    public static partial class SoundBankBuilder
    {
        static partial void BuildExtras(SoundBank bank, List<(string name, AudioClip clip)> clips)
        {
            BuildProfiles(bank);
            BuildPlaylists(bank, clips);
        }

        private static void BuildProfiles(SoundBank bank)
        {
            var list = new List<VehicleSoundProfile>();
            foreach (ProfileSpec s in SoundSpecs.Profiles)
            {
                string path = $"{BankFolder}/Profile_{s.Name}.asset";
                var p = AssetDatabase.LoadAssetAtPath<VehicleSoundProfile>(path);
                if (p == null)
                {
                    p = ScriptableObject.CreateInstance<VehicleSoundProfile>();
                    AssetDatabase.CreateAsset(p, path);
                }
                p.model = s.Model;
                p.idle = s.Idle; p.mid = s.Mid; p.heavy = s.Heavy;
                p.startUp = s.Start; p.shutDown = s.Stop;
                p.horn = s.Horn; p.bell = s.Bell; p.stopSound = s.StopSound;
                p.pitchLow = s.PitchLow; p.pitchHigh = s.PitchHigh; p.startFade = s.StartFade;
                p.chuff = s.Chuff; p.chuffsAtFullSpeed = s.ChuffsAtFullSpeed;
                EditorUtility.SetDirty(p);
                list.Add(p);
            }
            bank.profiles = list;
        }

        private static void BuildPlaylists(SoundBank bank, List<(string name, AudioClip clip)> clips)
        {
            var list = new List<Playlist>();
            foreach (PlaylistSpec s in SoundSpecs.Playlists)
            {
                string path = $"{BankFolder}/Playlist_{s.Id.Replace('.', '_')}.asset";
                var p = AssetDatabase.LoadAssetAtPath<Playlist>(path);
                if (p == null)
                {
                    p = ScriptableObject.CreateInstance<Playlist>();
                    AssetDatabase.CreateAsset(p, path);
                }
                var gains = new Dictionary<AudioClip, float>();
                foreach (Playlist.Track t in p.tracks) if (t.clip != null) gains[t.clip] = t.gainDb;
                p.id = s.Id;
                p.shuffle = s.Shuffle;
                p.gapSeconds = s.Gap;
                p.crossfadeSeconds = s.Crossfade;
                p.tracks = new List<Playlist.Track>();
                foreach (AudioClip clip in Match(clips, s.Pattern))
                    p.tracks.Add(new Playlist.Track
                    {
                        clip = clip, title = Title(clip.name), gainDb = gains.TryGetValue(clip, out float g) ? g : 0f,
                    });
                EditorUtility.SetDirty(p);
                list.Add(p);
            }
            bank.playlists = list;
        }

        /// <summary>"Music_BluesHarp" becomes "Blues Harp".</summary>
        internal static string Title(string fileName)
        {
            string s = fileName.StartsWith("Music_") ? fileName.Substring(6) : fileName;
            return System.Text.RegularExpressions.Regex.Replace(s.Replace('_', ' '), "(?<=[a-z0-9])(?=[A-Z])", " ").Trim();
        }
    }
}
