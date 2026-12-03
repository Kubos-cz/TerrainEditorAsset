using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>A stretch of one segment, lo &lt;= hi in its s.</summary>
    public struct ReserveSpan
    {
        public Segment Segment;
        public float Lo, Hi;

        public ReserveSpan(Segment segment, float a, float b)
        {
            Segment = segment;
            Lo = Mathf.Min(a, b);
            Hi = Mathf.Max(a, b);
        }

        public bool Overlaps(ReserveSpan other, float gap = 0f) =>
            Segment == other.Segment && other.Hi + gap > Lo && other.Lo - gap < Hi;
    }

    /// <summary>
    /// Occupancy and reservations (docs/RailNetwork.md section 6.4). Every train registers the track it stands on
    /// (its occupancy, from <see cref="Clearance"/> behind its rear bogie to as far ahead of its front) every tick; it
    /// blocks nothing by itself. Reservations are made only at signals: the stretch a train was cleared into. A
    /// train may pass a signal only when no other train's occupancy or reservation conflicts with the stretch.
    /// </summary>
    public partial class RailNetwork
    {
        /// <summary>Tiles kept clear between two trains' intervals, and beyond each train's end bogies.</summary>
        public const float Clearance = 0.75f;
        /// <summary>Seconds between deadlock checks.</summary>
        public const float DeadlockCheckInterval = 1f;

        private struct Interval
        {
            public TrainController Train;
            public float Lo, Hi;
        }

        private readonly Dictionary<Segment, List<Interval>> occupancy = new Dictionary<Segment, List<Interval>>();
        private readonly Dictionary<Segment, List<Interval>> reservations = new Dictionary<Segment, List<Interval>>();
        // Per train, what it holds (to release and look up fast).
        private readonly Dictionary<TrainController, List<ReserveSpan>> occupiedBy = new Dictionary<TrainController, List<ReserveSpan>>();
        private readonly Dictionary<TrainController, List<ReserveSpan>> reservedBy = new Dictionary<TrainController, List<ReserveSpan>>();
        private float deadlockTimer;

        /// <summary>Goes up whenever a reservation is made or released.</summary>
        public int ReservationVersion { get; private set; }

        /// <summary>The trains that currently hold track or stand on it here.</summary>
        public IEnumerable<TrainController> TrainsWithTrack => occupiedBy.Keys;

        #region Occupancy

        /// <summary>Replaces a train's occupancy (called by the train every tick).</summary>
        public void SetOccupancy(TrainController train, IReadOnlyList<ReserveSpan> spans)
        {
            ClearOccupancy(train);
            if (!occupiedBy.TryGetValue(train, out List<ReserveSpan> list)) occupiedBy[train] = list = new List<ReserveSpan>();
            foreach (ReserveSpan span in spans)
            {
                if (span.Segment == null || !span.Segment.IsValid) continue;
                list.Add(span);
                Add(occupancy, span, train);
            }
        }

        /// <summary>Drops a train's occupancy.</summary>
        public void ClearOccupancy(TrainController train)
        {
            if (!occupiedBy.TryGetValue(train, out List<ReserveSpan> list)) return;
            foreach (ReserveSpan span in list) Remove(occupancy, span.Segment, train, span.Lo, span.Hi);
            list.Clear();
        }

        /// <summary>A train's occupancy, rear to front (empty if none).</summary>
        public IReadOnlyList<ReserveSpan> OccupancyOf(TrainController train) =>
            occupiedBy.TryGetValue(train, out List<ReserveSpan> list) ? list : (IReadOnlyList<ReserveSpan>)System.Array.Empty<ReserveSpan>();

        #endregion

        #region Reservations

        /// <summary>
        /// Reserves every span for <paramref name="train"/>, all or nothing: false, with the train in the way as
        /// <paramref name="blocker"/>, when another train's occupancy or reservation conflicts with any of them.
        /// Spans on routes with points set those points.
        /// </summary>
        public bool TryReserve(TrainController train, IReadOnlyList<ReserveSpan> spans, out TrainController blocker,
                               TrainController ignore = null)
        {
            EnsureBuilt();
            blocker = null;
            foreach (ReserveSpan span in spans)
                if (Conflicts(train, span, out blocker, ignore)) return false;

            if (!reservedBy.TryGetValue(train, out List<ReserveSpan> list)) reservedBy[train] = list = new List<ReserveSpan>();
            foreach (ReserveSpan span in spans)
            {
                if (span.Segment == null || !span.Segment.IsValid) continue;
                list.Add(span);
                Add(reservations, span, train);
                SetPointsFor(span.Segment);
            }
            ReservationVersion++;
            return true;
        }

        /// <summary>
        /// Whether a span conflicts with another train's interval (docs/RailNetwork.md section 6.4): an occupancy within
        /// <see cref="Clearance"/> of it, a reservation overlapping it, or anything on a conflicting route of the piece.
        /// </summary>
        public bool Conflicts(TrainController train, ReserveSpan span, out TrainController blocker,
                              TrainController ignore = null)
        {
            blocker = null;
            Segment segment = span.Segment;
            if (segment == null || !segment.IsValid) return false;
            // Against standing or moving trains keep the clearance; reservations may meet at a boundary.
            if (Near(occupancy, segment, train, span, Clearance, out blocker, ignore)) return true;
            if (Near(reservations, segment, train, span, 0f, out blocker, ignore)) return true;
            int mask = segment.RouteData.conflicts;
            if (mask == 0) return false;
            for (int r = 0; r < segment.Piece.Routes.Count; r++)
            {
                if ((mask & (1 << r)) == 0) continue;
                Segment other = GetSegment(segment.Instance, r);
                if (other == null) continue;
                var all = new ReserveSpan(other, float.NegativeInfinity, float.PositiveInfinity);
                if (Near(occupancy, other, train, all, 0f, out blocker, ignore)) return true;
                if (Near(reservations, other, train, all, 0f, out blocker, ignore)) return true;
            }
            return false;
        }

        private static bool Near(Dictionary<Segment, List<Interval>> map, Segment segment, TrainController train,
                                 ReserveSpan span, float gap, out TrainController blocker, TrainController ignore = null)
        {
            blocker = null;
            if (!map.TryGetValue(segment, out List<Interval> list)) return false;
            foreach (Interval i in list)
            {
                if (i.Train == train || i.Train == null || i.Train == ignore) continue;
                if (i.Hi + gap > span.Lo && i.Lo - gap < span.Hi)
                {
                    blocker = i.Train;
                    return true;
                }
            }
            return false;
        }

        /// <summary>Frees one span of a train's reservation.</summary>
        public void Release(TrainController train, Segment segment, float lo, float hi)
        {
            if (!reservedBy.TryGetValue(train, out List<ReserveSpan> list)) return;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                ReserveSpan s = list[i];
                if (s.Segment != segment || Mathf.Abs(s.Lo - lo) > 1e-4f || Mathf.Abs(s.Hi - hi) > 1e-4f) continue;
                list.RemoveAt(i);
                Remove(reservations, segment, train, s.Lo, s.Hi);
                ReservationVersion++;
                return;
            }
        }

        /// <summary>Frees everything a train has reserved.</summary>
        public void ReleaseAll(TrainController train)
        {
            if (!reservedBy.TryGetValue(train, out List<ReserveSpan> list) || list.Count == 0) return;
            foreach (ReserveSpan s in list) Remove(reservations, s.Segment, train, s.Lo, s.Hi);
            list.Clear();
            ReservationVersion++;
        }

        /// <summary>Drops everything a train holds: its reservation and its occupancy (a deleted train).</summary>
        public void Forget(TrainController train)
        {
            ReleaseAll(train);
            ClearOccupancy(train);
            ClearBody(train);
            reservedBy.Remove(train);
            occupiedBy.Remove(train);
        }

        /// <summary>A train's reservation (empty if none).</summary>
        public IReadOnlyList<ReserveSpan> ReservationOf(TrainController train) =>
            reservedBy.TryGetValue(train, out List<ReserveSpan> list) ? list : (IReadOnlyList<ReserveSpan>)System.Array.Empty<ReserveSpan>();

        /// <summary>The train holding a point by reservation, else by occupancy, or null.</summary>
        public TrainController OwnerAt(Segment segment, float s)
        {
            foreach (var map in new[] { reservations, occupancy })
                if (segment != null && map.TryGetValue(segment, out List<Interval> list))
                    foreach (Interval i in list)
                        if (s >= i.Lo - 1e-4f && s <= i.Hi + 1e-4f) return i.Train;
            return null;
        }

        /// <summary>Whether any route of a piece is reserved.</summary>
        public bool IsReserved(GameObject piece) => HolderOf(piece) != null;

        /// <summary>The train that has reserved any route of a piece, or null.</summary>
        private TrainController HolderOf(GameObject piece)
        {
            if (piece == null || !piece.TryGetComponent(out TrackPiece data)) return null;
            for (int r = 0; r < data.Routes.Count; r++)
            {
                Segment s = GetSegment(piece, r);
                if (s != null && reservations.TryGetValue(s, out List<Interval> list) && list.Count > 0) return list[0].Train;
            }
            return null;
        }

        /// <summary>Whether a segment is reserved by a train other than <paramref name="train"/>.</summary>
        public bool IsHeldByOther(Segment segment, TrainController train)
        {
            if (segment == null || !reservations.TryGetValue(segment, out List<Interval> list)) return false;
            foreach (Interval i in list)
                if (i.Train != train) return true;
            return false;
        }

        /// <summary>The segments a train holds: reserved or stood on.</summary>
        public void HeldSegments(TrainController train, HashSet<Segment> result)
        {
            if (reservedBy.TryGetValue(train, out List<ReserveSpan> r)) foreach (ReserveSpan s in r) result.Add(s.Segment);
            if (occupiedBy.TryGetValue(train, out List<ReserveSpan> o)) foreach (ReserveSpan s in o) result.Add(s.Segment);
        }

        private static void Add(Dictionary<Segment, List<Interval>> map, ReserveSpan span, TrainController train)
        {
            if (!map.TryGetValue(span.Segment, out List<Interval> list)) map[span.Segment] = list = new List<Interval>(2);
            list.Add(new Interval { Train = train, Lo = span.Lo, Hi = span.Hi });
        }

        private static void Remove(Dictionary<Segment, List<Interval>> map, Segment segment, TrainController train, float lo, float hi)
        {
            if (segment == null || !map.TryGetValue(segment, out List<Interval> list)) return;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i].Train != train || Mathf.Abs(list[i].Lo - lo) > 1e-4f || Mathf.Abs(list[i].Hi - hi) > 1e-4f) continue;
                list.RemoveAt(i);
                break;
            }
            if (list.Count == 0) map.Remove(segment);
        }

        /// <summary>After a rebuild: intervals on segments that are gone are dropped; the rest stay.</summary>
        private void DropInvalidIntervals()
        {
            foreach (var map in new[] { occupancy, reservations })
            {
                var gone = new List<Segment>();
                foreach (Segment s in map.Keys) if (!s.IsValid) gone.Add(s);
                foreach (Segment s in gone) map.Remove(s);
            }
            foreach (var per in new[] { occupiedBy, reservedBy })
            {
                var dead = new List<TrainController>();
                foreach (var kv in per)
                {
                    if (kv.Key == null) { dead.Add(kv.Key); continue; }
                    kv.Value.RemoveAll(s => s.Segment == null || !s.Segment.IsValid);
                }
                foreach (TrainController t in dead) per.Remove(t);
            }
            foreach (List<BodySpan> body in bodies.Values)
                body.RemoveAll(b => b.Span.Segment == null || !b.Span.Segment.IsValid);
        }

        #endregion

        #region Deadlocks

        /// <summary>
        /// The network's per-frame work: the deadlock check once a second (docs/RailNetwork.md section 6.6). Called from
        /// LateUpdate in Play mode; the self-test calls it with its own time step.
        /// </summary>
        public void TickSignals(float dt)
        {
            deadlockTimer += dt;
            if (deadlockTimer < DeadlockCheckInterval) return;
            deadlockTimer = 0f;
            CheckDeadlocks();
        }

        private readonly List<TrainController> chain = new List<TrainController>();

        /// <summary>Follows the BlockedBy links of trains waiting at signals; a cycle marks its trains deadlocked.</summary>
        public void CheckDeadlocks()
        {
            var trains = new List<TrainController>();
            foreach (TrainController t in occupiedBy.Keys) if (t != null) trains.Add(t);
            foreach (TrainController t in trains)
            {
                t.InDeadlock = false;
                t.ReleaseInRing = false;
            }
            foreach (TrainController start in trains)
            {
                chain.Clear();
                TrainController at = start;
                // A train stopped close behind the train it follows waits for that one too.
                while (at != null && !chain.Contains(at))
                {
                    TrainController next;
                    if (at.State == TrainState.WaitingAtSignal) next = at.BlockedBy;
                    else if (at.Following != null && at.Speed <= 0f) next = at.Following;
                    else break;
                    chain.Add(at);
                    at = next;
                }
                if (at != null && !chain.Contains(at)) at = null;
                int loop = at != null ? chain.IndexOf(at) : -1;
                if (loop < 0) continue;
                // A ring of trains each waiting for the one ahead of it, all the same way round (a loop with as many
                // blocks as trains): released together, each following the one ahead at a safe distance. Anything
                // else (a head-on wait) is a real deadlock.
                bool following = true;
                for (int i = loop; i < chain.Count; i++)
                    following &= chain[i].State == TrainState.WaitingAtSignal ? chain[i].FollowingBlocker : true;
                for (int i = loop; i < chain.Count; i++)
                {
                    if (following) chain[i].ReleaseInRing = true;
                    else chain[i].InDeadlock = true;
                }
            }
        }

        #endregion
    }
}
