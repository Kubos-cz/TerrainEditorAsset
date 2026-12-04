using UnityEngine;

namespace TerrainEditor
{
    /// <summary>What an engine sound driver needs from a vehicle (trains now, road vehicles later).</summary>
    public interface IVehicleSoundSource
    {
        float Speed01 { get; }
        float Load01 { get; }
        bool Running { get; }
        Vector3 Position { get; }
    }

    /// <summary>
    /// Turns speed and load into engine loops (docs/SoundSystem.md section 5.6). Diesel: notches that step up and
    /// down with a lag, three loops crossfaded by rpm. Electric: fan, whine (pitched by speed) and motor (by load).
    /// Works without a manager too (it then only computes the values, for tests).
    /// </summary>
    public sealed class EngineSoundDriver
    {
        public const int Layers = 3;

        private readonly VehicleSoundProfile profile;
        private readonly Object owner;
        private readonly Transform follow;
        private readonly LoopHandle[] loops = new LoopHandle[Layers];
        private readonly float[] volume = new float[Layers];
        private readonly float[] pitch = { 1f, 1f, 1f };
        private bool wasRunning, started, stopped;
        private float runFade;
        private float notchTimer;

        public float Rpm01 { get; private set; }
        public int Notch { get; private set; }
        public float Volume(int layer) => volume[layer];
        public float Pitch(int layer) => pitch[layer];
        public VehicleSoundProfile Profile => profile;
        public LoopHandle Loop(int layer) => loops[layer];

        public EngineSoundDriver(VehicleSoundProfile profile, Object owner, Transform follow)
        {
            this.profile = profile;
            this.owner = owner;
            this.follow = follow;
        }

        public void Update(float speed01, float load01, bool running, float dt)
        {
            if (profile == null || profile.model == EngineSoundModel.None || stopped) return;
            speed01 = Mathf.Clamp01(speed01);
            load01 = Mathf.Clamp01(load01);

            if (running != wasRunning)
            {
                if (follow != null) GameSound.Play(running ? profile.startUp : profile.shutDown, follow.position, 1f, owner);
                wasRunning = running;
            }
            runFade = Mathf.MoveTowards(runFade, running ? 1f : 0f, dt / (running ? Mathf.Max(0.05f, profile.startFade) : 0.5f));

            if (profile.model == EngineSoundModel.Diesel) UpdateDiesel(speed01, running ? load01 : 0f, dt);
            else UpdateElectric(speed01, load01);

            for (int i = 0; i < Layers; i++) volume[i] *= runFade;

            if (!started && runFade > 0f) StartLoops();
            for (int i = 0; i < Layers; i++)
            {
                if (loops[i] == null) continue;
                loops[i].Volume = volume[i];
                loops[i].Pitch = pitch[i];
            }
        }

        private void UpdateDiesel(float speed01, float load01, float dt)
        {
            int notches = Mathf.Max(1, profile.notches);
            int target = Mathf.RoundToInt(Mathf.Max(load01, speed01 * 0.6f) * notches);
            if (target == Notch) notchTimer = 0f;
            else
            {
                notchTimer += dt;
                float step = target > Notch ? profile.rpmRise : profile.rpmFall;
                while (notchTimer >= step && target != Notch)
                {
                    notchTimer -= step;
                    Notch += target > Notch ? 1 : -1;
                }
            }
            Rpm01 += (Notch / (float)notches - Rpm01) * (1f - Mathf.Exp(-dt / 0.3f));
            float r = Mathf.Clamp01(Rpm01);

            // Equal-power crossfades: idle full at 0, mid peaks at 0.5, heavy full at 1.
            float lowHalf = Mathf.Clamp01(r / 0.5f), highHalf = Mathf.Clamp01((r - 0.5f) / 0.5f);
            volume[0] = r <= 0.5f ? Mathf.Cos(lowHalf * Mathf.PI * 0.5f) : 0f;
            volume[1] = r <= 0.5f ? Mathf.Sin(lowHalf * Mathf.PI * 0.5f) : Mathf.Cos(highHalf * Mathf.PI * 0.5f);
            volume[2] = r > 0.5f ? Mathf.Sin(highHalf * Mathf.PI * 0.5f) : 0f;
            pitch[0] = Mathf.Lerp(profile.pitchLow, profile.pitchHigh, lowHalf);
            pitch[1] = Mathf.Lerp(profile.pitchLow, profile.pitchHigh, r);
            pitch[2] = Mathf.Lerp(profile.pitchLow, profile.pitchHigh, highHalf);
        }

        private void UpdateElectric(float speed01, float load01)
        {
            Rpm01 = speed01;
            volume[0] = 0.6f;
            pitch[0] = 1f;
            volume[1] = 0.2f + 0.8f * speed01;
            pitch[1] = 0.6f + 1.2f * speed01;
            volume[2] = load01;
            pitch[2] = 0.8f + 0.4f * speed01;
        }

        private void StartLoops()
        {
            started = true;
            string[] ids = { profile.idle, profile.mid, profile.heavy };
            for (int i = 0; i < Layers; i++)
            {
                if (string.IsNullOrEmpty(ids[i])) continue;
                loops[i] = GameSound.StartLoop(ids[i], owner);
                if (loops[i] != null) { loops[i].Follow = follow; loops[i].Volume = 0f; }
            }
        }

        /// <summary>Stops all its loops; the driver does nothing afterwards.</summary>
        public void Stop()
        {
            stopped = true;
            for (int i = 0; i < Layers; i++)
            {
                loops[i]?.Stop(0.3f);
                loops[i] = null;
                volume[i] = 0f;
            }
        }
    }
}
