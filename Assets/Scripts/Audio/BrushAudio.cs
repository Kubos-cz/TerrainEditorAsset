using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Brush sounds: a dirt (or water) one-shot for every step a stroke takes, and a soft rumble loop while a
    /// stroke runs, louder right after a step. Added next to each brush by <see cref="PlacementAudio"/>.
    /// </summary>
    public class BrushAudio : MonoBehaviour
    {
        internal VoxelTerrainBrush brush;
        private LoopHandle loop;
        private int lastSteps;
        private float lastStepTime = -10f;

        private void Update()
        {
            if (brush == null) return;
            if (brush.StrokeActive)
            {
                int steps = brush.StrokeSteps;
                Vector3 at = brush.StrokeCentre;
                if (loop == null || loop.IsStopped)
                {
                    loop = GameSound.StartLoop(SoundIds.BrushLoop, this);
                    lastSteps = 0;
                }
                if (steps != lastSteps)
                {
                    string id = brush.Mode == VoxelTerrainBrush.BrushMode.Water ? SoundIds.BrushWater
                              : steps > lastSteps ? SoundIds.BrushRaise : SoundIds.BrushLower;
                    GameSound.Play(id, at, 1f, this);
                    lastSteps = steps;
                    lastStepTime = Time.unscaledTime;
                }
                if (loop != null)
                {
                    loop.Position = at;
                    float since = Time.unscaledTime - lastStepTime;
                    loop.Volume = since < 0.4f ? 1f : Mathf.Lerp(1f, 0.3f, (since - 0.4f) / 0.6f);
                }
            }
            else if (loop != null)
            {
                loop.Stop(0.15f);
                loop = null;
            }
        }

        private void OnDisable()
        {
            loop?.Stop(0.15f);
            loop = null;
        }
    }
}
