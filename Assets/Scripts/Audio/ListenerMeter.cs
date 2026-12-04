using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Measures what the listener hears (RMS and peak of each audio block) so tests can check levels and clipping.
    /// The audio thread writes, the main thread reads; single floats need no lock.
    /// </summary>
    public class ListenerMeter : MonoBehaviour
    {
        public const int HistorySize = 600;

        private volatile float lastRms, lastPeak, maxPeak;
        private readonly float[] rmsHistory = new float[HistorySize];
        private volatile int historyIndex;

        public float LastRms => lastRms;
        public float LastPeak => lastPeak;
        public float MaxPeakSinceReset => maxPeak;

        /// <summary>The last blocks' RMS values, oldest first.</summary>
        public float[] RmsHistory
        {
            get
            {
                var copy = new float[HistorySize];
                int start = historyIndex;
                for (int i = 0; i < HistorySize; i++) copy[i] = rmsHistory[(start + i) % HistorySize];
                return copy;
            }
        }

        public void ResetStats()
        {
            maxPeak = 0f;
            lastPeak = 0f;
            lastRms = 0f;
            System.Array.Clear(rmsHistory, 0, HistorySize);
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (data == null || data.Length == 0) return;
            double sum = 0;
            float peak = 0f;
            for (int i = 0; i < data.Length; i++)
            {
                float s = data[i];
                sum += s * s;
                float a = s < 0f ? -s : s;
                if (a > peak) peak = a;
            }
            float rms = (float)System.Math.Sqrt(sum / data.Length);
            lastRms = rms;
            lastPeak = peak;
            if (peak > maxPeak) maxPeak = peak;
            int i2 = historyIndex;
            rmsHistory[i2] = rms;
            historyIndex = (i2 + 1) % HistorySize;
        }
    }
}
