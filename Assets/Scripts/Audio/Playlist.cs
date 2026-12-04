using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// A list of music tracks. Written by Create Sound Bank from the Music_* clips under Assets/Audio
    /// (Assets/Audio/Bank/Playlist_&lt;id&gt;.asset). A track's gain is kept when the bank is rebuilt.
    /// </summary>
    public class Playlist : ScriptableObject
    {
        [System.Serializable]
        public struct Track
        {
            public AudioClip clip;
            public string title;
            [Tooltip("Loudness correction in dB (set by ear when the file wasn't levelled).")]
            public float gainDb;
        }

        public string id = "Playlist.Main";
        public List<Track> tracks = new List<Track>();
        public bool shuffle = true;
        [Tooltip("Silence between tracks, random in this range (seconds). 0 0 = crossfade instead.")]
        public Vector2 gapSeconds = new Vector2(30f, 90f);
        public float crossfadeSeconds = 3f;
    }
}
