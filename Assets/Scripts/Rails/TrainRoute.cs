using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// A way through the track graph found by the <see cref="RailRouter"/> (docs/RailNetwork.md section 5.2): the
    /// steps from the segment the train starts on to the one its goal is on.
    /// </summary>
    public sealed class TrainRoute
    {
        /// <summary>From the start segment to the goal segment, in travel order.</summary>
        public readonly List<TrackStep> Steps = new List<TrackStep>();
        /// <summary>Where on the last step the goal lies (its s).</summary>
        public float TargetS;
        /// <summary>Tiles from the start front to the goal.</summary>
        public float Length;
        /// <summary>What the router paid for it: length plus penalties.</summary>
        public float Cost;
        /// <summary>True when the route starts by reversing the train.</summary>
        public bool Reversed;
        /// <summary>Whether the train halts at the goal (false for a pass-through stop).</summary>
        public bool Halts = true;
        /// <summary>
        /// Waypoints passed on the way (a pass stop's line index and its distance from the start), in order.
        /// </summary>
        public readonly List<(int stopIndex, float distance)> Waypoints = new List<(int, float)>();

        /// <summary>The index of a step, or -1.</summary>
        public int IndexOf(Segment segment, int dir)
        {
            for (int i = 0; i < Steps.Count; i++)
                if (Steps[i].Segment == segment && Steps[i].Dir == dir) return i;
            return -1;
        }

        /// <summary>The step after <paramref name="index"/>, or a default step (no segment) past the end.</summary>
        public TrackStep NextAfter(int index) => index + 1 < Steps.Count && index >= -1 ? Steps[index + 1] : default;

        /// <summary>
        /// Tiles from a position on step <paramref name="index"/> to the goal, following the route; infinity if the
        /// position isn't on that step.
        /// </summary>
        public float DistanceFrom(TrackPosition pos, int index)
        {
            if (index < 0 || index >= Steps.Count || Steps[index].Segment != pos.Segment) return float.PositiveInfinity;
            TrackStep step = Steps[index];
            if (index == Steps.Count - 1) return Mathf.Max(0f, (TargetS - pos.S) * step.Dir);
            float d = step.Dir > 0 ? step.Segment.Length - pos.S : pos.S;
            for (int i = index + 1; i < Steps.Count - 1; i++) d += Steps[i].Segment.Length;
            TrackStep last = Steps[Steps.Count - 1];
            d += last.Dir > 0 ? TargetS : last.Segment.Length - TargetS;
            return d;
        }

        /// <summary>Whether every step's segment still exists.</summary>
        public bool IsValid
        {
            get
            {
                foreach (TrackStep s in Steps)
                    if (s.Segment == null || !s.Segment.IsValid) return false;
                return Steps.Count > 0;
            }
        }
    }
}
