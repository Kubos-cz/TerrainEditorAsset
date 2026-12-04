using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    public static partial class SoundSelfTest
    {
        private static void RunMusicChecks()
        {
            Check("Shuffle covers every track before a repeat, never restarts with the last", TestShuffle);
            Check("Equal-power crossfade keeps the power", TestEqualPower);
            Check("Gaps stay inside their range", TestGaps);
            Check("Playlist titles from file names", () =>
                SoundBankBuilder.Title("Music_BluesHarp") == "Blues Harp" ? null : SoundBankBuilder.Title("Music_BluesHarp"));
        }

        private static string TestShuffle()
        {
            var rng = new System.Random(7);
            foreach (int n in new[] { 1, 2, 3, 7 })
            {
                int last = -1;
                for (int round = 0; round < 10; round++)
                {
                    List<int> order = MusicPlayer.ShuffleOrder(n, last, rng);
                    if (order.Count != n || new HashSet<int>(order).Count != n) return $"n {n}: not every track once";
                    if (n > 1 && order[0] == last) return $"n {n}: round {round} starts with the last track";
                    last = order[n - 1];
                }
            }
            return null;
        }

        private static string TestEqualPower()
        {
            for (int i = 0; i <= 100; i++)
            {
                (float a, float b) = MusicPlayer.EqualPower(i / 100f);
                float p = a * a + b * b;
                if (Mathf.Abs(p - 1f) > 0.02f) return $"power {p} at {i}%";
            }
            return null;
        }

        private static string TestGaps()
        {
            var rng = new System.Random(3);
            for (int i = 0; i < 1000; i++)
            {
                float g = MusicPlayer.PickGap(new Vector2(30f, 90f), rng);
                if (g < 30f || g > 90f) return $"gap {g}";
            }
            return null;
        }
    }
}
