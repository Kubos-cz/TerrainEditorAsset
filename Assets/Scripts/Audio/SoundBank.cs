using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// All sounds by id, plus the vehicle sound profiles and the music playlists. Lives at
    /// Assets/Audio/Resources/SoundBank.asset and is written by Tools > Voxel Terrain > Create Sound Bank.
    /// </summary>
    public class SoundBank : ScriptableObject
    {
        public const string ResourcePath = "SoundBank";

        public List<SoundDef> sounds = new List<SoundDef>();
        public List<VehicleSoundProfile> profiles = new List<VehicleSoundProfile>();
        public List<Playlist> playlists = new List<Playlist>();

        private Dictionary<string, SoundDef> map;

        /// <summary>The def with this id, or null.</summary>
        public SoundDef Get(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (map == null || map.Count != sounds.Count) Rebuild();
            return map.TryGetValue(id, out SoundDef d) ? d : null;
        }

        public bool Has(string id) => Get(id) != null;

        /// <summary>The playlist with this id, or null.</summary>
        public Playlist GetPlaylist(string id)
        {
            if (playlists == null) return null;
            foreach (Playlist p in playlists) if (p != null && p.id == id) return p;
            return null;
        }

        /// <summary>Forgets the id lookup (after the list changed).</summary>
        public void Rebuild()
        {
            map = new Dictionary<string, SoundDef>();
            foreach (SoundDef d in sounds)
                if (d != null && !string.IsNullOrEmpty(d.id)) map[d.id] = d;
        }

        private void OnEnable() { map = null; }
    }
}
