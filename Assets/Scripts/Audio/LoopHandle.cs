using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// A running loop that an emitter owns. Made only by <see cref="SoundManager.StartLoop"/> (through
    /// <see cref="GameSound.StartLoop"/>). The emitter sets Volume, Pitch and Position (or Follow) every frame; the
    /// manager decides whether it gets a real voice or stays virtual (silent, no source, state kept).
    /// </summary>
    public sealed class LoopHandle
    {
        /// <summary>0..1, multiplied with the def's volume and the bus.</summary>
        public float Volume = 1f;
        /// <summary>Multiplied with the def's pitch.</summary>
        public float Pitch = 1f;
        public Vector3 Position;
        /// <summary>If set, Position is read from it every frame.</summary>
        public Transform Follow;

        public SoundDef Def { get; }
        public Object Owner { get; }
        public bool IsVirtual => voice < 0;
        public bool IsStopped { get; private set; }

        // Manager state.
        internal int voice = -1;
        internal float fade;              // 0..1 fade of the real voice
        internal float stopFade = 0.2f;
        internal float listenerVolume;    // last estimate, used to rank handles
        internal bool removed;

        internal LoopHandle(SoundDef def, Object owner)
        {
            Def = def;
            Owner = owner;
        }

        /// <summary>Stops the loop, fading out over the given seconds. The handle can't be restarted.</summary>
        public void Stop(float fadeSeconds = 0.2f)
        {
            if (IsStopped) return;
            IsStopped = true;
            stopFade = Mathf.Max(0.01f, fadeSeconds);
        }

        internal Vector3 CurrentPosition => Follow != null ? Follow.position : Position;
    }
}
