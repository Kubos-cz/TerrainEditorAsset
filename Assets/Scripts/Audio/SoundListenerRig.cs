using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Places the audio listener near the RTS camera's focus point instead of on the camera, so effects sound as
    /// loud at the screen centre at every zoom (docs/SoundSystem.md section 2.4). Also gives the zoom gain: far
    /// views make effects quieter so the ambience takes over.
    /// </summary>
    public static class SoundListenerRig
    {
        /// <summary>Distance up to which effects are at full level.</summary>
        public const float FullGainDistance = 40f;
        public const float FarGain = 0.4f;

        /// <summary>Multiplies 3D effects voices: 1 up to 40 tiles of zoom, 0.4 at the camera's max distance.</summary>
        public static float ZoomGain { get; private set; } = 1f;

        /// <summary>Makes the "Listener" child with an AudioListener and a ListenerMeter.</summary>
        internal static Transform CreateListener(Transform parent, out ListenerMeter meter)
        {
            var go = new GameObject("Listener");
            go.transform.SetParent(parent, false);
            go.AddComponent<AudioListener>();
            meter = go.AddComponent<ListenerMeter>();
            return go.transform;
        }

        /// <summary>Disables (doesn't destroy) the main camera's AudioListener and returns it, or null.</summary>
        internal static AudioListener DisableCameraListener()
        {
            Camera cam = Camera.main;
            if (cam == null) return null;
            var l = cam.GetComponent<AudioListener>();
            if (l == null || !l.enabled) return null;
            l.enabled = false;
            return l;
        }

        /// <summary>Moves the listener for this frame and updates the zoom gain.</summary>
        internal static void Place(Transform listener, VoxelRTSCamera rts)
        {
            if (rts != null)
            {
                listener.position = Vector3.Lerp(rts.Focus, rts.transform.position, 0.25f);
                listener.rotation = Quaternion.Euler(0f, rts.Yaw, 0f);
                float max = Mathf.Max(FullGainDistance + 1f, rts.MaxDistance);
                ZoomGain = Mathf.Lerp(1f, FarGain, Mathf.InverseLerp(FullGainDistance, max, rts.Distance));
                return;
            }
            ZoomGain = 1f;
            if (!Application.isPlaying) return;
            Camera cam = Camera.main;
            if (cam != null)
            {
                listener.position = cam.transform.position;
                listener.rotation = cam.transform.rotation;
            }
        }

        /// <summary>The camera's distance as 0 (default zoom or closer) .. 1 (farthest), for ambience.</summary>
        public static float Zoom01(VoxelRTSCamera rts)
        {
            if (rts == null) return 0f;
            return Mathf.InverseLerp(FullGainDistance, Mathf.Max(FullGainDistance + 1f, rts.MaxDistance), rts.Distance);
        }
    }
}
