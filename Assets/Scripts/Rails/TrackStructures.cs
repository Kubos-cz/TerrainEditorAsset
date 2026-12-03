using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TerrainEditor
{
    /// <summary>
    /// On the VoxelWorld: the things drawn round the track (docs/TrackBuilding.md sections 2.4 and 2.5). Pieces
    /// whose tiles are raised get a bridge (deck, parapets, girders, piers and abutments) or an earth embankment,
    /// swept along their own path, and tunnels get a portal where they come out. Electrified pieces get overhead
    /// wires, masts and cantilevers (section 2.7); in a tunnel only the contact wire.
    /// <para>
    /// Everything is built at runtime and never saved: one "Supports" child per piece instance, with one mesh and a
    /// submesh per material, and one portal per tunnel mouth. It is brought up to date when the track network
    /// changes or a block is rebuilt; a piece is only rebuilt when what it needs has changed.
    /// </para>
    /// </summary>
    [RequireComponent(typeof(VoxelWorld))]
    [DisallowMultipleComponent]
    public class TrackStructures : MonoBehaviour
    {
        private const float T = 1f / 16f;               // one texel, in voxels
        private const float Epsilon = 0.001f;
        private const float PierReach = 0.5f;           // how near a tile's centre the path must pass for a pier
        private const string SupportsName = "Supports";

        private const float DeckDepth = 2 * T;          // the bridge's deck plate
        private const float MaxSpan = 8f;               // give up looking for the next mast after this far
        private const int StraightSpacing = 4;          // tiles between masts on straights and ramps
        private const float EndReach = 2f;              // the line's end gets a mast of its own if none is this near

        // The overhead line, in texels above the track level. Wires are square and well under a texel thick.
        private const float WireSize = 0.4f * T;
        private const float DropperSize = 0.25f * T;
        private const float ContactHeight = 20.2f * T;
        private const float HoldHeight = 24.1f * T;     // the messenger resting on a cantilever
        private const float MaxSag = 3f * T;
        private const float SagPerTileSquared = 0.75f * T; // 3 texels over the usual 2-tile span

        [SerializeField] private Material steel;
        [SerializeField] private Material masonry;
        [SerializeField] private Material earth;
        [SerializeField] private Material wire;
        [SerializeField] private Material mast;
        [SerializeField] private GameObject portalPrefab;

        /// <summary>What a stretch of a piece stands on.</summary>
        public enum Support { None, Embankment, Bridge }

        /// <summary>What was built for one piece.</summary>
        public sealed class Built
        {
            internal GameObject root;
            internal Mesh mesh;
            internal int hash;
            /// <summary>Support of every sweep step along the path.</summary>
            public Support[] Steps;
            /// <summary>Where the piers stand, as world columns.</summary>
            public readonly List<Vector2Int> Piers = new List<Vector2Int>();
            /// <summary>Where the masts of the wires stand, as world columns.</summary>
            public readonly List<Vector2Int> Masts = new List<Vector2Int>();
            public int Abutments;
            /// <summary>The built mesh, null when the piece needs nothing.</summary>
            public Mesh Mesh => mesh;
        }

        private sealed class Plan
        {
            public Support[] steps;
            public float[] ground;       // the ground's lowest corner under each step
            public readonly List<(float s, float ground, Vector2Int column)> piers =
                new List<(float, float, Vector2Int)>();
            public readonly List<(float s, int dir, float ground)> abutments = new List<(float, int, float)>();
            public bool electric, tunnel;
            /// <summary>
            /// Where the messenger wire is held, in distances along this piece: its own masts, and the nearest hold
            /// before its start and past its end (maybe on another piece). An anchor is where the wire comes down to
            /// the contact wire because the overhead line ends.
            /// </summary>
            public readonly List<(float s, bool anchor)> holds = new List<(float, bool)>();
            /// <summary>Where masts stand: distance, and how far down from the track level they reach.</summary>
            public readonly List<(float s, float bottom, Vector2Int column)> masts =
                new List<(float, float, Vector2Int)>();

            public int Hash()
            {
                unchecked
                {
                    int h = steps.Length * 4 + (electric ? 1 : 0) + (tunnel ? 2 : 0);
                    foreach (var m in masts) h = h * 31 + m.s.GetHashCode() * 7 + m.bottom.GetHashCode();
                    foreach (var o in holds) h = h * 31 + o.s.GetHashCode() * 3 + (o.anchor ? 1 : 0);
                    for (int i = 0; i < steps.Length; i++) h = h * 31 + (int)steps[i] * 1000 + ground[i].GetHashCode();
                    foreach (var p in piers) h = h * 31 + p.s.GetHashCode() * 7 + p.ground.GetHashCode();
                    foreach (var a in abutments) h = h * 31 + a.s.GetHashCode() * 7 + a.dir * 3 + a.ground.GetHashCode();
                    return h;
                }
            }
        }

        private RailNetwork network;
        private VoxelWorld world;
        private bool dirty = true;
        private Transform portalRoot;
        private readonly Dictionary<GameObject, Built> built = new Dictionary<GameObject, Built>();
        private readonly Dictionary<Vector3Int, GameObject> portals = new Dictionary<Vector3Int, GameObject>();
        private readonly List<TrackTile> tiles = new List<TrackTile>();
        private readonly List<TrackTile> otherTiles = new List<TrackTile>();
        private readonly List<(float s, float bottom, Vector2Int column)> otherMasts =
            new List<(float, float, Vector2Int)>();
        private readonly List<GameObject> gone = new List<GameObject>();
        private readonly HashSet<GameObject> seen = new HashSet<GameObject>();

        /// <summary>How many piece meshes have been built so far (nothing is rebuilt while nothing changes).</summary>
        public int BuildCount { get; private set; }
        public int PortalCount => portals.Count;

        /// <summary>What was built for a piece, or null.</summary>
        public Built Get(GameObject instance) =>
            instance != null && built.TryGetValue(instance, out Built b) ? b : null;

        private void FindParts()
        {
            if (world == null) world = GetComponent<VoxelWorld>();
            if (network == null && !TryGetComponent(out network)) network = gameObject.AddComponent<RailNetwork>();
        }

        private void OnEnable()
        {
            FindParts();
            network.Changed += MarkDirty;
            VoxelTerrain.Rebuilt += OnTerrainRebuilt;
            dirty = true;
        }

        private void OnDisable()
        {
            if (network != null) network.Changed -= MarkDirty;
            VoxelTerrain.Rebuilt -= OnTerrainRebuilt;
            Clear();
        }

        /// <summary>Asks for everything to be brought up to date before the next frame is drawn.</summary>
        public void MarkDirty() => dirty = true;

        private void OnTerrainRebuilt(VoxelTerrain block)
        {
            if (block != null && block.World == world) dirty = true;
        }

        private void LateUpdate()
        {
            if (network == null) return;
            network.EnsureBuilt();
            if (dirty) Refresh();
        }

        /// <summary>Brings the supports and portals up to date now.</summary>
        public void Refresh()
        {
            FindParts(); // outside Play mode (the self-test) OnEnable doesn't run
            IReadOnlyCollection<Segment> segments = network.Segments; // brings the network up to date first
            dirty = false;

            seen.Clear();
            foreach (Segment segment in segments)
                if (segment.IsValid && segment.Route == 0 && segment.Placed != null)
                {
                    seen.Add(segment.Instance);
                    RefreshPiece(segment);
                }

            gone.Clear();
            foreach (GameObject key in built.Keys)
                if (key == null || !seen.Contains(key)) gone.Add(key);
            foreach (GameObject key in gone)
            {
                Release(built[key]);
                built.Remove(key);
            }
            RefreshPortals();
        }

        private void Clear()
        {
            foreach (Built b in built.Values) Release(b);
            built.Clear();
            foreach (GameObject p in portals.Values) DestroySafe(p);
            portals.Clear();
            if (portalRoot != null) DestroySafe(portalRoot.gameObject);
            portalRoot = null;
            dirty = true;
        }

        private static void Release(Built b)
        {
            DestroySafe(b.root);
            DestroySafe(b.mesh);
            b.root = null;
            b.mesh = null;
        }

        #region Planning

        /// <summary>The ground of a world column: lowest corner and water level (0 = dry). False off the map.</summary>
        private bool Ground(Segment segment, Vector2Int column, out int min, out int water)
        {
            min = water = 0;
            VoxelTerrain owner = segment.Block.ResolveColumn(column, out int x, out int z);
            if (owner == null) return false;
            min = owner.GetMinHeight(x, z);
            water = owner.HasWater(x, z) ? owner.GetWater(x, z) : 0;
            return true;
        }

        private static Vector2 GridPoint(Segment segment, Vector3 local)
        {
            VoxelTerrain.PlacedObject p = segment.Placed;
            Vector2 origin = segment.Block.ColumnOrigin + new Vector2Int(p.x, p.z);
            return origin + new Vector2(0.5f, 0.5f) + TrackPaths.Rotate(new Vector2(local.x, local.z), p.rotation);
        }

        private static Vector2Int ColumnAt(Vector2 grid) =>
            new Vector2Int(Mathf.FloorToInt(grid.x), Mathf.FloorToInt(grid.y));

        /// <summary>What holds up the deck at a height over a column.</summary>
        private static Support SupportAt(float deck, int ground, int water)
        {
            if (ground >= deck + TrackPlacement.Cover - Epsilon) return Support.None; // tunnel
            if (water > 0) return Support.Bridge;
            float gap = deck - ground;
            if (gap > 1f + Epsilon) return Support.Bridge;
            return gap > T + Epsilon ? Support.Embankment : Support.None;
        }

        private Plan MakePlan(Segment segment)
        {
            ITrackPath path = segment.Path;
            VoxelTerrain.PlacedObject p = segment.Placed;
            TrackRoute route = segment.Piece.Routes[segment.Route];
            int count = TrackMeshBuilder.Segments(route.kind, route.size, path.Length);
            var plan = new Plan { steps = new Support[count], ground = new float[count] };

            for (int i = 0; i < count; i++)
            {
                path.Sample(path.Length * (i + 0.5f) / count, out Vector3 mid, out _);
                if (!Ground(segment, ColumnAt(GridPoint(segment, mid)), out int min, out int water)) continue;
                plan.steps[i] = SupportAt(p.level + mid.y, min, water);
                plan.ground[i] = min;
            }

            // Abutments: where a bridge stretch meets something else, within the piece or just past its ends.
            for (int i = 0; i <= count; i++)
            {
                bool before = i > 0 ? plan.steps[i - 1] == Support.Bridge : !EndsOnLand(segment, 0);
                bool after = i < count ? plan.steps[i] == Support.Bridge : !EndsOnLand(segment, 1);
                if (before == after) continue;
                int step = after ? i : i - 1;
                if (step < 0 || step >= count) continue; // the bridge is the neighbour's: it builds the abutment
                plan.abutments.Add((path.Length * i / count, after ? 1 : -1, plan.ground[step]));
            }

            PlanPiers(segment, plan);
            plan.electric = segment.Electrified;
            if (plan.electric)
            {
                plan.tunnel = network.IsTunnel(segment);
                if (!plan.tunnel)
                {
                    PlanMasts(segment, tiles, plan.masts);
                    PlanHolds(segment, plan);
                }
            }
            return plan;
        }

        /// <summary>The wires-only plan of a second route of a piece (no deck, piers or abutments).</summary>
        private Plan WirePlan(Segment segment)
        {
            var plan = new Plan { steps = new Support[0], ground = new float[0], electric = segment.Electrified };
            if (!plan.electric) return plan;
            plan.tunnel = network.IsTunnel(segment);
            if (plan.tunnel) return plan;
            VoxelTerrain.PlacedObject p = segment.Placed;
            TrackPlacement.Evaluate(segment.Block, p.prefab, p.x, p.z, p.rotation, p.level, false, tiles, out _);
            PlanMasts(segment, tiles, plan.masts);
            PlanHolds(segment, plan);
            return plan;
        }

        /// <summary>
        /// Which side of its path a route's masts stand on: +1 right, -1 left. Plain pieces: the right of straights
        /// and the outside of curves. A piece with several routes keeps route 0's masts off the side its other
        /// routes leave towards, and a parallel route (a crossover's second straight) gets them on the far side.
        /// </summary>
        private static float MastSide(Segment segment)
        {
            TrackPiece piece = segment.Piece;
            TrackRoute route = piece.Routes[segment.Route];
            if (piece.Routes.Count < 2)
                return route.kind == TrackPathKind.CurveRight ? -1f : 1f;

            // The way the other routes go off route 0, at rotation 0 (+1 right, -1 left, 0 both or neither).
            float diverge = 0f;
            for (int r = 1; r < piece.Routes.Count; r++)
            {
                TrackRoute other = piece.Routes[r];
                float x = piece.Ends[other.to].point.x + piece.Ends[other.from].point.x;
                diverge += Mathf.Sign(x) * (Mathf.Abs(x) > 0.01f ? 1f : 0f);
            }
            diverge = Mathf.Sign(diverge) * (Mathf.Abs(diverge) > 0.01f ? 1f : 0f);
            if (segment.Route == 0) return diverge != 0f ? -diverge : 1f;
            if (route.shift.x != 0f) return Mathf.Sign(route.shift.x);
            if (route.kind == TrackPathKind.CurveRight) return -1f;
            return 1f;
        }

        /// <summary>Whether the ground just past an end of the piece holds the track without a bridge.</summary>
        private bool EndsOnLand(Segment segment, int end)
        {
            segment.Path.Sample(end == 0 ? 0f : segment.Length, out Vector3 at, out Vector3 forward);
            Vector3 beyond = at + (end == 0 ? -0.5f : 0.5f) * new Vector3(forward.x, 0f, forward.z).normalized;
            if (!Ground(segment, ColumnAt(GridPoint(segment, beyond)), out int min, out int water)) return false;
            return SupportAt(segment.Placed.level + at.y, min, water) != Support.Bridge;
        }

        /// <summary>
        /// A pier on every bridge tile with an even x + z (a checkerboard), at the point of the path nearest the
        /// tile's centre if it passes close enough: not over a lower track, nor where the gap is under a voxel.
        /// </summary>
        private void PlanPiers(Segment segment, Plan plan)
        {
            VoxelTerrain.PlacedObject p = segment.Placed;
            TrackPlacement.Evaluate(segment.Block, p.prefab, p.x, p.z, p.rotation, p.level, false, tiles, out _);
            foreach (TrackTile tile in tiles)
            {
                if (((tile.column.x + tile.column.y) & 1) != 0) continue;
                if (!NearestOnPath(segment, tile.column, out float s, out float deck)) continue;
                if (!Ground(segment, tile.column, out int min, out int water)) continue;
                if (SupportAt(deck, min, water) != Support.Bridge || deck - min < 1f - Epsilon) continue;
                if (CoversLowerTrack(segment, tile.column, deck)) continue;
                plan.piers.Add((s, min, tile.column));
            }
        }

        /// <summary>
        /// Masts outside tunnels: every 4th tile on straights and ramps (counted in world tiles, so it doesn't matter
        /// which pieces a run is made of), and closer on curves, on every checkerboard tile. Where the overhead line
        /// ends and no mast is within 2 tiles, one more goes near that end. All stand on checkerboard tiles, so on a
        /// bridge they share their tiles with piers. A mast goes down into the ground under the track's tile, or is
        /// bolted to the side of the deck where the track is on a bridge.
        /// </summary>
        private void PlanMasts(Segment segment, List<TrackTile> footprint,
                               List<(float s, float bottom, Vector2Int column)> result)
        {
            bool curve = TrackPaths.IsCurve(segment.Piece.Routes[segment.Route].kind);
            foreach (TrackTile tile in footprint)
            {
                int diagonal = tile.column.x + tile.column.y; // goes up by one per tile along a straight run
                if ((diagonal & 1) != 0 || !curve && Mathf.Abs(diagonal) % StraightSpacing != 0) continue;
                if (TryMast(segment, tile.column, out var found)) result.Add(found);
            }

            for (int end = 0; end < 2; end++)
            {
                if (!LineEndsAt(segment, end)) continue;
                float at = end == 0 ? 0f : segment.Length;
                bool held = false;
                foreach (var m in result) held |= Mathf.Abs(m.s - at) <= EndReach;
                if (held) continue;

                var nearest = default((float s, float bottom, Vector2Int column));
                float distance = EndReach;
                foreach (TrackTile tile in footprint)
                {
                    if (((tile.column.x + tile.column.y) & 1) != 0) continue;
                    if (!TryMast(segment, tile.column, out var found) || Mathf.Abs(found.s - at) > distance) continue;
                    distance = Mathf.Abs(found.s - at);
                    nearest = found;
                }
                if (nearest != default) result.Add(nearest);
            }
        }

        /// <summary>The mast a footprint tile would have, if the path passes close enough to its centre.</summary>
        private bool TryMast(Segment segment, Vector2Int column,
                             out (float s, float bottom, Vector2Int column) mast)
        {
            mast = default;
            if (!NearestOnPath(segment, column, out float s, out float deck)) return false;
            if (!Ground(segment, column, out int min, out int water)) return false;
            float bottom = SupportAt(deck, min, water) == Support.Bridge ? -DeckDepth : Mathf.Min(min - deck - T, -T);
            mast = (s, bottom, column);
            return true;
        }

        /// <summary>Whether the overhead line stops at an end: nothing there, plain track or a tunnel.</summary>
        private bool LineEndsAt(Segment segment, int end) =>
            !network.TryGetNext(segment, end, out SegmentEnd next) || !next.Segment.Electrified ||
            network.IsTunnel(next.Segment);

        private void PlanHolds(Segment segment, Plan plan)
        {
            (float distance, bool anchor) before = NextHold(segment, 0), after = NextHold(segment, 1);
            plan.holds.Add((-before.distance, before.anchor));
            foreach (var m in plan.masts) plan.holds.Add((m.s, false));
            plan.holds.Add((segment.Length + after.distance, after.anchor));
            plan.holds.Sort((a, b) => a.s.CompareTo(b.s));
        }

        /// <summary>
        /// How far past an end of a piece the messenger wire is held next: the first mast along the track, or an
        /// anchor where the overhead line stops (open end, plain track, a tunnel).
        /// </summary>
        private (float, bool) NextHold(Segment segment, int end)
        {
            float travelled = 0f;
            Segment current = segment;
            int at = end;
            while (travelled < MaxSpan)
            {
                if (!network.TryGetNext(current, at, out SegmentEnd next) || !next.Segment.Electrified ||
                    network.IsTunnel(next.Segment))
                    return (travelled, true);

                Segment piece = next.Segment;
                VoxelTerrain.PlacedObject p = piece.Placed;
                TrackPlacement.Evaluate(piece.Block, p.prefab, p.x, p.z, p.rotation, p.level, false, otherTiles, out _);
                otherMasts.Clear();
                PlanMasts(piece, otherTiles, otherMasts);
                float nearest = float.PositiveInfinity;
                foreach (var m in otherMasts) nearest = Mathf.Min(nearest, next.End == 0 ? m.s : piece.Length - m.s);
                if (!float.IsPositiveInfinity(nearest)) return (travelled + nearest, false);

                travelled += piece.Length;
                current = piece;
                at = 1 - next.End;
            }
            return (travelled, true);
        }

        /// <summary>The point of a piece's path nearest a tile's centre, if within <see cref="PierReach"/>.</summary>
        private static bool NearestOnPath(Segment segment, Vector2Int column, out float s, out float deck)
        {
            var centre = new Vector2(column.x + 0.5f, column.y + 0.5f);
            ITrackPath path = segment.Path;
            int samples = Mathf.CeilToInt(path.Length * 64f);
            float best = float.PositiveInfinity;
            s = deck = 0f;
            for (int i = 0; i <= samples; i++)
            {
                float at = path.Length * i / samples;
                path.Sample(at, out Vector3 point, out _);
                float d = Vector2.Distance(GridPoint(segment, point), centre);
                if (d >= best) continue;
                best = d;
                s = at;
                deck = segment.Placed.level + point.y;
            }
            return best <= PierReach;
        }

        private static bool CoversLowerTrack(Segment segment, Vector2Int column, float deck)
        {
            foreach (VoxelOccupancy.Entry e in segment.Block.Occupancy.At(column))
            {
                if (e.placed == segment.Placed || e.placed.instance == null || !e.placed.hasLevel) continue;
                if (!VoxelTerrain.IsTrack(e.placed.prefab)) continue;
                TrackPlacement.LevelRange(e.placed.prefab, e.placed.level, out _, out int top);
                if (top < deck - Epsilon) return true;
            }
            return false;
        }

        #endregion

        #region Building

        private void RefreshPiece(Segment segment)
        {
            Plan plan = MakePlan(segment);
            int hash = plan.Hash();

            // A piece with several routes (a switch): its structures come from route 0, the wires from every route
            // (docs/RailNetwork.md section 3.3, R6).
            var others = new List<(Segment segment, Plan plan, float side, bool poles)>();
            for (int r = 1; r < segment.Piece.Routes.Count && plan.electric; r++)
            {
                Segment other = network.GetSegment(segment.Instance, r);
                if (other == null || !other.IsValid) continue;
                Plan wires = WirePlan(other);
                bool poles = !segment.Piece.Conflicts(r, 0);
                others.Add((other, wires, MastSide(other), poles));
                unchecked { hash = hash * 31 + wires.Hash() + (poles ? 17 : 0); }
            }
            if (built.TryGetValue(segment.Instance, out Built b))
            {
                if (b.hash == hash && (b.mesh == null || b.root != null)) return;
                Release(b);
            }
            else
            {
                b = new Built();
                built.Add(segment.Instance, b);
            }

            b.hash = hash;
            b.Steps = plan.steps;
            b.Abutments = plan.abutments.Count;
            b.Piers.Clear();
            foreach (var pier in plan.piers) b.Piers.Add(pier.column);

            b.Masts.Clear();
            foreach (var mast in plan.masts) b.Masts.Add(mast.column);

            var steelData = new TrackMeshData();
            var mastData = new TrackMeshData();
            var wireData = new TrackMeshData();
            var masonryData = new TrackMeshData();
            var earthData = new TrackMeshData();
            BuildDeck(segment, plan, steelData, earthData);
            foreach (var pier in plan.piers) BuildPier(segment, masonryData, pier.s, pier.ground);
            foreach (var (s, dir, ground) in plan.abutments) BuildAbutment(segment, masonryData, s, dir, ground);

            if (plan.electric) BuildWires(segment, plan, MastSide(segment), true, wireData, mastData);
            foreach (var (other, otherPlan, side, poles) in others)
                BuildWires(other, otherPlan, side, poles, wireData, mastData);

            Attach(segment, b, (steelData, steel), (masonryData, masonry), (earthData, earth), (mastData, mast),
                   (wireData, wire));
        }

        private static Vector2[] Rect(float x0, float x1, float y0, float y1) => new[]
        {
            new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x1, y1), new Vector2(x0, y1),
        };

        /// <summary>An embankment's cross-section: 12 texels on top, sides falling 2 down for 1 out, into the ground.</summary>
        private static Vector2[] Bank(float deck, float ground)
        {
            float bottom = Mathf.Min(ground - deck - T, -T);
            float top = 6 * T, foot = top - bottom * 0.5f;
            return new[]
            {
                new Vector2(-foot, bottom), new Vector2(foot, bottom), new Vector2(top, 0f), new Vector2(-top, 0f),
            };
        }

        private static void BuildDeck(Segment segment, Plan plan, TrackMeshData steelData, TrackMeshData earthData)
        {
            ITrackPath path = segment.Path;
            int count = plan.steps.Length;
            Vector2[] plate = Rect(-7.5f * T, 7.5f * T, -DeckDepth, 0f);
            Vector2[] leftWall = Rect(-7.5f * T, -6.75f * T, 0f, 1.5f * T);
            Vector2[] rightWall = Rect(6.75f * T, 7.5f * T, 0f, 1.5f * T);
            Vector2[] leftGirder = Rect(-5.5f * T, -3.5f * T, -4 * T, -DeckDepth);
            Vector2[] rightGirder = Rect(3.5f * T, 5.5f * T, -4 * T, -DeckDepth);

            for (int i = 0; i < count; i++)
            {
                Support kind = plan.steps[i];
                if (kind == Support.None) continue;
                float s0 = path.Length * i / count, s1 = path.Length * (i + 1) / count;
                bool capStart = i == 0 || plan.steps[i - 1] != kind;
                bool capEnd = i == count - 1 || plan.steps[i + 1] != kind;
                if (kind == Support.Bridge)
                {
                    foreach (Vector2[] section in new[] { plate, leftWall, rightWall, leftGirder, rightGirder })
                        TrackMeshBuilder.Prism(steelData, path, s0, s1, section, section, capStart, capEnd);
                    continue;
                }
                path.Sample(s0, out Vector3 p0, out _);
                path.Sample(s1, out Vector3 p1, out _);
                int level = segment.Placed.level;
                TrackMeshBuilder.Prism(earthData, path, s0, s1, Bank(level + p0.y, plan.ground[i]),
                                       Bank(level + p1.y, plan.ground[i]), capStart, capEnd);
            }
        }

        private static void BuildPier(Segment segment, TrackMeshData data, float s, float ground)
        {
            segment.Path.Sample(s, out Vector3 at, out Vector3 forward);
            Quaternion turn = Quaternion.LookRotation(new Vector3(forward.x, 0f, forward.z), Vector3.up);
            float bottom = ground - (segment.Placed.level + at.y) - T; // a texel into the ground or the lake bed
            void Part(float halfWidth, float halfLength, float y0, float y1) =>
                data.Box(at + Vector3.up * (y0 + y1) * 0.5f, turn,
                         new Vector3(2f * halfWidth, y1 - y0, 2f * halfLength));
            Part(7.5f * T, 4 * T, -5.5f * T, -4 * T);       // cap, as wide as the deck
            Part(5.5f * T, 3 * T, bottom, -5.5f * T);       // shaft
            Part(6.5f * T, 4 * T, bottom, bottom + 2 * T);  // footing
        }

        /// <summary>A masonry end to a bridge, 4 texels long on its side, from the track down into the ground.</summary>
        private static void BuildAbutment(Segment segment, TrackMeshData data, float s, int dir, float ground)
        {
            ITrackPath path = segment.Path;
            float s0 = Mathf.Clamp(dir > 0 ? s : s - 4 * T, 0f, path.Length);
            float s1 = Mathf.Clamp(dir > 0 ? s + 4 * T : s, 0f, path.Length);
            if (s1 - s0 < Epsilon) return;
            Vector2[] Section(float at)
            {
                path.Sample(at, out Vector3 p, out _);
                float bottom = Mathf.Min(ground - (segment.Placed.level + p.y) - T, -4 * T);
                // A hair inside and outside the deck's faces, so they don't flicker against each other.
                return Rect(-7.5f * T - 0.002f, 7.5f * T + 0.002f, bottom, -0.002f);
            }
            TrackMeshBuilder.Prism(data, path, s0, s1, Section(s0), Section(s1), true, true);
        }

        /// <summary>
        /// The overhead line of an electrified piece: a straight contact wire along the whole path and, outside
        /// tunnels, a messenger wire hanging in a curve from mast to mast, droppers between the two, and the masts
        /// with their cantilevers. Masts stand on the right of straights and ramps and on the outside of curves.
        /// Everything is a square section swept along the path into the piece's mesh: nothing moves or simulates.
        /// </summary>
        private static void BuildWires(Segment segment, Plan plan, float side, bool poles, TrackMeshData wireData,
                                       TrackMeshData mastData)
        {
            ITrackPath path = segment.Path;
            int steps = Mathf.Max(1, Mathf.CeilToInt(path.Length * 8f));

            // Cut the path evenly, and at every mast so the wire's low and high points stay where they belong.
            var cuts = new List<float>();
            for (int i = 0; i <= steps; i++) cuts.Add(path.Length * i / steps);
            foreach (var hold in plan.holds)
                if (hold.s > Epsilon && hold.s < path.Length - Epsilon) cuts.Add(hold.s);
            cuts.Sort();

            Vector2[] contact = Wire(ContactHeight);
            for (int i = 0; i + 1 < cuts.Count; i++)
            {
                float s0 = cuts[i], s1 = cuts[i + 1];
                if (s1 - s0 < Epsilon) continue;
                bool first = i == 0, last = i + 2 == cuts.Count;
                TrackMeshBuilder.Prism(wireData, path, s0, s1, contact, contact, first, last);
                if (!plan.tunnel)
                    TrackMeshBuilder.Prism(wireData, path, s0, s1, Wire(MessengerHeight(plan.holds, s0)),
                                           Wire(MessengerHeight(plan.holds, s1)), first, last);
            }
            if (plan.tunnel) return;

            // Droppers at the quarter points of each span. A span reaching past the piece is cut at its ends, so
            // the neighbour draws the others; one falling right on a joint belongs to the piece it starts.
            for (int i = 0; i + 1 < plan.holds.Count; i++)
                for (int quarter = 1; quarter < 4; quarter++)
                {
                    float s = Mathf.Lerp(plan.holds[i].s, plan.holds[i + 1].s, quarter * 0.25f);
                    if (s < -Epsilon || s >= path.Length - Epsilon) continue;
                    float bottom = ContactHeight + WireSize * 0.5f;
                    float top = MessengerHeight(plan.holds, s) - WireSize * 0.5f;
                    if (top - bottom < 0.6f * T) continue;
                    path.Sample(Mathf.Max(0f, s), out Vector3 at, out Vector3 forward);
                    wireData.Box(at + Vector3.up * (bottom + top) * 0.5f, Facing(forward),
                                 new Vector3(DropperSize, top - bottom, DropperSize));
                }

            if (!poles) return;
            foreach (var mast in plan.masts) BuildMast(path, mast.s, mast.bottom, side, mastData);
        }

        private static Vector2[] Wire(float height) =>
            Rect(-WireSize * 0.5f, WireSize * 0.5f, height - WireSize * 0.5f, height + WireSize * 0.5f);

        /// <summary>The messenger wire's height at a distance: a parabola hanging between two holds.</summary>
        private static float MessengerHeight(List<(float s, bool anchor)> holds, float s)
        {
            int i = 0;
            while (i + 2 < holds.Count && s > holds[i + 1].s) i++;
            var a = holds[i];
            var b = holds[i + 1];
            float span = b.s - a.s;
            float ha = a.anchor ? ContactHeight : HoldHeight, hb = b.anchor ? ContactHeight : HoldHeight;
            if (span < Epsilon) return Mathf.Max(ha, hb);
            float t = Mathf.Clamp01((s - a.s) / span);
            float sag = Mathf.Min(MaxSag, SagPerTileSquared * span * span);
            if (a.anchor || b.anchor) sag = Mathf.Min(sag, 0.8f * T); // already on its way down
            return Mathf.Max(ContactHeight, Mathf.Lerp(ha, hb, t) - sag * 4f * t * (1f - t));
        }

        /// <summary>
        /// A slim pole just off the ballast, with a top arm that carries the messenger wire, a diagonal stay under
        /// it and a thin registration arm that holds the contact wire.
        /// </summary>
        private static void BuildMast(ITrackPath path, float s, float bottom, float side, TrackMeshData data)
        {
            path.Sample(s, out Vector3 at, out Vector3 forward);
            Quaternion turn = Facing(forward);
            Vector3 right = turn * Vector3.right;
            Vector3 Point(float x, float y) => at + right * (x * T * side) + Vector3.up * (y * T);

            // A bar in the cross-section from (x0, y0) to (x1, y1), in texels, square and `size` texels thick.
            void Bar(float x0, float y0, float x1, float y1, float size)
            {
                Vector3 from = Point(x0, y0), to = Point(x1, y1);
                Vector3 along = to - from;
                Quaternion rotation = Quaternion.LookRotation(along, Vector3.Cross(along, turn * Vector3.forward));
                data.Box((from + to) * 0.5f, rotation, new Vector3(size * T, size * T, along.magnitude));
            }

            const float pole = 7.9f;
            Bar(pole, bottom / T, pole, 25f, 1.2f);          // pole
            Bar(pole, 23.5f, -1f, 23.5f, 0.7f);              // top arm, under the messenger
            Bar(pole, 21.2f, 3f, 23.4f, 0.5f);               // stay
            Bar(pole, 20.75f, -0.4f, 20.55f, 0.35f);         // registration arm to the contact wire
        }

        private static Quaternion Facing(Vector3 forward) =>
            Quaternion.LookRotation(new Vector3(forward.x, 0f, forward.z), Vector3.up);

        /// <summary>Puts the parts that have triangles on the piece as one unsaved mesh.</summary>
        private void Attach(Segment segment, Built b, params (TrackMeshData data, Material material)[] parts)
        {
            var used = new List<TrackMeshData>();
            var materials = new List<Material>();
            foreach (var (data, material) in parts)
            {
                if (data.IsEmpty) continue;
                used.Add(data);
                materials.Add(material);
            }
            if (used.Count == 0) return;

            b.mesh = new Mesh { name = "TrackSupports", hideFlags = HideFlags.DontSave };
            TrackMeshBuilder.Fill(b.mesh, used.ToArray());
            BuildCount++;

            b.root = new GameObject(SupportsName, typeof(MeshFilter), typeof(MeshRenderer)) { hideFlags = HideFlags.DontSave };
            b.root.transform.SetParent(segment.Instance.transform, false);
            b.root.layer = segment.Instance.layer;
            b.root.GetComponent<MeshFilter>().sharedMesh = b.mesh;
            var renderer = b.root.GetComponent<MeshRenderer>();
            renderer.sharedMaterials = materials.ToArray();
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
        }

        #endregion

        #region Portals

        /// <summary>
        /// A portal on every joint where a tunnel meets a piece that isn't one, or ends in the open: not where the
        /// ground beyond is tunnel deep too (an end inside a hill).
        /// </summary>
        private void RefreshPortals()
        {
            var wanted = new HashSet<Vector3Int>();
            if (portalPrefab != null)
                foreach (Joint joint in network.Joints)
                {
                    if (!TryGetPortal(joint, out Vector2Int outward)) continue;
                    wanted.Add(joint.Key);
                    Quaternion rotation = world.transform.rotation *
                                          Quaternion.LookRotation(new Vector3(outward.x, 0f, outward.y), Vector3.up);
                    if (portals.TryGetValue(joint.Key, out GameObject portal) && portal != null)
                    {
                        portal.transform.SetPositionAndRotation(joint.Position, rotation);
                        continue;
                    }
                    if (portalRoot == null)
                    {
                        portalRoot = new GameObject("Tunnel Portals") { hideFlags = HideFlags.DontSave }.transform;
                        portalRoot.SetParent(world.transform, false);
                    }
                    portal = Instantiate(portalPrefab, joint.Position, rotation, portalRoot);
                    portal.hideFlags = HideFlags.DontSave;
                    portal.transform.localScale = Vector3.one * world.VoxelSize;
                    portals[joint.Key] = portal;
                }

            var stale = new List<Vector3Int>();
            foreach (var kv in portals)
                if (!wanted.Contains(kv.Key)) stale.Add(kv.Key);
            foreach (Vector3Int key in stale)
            {
                DestroySafe(portals[key]);
                portals.Remove(key);
            }
        }

        private bool TryGetPortal(Joint joint, out Vector2Int outward)
        {
            outward = default;
            Segment plus = TunnelOn(joint.Plus), minus = TunnelOn(joint.Minus);
            if ((plus == null) == (minus == null)) return false;
            outward = plus != null ? new Vector2Int(-joint.Axis.x, -joint.Axis.y) : joint.Axis;
            Vector2 beyond = new Vector2(joint.Key.x, joint.Key.y) * 0.5f + (Vector2)outward * 0.5f;
            Segment tunnel = plus ?? minus;
            return !Ground(tunnel, ColumnAt(beyond), out int min, out _) ||
                   min < joint.Level + TrackPlacement.Cover;
        }

        private Segment TunnelOn(List<SegmentEnd> side)
        {
            foreach (SegmentEnd end in side)
                if (network.IsTunnel(end.Segment)) return end.Segment;
            return null;
        }

        #endregion

        private static void DestroySafe(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }
    }
}
