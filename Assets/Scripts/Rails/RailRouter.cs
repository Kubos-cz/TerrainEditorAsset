using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>What a train asks the <see cref="RailRouter"/> for.</summary>
    public sealed class RouteRequest
    {
        /// <summary>The front, heading the way the train would go.</summary>
        public TrackPosition From;
        /// <summary>A stop point; its Dir is ignored.</summary>
        public TrackPosition To;
        /// <summary>Electric trains: segments without wires are not entered.</summary>
        public bool WiredOnly;
        /// <summary>Track other trains hold costs extra (<see cref="RailRouter.BusyPenalty"/>).</summary>
        public bool AvoidBusy;
        /// <summary>For AvoidBusy: whose reservations don't count.</summary>
        public TrainController Train;
        /// <summary>Segments not to enter; may be null.</summary>
        public HashSet<Segment> Forbidden;
        /// <summary>A stop up to this far behind the front counts as reached (tiles).</summary>
        public float BehindTolerance;
        /// <summary>Speed for the speed limit cost (docs/RailNetwork.md section 11); 0 = length only.</summary>
        public float MaxSpeed;
    }

    /// <summary>
    /// A* over directed segments (docs/RailNetwork.md section 5.1): a node is a segment travelled one way. The cost is
    /// track length plus small penalties for diverging routes and for track other trains hold; the heuristic is the
    /// straight XZ distance from a node's exit joint to the goal.
    /// </summary>
    public sealed class RailRouter
    {
        public const float DivergePenalty = 0.5f;
        public const float BusyPenalty = 20f;
        public const int MaxExpanded = 20000;

        private readonly RailNetwork network;

        private struct Node
        {
            public float Cost;      // to the node's exit, penalties included
            public float Distance;  // to the node's exit, tiles
            public TrackStep Parent;
            public bool HasParent;
            public bool Closed;
        }

        private struct Open
        {
            public float F;
            public float Cost, Distance;
            public TrackStep Step;
            public bool IsGoal;
            public TrackStep Parent; // for a goal entry: the step it was reached from (== Step)
        }

        private readonly Dictionary<TrackStep, Node> nodes = new Dictionary<TrackStep, Node>();
        private readonly List<Open> heap = new List<Open>();
        private readonly List<SegmentEnd> ways = new List<SegmentEnd>();

        /// <summary>Nodes expanded by the last search (for the self-test).</summary>
        public int LastExpanded { get; private set; }

        public RailRouter(RailNetwork network) => this.network = network;

        /// <summary>Finds the cheapest route from the request's front to its goal point.</summary>
        public bool TryFindRoute(RouteRequest request, out TrainRoute route)
        {
            route = null;
            LastExpanded = 0;
            network.EnsureBuilt();
            TrackPosition from = request.From, to = request.To;
            if (!from.IsValid || !to.IsValid) return false;
            float voxel = network.World != null ? network.World.VoxelSize : 1f;
            Vector3 goal = to.Position / voxel;

            // The goal on the start segment, ahead (or a hair behind).
            if (from.Segment == to.Segment)
            {
                float ahead = (to.S - from.S) * from.Dir;
                if (ahead >= -request.BehindTolerance)
                {
                    route = new TrainRoute { TargetS = to.S, Length = Mathf.Max(0f, ahead), Cost = Mathf.Max(0f, ahead) };
                    route.Steps.Add(new TrackStep(from.Segment, from.Dir));
                    return true;
                }
            }

            nodes.Clear();
            heap.Clear();
            var start = new TrackStep(from.Segment, from.Dir);
            float first = from.Dir > 0 ? from.Segment.Length - from.S : from.S;
            nodes[start] = new Node { Cost = first, Distance = first };
            Push(new Open { F = first + Heuristic(start, goal, voxel), Cost = first, Distance = first, Step = start });

            while (heap.Count > 0)
            {
                Open open = Pop();
                if (open.IsGoal)
                {
                    route = Build(open, to, start);
                    return true;
                }
                Node node = nodes[open.Step];
                if (node.Closed || open.Cost > node.Cost + 1e-5f) continue;
                node.Closed = true;
                nodes[open.Step] = node;
                if (++LastExpanded > MaxExpanded || node.Distance > RailNetwork.MaxSearchDistance) break;

                network.GetNextAll(open.Step.Segment, open.Step.ExitEnd, ways);
                foreach (SegmentEnd e in ways)
                {
                    var step = new TrackStep(e.Segment, e.End == 0 ? 1 : -1);
                    if (!MayEnter(request, step)) continue;
                    float extra = Penalty(request, step);

                    if (step.Segment == to.Segment)
                    {
                        float entry = step.Dir > 0 ? 0f : step.Segment.Length;
                        float partial = Mathf.Abs(to.S - entry);
                        Push(new Open
                        {
                            F = node.Cost + partial + extra,
                            Cost = node.Cost + partial + extra,
                            Distance = node.Distance + partial,
                            Step = step,
                            IsGoal = true,
                            Parent = open.Step,
                        });
                    }

                    float cost = node.Cost + StepCost(request, step) + extra;
                    if (nodes.TryGetValue(step, out Node known) && (known.Closed || known.Cost <= cost)) continue;
                    nodes[step] = new Node
                    {
                        Cost = cost, Distance = node.Distance + step.Segment.Length, Parent = open.Step, HasParent = true,
                    };
                    Push(new Open { F = cost + Heuristic(step, goal, voxel), Cost = cost, Distance = node.Distance + step.Segment.Length, Step = step });
                }
            }
            return false;
        }

        private bool MayEnter(RouteRequest request, TrackStep step)
        {
            if (!step.Segment.IsValid) return false;
            if (request.WiredOnly && !step.Segment.Electrified) return false;
            if (request.Forbidden != null && request.Forbidden.Contains(step.Segment)) return false;
            return network.MayEnter(step);
        }

        /// <summary>Length, or the time it costs under a speed limit (docs/RailNetwork.md section 11).</summary>
        private static float StepCost(RouteRequest request, TrackStep step)
        {
            float length = step.Segment.Length;
            float limit = step.Segment.SpeedLimit;
            if (request.MaxSpeed > 0f && limit > 0f && limit < request.MaxSpeed) length *= request.MaxSpeed / limit;
            return length;
        }

        private float Penalty(RouteRequest request, TrackStep step)
        {
            float p = step.Segment.Points == 1 ? DivergePenalty : 0f;
            if (request.AvoidBusy && network.IsHeldByOther(step.Segment, request.Train)) p += BusyPenalty;
            return p;
        }

        private static float Heuristic(TrackStep step, Vector3 goal, float voxel)
        {
            Joint exit = step.Segment.Joints[step.ExitEnd];
            if (exit == null) return 0f;
            Vector3 p = exit.Position / voxel;
            float dx = p.x - goal.x, dz = p.z - goal.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private TrainRoute Build(Open goal, TrackPosition to, TrackStep start)
        {
            var route = new TrainRoute { TargetS = to.S, Length = goal.Distance, Cost = goal.Cost };
            var reversed = new List<TrackStep> { goal.Step };
            TrackStep at = goal.Parent;
            for (int guard = 0; guard < 100000; guard++)
            {
                reversed.Add(at);
                Node node = nodes[at];
                if (!node.HasParent) break;
                at = node.Parent;
            }
            for (int i = reversed.Count - 1; i >= 0; i--) route.Steps.Add(reversed[i]);
            return route;
        }

        #region Heap

        private void Push(Open item)
        {
            heap.Add(item);
            int i = heap.Count - 1;
            while (i > 0)
            {
                int parent = (i - 1) / 2;
                if (heap[parent].F <= heap[i].F) break;
                (heap[parent], heap[i]) = (heap[i], heap[parent]);
                i = parent;
            }
        }

        private Open Pop()
        {
            Open top = heap[0];
            int last = heap.Count - 1;
            heap[0] = heap[last];
            heap.RemoveAt(last);
            int i = 0;
            while (true)
            {
                int l = 2 * i + 1, r = l + 1, smallest = i;
                if (l < heap.Count && heap[l].F < heap[smallest].F) smallest = l;
                if (r < heap.Count && heap[r].F < heap[smallest].F) smallest = r;
                if (smallest == i) break;
                (heap[smallest], heap[i]) = (heap[i], heap[smallest]);
                i = smallest;
            }
            return top;
        }

        #endregion
    }
}
