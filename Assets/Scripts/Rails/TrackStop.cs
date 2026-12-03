using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// A stop beside the track: a sign in an edge slot of a tile covered by track. The <see cref="RailNetwork"/>
    /// attaches it to the nearest track point on its own tile after every rebuild; a train halts there with its
    /// front bogie on that point. A stop whose track is gone is unattached and trains skip it.
    /// </summary>
    [ExecuteAlways] // registered in Edit mode too, so the self-test's stops attach
    [DisallowMultipleComponent]
    public class TrackStop : MonoBehaviour
    {
        [Tooltip("Name of the stop. Empty = \"Stop N\", numbered when it is first attached to a track.")]
        [SerializeField] private string stopName;
        [Tooltip("How long a train waits here, in seconds.")]
        [SerializeField, Min(0f)] private float dwellSeconds = 3f;

        /// <summary>Every enabled stop.</summary>
        public static readonly List<TrackStop> All = new List<TrackStop>();
        /// <summary>Goes up when a stop is enabled or disabled, so the network re-attaches the stops.</summary>
        internal static int RegistryVersion { get; private set; }

        private static int numbered;
        private int number;

        public string Name => !string.IsNullOrEmpty(stopName) ? stopName : number > 0 ? $"Stop {number}" : "Stop";
        public float DwellSeconds => dwellSeconds;

        /// <summary>Renames the stop (empty: "Stop N" again).</summary>
        public void Rename(string name) => stopName = string.IsNullOrWhiteSpace(name) ? null : name.Trim();

        /// <summary>Sets how long trains wait here.</summary>
        public void SetDwell(float seconds) => dwellSeconds = Mathf.Max(0f, seconds);
        /// <summary>Whether there is track at the stop.</summary>
        public bool Attached { get; private set; }
        /// <summary>Its tile and slot, for saving later: (world column x, z, slot).</summary>
        public Vector3Int StableKey { get; internal set; }
        /// <summary>The station it is a platform of, or null (docs/RailNetwork.md section 10).</summary>
        public TrackStation Station { get; internal set; }
        /// <summary>The track point of the stop while <see cref="Attached"/> (its Dir means nothing).</summary>
        public TrackPosition Position { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetNumbers() => numbered = 0;

        private void OnEnable()
        {
            if (!All.Contains(this)) All.Add(this);
            RegistryVersion++;
        }

        private void OnDisable()
        {
            All.Remove(this);
            Detach();
            RegistryVersion++;
        }

        internal void Attach(TrackPosition position)
        {
            if (number == 0) number = ++numbered;
            Attached = true;
            Position = position;
        }

        internal void Detach()
        {
            Attached = false;
            Position = default;
        }
    }
}
