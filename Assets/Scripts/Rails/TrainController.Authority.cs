using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Movement authority (docs/RailNetwork.md sections 6.4-6.6): the train registers the track it stands on, and at
    /// each signal for its direction asks for the whole stretch to the next safe point (the next signal, its target
    /// stop or an open end) in one go. Cleared, it reserves the stretch and the signal shows Clear; otherwise it
    /// waits before the signal. Away from signals trains still pass through each other.
    /// </summary>
    public partial class TrainController
    {
        /// <summary>The front bogie stops this far before a signal at Stop, in tiles.</summary>
        public const float SignalMargin = 0.75f;
        /// <summary>Seconds between requests while a train waits at a signal.</summary>
        public const float AskInterval = 0.25f;
        /// <summary>Seconds at a signal before the train looks for another way and shows the warning.</summary>
        public const float BlockedWarningSeconds = 20f;
        /// <summary>Seconds between re-plans while blocked.</summary>
        public const float BlockedReplanSeconds = 10f;
        private const float ApproachExtra = 1.5f;
        private const float MaxStretch = 10000f;

        /// <summary>A stretch reserved at a signal, with which of its spans the train has reached.</summary>
        private sealed class Stretch
        {
            public TrackSignal Signal;
            public bool Passed;
            public readonly List<ReserveSpan> Spans = new List<ReserveSpan>();
            public readonly List<bool> Entered = new List<bool>();
        }

        private struct AheadStep
        {
            public TrackStep Step;
            /// <summary>The stretch of the step ahead: from (nearest the train) to, in its s.</summary>
            public float From, To;
            /// <summary>Distance from the front to From.</summary>
            public float Start;
            public float Length => Mathf.Abs(To - From);
        }

        private readonly List<Stretch> stretches = new List<Stretch>();
        private readonly List<ReserveSpan> occupancyBuffer = new List<ReserveSpan>();
        private readonly List<AheadStep> aheadBuffer = new List<AheadStep>();
        private TrackSignal signalAhead;
        private float signalDistance = float.PositiveInfinity;
        private float askTimer, waitTime, replanTimer;

        /// <summary>The train in the way while waiting at a signal, or null.</summary>
        public TrainController BlockedBy { get; private set; }
        /// <summary>Set by the network's deadlock check: this train waits in a cycle of trains waiting on each other.</summary>
        public bool InDeadlock { get; internal set; }
        /// <summary>
        /// True when the train in the way (<see cref="BlockedBy"/>) is ahead going the same way on the stretch asked for,
        /// so it could be followed; false when it is head-on or elsewhere.
        /// </summary>
        public bool FollowingBlocker { get; private set; }
        /// <summary>Set by the network: this train waits in a ring of same-way trains, which are released together.</summary>
        public bool ReleaseInRing { get; internal set; }
        /// <summary>The train this one was released to follow (it keeps a safe distance behind it), or null.</summary>
        public TrainController Following => followTrain;
        /// <summary>Tiles kept between the front bogie and the end of the followed train's occupancy.</summary>
        public const float FollowGap = 0.5f;

        private TrainController followTrain;
        private float followRoom = float.PositiveInfinity;
        private readonly Dictionary<Segment, int> stretchDirs = new Dictionary<Segment, int>();

        /// <summary>The signal the train is heading for (not cleared for it), or null.</summary>
        public TrackSignal SignalAhead => signalAhead;
        /// <summary>Seconds waited at the current signal.</summary>
        public float SignalWait => waitTime;
        /// <summary>True when waiting at a signal has become a warning (a deadlock, or 20 s).</summary>
        public bool SignalWarning =>
            State == TrainState.WaitingAtSignal && (InDeadlock || waitTime > BlockedWarningSeconds);

        /// <summary>Tiles from the front to where it must stop for the signal ahead (infinity if none).</summary>
        private float SignalRoom =>
            signalAhead != null ? signalDistance - SignalMargin : float.PositiveInfinity;

        #region Looking ahead

        /// <summary>
        /// The track ahead of the front, along the route (while not about to reverse) and then the points as set, up
        /// to <paramref name="max"/> tiles, into <paramref name="result"/>.
        /// </summary>
        private void WalkAhead(float max, List<AheadStep> result)
        {
            result.Clear();
            if (!Front.IsValid) return;
            var step = new TrackStep(Front.Segment, Front.Dir);
            float from = Front.S, start = 0f;
            int index = route != null && !reversePending ? routeIndex : -1;
            for (int guard = 0; guard < 100000; guard++)
            {
                float to = step.Dir > 0 ? step.Segment.Length : 0f;
                var a = new AheadStep { Step = step, From = from, To = to, Start = start };
                result.Add(a);
                start += a.Length;
                if (start > max) return;

                TrackStep next = default;
                if (index >= 0 && index + 1 < route.Steps.Count)
                {
                    next = route.Steps[++index];
                }
                else
                {
                    index = -1;
                    if (!Network.TryGetNext(step.Segment, step.ExitEnd, out SegmentEnd e)) return;
                    next = new TrackStep(e.Segment, e.End == 0 ? 1 : -1);
                }
                if (next.Segment == null || !next.Segment.IsValid) return;
                if (NeedsWires && !next.Segment.Electrified) return;
                step = next;
                from = step.Dir > 0 ? 0f : step.Segment.Length;
            }
        }

        /// <summary>The first signal ahead for the train's direction that isn't cleared for it, within a distance.</summary>
        private TrackSignal FindSignalAhead(float max, out float distance)
        {
            WalkAhead(max, aheadBuffer);
            foreach (AheadStep a in aheadBuffer)
            {
                TrackSignal best = null;
                float bestAt = float.PositiveInfinity;
                foreach (TrackSignal signal in Network.SignalsOn(a.Step.Segment))
                {
                    if (signal == null || !signal.Attached || signal.Position.Dir != a.Step.Dir) continue;
                    if (signal.HeldBy == this && signal.Aspect == SignalAspect.Clear) continue;
                    float along = (signal.Position.S - a.From) * a.Step.Dir;
                    if (along < -1e-3f) continue; // behind the front
                    float at = a.Start + Mathf.Max(0f, along);
                    if (at < bestAt) { bestAt = at; best = signal; }
                }
                if (best != null && bestAt <= max)
                {
                    distance = bestAt;
                    return best;
                }
            }
            distance = float.PositiveInfinity;
            return null;
        }

        /// <summary>
        /// The stretch from a signal's boundary (<paramref name="boundary"/> tiles ahead) to the next safe point: the
        /// next signal for this direction, the halting target, or an open end.
        /// </summary>
        private List<ReserveSpan> StretchFrom(TrackSignal signal, float boundary)
        {
            var spans = new List<ReserveSpan>();
            float end = hasTarget && !reversePending ? distanceToTarget : float.PositiveInfinity;
            WalkAhead(boundary + MaxStretch, aheadBuffer);
            foreach (AheadStep a in aheadBuffer)
            {
                float stepEnd = a.Start + a.Length;
                if (stepEnd < boundary) continue;
                float lo = Mathf.Max(boundary, a.Start); // distances from the front
                // The next signal for this direction past the boundary ends the stretch.
                foreach (TrackSignal other in Network.SignalsOn(a.Step.Segment))
                {
                    if (other == null || !other.Attached || other.Position.Dir != a.Step.Dir) continue;
                    float at = a.Start + (other.Position.S - a.From) * a.Step.Dir;
                    if (at > boundary + 1e-3f && at >= a.Start - 1e-3f && at < end) end = at;
                }
                float hi = Mathf.Min(stepEnd, end);
                if (hi > lo)
                    spans.Add(new ReserveSpan(a.Step.Segment, a.From + (lo - a.Start) * a.Step.Dir,
                                              a.From + (hi - a.Start) * a.Step.Dir));
                if (stepEnd >= end) break;
            }
            return spans;
        }

        #endregion

        #region Each tick

        /// <summary>Registers the track the train stands on with the network (rear - clearance to front + clearance).</summary>
        private void UpdateOccupancy(float extra = 0f, bool force = false)
        {
            if (Network == null || State == TrainState.Derailed || (IsCrashed && !force) || !Front.IsValid) return; // keeps what it had
            occupancyBuffer.Clear();
            float left = span + RailNetwork.Clearance + extra;
            float s = Front.S;
            for (int i = occupied.Count - 1; i >= 0 && left > 0f; i--)
            {
                TrackStep step = occupied[i];
                if (!step.Segment.IsValid) break;
                if (i < occupied.Count - 1) s = step.Dir > 0 ? step.Segment.Length : 0f;
                float entry = step.Dir > 0 ? 0f : step.Segment.Length;
                float take = Mathf.Min(left, Mathf.Abs(s - entry));
                occupancyBuffer.Add(new ReserveSpan(step.Segment, s, s - step.Dir * take));
                left -= take;
            }
            WalkAhead(RailNetwork.Clearance, aheadBuffer);
            foreach (AheadStep a in aheadBuffer)
            {
                float take = Mathf.Min(a.Length, RailNetwork.Clearance - a.Start);
                if (take <= 0f) break;
                occupancyBuffer.Add(new ReserveSpan(a.Step.Segment, a.From, a.From + a.Step.Dir * take));
            }
            Network.SetOccupancy(this, occupancyBuffer);
            if (!Network.Accidents) return;
            BodySpans(bodyBuffer);
            Network.SetBody(this, bodyBuffer);
        }

        /// <summary>
        /// Before moving: drops passed signals to Stop, frees reserved track the train has left, finds the signal ahead
        /// and, near it, asks for the stretch beyond (4 times a second while refused).
        /// </summary>
        private void UpdateAuthority(float dt)
        {
            ReleaseBehind();
            UpdateFollowing();
            float lookahead = Speed * Speed / (2f * braking) + ApproachExtra + SignalMargin + 0.5f;
            signalAhead = FindSignalAhead(Mathf.Max(lookahead, 4f), out signalDistance);
            if (signalAhead == null)
            {
                BlockedBy = null;
                waitTime = 0f;
                if (State == TrainState.WaitingAtSignal) State = TrainState.Driving;
                return;
            }
            if (!EngineRunning) return; // keeps what it holds and asks for nothing

            float approach = Speed * Speed / (2f * braking) + ApproachExtra + SignalMargin;
            if (signalDistance > approach) return;
            // A halting target before the signal: it stops there anyway, and asks after leaving it.
            if (hasTarget && !reversePending && distanceToTarget <= signalDistance) return;
            askTimer -= dt;
            if (askTimer > 0f) return;
            askTimer = AskInterval;

            List<ReserveSpan> spans = StretchFrom(signalAhead, signalDistance);
            stretchDirs.Clear();
            foreach (AheadStep a in aheadBuffer) stretchDirs[a.Step.Segment] = a.Step.Dir;
            // Released in a ring: the train ahead (the one this train waits for) doesn't count; this one follows it.
            TrainController ignore = ReleaseInRing && FollowingBlocker ? BlockedBy : null;
            if (Network.TryReserve(this, spans, out TrainController blocker, ignore))
            {
                if (ignore != null) followTrain = ignore;
                ReleaseInRing = false;
                var stretch = new Stretch { Signal = signalAhead };
                foreach (ReserveSpan s in spans)
                {
                    stretch.Spans.Add(s);
                    stretch.Entered.Add(false);
                }
                stretches.Add(stretch);
                signalAhead.SetAspect(SignalAspect.Clear, this);
                BlockedBy = null;
                waitTime = 0f;
                askTimer = 0f;
                if (State == TrainState.WaitingAtSignal) State = TrainState.Driving;
                // The next signal, if any, limits it from now on.
                signalAhead = FindSignalAhead(Mathf.Max(lookahead, 4f), out signalDistance);
            }
            else
            {
                BlockedBy = blocker;
                FollowingBlocker = IsAheadSameWay(blocker);
            }
        }

        /// <summary>
        /// Whether another train stands on the stretch asked for going the same way as this one would (it can be
        /// followed), and nowhere on it the other way (head-on).
        /// </summary>
        private bool IsAheadSameWay(TrainController other)
        {
            if (other == null) return false;
            bool same = false;
            foreach (TrackStep step in other.Occupied)
            {
                if (!stretchDirs.TryGetValue(step.Segment, out int dir)) continue;
                if (dir != step.Dir) return false;
                same = true;
            }
            return same;
        }

        /// <summary>
        /// While following a released train: the room up to <see cref="FollowGap"/> short of its occupancy, found along
        /// the track ahead. When it is no longer ahead within reach, following ends.
        /// </summary>
        private void UpdateFollowing()
        {
            followRoom = float.PositiveInfinity;
            if (followTrain == null) return;
            if (!followTrain.isActiveAndEnabled && !TrainController.All.Contains(followTrain)) { followTrain = null; return; }
            IReadOnlyList<ReserveSpan> theirs = Network.OccupancyOf(followTrain);
            WalkAhead(Speed * Speed / (2f * braking) + 30f, aheadBuffer);
            foreach (AheadStep a in aheadBuffer)
                foreach (ReserveSpan span in theirs)
                {
                    if (span.Segment != a.Step.Segment) continue;
                    float near = a.Step.Dir > 0 ? span.Lo : span.Hi, far = a.Step.Dir > 0 ? span.Hi : span.Lo;
                    if ((far - a.From) * a.Step.Dir < 0f) continue; // behind the front
                    float along = (near - a.From) * a.Step.Dir;
                    followRoom = Mathf.Min(followRoom, Mathf.Max(0f, a.Start + Mathf.Max(0f, along) - FollowGap));
                }
            if (float.IsPositiveInfinity(followRoom)) followTrain = null; // gone on ahead
        }

        /// <summary>
        /// Signals whose boundary the front has passed go back to Stop; reserved spans the train has been on and has
        /// now left (rear plus clearance) are freed.
        /// </summary>
        private void ReleaseBehind()
        {
            IReadOnlyList<ReserveSpan> mine = Network.OccupancyOf(this);
            for (int k = stretches.Count - 1; k >= 0; k--)
            {
                Stretch stretch = stretches[k];
                if (!stretch.Passed && FrontHasPassed(stretch.Signal))
                {
                    stretch.Passed = true;
                    if (stretch.Signal != null && stretch.Signal.HeldBy == this) stretch.Signal.SetAspect(SignalAspect.Stop);
                }
                for (int i = stretch.Spans.Count - 1; i >= 0; i--)
                {
                    ReserveSpan s = stretch.Spans[i];
                    bool under = false;
                    foreach (ReserveSpan o in mine) under |= s.Overlaps(o);
                    if (under)
                    {
                        stretch.Entered[i] = true;
                        continue;
                    }
                    // Left behind, or skipped (a later span is already reached).
                    bool skipped = false;
                    for (int j = i + 1; j < stretch.Entered.Count && !skipped; j++) skipped = stretch.Entered[j];
                    if (!stretch.Entered[i] && !skipped) continue;
                    Network.Release(this, s.Segment, s.Lo, s.Hi);
                    stretch.Spans.RemoveAt(i);
                    stretch.Entered.RemoveAt(i);
                }
                if (stretch.Spans.Count == 0 && stretch.Passed) stretches.RemoveAt(k);
            }
        }

        /// <summary>Whether the front is past a signal's boundary (its segment is on the occupied path, behind the front).</summary>
        private bool FrontHasPassed(TrackSignal signal)
        {
            if (signal == null || !signal.Attached) return true;
            TrackPosition at = signal.Position;
            for (int i = occupied.Count - 1; i >= 0; i--)
            {
                TrackStep step = occupied[i];
                if (step.Segment != at.Segment || step.Dir != at.Dir) continue;
                if (i < occupied.Count - 1) return true;
                return (Front.S - at.S) * Front.Dir > 0f;
            }
            return false;
        }

        /// <summary>
        /// Frees the reservation ahead of the front (on reversing and re-planning): every stretch whose signal the
        /// front hasn't passed, with the signal back to Stop. With <paramref name="all"/>, also the spans not yet
        /// reached of stretches it is in (reversing).
        /// </summary>
        private void ReleaseAhead(bool all)
        {
            if (Network == null) return;
            for (int k = stretches.Count - 1; k >= 0; k--)
            {
                Stretch stretch = stretches[k];
                if (!stretch.Passed && FrontHasPassed(stretch.Signal)) stretch.Passed = true;
                if (stretch.Passed && !all) continue;
                for (int i = stretch.Spans.Count - 1; i >= 0; i--)
                {
                    if (stretch.Entered[i]) continue;
                    ReserveSpan s = stretch.Spans[i];
                    Network.Release(this, s.Segment, s.Lo, s.Hi);
                    stretch.Spans.RemoveAt(i);
                    stretch.Entered.RemoveAt(i);
                }
                if (!stretch.Passed && stretch.Signal != null && stretch.Signal.HeldBy == this)
                    stretch.Signal.SetAspect(SignalAspect.Stop);
                if (stretch.Spans.Count == 0 || !stretch.Passed) stretches.RemoveAt(k);
            }
            signalAhead = null;
            signalDistance = float.PositiveInfinity;
            askTimer = 0f;
            if (all) followTrain = null; // reversing: no longer behind it
        }

        /// <summary>Frees everything the train holds on the network: its reservation and occupancy (when deleting it).</summary>
        public void ReleaseTrack() => ForgetAuthority();

        /// <summary>Drops everything the train holds (it is being removed).</summary>
        private void ForgetAuthority()
        {
            foreach (Stretch stretch in stretches)
                if (stretch.Signal != null && stretch.Signal.HeldBy == this) stretch.Signal.SetAspect(SignalAspect.Stop);
            stretches.Clear();
            if (Network != null) Network.Forget(this);
        }

        /// <summary>
        /// While waiting at a signal: after 20 s, or at once in a deadlock, and then every 10 s, look for a route that
        /// avoids the track the blocking train holds (docs/RailNetwork.md section 6.6).
        /// </summary>
        private void WhileBlocked(float dt)
        {
            waitTime += dt;
            replanTimer -= dt;
            if (!(InDeadlock || waitTime > BlockedWarningSeconds) || replanTimer > 0f) return;
            replanTimer = BlockedReplanSeconds;
            if (route == null || targetStop == null || BlockedBy == null) return;

            var forbidden = new HashSet<Segment>();
            Network.HeldSegments(BlockedBy, forbidden);
            forbidden.Remove(Front.Segment);
            var request = new RouteRequest
            {
                From = Front, To = targetStop.Position, WiredOnly = NeedsWires, BehindTolerance = BehindTolerance,
                Train = this, MaxSpeed = maxSpeed, AvoidBusy = true, Forbidden = forbidden,
            };
            if (!Network.Router.TryFindRoute(request, out TrainRoute other)) return;
            if (SameSteps(other, route)) return;
            ReleaseAhead(false);
            FollowRoute(other);
            State = TrainState.Driving;
        }

        private static bool SameSteps(TrainRoute a, TrainRoute b)
        {
            if (a == null || b == null || a.Steps.Count != b.Steps.Count) return false;
            for (int i = 0; i < a.Steps.Count; i++)
                if (!a.Steps[i].Equals(b.Steps[i])) return false;
            return true;
        }

        /// <summary>Whether this train may set a piece's points now: not while another train has reserved it.</summary>
        private bool CanSetPoints(GameObject piece)
        {
            if (Network == null || piece == null || !piece.TryGetComponent(out TrackPiece data)) return true;
            for (int r = 0; r < data.Routes.Count; r++)
                if (Network.IsHeldByOther(Network.GetSegment(piece, r), this)) return false;
            return true;
        }

        #endregion

        #region Speed limits (docs/RailNetwork.md section 11)

        /// <summary>
        /// The highest speed the speed limits allow now: no more than a limit while any bogie is on its segment, and
        /// slow enough to brake down to each limit ahead (within braking distance plus a segment) before reaching it.
        /// </summary>
        private float SpeedCap(float dt)
        {
            float cap = float.PositiveInfinity;
            // Under the train: the steps from the front back over the span.
            float covered = Front.Dir > 0 ? Front.S : Front.Segment.Length - Front.S;
            for (int i = occupied.Count - 1; i >= 0; i--)
            {
                float limit = occupied[i].Segment.SpeedLimit;
                if (limit > 0f) cap = Mathf.Min(cap, limit);
                if (covered >= span) break;
                if (i > 0) covered += occupied[i - 1].Segment.Length;
            }
            // Ahead.
            WalkAhead(Speed * Speed / (2f * braking) + 4f, aheadBuffer);
            foreach (AheadStep a in aheadBuffer)
            {
                float limit = a.Step.Segment.SpeedLimit;
                // Less this tick's move, so the train is down to the limit when the front gets there.
                float d = Mathf.Max(0f, a.Start - Speed * dt);
                if (limit > 0f) cap = Mathf.Min(cap, Mathf.Sqrt(limit * limit + 2f * braking * d));
            }
            return cap;
        }

        #endregion
    }
}
