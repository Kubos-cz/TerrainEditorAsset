using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>What a signal shows.</summary>
    public enum SignalAspect { Stop, Clear }

    /// <summary>
    /// A semaphore signal beside the track (docs/RailNetwork.md section 6.2), in an edge slot of a track tile like a
    /// stop. It governs one direction of travel: the trains it faces (its +Z points at them). The
    /// <see cref="RailNetwork"/> attaches it to the track on its own tile after every rebuild; its
    /// <see cref="Position"/>'s Dir is the governed direction and its point is the block boundary. A one-way signal
    /// may never be passed from behind: the router doesn't route through it the wrong way.
    /// <para>
    /// The model has a child <c>Arm</c> that pivots at the mast: horizontal for Stop, raised 45° for Clear, with
    /// <c>Lamp_Stop</c> (red) and <c>Lamp_Clear</c> (green) children shown by the aspect.
    /// </para>
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class TrackSignal : MonoBehaviour
    {
        public const string ArmName = "Arm";
        public const string StopLampName = "Lamp_Stop";
        public const string ClearLampName = "Lamp_Clear";
        /// <summary>Arm angle at Clear, degrees.</summary>
        public const float ClearAngle = 45f;
        /// <summary>Seconds the arm takes to move.</summary>
        public const float MoveSeconds = 0.6f;

        [Tooltip("A one-way signal: trains may never pass it from behind.")]
        [SerializeField] private bool oneWay;

        /// <summary>Every enabled signal.</summary>
        public static readonly List<TrackSignal> All = new List<TrackSignal>();
        /// <summary>Goes up when a signal is enabled or disabled, so the network re-attaches the signals.</summary>
        internal static int RegistryVersion { get; private set; }

        private static int numbered;
        private int number;

        private Transform arm;
        private GameObject stopLamp, clearLamp;
        private float angle, fromAngle, toAngle, moveTime = -1f;

        public bool OneWay => oneWay;
        public string Name => number > 0 ? $"Signal {number}" : "Signal";
        /// <summary>Whether there is plain track at the signal.</summary>
        public bool Attached { get; private set; }
        /// <summary>Why it isn't attached ("Needs track", "Not on a switch"), or null.</summary>
        public string Problem { get; private set; }
        /// <summary>The block boundary; Dir is the governed direction of travel. Valid while <see cref="Attached"/>.</summary>
        public TrackPosition Position { get; private set; }
        public SignalAspect Aspect { get; private set; }
        /// <summary>The train it was cleared for, or null.</summary>
        public TrainController HeldBy { get; private set; }
        /// <summary>The arm's angle now, degrees (0 = Stop, 45 = Clear).</summary>
        public float ArmAngle => angle;
        /// <summary>Whether the arm is moving.</summary>
        public bool Moving => moveTime >= 0f;
        /// <summary>Its tile and slot, for saving later: (world column x, z, slot).</summary>
        public Vector3Int StableKey { get; internal set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetNumbers() => numbered = 0;

        private void OnEnable()
        {
            if (!All.Contains(this)) All.Add(this);
            RegistryVersion++;
            FindParts();
            Pose(angle);
        }

        private void OnDisable()
        {
            All.Remove(this);
            Detach(null);
            RegistryVersion++;
        }

        private void FindParts()
        {
            if (arm == null) arm = transform.Find(ArmName);
            if (arm == null) return;
            if (stopLamp == null) stopLamp = arm.Find(StopLampName)?.gameObject;
            if (clearLamp == null) clearLamp = arm.Find(ClearLampName)?.gameObject;
        }

        internal void Attach(TrackPosition position)
        {
            if (number == 0) number = ++numbered;
            Attached = true;
            Problem = null;
            Position = position;
            // The arm reaches over the track: mirrored when the track is on the model's -X side (a signal turned
            // round with R, like a left-hand semaphore).
            FindParts();
            if (arm != null && position.IsValid)
            {
                bool mirror = transform.InverseTransformPoint(position.Position).x < 0f;
                arm.localScale = new Vector3(mirror ? -1f : 1f, 1f, 1f);
            }
        }

        /// <summary>Whether the arm is mirrored to reach over track on the model's -X side.</summary>
        public bool ArmMirrored => arm != null && arm.localScale.x < 0f;

        internal void Detach(string problem)
        {
            Attached = false;
            Problem = problem;
            Position = default;
            if (Aspect != SignalAspect.Stop) SetAspect(SignalAspect.Stop);
            HeldBy = null;
        }

        /// <summary>Shows Stop or Clear (held for <paramref name="train"/>); the arm moves over 0.6 s.</summary>
        public void SetAspect(SignalAspect aspect, TrainController train = null)
        {
            HeldBy = aspect == SignalAspect.Clear ? train : null;
            if (aspect == Aspect && moveTime < 0f) return;
            GameSound.Play(SoundIds.TrackSignalArm, transform.position);
            Aspect = aspect;
            fromAngle = angle;
            toAngle = aspect == SignalAspect.Clear ? ClearAngle : 0f;
            moveTime = 0f;
        }

        /// <summary>Moves the arm on by <paramref name="dt"/> seconds (Update does this in Play mode).</summary>
        public void AdvanceAnimation(float dt)
        {
            if (moveTime < 0f) return;
            moveTime += dt;
            float t = Mathf.Clamp01(moveTime / MoveSeconds);
            float eased = 1f - (1f - t) * (1f - t); // ease out
            Pose(Mathf.Lerp(fromAngle, toAngle, eased), t >= 0.5f);
            if (t >= 1f) moveTime = -1f;
        }

        private void Update()
        {
            if (Application.isPlaying) AdvanceAnimation(Time.deltaTime);
        }

        /// <summary>Puts the arm at an angle and shows the lamp of the aspect (or of the old one before halfway).</summary>
        private void Pose(float degrees, bool lampOfTarget = true)
        {
            angle = degrees;
            FindParts();
            if (arm != null) arm.localRotation = Quaternion.Euler(0f, 0f, degrees);
            SignalAspect shown = lampOfTarget ? Aspect : (Aspect == SignalAspect.Clear ? SignalAspect.Stop : SignalAspect.Clear);
            if (stopLamp != null) stopLamp.SetActive(shown == SignalAspect.Stop);
            if (clearLamp != null) clearLamp.SetActive(shown == SignalAspect.Clear);
        }
    }
}
