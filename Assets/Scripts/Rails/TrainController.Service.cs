using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Serving a line (docs/RailNetwork.md section 7): the service order (loop, or back and forth), legs to the next
    /// halting stop routed through the pass stops between as waypoints, and dwell times per line stop.
    /// </summary>
    public partial class TrainController
    {
        private readonly List<int> legStops = new List<int>();
        private readonly List<(int index, TrackPosition at)> legPoints = new List<(int, TrackPosition)>();
        private int targetIndex = -1;
        private int waypointsPassed;

        /// <summary>+1 or -1: the way a back-and-forth line is being run through.</summary>
        public int StopStep { get; private set; } = 1;

        /// <summary>The stop (a platform, for a station) the train is heading for or waits at, or null.</summary>
        public TrackStop TargetStop => hasTarget ? targetStop : null;

        /// <summary>Index into the line's stops of the halting stop the train is heading for (or at), or -1.</summary>
        public int TargetIndex => hasTarget ? targetIndex : -1;

        /// <summary>The line was edited: plan again (a dwelling train does when it leaves).</summary>
        public void OnLineEdited()
        {
            if (Line == null) return;
            if (Line.Stops.Count == 0) NextStop = 0;
            else NextStop = Mathf.Clamp(NextStop, 0, Line.Stops.Count - 1);
            if (Network == null || State == TrainState.Derailed || State == TrainState.Dwelling || IsCrashed ||
                !Front.IsValid) return;
            Plan();
        }

        /// <summary>
        /// The usable line stops from <see cref="NextStop"/> on, in service order, up to and including the first
        /// halting one: the waypoints, then the goal. False when the line has no usable halting stop.
        /// </summary>
        private bool CollectLeg(List<int> result)
        {
            result.Clear();
            int count = Line?.Stops?.Count ?? 0;
            if (count == 0) return false;
            int index = Mathf.Clamp(NextStop, 0, count - 1), step = StopStep;
            for (int i = 0; i <= 2 * count; i++)
            {
                LineStop entry = Line.Stops[index];
                if (RailLines.IsUsable(entry))
                {
                    result.Add(index);
                    if (!entry.Pass) return true;
                }
                else if (result.Count == 0)
                {
                    NextStop = RailLines.Following(Line, index, ref step); // skip it for good
                    StopStep = step;
                }
                index = RailLines.Following(Line, index, ref step);
            }
            result.Clear();
            return false;
        }

        /// <summary>
        /// Plans the leg to the next halting stop (called by <see cref="Plan"/> with a line): forwards, or while
        /// standing after reversing, whichever is cheaper.
        /// </summary>
        private void PlanLine()
        {
            if (!CollectLeg(legStops))
            {
                lineUnusable = true; // shuttle meanwhile
                return;
            }
            NextStop = legStops[0];
            int goalIndex = legStops[legStops.Count - 1];
            TrackStop goal = GoalStop(Line.Stops[goalIndex]);
            if (goal == null)
            {
                lineUnusable = true;
                return;
            }

            // A hair's breadth behind the front: already there.
            if (legStops.Count == 1 &&
                Network.TryDistanceTo(Front.Reversed, goal.Position.Segment, goal.Position.S, BehindTolerance, out _, NeedsWires))
            {
                targetStop = goal;
                targetIndex = goalIndex;
                hasTarget = true;
                distanceToTarget = 0f;
                return;
            }

            legPoints.Clear();
            for (int i = 0; i < legStops.Count - 1; i++) legPoints.Add((legStops[i], RailLines.PointOf(Line.Stops[legStops[i]])));
            legPoints.Add((goalIndex, goal.Position));

            bool forward = TryRouteThrough(Front, legPoints, out TrainRoute ahead);
            TrainRoute back = null;
            if (Speed <= 0f || !forward)
            {
                if (TryRouteThrough(BehindFront(Span, out _), legPoints, out back)) back.Reversed = true;
                else back = null;
            }
            if (back != null && (!forward || back.Cost + ReversePenalty < ahead.Cost))
            {
                targetStop = goal;
                targetIndex = goalIndex;
                hasTarget = true;
                reversePending = true; // brake to a halt, reverse, plan again
                route = back;
                return;
            }
            if (!forward)
            {
                State = TrainState.NoRoute;
                return;
            }
            FollowRoute(ahead);
            targetStop = goal;
            targetIndex = goalIndex;
            hasTarget = true;
        }

        /// <summary>The stop a line stop sends this train to: the stop, or a free platform of its station (phase 10).</summary>
        private TrackStop GoalStop(LineStop entry)
        {
            if (entry.Station == null) return RailLines.IsUsable(entry.Stop) ? entry.Stop : null;
            return PickPlatform(entry.Station);
        }

        /// <summary>
        /// A route from <paramref name="from"/> through the points in order: each part continues the way the last
        /// arrived (no reversing at a waypoint), and the parts are joined into one route with its waypoints listed.
        /// </summary>
        private bool TryRouteThrough(TrackPosition from, List<(int index, TrackPosition at)> points, out TrainRoute route)
        {
            route = null;
            var joined = new TrainRoute();
            TrackPosition at = from;
            for (int k = 0; k < points.Count; k++)
            {
                var request = new RouteRequest
                {
                    From = at, To = points[k].at, WiredOnly = NeedsWires, BehindTolerance = k == 0 ? BehindTolerance : 0f,
                    Train = this, MaxSpeed = maxSpeed, AvoidBusy = true,
                };
                if (!Network.Router.TryFindRoute(request, out TrainRoute part)) return false;
                int skip = joined.Steps.Count > 0 && part.Steps.Count > 0 && joined.Steps[joined.Steps.Count - 1].Equals(part.Steps[0]) ? 1 : 0;
                for (int i = skip; i < part.Steps.Count; i++) joined.Steps.Add(part.Steps[i]);
                joined.Length += part.Length;
                joined.Cost += part.Cost;
                joined.TargetS = part.TargetS;
                if (k < points.Count - 1) joined.Waypoints.Add((points[k].index, joined.Length));
                TrackStep last = part.Steps[part.Steps.Count - 1];
                at = new TrackPosition { Segment = last.Segment, S = part.TargetS, Dir = last.Dir };
            }
            route = joined;
            return true;
        }

        /// <summary>The service order moves on as the front passes each waypoint of the route.</summary>
        private void PassWaypoints()
        {
            if (route == null || reversePending || Line == null || waypointsPassed >= route.Waypoints.Count) return;
            float travelled = route.Length - distanceToTarget;
            while (waypointsPassed < route.Waypoints.Count && travelled >= route.Waypoints[waypointsPassed].distance - ArriveDistance)
            {
                int step = StopStep;
                NextStop = RailLines.Following(Line, route.Waypoints[waypointsPassed].stopIndex, ref step);
                StopStep = step;
                waypointsPassed++;
            }
        }

        /// <summary>
        /// The platform of a station a train is sent to (docs/RailNetwork.md section 10): of the usable platforms, the
        /// one the cheapest route reaches, with track other trains hold made dearer, so a free one is chosen.
        /// </summary>
        private TrackStop PickPlatform(TrackStation station)
        {
            TrackStop best = null;
            float bestCost = float.PositiveInfinity;
            foreach (TrackStop platform in station.Platforms)
            {
                if (!RailLines.IsUsable(platform)) continue;
                var request = new RouteRequest
                {
                    From = Front, To = platform.Position, WiredOnly = NeedsWires, BehindTolerance = BehindTolerance,
                    Train = this, MaxSpeed = maxSpeed, AvoidBusy = true,
                };
                float cost = float.PositiveInfinity;
                if (Network.Router.TryFindRoute(request, out TrainRoute r)) cost = r.Cost;
                if (Speed <= 0f)
                {
                    request.From = BehindFront(Span, out _);
                    if (Network.Router.TryFindRoute(request, out TrainRoute b)) cost = Mathf.Min(cost, b.Cost + ReversePenalty);
                }
                cost += PlatformBusyCost(platform);
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = platform;
                }
            }
            return best;
        }

        /// <summary>Extra cost of a platform where another train stands or is heading.</summary>
        private float PlatformBusyCost(TrackStop platform)
        {
            TrainController owner = Network.OwnerAt(platform.Position.Segment, platform.Position.S);
            if (owner != null && owner != this) return RailRouter.BusyPenalty;
            foreach (TrainController other in TrainController.All)
                if (other != this && other != null && other.Network == Network && other.targetStop == platform && other.hasTarget)
                    return RailRouter.BusyPenalty;
            return 0f;
        }

        /// <summary>Seconds to wait at the stop just reached: the line stop's own dwell, else the stop's.</summary>
        private float DwellFor(TrackStop stop)
        {
            if (Line != null && targetIndex >= 0 && targetIndex < Line.Stops.Count && Line.Stops[targetIndex].Dwell >= 0f)
                return Line.Stops[targetIndex].Dwell;
            return stop.DwellSeconds;
        }

        /// <summary>After a dwell: the next line stop in service order.</summary>
        private void SelectFollowingStop()
        {
            if (Line == null || Line.Stops.Count == 0) return;
            int step = StopStep;
            NextStop = RailLines.Following(Line, targetIndex >= 0 ? targetIndex : NextStop, ref step);
            StopStep = step;
        }
    }
}
