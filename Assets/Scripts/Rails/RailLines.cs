using System;
using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>How a line runs through its stops. Saved as numbers: add new kinds at the end.</summary>
    public enum LineKind { Loop, BackAndForth }

    /// <summary>One stop of a line (docs/RailNetwork.md section 7.1).</summary>
    [Serializable]
    public class LineStop
    {
        public TrackStop Stop;
        /// <summary>Or a station (phase 10): when set, <see cref="Stop"/> is ignored and the train takes a free platform.</summary>
        [NonSerialized] public TrackStation Station;
        /// <summary>Seconds at the stop; -1 = the stop's own.</summary>
        public float Dwell = -1f;
        /// <summary>Routed through, not stopped at.</summary>
        public bool Pass;

        /// <summary>The name shown for it: the station's or the stop's.</summary>
        public string Name => Station != null ? Station.Name : Stop != null ? Stop.Name : "(gone)";
    }

    /// <summary>A line: the stops trains serve, in order, and how they run through them.</summary>
    [Serializable]
    public class TrainLine
    {
        /// <summary>Unique, never reused in a session (for saving later).</summary>
        public int Id;
        public string Name;
        public Color Color;
        public LineKind Kind;
        public List<LineStop> Stops = new List<LineStop>();
        /// <summary>Goes up on every edit.</summary>
        public int Version;
    }

    /// <summary>One leg of a line in service order: the usual route from one line stop to the next.</summary>
    public sealed class LineLeg
    {
        /// <summary>Indices into the line's stops.</summary>
        public int From, To;
        /// <summary>Null when there is no route.</summary>
        public TrainRoute Route;
        public bool NoRoute => Route == null;
        public float Length => Route != null ? Route.Length : 0f;

        /// <summary>
        /// Seconds to drive the leg at <paramref name="maxSpeed"/>, slower on segments with a lower speed limit
        /// (docs/RailNetwork.md section 11); without acceleration or dwells.
        /// </summary>
        public float TimeAt(float maxSpeed)
        {
            if (Route == null || maxSpeed <= 0f) return 0f;
            float time = Route.Length / maxSpeed;
            foreach (TrackStep step in Route.Steps)
            {
                float limit = step.Segment != null ? step.Segment.SpeedLimit : 0f;
                if (limit > 0f && limit < maxSpeed) time += step.Segment.Length * (1f / limit - 1f / maxSpeed);
            }
            return time;
        }
    }

    /// <summary>
    /// The train lines of a world (docs/RailNetwork.md section 7). Lines are independent of trains: a line lives
    /// until it is removed, with or without trains, and trains are assigned to it. They aren't saved: like
    /// player-built track, they last for the Play session.
    /// </summary>
    [DisallowMultipleComponent]
    public class RailLines : MonoBehaviour
    {
        [Tooltip("The lines made in this Play session.")]
        [SerializeField] private List<TrainLine> lines = new List<TrainLine>();

        /// <summary>The 12 line colours.</summary>
        public static readonly Color[] Palette =
        {
            new Color(0.95f, 0.25f, 0.2f),  // red
            new Color(0.25f, 0.5f, 1f),     // blue
            new Color(0.25f, 0.8f, 0.3f),   // green
            new Color(1f, 0.6f, 0.15f),     // orange
            new Color(0.7f, 0.35f, 0.9f),   // purple
            new Color(0.2f, 0.85f, 0.9f),   // cyan
            new Color(1f, 0.45f, 0.75f),    // pink
            new Color(0.65f, 0.9f, 0.2f),   // lime
            new Color(0.6f, 0.4f, 0.22f),   // brown
            new Color(0.15f, 0.22f, 0.55f), // navy
            new Color(0.1f, 0.55f, 0.5f),   // teal
            new Color(0.6f, 0.62f, 0.65f),  // grey
        };

        private int created;
        private static int nextId;

        /// <summary>Raised after any line is made, edited or removed.</summary>
        public event Action Changed;
        /// <summary>Goes up on every change to any line.</summary>
        public int Version { get; private set; }

        public IReadOnlyList<TrainLine> Lines => lines;

        /// <summary>The colour the next line gets.</summary>
        public Color NextColor => Palette[created % Palette.Length];

        #region Editing

        /// <summary>Makes a new, empty line ("Line N" in the next colour, unless named).</summary>
        public TrainLine Create(string name = null)
        {
            var line = new TrainLine { Id = ++nextId, Color = NextColor, Kind = LineKind.Loop };
            created++;
            line.Name = string.IsNullOrEmpty(name) ? $"Line {created}" : name;
            lines.Add(line);
            Touch(line);
            return line;
        }

        /// <summary>Makes a line through the stops, in order.</summary>
        public TrainLine Create(IList<TrackStop> stops)
        {
            TrainLine line = Create();
            foreach (TrackStop stop in stops) line.Stops.Add(new LineStop { Stop = stop });
            Touch(line);
            return line;
        }

        public void Rename(TrainLine line, string name)
        {
            if (line == null || string.IsNullOrWhiteSpace(name) || line.Name == name) return;
            line.Name = name.Trim();
            Touch(line, false);
        }

        public void SetColor(TrainLine line, Color color)
        {
            if (line == null) return;
            line.Color = color;
            Touch(line, false);
        }

        public void SetKind(TrainLine line, LineKind kind)
        {
            if (line == null || line.Kind == kind) return;
            line.Kind = kind;
            Touch(line);
        }

        /// <summary>Adds a stop (at the end, or before <paramref name="index"/>).</summary>
        public LineStop AddStop(TrainLine line, TrackStop stop, int index = -1)
        {
            if (line == null || stop == null) return null;
            var entry = new LineStop { Stop = stop };
            if (index < 0 || index > line.Stops.Count) line.Stops.Add(entry);
            else line.Stops.Insert(index, entry);
            if (line.Stops.Count == 1) entry.Pass = false;
            Touch(line);
            return entry;
        }

        /// <summary>Adds a station (phase 10) as a line stop.</summary>
        public LineStop AddStation(TrainLine line, TrackStation station, int index = -1)
        {
            if (line == null || station == null) return null;
            var entry = new LineStop { Station = station, Stop = station.Platforms.Count > 0 ? station.Platforms[0] : null };
            if (index < 0 || index > line.Stops.Count) line.Stops.Add(entry);
            else line.Stops.Insert(index, entry);
            Touch(line);
            return entry;
        }

        public void RemoveStopAt(TrainLine line, int index)
        {
            if (line == null || index < 0 || index >= line.Stops.Count) return;
            line.Stops.RemoveAt(index);
            if (line.Stops.Count > 0) line.Stops[0].Pass = false; // the first stop is never passed
            Touch(line);
        }

        public void MoveStop(TrainLine line, int from, int to)
        {
            if (line == null || from < 0 || from >= line.Stops.Count) return;
            to = Mathf.Clamp(to, 0, line.Stops.Count - 1);
            if (from == to) return;
            LineStop entry = line.Stops[from];
            line.Stops.RemoveAt(from);
            line.Stops.Insert(to, entry);
            line.Stops[0].Pass = false;
            Touch(line);
        }

        /// <summary>Seconds at a line stop; negative = the stop's own.</summary>
        public void SetDwell(TrainLine line, int index, float seconds)
        {
            if (line == null || index < 0 || index >= line.Stops.Count) return;
            line.Stops[index].Dwell = seconds < 0f ? -1f : seconds;
            Touch(line, false);
        }

        /// <summary>Makes a line stop a waypoint (routed through, not stopped at). The first stop can't be one.</summary>
        public void SetPass(TrainLine line, int index, bool pass)
        {
            if (line == null || index < 0 || index >= line.Stops.Count) return;
            line.Stops[index].Pass = pass && index > 0;
            Touch(line);
        }

        /// <summary>Gives a train a line, or none (null: it shuttles).</summary>
        public void Assign(TrainController train, TrainLine line)
        {
            if (train == null || train.Line == line) return;
            train.SetLine(line);
            Version++;
            Changed?.Invoke();
        }

        /// <summary>The trains serving a line.</summary>
        public List<TrainController> Trains(TrainLine line)
        {
            var result = new List<TrainController>();
            foreach (TrainController train in TrainController.All)
                if (train != null && train.Line == line) result.Add(train);
            return result;
        }

        /// <summary>How many trains serve a line.</summary>
        public int TrainCount(TrainLine line) => Trains(line).Count;

        /// <summary>Removes a train and its cars. Its line stays (lines live until they are deleted).</summary>
        public void DeleteTrain(TrainController train)
        {
            if (train == null) return;
            // Wrecks of other trains that lie on it fall onto what is under it (docs/CrashV2.md 4.6, M6).
            if (train.Network != null) WreckSimulator.For(train.Network).Resettle(train);
            train.ReleaseTrack(); // before destroying it (docs/RailNetwork.md section 6.5)
            train.ClearCrashObjects(); // its debris goes with it
            foreach (RollingStock vehicle in train.Vehicles)
                if (vehicle != null) vehicle.gameObject.SetActive(false); // the engine leaves TrainController.All at once
            if (Application.isPlaying) Destroy(train.gameObject);
            else DestroyImmediate(train.gameObject);
            Version++;
            Changed?.Invoke();
        }

        /// <summary>Removes a line. Trains on it fall back to shuttling.</summary>
        public void Remove(TrainLine line)
        {
            if (line == null || !lines.Remove(line)) return;
            foreach (TrainController train in TrainController.All.ToArray())
                if (train.Line == line) train.SetLine(null);
            legCache.Remove(line);
            Version++;
            Changed?.Invoke();
        }

        /// <summary>
        /// After an edit: the line's version goes up and, when the stops or the service changed, its trains plan
        /// again.
        /// </summary>
        private void Touch(TrainLine line, bool replan = true)
        {
            line.Version++;
            Version++;
            if (replan)
                foreach (TrainController train in TrainController.All.ToArray())
                    if (train != null && train.Line == line) train.OnLineEdited();
            Changed?.Invoke();
        }

        /// <summary>Re-plans the trains of a line (the self-test, whose trains aren't in TrainController.All, passes them).</summary>
        public void Replan(TrainLine line, IEnumerable<TrainController> trains)
        {
            foreach (TrainController train in trains)
                if (train != null && train.Line == line) train.OnLineEdited();
        }

        #endregion

        #region Stations (docs/RailNetwork.md section 10)

        private readonly List<TrackStation> stations = new List<TrackStation>();
        private static int nextStationId;

        public IReadOnlyList<TrackStation> Stations => stations;

        /// <summary>
        /// Joins two stops into one station: the station of either (both stations merge into the first), or a new one
        /// named after <paramref name="a"/>. Returns the station.
        /// </summary>
        public TrackStation Join(TrackStop a, TrackStop b)
        {
            if (a == null || b == null || a == b) return a != null ? a.Station : null;
            TrackStation station = a.Station ?? b.Station;
            if (station == null)
            {
                station = new TrackStation { Id = ++nextStationId, Name = a.Name };
                stations.Add(station);
            }
            foreach (TrackStop stop in new[] { a, b })
            {
                if (stop.Station == station) { if (!station.Platforms.Contains(stop)) station.Platforms.Add(stop); continue; }
                if (stop.Station != null) Merge(stop.Station, station);
                else
                {
                    stop.Station = station;
                    station.Platforms.Add(stop);
                }
            }
            StationsChanged();
            return station;
        }

        private void Merge(TrackStation from, TrackStation into)
        {
            foreach (TrackStop p in from.Platforms)
            {
                p.Station = into;
                if (!into.Platforms.Contains(p)) into.Platforms.Add(p);
            }
            stations.Remove(from);
            foreach (TrainLine line in lines)
                foreach (LineStop entry in line.Stops)
                    if (entry.Station == from) entry.Station = into;
        }

        /// <summary>
        /// Takes a stop out of its station. A station left with one platform is dissolved; line stops on it fall back
        /// to that stop.
        /// </summary>
        public void Leave(TrackStop stop)
        {
            TrackStation station = stop != null ? stop.Station : null;
            if (station == null) return;
            station.Platforms.Remove(stop);
            stop.Station = null;
            if (station.Platforms.Count <= 1)
            {
                TrackStop last = station.Platforms.Count == 1 ? station.Platforms[0] : stop;
                if (station.Platforms.Count == 1) station.Platforms[0].Station = null;
                station.Platforms.Clear();
                stations.Remove(station);
                foreach (TrainLine line in lines)
                    foreach (LineStop entry in line.Stops)
                        if (entry.Station == station)
                        {
                            entry.Station = null;
                            entry.Stop = last;
                        }
            }
            StationsChanged();
        }

        public void RenameStation(TrackStation station, string name)
        {
            if (station == null || string.IsNullOrWhiteSpace(name)) return;
            station.Name = name.Trim();
            StationsChanged();
        }

        private void StationsChanged()
        {
            foreach (TrainLine line in lines) Touch(line, false);
            Version++;
            Changed?.Invoke();
        }

        #endregion

                #region Service order

        /// <summary>
        /// The line stop after <paramref name="index"/> in service order (docs/RailNetwork.md section 7.2): after the
        /// last, the first (Loop), or back the other way (Back and forth: <paramref name="step"/> flips at the ends).
        /// </summary>
        public static int Following(TrainLine line, int index, ref int step)
        {
            int count = line?.Stops?.Count ?? 0;
            if (count <= 1) return 0;
            if (step == 0) step = 1;
            if (line.Kind == LineKind.Loop) return ((index + 1) % count + count) % count;
            int next = index + step;
            if (next < 0 || next >= count)
            {
                step = -step;
                next = index + step;
            }
            return Mathf.Clamp(next, 0, count - 1);
        }

        /// <summary>Whether a line stop can be served: its stop (or one of its station's platforms) has track.</summary>
        public static bool IsUsable(LineStop entry)
        {
            if (entry == null) return false;
            if (entry.Station != null)
            {
                foreach (TrackStop p in entry.Station.Platforms)
                    if (IsUsable(p)) return true;
                return false;
            }
            return IsUsable(entry.Stop);
        }

        public static bool IsUsable(TrackStop stop) =>
            stop != null && stop.isActiveAndEnabled && stop.Attached && stop.Position.IsValid;

        #endregion

        #region Legs

        private sealed class CachedLegs
        {
            public int LineVersion, NetworkVersion;
            public List<LineLeg> Legs;
        }

        private readonly Dictionary<TrainLine, CachedLegs> legCache = new Dictionary<TrainLine, CachedLegs>();

        /// <summary>How many times legs were worked out (for the self-test).</summary>
        public int LegBuilds { get; private set; }

        /// <summary>
        /// The legs of one full cycle of a line (docs/RailNetwork.md section 7.4): per line stop, the route to the next
        /// in service order (for Back and forth, out and back). The first leg goes whichever way from its stop is
        /// shorter; each later one carries on the way the last arrived, or turns round (with the reverse penalty) at a
        /// halting stop. Cached until the line or the network changes. Reservations are ignored.
        /// </summary>
        public IReadOnlyList<LineLeg> GetLegs(TrainLine line, RailNetwork network)
        {
            if (line == null || network == null) return Array.Empty<LineLeg>();
            network.EnsureBuilt();
            if (legCache.TryGetValue(line, out CachedLegs cached) && cached.LineVersion == line.Version &&
                cached.NetworkVersion == network.Version)
                return cached.Legs;

            var legs = new List<LineLeg>();
            int count = line.Stops.Count;
            if (count >= 2)
            {
                // One cycle of service order from stop 0.
                var order = new List<int> { 0 };
                int step = 1, at = 0;
                int length = line.Kind == LineKind.Loop ? count : 2 * (count - 1);
                for (int i = 0; i < length; i++)
                {
                    at = Following(line, at, ref step);
                    order.Add(at);
                }

                int arrivedDir = 0;
                for (int i = 0; i + 1 < order.Count; i++)
                {
                    var leg = new LineLeg { From = order[i], To = order[i + 1] };
                    LineStop from = line.Stops[leg.From], to = line.Stops[leg.To];
                    if (IsUsable(from) && IsUsable(to))
                    {
                        TrackPosition start = PointOf(from);
                        TrainRoute best = null;
                        foreach (int dir in new[] { 1, -1 })
                        {
                            bool turning = arrivedDir != 0 && dir != arrivedDir;
                            if (turning && from.Pass) continue; // no turning round at a waypoint
                            start.Dir = dir;
                            if (!network.Router.TryFindRoute(new RouteRequest { From = start, To = PointOf(to) }, out TrainRoute r))
                                continue;
                            float cost = r.Cost + (turning ? TrainController.ReversePenalty : 0f);
                            if (best == null || cost < best.Cost + (best.Reversed ? TrainController.ReversePenalty : 0f))
                            {
                                r.Reversed = turning;
                                best = r;
                            }
                        }
                        leg.Route = best;
                        if (best != null) arrivedDir = best.Steps[best.Steps.Count - 1].Dir;
                    }
                    legs.Add(leg);
                }
            }
            LegBuilds++;
            legCache[line] = new CachedLegs { LineVersion = line.Version, NetworkVersion = network.Version, Legs = legs };
            return legs;
        }

        /// <summary>Where a line stop is on the track (a station's first usable platform).</summary>
        public static TrackPosition PointOf(LineStop entry)
        {
            if (entry.Station != null)
                foreach (TrackStop p in entry.Station.Platforms)
                    if (IsUsable(p)) return p.Position;
            return entry.Stop != null ? entry.Stop.Position : default;
        }

        #endregion
    }
}
