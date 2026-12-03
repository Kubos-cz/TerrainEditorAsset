using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TerrainEditor
{
    /// <summary>
    /// The line checks of docs/RailNetwork.md (phases 7-10): service order, pass stops, dwell times, legs, line
    /// editing, the line map and stations. Run from <see cref="Run"/> inside its temporary scene.
    /// </summary>
    public static partial class RailSelfTest
    {
        private static void RunLineChecks()
        {
            Check("Line: back and forth serves A B C B A", () => WithWorld(TestBackAndForth));
            Check("Line: pass stop is passed at speed", () => WithWorld(TestPassStop));
            Check("Line: dwell override", () => WithWorld(TestDwellOverride));
            Check("Line: legs and their lengths", () => WithWorld(TestLegs));
            Check("Line: survives its last train", () => WithWorld(TestLineSurvives));
            Check("Line: edits bump the version and re-plan trains", () => WithWorld(TestLineEdits));
            Check("Line window model: add, move, remove, assign", () => WithWorld(TestLineWindowModel));
            Check("Map: shared segments get side-by-side offsets", () => WithWorld(TestMapOffsets));
            Check("Map: meshes rebuild only on change", () => WithWorld(TestMapRebuilds));
            Check("Map: lanes keep their side across a piece laid the other way", () => WithWorld(TestMapLanesContinuous));
            Check("Station: the free platform is chosen", () => WithWorld(TestStationPlatforms));
            Check("Station: join and leave", () => WithWorld(TestStationJoin));
        }

        #region Phase 7: line data, service order and legs

        /// <summary>The order in which a train reaches the halting stops of its line (names from the stop list).</summary>
        private static string ArrivalOrder(TestWorld t, TrainController train, IList<TrackStop> stops, string[] names,
                                           int arrivals, float seconds, Func<string> invariant = null)
        {
            var order = new List<string>();
            TrainState was = train.State;
            string problem = Simulate(t, new[] { train }, seconds, invariant: invariant, each: () =>
            {
                if (train.State == TrainState.Dwelling && was != TrainState.Dwelling)
                {
                    TrackStop at = train.Line.Stops[train.TargetIndex].Stop;
                    int i = stops.IndexOf(at);
                    order.Add(i >= 0 ? names[i] : "?");
                }
                was = train.State;
            }, until: () => order.Count >= arrivals);
            return problem ?? string.Join(" ", order);
        }

        private static string TestBackAndForth(TestWorld t)
        {
            BuildLine(t); // x 24, z 4 .. 23
            TrackStop a = t.PlaceStop(24, 7), b = t.PlaceStop(24, 13), c = t.PlaceStop(24, 21);
            TrainController train = PlaceTrain(t, At(t, 24, 4, 1.5f, 1));
            TrainLine line = t.Lines.Create(new[] { a, b, c });
            t.Lines.SetKind(line, LineKind.BackAndForth);
            train.SetLine(line);
            string got = ArrivalOrder(t, train, new[] { a, b, c }, new[] { "A", "B", "C" }, 9, 200f, () => CheckBogies(train));
            return got == "A B C B A B C B A" ? null : $"served {got}";
        }

        private static string TestPassStop(TestWorld t)
        {
            BuildLine(t);
            TrackStop a = t.PlaceStop(24, 5), p = t.PlaceStop(24, 13), c = t.PlaceStop(24, 21);
            TrainController train = PlaceTrain(t, At(t, 24, 4, 1.5f, 1));
            TrainLine line = t.Lines.Create(new[] { a, p, c });
            t.Lines.SetPass(line, 1, true);
            train.SetLine(line);
            float speedAtP = -1f, nearest = float.PositiveInfinity;
            bool dwelledAtP = false, reachedC = false;
            string problem = Simulate(t, new[] { train }, 60f, each: () =>
            {
                float d = Vector3.Distance(train.Front.Position, p.Position.Position);
                if (d < nearest && train.State == TrainState.Driving)
                {
                    nearest = d;
                    speedAtP = train.Speed;
                }
                if (train.State == TrainState.Dwelling && train.TargetIndex == 1) dwelledAtP = true;
                if (train.State == TrainState.Dwelling && train.TargetIndex == 2) reachedC = true;
            }, until: () => reachedC);
            if (problem != null) return problem;
            if (dwelledAtP) return "it dwelt at the pass stop";
            if (!reachedC) return $"never reached C ({train.State})";
            if (nearest > 0.1f) return $"never passed P (nearest {nearest:0.00})";
            return speedAtP >= 0.9f * train.MaxSpeed ? null : $"passed P at {speedAtP:0.00} tiles/s";
        }

        private static string TestDwellOverride(TestWorld t)
        {
            BuildLine(t);
            TrackStop a = t.PlaceStop(24, 7), b = t.PlaceStop(24, 15);
            TrainController train = PlaceTrain(t, At(t, 24, 4, 1.5f, 1));
            TrainLine line = t.Lines.Create(new[] { a, b });
            t.Lines.SetDwell(line, 1, 5f);
            train.SetLine(line);
            var dwells = new List<(int stop, float seconds)>();
            float dwelt = 0f;
            int at = -1;
            const float dt = 0.02f;
            string problem = Simulate(t, new[] { train }, 120f, dt, each: () =>
            {
                if (train.State == TrainState.Dwelling)
                {
                    at = train.TargetIndex;
                    dwelt += dt;
                }
                else if (dwelt > 0f)
                {
                    dwells.Add((at, dwelt));
                    dwelt = 0f;
                }
            }, until: () => dwells.Count >= 4);
            if (problem != null) return problem;
            if (dwells.Count < 4) return $"{dwells.Count} dwells";
            foreach (var (stop, seconds) in dwells)
            {
                float expected = stop == 1 ? 5f : 3f;
                if (Mathf.Abs(seconds - expected) > dt + 1e-3f) return $"{seconds:0.00} s at stop {stop}, expected {expected}";
            }
            return null;
        }

        private static string TestLegs(TestWorld t)
        {
            t.BuildOval();
            t.Network.EnsureBuilt();
            TrackStop a = t.PlaceStop(10, 11, VoxelSlot.EdgeNegX), b = t.PlaceStop(13, 14, VoxelSlot.EdgePosZ),
                      c = t.PlaceStop(16, 11, VoxelSlot.EdgePosX);
            TrainLine line = t.Lines.Create(new[] { a, b, c });
            IReadOnlyList<LineLeg> legs = t.Lines.GetLegs(line, t.Network);
            if (legs.Count != 3) return $"{legs.Count} legs";
            float sum = 0f, oval = 0f;
            foreach (LineLeg leg in legs)
            {
                if (leg.NoRoute) return $"leg {leg.From} -> {leg.To} has no route";
                sum += leg.Length;
            }
            foreach (Segment s in t.Network.Segments) oval += s.Length;
            if (Mathf.Abs(sum - oval) > 0.01f) return $"the legs add up to {sum}, the oval is {oval}";

            // A fourth stop on a piece of track of its own: the legs to and from it have no route.
            t.Place("Track_Long", 26, 4, 0);
            TrackStop d = t.PlaceStop(26, 6);
            t.Lines.AddStop(line, d);
            legs = t.Lines.GetLegs(line, t.Network);
            int none = 0;
            foreach (LineLeg leg in legs) if (leg.NoRoute) none++;
            if (legs.Count != 4 || none != 2) return $"with an unreachable stop: {legs.Count} legs, {none} without a route";
            // Back and forth: out and back.
            t.Lines.RemoveStopAt(line, 3);
            t.Lines.SetKind(line, LineKind.BackAndForth);
            legs = t.Lines.GetLegs(line, t.Network);
            return legs.Count == 4 && legs[0].From == 0 && legs[1].To == 2 && legs[2].To == 1 && legs[3].To == 0
                ? null
                : $"back and forth: {legs.Count} legs";
        }

        private static string TestLineSurvives(TestWorld t)
        {
            t.BuildOval();
            t.Network.EnsureBuilt();
            TrackStop a = t.PlaceStop(10, 11, VoxelSlot.EdgeNegX), b = t.PlaceStop(16, 11, VoxelSlot.EdgePosX);
            TrainLine line = t.Lines.Create(new[] { a, b });
            TrainController first = PlaceTrain(t, At(t, 13, 14, 0.5f, 1));
            t.Lines.Assign(first, line);
            if (t.Lines.TrainCount(line) != 1) return $"{t.Lines.TrainCount(line)} trains on the line";
            t.Lines.DeleteTrain(first);
            if (!ContainsLine(t.Lines, line)) return "the line went with its last train";

            TrainController second = PlaceTrain(t, At(t, 13, 8, 0.5f, 1));
            t.Lines.Assign(second, line);
            t.Lines.Remove(line);
            if (ContainsLine(t.Lines, line)) return "Remove left the line";
            return second.Line == null ? null : "the train still has the removed line";
        }

        private static bool ContainsLine(RailLines lines, TrainLine line)
        {
            foreach (TrainLine l in lines.Lines) if (l == line) return true;
            return false;
        }

        private static string TestLineEdits(TestWorld t)
        {
            t.BuildOval();
            t.Network.EnsureBuilt();
            TrackStop a = t.PlaceStop(10, 11, VoxelSlot.EdgeNegX), b = t.PlaceStop(13, 14, VoxelSlot.EdgePosZ),
                      c = t.PlaceStop(16, 11, VoxelSlot.EdgePosX);
            TrainLine line = t.Lines.Create(new[] { c, a, b });
            TrainController train = PlaceTrain(t, At(t, 13, 8, 0.5f, 1));
            t.Lines.Assign(train, line);
            Simulate(t, new[] { train }, 0.5f);
            if (train.TargetIndex != 0 || line.Stops[train.TargetIndex].Stop != c) return "it isn't heading for C first";
            int version = line.Version, all = t.Lines.Version;
            t.Lines.MoveStop(line, 1, 0); // A first now
            if (line.Version <= version || t.Lines.Version <= all) return "the versions didn't go up";
            if (line.Stops[0].Stop != a) return "MoveStop didn't move it";
            Simulate(t, new[] { train }, 0.1f);
            if (train.TargetIndex < 0 || line.Stops[train.TargetIndex].Stop != a) return "the running train didn't re-plan to A";
            t.Lines.Rename(line, "Coast");
            t.Lines.SetColor(line, RailLines.Palette[7]);
            return line.Name == "Coast" && line.Color == RailLines.Palette[7] && RailLines.Palette.Length == 12
                ? null
                : "rename or colour didn't take";
        }

        #endregion

        #region Phase 8: the Line window

        private static string TestLineWindowModel(TestWorld t)
        {
            t.BuildOval();
            t.Network.EnsureBuilt();
            TrackStop a = t.PlaceStop(10, 11, VoxelSlot.EdgeNegX), b = t.PlaceStop(13, 14, VoxelSlot.EdgePosZ),
                      c = t.PlaceStop(16, 11, VoxelSlot.EdgePosX);
            TrainLine line = t.Lines.Create(new[] { a, b, c });
            TrainController train = PlaceTrain(t, At(t, 13, 8, 0.5f, 1));

            var go = new GameObject("Line Window");
            go.transform.SetParent(t.Root.transform, false);
            var skin = new RTSUISkin();
            try
            {
                var window = go.AddComponent<LineWindow>();
                window.Build(skin);
                window.Init(null, t.Lines, t.Network);
                window.SetLine(line, null);
                window.Open();

                window.MoveStop(2, 0);           // C first
                if (line.Stops[0].Stop != c) return "MoveStop didn't reorder";
                window.TogglePass(1);
                if (!line.Stops[1].Pass) return "pass didn't take";
                window.TogglePass(0);
                if (line.Stops[0].Pass) return "the first stop became a pass stop";
                window.SetDwellText(2, "7.5");
                if (Mathf.Abs(line.Stops[2].Dwell - 7.5f) > 1e-4f) return $"dwell {line.Stops[2].Dwell}";
                window.SetDwellText(2, "");
                if (line.Stops[2].Dwell >= 0f) return "an empty dwell didn't reset to the stop's own";
                window.RemoveStop(1);
                if (line.Stops.Count != 2) return $"{line.Stops.Count} stops after removing one";
                window.Rename("Harbour");
                window.SetColour(3);
                if (line.Name != "Harbour" || line.Color != RailLines.Palette[3]) return "rename or colour";
                window.SetKind(LineKind.BackAndForth);
                if (line.Kind != LineKind.BackAndForth) return "service";
                window.ShowAssign(true);
                window.Assign(train);
                if (train.Line != line || window.Assigning) return "assign";
                window.Unassign(train);
                if (train.Line != null) return "unassign";
                window.Close();
                return null;
            }
            finally
            {
                skin.Dispose();
            }
        }

        #endregion

        #region Phase 9: the line map

        private static string TestMapOffsets(TestWorld t)
        {
            BuildLine(t);
            TrackStop a = t.PlaceStop(24, 5), b = t.PlaceStop(24, 21);
            TrainLine first = t.Lines.Create(new[] { a, b }), second = t.Lines.Create(new[] { a, b });
            var overlay = t.Root.AddComponent<LineOverlay>();
            overlay.Init(null, t.Lines, t.Network);
            Segment middle = t.SegmentAt(24, 12);
            float o1 = overlay.OffsetOf(first, middle), o2 = overlay.OffsetOf(second, middle);
            float half = LineOverlay.RibbonSpacing * 0.5f;
            if (Mathf.Abs(Mathf.Abs(o1) - half) > 1e-4f || Mathf.Abs(o1 + o2) > 1e-4f) return $"offsets {o1} and {o2}, expected -/+{half}";
            if (overlay.LinesOn(middle).Count != 2) return $"{overlay.LinesOn(middle).Count} lines on the segment";
            t.Lines.Remove(second);
            o1 = overlay.OffsetOf(first, middle);
            return Mathf.Abs(o1) < 1e-4f ? null : $"alone, the line is offset {o1}";
        }

        private static string TestMapLanesContinuous(TestWorld t)
        {
            t.Place("Track_Long", 24, 4, 0);
            t.Place("Track_Long", 24, 11, 2); // z 8 .. 11, its s running the other way
            t.Place("Track_Long", 24, 12, 0);
            t.Network.EnsureBuilt();
            TrackStop a = t.PlaceStop(24, 5), b = t.PlaceStop(24, 14);
            TrainLine first = t.Lines.Create(new[] { a, b }), second = t.Lines.Create(new[] { a, b });
            var overlay = t.Root.AddComponent<LineOverlay>();
            overlay.Init(null, t.Lines, t.Network);
            foreach (TrainLine line in new[] { first, second })
            {
                float side = 0f;
                foreach (var (x, z) in new[] { (24, 4), (24, 11), (24, 12) })
                {
                    Segment seg = t.SegmentAt(x, z);
                    seg.Sample(seg.Length * 0.5f, out _, out Vector3 f);
                    // World side of the lane: its offset to the right of +s, turned into "east or west of the track".
                    float east = overlay.OffsetOf(line, seg) * Vector3.Dot(Vector3.Cross(Vector3.up, f), Vector3.right);
                    if (side != 0f && Mathf.Sign(east) != Mathf.Sign(side)) return $"{line.Name} swaps sides at ({x}, {z})";
                    side = east;
                }
            }
            return null;
        }

        private static string TestMapRebuilds(TestWorld t)
        {
            BuildLine(t);
            TrackStop a = t.PlaceStop(24, 5), b = t.PlaceStop(24, 13), c = t.PlaceStop(24, 21);
            TrainLine line = t.Lines.Create(new[] { a, b });
            var overlay = t.Root.AddComponent<LineOverlay>();
            overlay.Init(null, t.Lines, t.Network);
            overlay.UpdateMeshes();
            int count = overlay.RebuildCount;
            for (int i = 0; i < 100; i++) overlay.UpdateMeshes();
            if (overlay.RebuildCount != count) return $"{overlay.RebuildCount - count} rebuilds without edits";
            t.Lines.AddStop(line, c);
            for (int i = 0; i < 100; i++) overlay.UpdateMeshes();
            return overlay.RebuildCount == count + 1 ? null : $"{overlay.RebuildCount - count} rebuilds after one edit";
        }

        #endregion

        #region Phase 10: stations

        private static string TestStationPlatforms(TestWorld t)
        {
            t.Place("Track_Long", 24, 0, 0);
            t.Place("Track_Long", 24, 4, 0);
            BuildPassingLoop(t);
            t.Place("Track_Long", 24, 20, 0);
            t.Place("Track_Long", 24, 24, 0);
            t.Network.EnsureBuilt();
            TrackStop a = t.PlaceStop(24, 2), p1 = t.PlaceStop(24, 13), p2 = t.PlaceStop(25, 13), c = t.PlaceStop(24, 26);
            TrackStation station = t.Lines.Join(p1, p2);
            TrainLine line = t.Lines.Create();
            t.Lines.AddStop(line, a);
            t.Lines.AddStation(line, station);
            t.Lines.AddStop(line, c);
            t.Lines.SetKind(line, LineKind.BackAndForth);
            TrainController up = PlaceTrain(t, At(t, 24, 0, 2.5f, 1)), down = PlaceTrain(t, At(t, 24, 24, 2.5f, -1));
            up.SetLine(line);
            down.SetLine(line);
            down.NextStop = 1; // heading for the station too
            down.OnLineEdited();
            var trains = new List<TrainController> { up, down };
            bool together = false;
            string problem = Simulate(t, trains, 120f, invariant: () =>
            {
                bool both = station.Platforms.Contains(up.TargetStop) && station.Platforms.Contains(down.TargetStop);
                return both && up.TargetStop == down.TargetStop ? "both trains sent to the same platform" : null;
            }, each: () => together |= station.Platforms.Contains(up.TargetStop) && station.Platforms.Contains(down.TargetStop),
               until: () => together);
            if (problem != null) return problem;
            return together ? null : $"never both bound for the station ({up.State} at {up.TargetStop?.Name}, {down.State} at {down.TargetStop?.Name})";
        }

        private static string TestStationJoin(TestWorld t)
        {
            BuildLine(t);
            TrackStop a = t.PlaceStop(24, 5), b = t.PlaceStop(24, 9), c = t.PlaceStop(24, 13);
            a.Rename("Harbour");
            TrackStation station = t.Lines.Join(a, b);
            if (station == null || station.Name != "Harbour" || station.Platforms.Count != 2 || b.Station != station)
                return "join a and b";
            if (t.Lines.Join(c, b) != station || station.Platforms.Count != 3) return "join c onto it";
            TrainLine line = t.Lines.Create();
            t.Lines.AddStation(line, station);
            if (line.Stops[0].Name != "Harbour") return $"the line stop reads '{line.Stops[0].Name}'";
            t.Lines.RenameStation(station, "Port");
            if (line.Stops[0].Name != "Port") return "rename";
            t.Lines.Leave(c);
            if (station.Platforms.Count != 2 || c.Station != null) return "leave c";
            t.Lines.Leave(b);
            if (t.Lines.Stations.Count != 0 || a.Station != null || b.Station != null) return "a station of one wasn't dissolved";
            return line.Stops[0].Station == null && line.Stops[0].Stop == a ? null : "the line stop didn't fall back to the stop";
        }

        #endregion
    }
}
