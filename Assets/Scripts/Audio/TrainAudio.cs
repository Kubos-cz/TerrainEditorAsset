using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// The sounds of one train, made by watching its public state each frame (docs/SoundSystem.md section 5):
    /// engine, rumble, rail-joint clacks, curve and brake squeal, air release at stops, the bell of US engines
    /// and coach doors. The horn is never played (decision). The <see cref="SoundManager"/> adds one to every
    /// train, so no prefab change is needed. It never changes the train.
    /// </summary>
    [DisallowMultipleComponent]
    public class TrainAudio : MonoBehaviour, IVehicleSoundSource
    {
        private static readonly List<TrainAudio> all = new List<TrainAudio>();
        private static readonly HashSet<TrainAudio> clackers = new HashSet<TrainAudio>();
        private static float nextRanking;

        // Play mode can start without a domain reload: clear the statics.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            all.Clear();
            clackers.Clear();
            nextRanking = 0f;
        }

        private TrainController train;
        private VehicleSoundProfile engineProfile;
        private EngineSoundDriver engine;
        private LoopHandle rumble, squeal, brakes, bell;
        private float lastSpeed, accel, speed01, load01;
        private bool crashedStop;

        private struct Wheel { public Vector2Int a, b; public float yaw; public bool init; }
        private readonly List<Wheel> wheels = new List<Wheel>();

        private bool moving;
        private float stoppedAt = -10f;
        private bool approaching;
        private float departBell;
        private TrainState lastState;

        // Exposed for the tests.
        public float Speed01 => speed01;
        public float Load01 => load01;
        public bool Running => train != null && train.EngineRunning && !train.IsCrashed && train.State != TrainState.NoPower;
        public Vector3 Position => train != null ? train.Engine.transform.position : transform.position;
        public EngineSoundDriver Engine => engine;
        public float RumbleVolume => rumble != null ? rumble.Volume : 0f;
        public float SquealVolume => squeal != null ? squeal.Volume : 0f;
        public float BrakeSquealVolume => brakes != null ? brakes.Volume : 0f;
        public float BellVolume => bell != null ? bell.Volume : 0f;
        public LoopHandle BellLoop => bell;
        public bool IsClacking => clackers.Contains(this);
        public TrainController Train => train;

        /// <summary>Adds a TrainAudio to every train without one (the manager calls it once a second).</summary>
        public static void AttachAll()
        {
            foreach (TrainController t in TrainController.All)
                if (t != null && t.GetComponent<TrainAudio>() == null) t.gameObject.AddComponent<TrainAudio>();
        }

        private void OnEnable() { all.Add(this); }

        private void OnDisable()
        {
            all.Remove(this);
            clackers.Remove(this);
            StopAll();
        }

        private void Start()
        {
            train = GetComponent<TrainController>();
            lastState = train != null ? train.State : TrainState.Driving;
        }

        private void StopAll()
        {
            engine?.Stop();
            engine = null;
            rumble?.Stop(0.3f); rumble = null;
            squeal?.Stop(0.3f); squeal = null;
            brakes?.Stop(0.2f); brakes = null;
            bell?.Stop(0.3f); bell = null;
        }

        private void LateUpdate()
        {
            if (train == null || SoundManager.Instance == null || train.Vehicles.Count == 0) return;
            float dt = Mathf.Max(1e-4f, Time.deltaTime);
            SoundBank bank = SoundManager.Instance.Bank;

            if (train.IsCrashed)
            {
                // The crash makes its own sounds.
                if (!crashedStop) { StopAll(); crashedStop = true; }
                return;
            }
            crashedStop = false;

            RollingStock lead = train.Engine;
            if (engine == null || engineProfile != SoundProfiles.For(lead, bank))
            {
                engine?.Stop();
                engineProfile = SoundProfiles.For(lead, bank);
                engine = new EngineSoundDriver(engineProfile, lead, lead.transform);
            }

            // 1-2. Speed, acceleration, load.
            float speed = Mathf.Abs(train.Speed);
            speed01 = train.MaxSpeed > 0f ? Mathf.Clamp01(speed / train.MaxSpeed) : 0f;
            float rawAccel = (speed - lastSpeed) / dt;
            accel += (rawAccel - accel) * (1f - Mathf.Exp(-dt / 0.3f));
            lastSpeed = speed;
            load01 = ComputeLoad(speed01);

            // 3. Engine.
            engine.Update(speed01, load01, Running, dt);

            // 4. Rumble on the middle vehicle.
            RollingStock middle = train.Vehicles[train.Vehicles.Count / 2];
            Loop(ref rumble, engineProfile != null ? engineProfile.rumble : "Train.Rumble", middle.transform,
                 speed01 < 0.03f ? 0f : 0.2f + 0.8f * speed01, 0.8f + 0.4f * speed01);

            // 5. Joint clacks, 6. curve squeal.
            RankClackers();
            Wheels(speed01, speed, dt, out float squealTarget, out Transform squealAt);
            float sv = squeal != null ? squeal.Volume : 0f;
            sv = squealTarget > sv ? squealTarget : Mathf.MoveTowards(sv, 0f, dt / 0.4f);
            Loop(ref squeal, "Train.Squeal", squealAt != null ? squealAt : lead.transform, sv, 1f);

            // 7. Brakes.
            bool braking = accel < -0.5f * train.Braking * 0.8f;
            float bt = braking && speed01 < 0.35f && speed > 0.05f ? 1f - speed01 / 0.35f : 0f;
            float bv = brakes != null ? brakes.Volume : 0f;
            Loop(ref brakes, engineProfile != null ? engineProfile.brakeSqueal : "Train.BrakeSqueal", lead.transform,
                 Mathf.MoveTowards(bv, bt, dt / 0.2f), 1f);

            // 8. Stopping and leaving.
            if (moving && speed < 0.01f) { moving = false; stoppedAt = Time.time; }
            if (!moving && speed > 0.05f)
            {
                moving = true;
                GameSound.Play(engineProfile != null ? engineProfile.brakeRelease : "Train.BrakeRelease", lead.transform.position, 1f, lead);
            }
            // Air release on every full stop (stations, signals, line ends, a stop by hand), not after a crash.
            if (!moving && stoppedAt > 0f && Time.time - stoppedAt < 2f && !train.IsCrashed &&
                train.State != TrainState.Crashing && train.State != TrainState.Derailed)
            {
                GameSound.Play(engineProfile != null ? engineProfile.airRelease : "Train.AirRelease", lead.transform.position, 1f, lead);
                stoppedAt = -10f;
            }

            // 9. Bell (US engines): while arriving and for 3 s after leaving a stop.
            TrainState state = train.State;
            if (state == TrainState.Driving && braking && speed01 < 0.3f && speed > 0.01f) approaching = true;
            if (speed < 0.01f || state != TrainState.Driving) approaching = false;
            if (lastState == TrainState.Dwelling && state == TrainState.Driving) departBell = 3f;
            departBell = Mathf.Max(0f, departBell - dt);
            if (engineProfile != null && !string.IsNullOrEmpty(engineProfile.bell))
                Loop(ref bell, engineProfile.bell, lead.transform, approaching || departBell > 0f ? 1f : 0f, 1f);

            // 10. Doors at coaches.
            if (state != lastState && (state == TrainState.Dwelling || lastState == TrainState.Dwelling))
            {
                foreach (RollingStock v in train.Vehicles)
                {
                    VehicleSoundProfile p = SoundProfiles.For(v, bank);
                    if (p != null && !string.IsNullOrEmpty(p.stopSound)) GameSound.Play(p.stopSound, v.transform.position, 1f, v);
                }
            }
            lastState = state;
        }

        /// <summary>How hard the engine works, 0..1 (later mass and power will change this).</summary>
        private float ComputeLoad(float s01)
        {
            if (!train.EngineRunning) return 0f;
            if (accel > 0.05f) return Mathf.Clamp01(0.5f + accel / Mathf.Max(0.01f, train.Acceleration) * 0.5f);
            if (Mathf.Abs(accel) <= 0.05f && s01 > 0.05f) return 0.4f;
            return 0f;
        }

        private void Loop(ref LoopHandle h, string id, Transform at, float volume, float pitch)
        {
            if (h == null && volume > 0.001f && !string.IsNullOrEmpty(id)) h = GameSound.StartLoop(id, this);
            if (h == null) return;
            h.Follow = at;
            h.Volume = volume;
            h.Pitch = pitch;
        }

        private void Wheels(float s01, float speed, float dt, out float squealTarget, out Transform squealAt)
        {
            squealTarget = 0f;
            squealAt = null;
            IReadOnlyList<RollingStock> vs = train.Vehicles;
            while (wheels.Count < vs.Count) wheels.Add(default);
            if (wheels.Count > vs.Count) wheels.RemoveRange(vs.Count, wheels.Count - vs.Count);
            bool clack = IsClacking && speed > 0.05f;
            float intensity = (0.3f + 0.7f * s01) * (s01 > 0.8f ? 0.5f : 1f);
            float bestRadius = float.MaxValue;
            for (int i = 0; i < vs.Count; i++)
            {
                RollingStock v = vs[i];
                Transform t = v.transform;
                Vector3 half = t.forward * (v.bogieSpacing * 0.5f);
                Vector3 pa = t.position + half, pb = t.position - half;
                var ta = new Vector2Int(Mathf.FloorToInt(pa.x), Mathf.FloorToInt(pa.z));
                var tb = new Vector2Int(Mathf.FloorToInt(pb.x), Mathf.FloorToInt(pb.z));
                Wheel w = wheels[i];
                float yaw = t.eulerAngles.y;
                if (w.init)
                {
                    if (clack && ta != w.a) GameSound.Play("Train.Clack", pa, intensity, v);
                    if (clack && tb != w.b) GameSound.Play("Train.Clack", pb, intensity, v);
                    float yawRate = Mathf.Abs(Mathf.DeltaAngle(w.yaw, yaw)) * Mathf.Deg2Rad / dt;
                    if (yawRate > 1e-3f)
                    {
                        float radius = speed / yawRate;
                        if (radius < bestRadius) { bestRadius = radius; squealAt = t; }
                    }
                }
                w.a = ta; w.b = tb; w.yaw = yaw; w.init = true;
                wheels[i] = w;
            }
            if (bestRadius < 3.5f && s01 > 0.3f) squealTarget = Mathf.Clamp01((s01 - 0.3f) / 0.5f);
        }

        /// <summary>Only the 3 moving trains nearest the listener make joint clacks (updated every 0.25 s).</summary>
        private static void RankClackers()
        {
            if (Time.unscaledTime < nextRanking) return;
            nextRanking = Time.unscaledTime + 0.25f;
            clackers.Clear();
            SoundManager m = SoundManager.Instance;
            if (m == null) return;
            Vector3 lp = m.Listener.position;
            var moving = new List<(float d, TrainAudio a)>();
            foreach (TrainAudio a in all)
                if (a.train != null && Mathf.Abs(a.train.Speed) > 0.05f && !a.train.IsCrashed)
                    moving.Add(((a.Position - lp).sqrMagnitude, a));
            moving.Sort((x, y) => x.d.CompareTo(y.d));
            for (int i = 0; i < moving.Count && i < 3; i++) clackers.Add(moving[i].a);
        }
    }
}
