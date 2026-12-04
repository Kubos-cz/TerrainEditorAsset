using UnityEngine;

namespace TerrainEditor
{
    /// <summary>Runs <see cref="CrashAudio.Tick"/> each frame; added by the manager to itself.</summary>
    public class CrashAudioRunner : MonoBehaviour
    {
        private void LateUpdate() => CrashAudio.Tick(Time.deltaTime);
    }
}
