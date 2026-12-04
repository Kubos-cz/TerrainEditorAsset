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
    /// Steam: a hiss while standing, a running wash with speed, and a chuff one-shot fired at a rate that follows the
    /// speed (4 per driver turn), louder under load. Works without a manager too (it then only computes the values,
    /// for tests).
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
        private float chuffPhase;

        public float Rpm01 { get; private set; }
        public int Notch { get; private set; }
        public float Volume(int layer) => volume[layer];
        public float Pitch(int layer) => pitch[layer];
        public VehicleSoundProfile Profile => profile;
        public LoopHandle Loop(int layer) => loops[layer];
        /// <summary>Steam: chuffs fired so far, and the strength (0..1) of the last one.</summary>
        public int Chuffs { get; private set; }
        public float LastChuff { get; private set; }
        /// <summary>Steam: chuffs per second now.</summary>
        public float ChuffRate { get; private set; }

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
            else if (profile.model == EngineSoundModel.Steam) UpdateSteam(speed01, running ? load01 : 0f, dt);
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

        private void UpdateSteam(float speed01, float load01, float dt)
        {
            Rpm01 = speed01;
            // Hiss: full while standing, under the chuffs once moving. Running wash: rises with speed.
            volume[0] = Mathf.Lerp(0.8f, 0.35f, Mathf.Clamp01(speed01 / 0.3f));
            pitch[0] = 1f;
            volume[1] = speed01 < 0.01f ? 0f : 0.15f + 0.6f * speed01;
            pitch[1] = 0.85f + 0.3f * speed01;
            volume[2] = 0f;

            // Chuffs: one per quarter turn of the drivers. With steam shut off (no load) they fall to a soft puff.
            ChuffRate = runFade > 0.5f ? Mathf.Max(0f, profile.chuffsAtFullSpeed) * speed01 : 0f;
            if (ChuffRate <= 0.05f) { chuffPhase = 1f; return; } // the first chuff comes as soon as it moves
            chuffPhase += ChuffRate * dt;
            if (chuffPhase < 1f) return;
            chuffPhase -= Mathf.Floor(chuffPhase);
            Chuffs++;
            LastChuff = (0.3f + 0.7f * load01) * runFade;
            if (follow != null && !string.IsNullOrEmpty(profile.chuff))
                GameSound.Play(profile.chuff, follow.position, LastChuff, owner);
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
