using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// The occupied path (docs/RailNetwork.md section 4.3): the steps the train stands on, from the one under its
    /// rear bogie (with a little margin behind) to the one under its front, in travel order. Every vehicle position
    /// comes from it, never from walking the graph backwards, so cars stay on the branch they came from whatever the
    /// points behind the front are set to.
    /// </summary>
    public partial class TrainController
    {
        /// <summary>Tiles of track kept on the path behind the rear bogie (for the occupancy's clearance).</summary>
        private const float OccupiedMargin = 1f;

        private readonly List<TrackStep> occupied = new List<TrackStep>();
        private readonly List<TrackStep> enteredBuffer = new List<TrackStep>();

        /// <summary>The step of <see cref="Route"/> the front is on, or -1 (off the route, or none).</summary>
        public int RouteIndex => reversePending ? -1 : routeIndex;

        /// <summary>The steps the train stands on, rear to front, in travel order. The front is on the last one.</summary>
        public IReadOnlyList<TrackStep> Occupied => occupied;

        /// <summary>
        /// The point <paramref name="offset"/> tiles behind the front along the occupied path, heading backwards.
        /// <paramref name="reach"/> is how far it got (less where the path ends or its track is gone).
        /// </summary>
        public TrackPosition BehindFront(float offset, out float reach) => BehindFront(offset, out reach, out _);

        private TrackPosition BehindFront(float offset, out float reach, out int stepIndex)
        {
            TrackPosition pos = Front.Reversed;
            stepIndex = occupied.Count - 1;
            reach = 0f;
            if (!pos.IsValid) return pos;
            float left = Mathf.Max(0f, offset);
            for (int guard = 0; guard < 100000; guard++)
            {
                float remaining = pos.Dir > 0 ? pos.Segment.Length - pos.S : pos.S;
                if (left <= remaining)
                {
                    pos.S += pos.Dir * left;
                    reach = offset;
                    return pos;
                }
                left -= remaining;
                if (stepIndex <= 0 || !occupied[stepIndex - 1].Segment.IsValid)
                {
                    pos.S = pos.Dir > 0 ? pos.Segment.Length : 0f;
                    reach = offset - left;
                    return pos;
                }
                stepIndex--;
                TrackStep step = occupied[stepIndex];
                pos.Segment = step.Segment;
                pos.Dir = -step.Dir;
                pos.S = step.Dir > 0 ? step.Segment.Length : 0f;
            }
            return pos;
        }

        /// <summary>Starts the path afresh at the front and fills it backwards along the points as set.</summary>
        private void ResetOccupied()
        {
            occupied.Clear();
            if (!Front.IsValid) return;
            occupied.Add(new TrackStep(Front.Segment, Front.Dir));
            ExtendBehind(span + OccupiedMargin);
        }

        /// <summary>
        /// Makes the path reach <paramref name="needed"/> tiles behind the front, walking on backwards from its rear
        /// end along the points as set; returns how far it reaches.
        /// </summary>
        private float ExtendBehind(float needed)
        {
            BehindFront(needed, out float reach, out _);
            if (reach >= needed || occupied.Count == 0 || !occupied[0].Segment.IsValid) return reach;
            TrackStep first = occupied[0];
            var pos = new TrackPosition
            {
                Segment = first.Segment,
                Dir = -first.Dir,
                S = first.Dir > 0 ? 0f : first.Segment.Length,
            };
            enteredBuffer.Clear();
            int index = -1;
            Network.Advance(ref pos, needed - reach, false, null, ref index, enteredBuffer);
            foreach (TrackStep step in enteredBuffer) occupied.Insert(0, step.Reversed);
            BehindFront(needed, out reach, out _);
            return reach;
        }

        /// <summary>Drops the steps wholly further back than the rear bogie plus the margin.</summary>
        private void TrimOccupied()
        {
            if (occupied.Count < 2 || !Front.IsValid) return;
            float needed = span + OccupiedMargin;
            int i = occupied.Count - 1;
            float d = Front.Dir > 0 ? Front.S : Front.Segment.Length - Front.S;
            while (i > 0 && d < needed)
            {
                i--;
                d += occupied[i].Segment.Length;
            }
            if (i > 0) occupied.RemoveRange(0, i);
        }

        /// <summary>
        /// Moves the front on by <paramref name="distance"/> along the route (or the points as set), adding the
        /// steps it enters to the path. Returns the distance moved.
        /// </summary>
        private float AdvanceFront(float distance, bool wiredOnly, bool trim = true)
        {
            if (distance <= 0f || !Front.IsValid) return 0f;
            if (occupied.Count == 0 || occupied[occupied.Count - 1].Segment != Front.Segment) ResetOccupied();
            enteredBuffer.Clear();
            // A route that starts by reversing applies only after the reverse.
            TrainRoute following = reversePending ? null : route;
            float moved = Network.Advance(ref Front, distance, wiredOnly, following, ref routeIndex, enteredBuffer);
            foreach (TrackStep step in enteredBuffer)
            {
                occupied.Add(step);
                OnEnteredStep(step);
            }
            if (trim && enteredBuffer.Count > 0) TrimOccupied();
            return moved;
        }

        /// <summary>A train stepping onto a route of a switch sets its points to match (trailing moves run through).</summary>
        private void OnEnteredStep(TrackStep step)
        {
            if (step.Segment.Points < 0) return;
            if (!CanSetPoints(step.Segment.Instance)) return;
            Network.SetPointsFor(step.Segment);
        }

        /// <summary>The rear-most bogie becomes the front: the path is turned round and cut at the new front.</summary>
        private void ReversePath()
        {
            TrackPosition newFront = BehindFront(span, out _, out int index);
            var reversed = new List<TrackStep>(occupied.Count - index);
            for (int i = occupied.Count - 1; i >= index; i--) reversed.Add(occupied[i].Reversed);
            occupied.Clear();
            occupied.AddRange(reversed);
            Front = newFront;
            if (occupied.Count == 0 || occupied[occupied.Count - 1].Segment != Front.Segment) ResetOccupied();
            else ExtendBehind(span + OccupiedMargin);
        }

        /// <summary>Moves the front back along the path by <paramref name="distance"/> (the leading end closing up).</summary>
        private void PullFrontBack(float distance)
        {
            TrackPosition back = BehindFront(distance, out _, out int index);
            if (index < occupied.Count - 1) occupied.RemoveRange(index + 1, occupied.Count - index - 1);
            Front = back.Reversed;
        }
    }
}
