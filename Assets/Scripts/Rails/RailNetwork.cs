using System;
using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>A tile edge midpoint at one level, where track ends meet.</summary>
    public sealed class Joint
    {
        /// <summary>Doubled world-grid coordinates of the tile edge midpoint (x, y) and the level (z); exact integers.</summary>
        public Vector3Int Key;
        /// <summary>Height of the joint, in voxels: the level of the ends that meet here.</summary>
        public int Level => Key.z;
        /// <summary>Crossing direction: (1, 0) if Key.x is even, (0, 1) if Key.y is even.</summary>
        public Vector2Int Axis;
        /// <summary>World position, from the first segment end attached.</summary>
        public Vector3 Position;
        /// <summary>Ends whose piece lies on the +Axis side.</summary>
        public readonly List<SegmentEnd> Plus = new List<SegmentEnd>(1);
        /// <summary>Ends whose piece lies on the -Axis side.</summary>
        public readonly List<SegmentEnd> Minus = new List<SegmentEnd>(1);

        /// <summary>Whether the +Axis (side &gt; 0) or -Axis side has no track.</summary>
        public bool IsOpen(int side) => (side > 0 ? Plus : Minus).Count == 0;
    }

    /// <summary>One end of a segment: End 0 = path start (s = 0), 1 = path end.</summary>
    public struct SegmentEnd
    {
        public Segment Segment;
        public int End;
    }

    /// <summary>
    /// A joint side with two or more segment ends (docs/RailNetwork.md section 4.1): a train arriving at the joint from
    /// the other side must choose one. All choices of a junction belong to one piece (the one with the points).
    /// </summary>
    public sealed class Junction
    {
        public Joint Joint;
        /// <summary>+1: the ends on the joint's Plus side, -1: Minus.</summary>
        public int Side;
        /// <summary>The choices.</summary>
        public readonly List<SegmentEnd> Ends = new List<SegmentEnd>();
        /// <summary>The piece the choices belong to.</summary>
        public GameObject Piece;
    }

    /// <summary>One route of a placed track piece: an edge of the track graph.</summary>
    public sealed class Segment
    {
        public GameObject Instance;
        public TrackPiece Piece;
        public int Route;
        public ITrackPath Path;
        public float Length;
        /// <summary>The terrain block the piece is placed on, and its placement there.</summary>
        internal VoxelTerrain Block;
        internal VoxelTerrain.PlacedObject Placed;
        /// <summary>The placed level, in voxels.</summary>
        public int Level => Placed != null ? Placed.level : 0;
        /// <summary>The route's data.</summary>
        public TrackRoute RouteData => Piece.Routes[Route];
        /// <summary>Which points setting the route needs: -1 any, 0 normal, 1 reverse.</summary>
        public int Points => Piece != null ? Piece.Routes[Route].Points : -1;
        /// <summary>The route's speed limit in tiles per second, 0 for none.</summary>
        public float SpeedLimit => Piece != null ? Piece.Routes[Route].speedLimit : 0f;
        /// <summary>Whether the piece has overhead wires.</summary>
        public bool Electrified => Placed != null && (Placed.trackFlags & VoxelTerrain.ElectrifiedFlag) != 0;
        /// <summary>[0] at s = 0, [1] at s = Length.</summary>
        public readonly Joint[] Joints = new Joint[2];

        private bool valid;

        /// <summary>False once its piece is gone.</summary>
        public bool IsValid
        {
            get => valid && Instance != null;
            internal set => valid = value;
        }

        /// <summary>World position and direction at distance <paramref name="s"/> (towards s = Length).</summary>
        public void Sample(float s, out Vector3 position, out Vector3 forward)
        {
            // Local path point -> world through the placed instance (handles the tilt on slopes).
            Path.Sample(Mathf.Clamp(s, 0f, Length), out Vector3 p, out Vector3 f);
            position = Instance.transform.TransformPoint(p);
            forward = Instance.transform.TransformDirection(f).normalized;
        }
    }

    /// <summary>
    /// The track graph of a <see cref="VoxelWorld"/>, built from the placed track pieces (<see cref="TrackPiece"/>).
    /// Pieces join where their ends meet at the same tile edge midpoint from opposite sides.
    ///
    /// It is never edited by hand: whenever the world's occupancy map changes (load, Undo/Redo, Generate/Clear, a
    /// block enabled or disabled, an object placed, removed or turned by anything) the next query rebuilds it, and
    /// re-attaches every <see cref="TrackStop"/>. A piece that is still there keeps its <see cref="Segment"/> object,
    /// so positions held by trains stay valid. Distances are in tiles.
    /// </summary>
    [RequireComponent(typeof(VoxelWorld))]
    [DisallowMultipleComponent]
    public partial class RailNetwork : MonoBehaviour
    {
        /// <summary>How far the distance searches go, in tiles.</summary>
        public const float MaxSearchDistance = 10000f;
        private const int MaxSteps = 10000;
        private const float StopSnapDistance = 0.75f;
        private const float OverlapDistance = 0.25f; // tracks this close in XZ are told apart by height

        [Tooltip("Draw the track graph in the Scene view outside Play mode too.")]
        [SerializeField] private bool drawInEditor;

        [SerializeField, Tooltip("Trains collide, derail and are damaged (docs/TrainCollisions.md). Off: they pass " +
                                 "through each other away from signals.")]
        private bool accidents;

        [SerializeField, Tooltip("Vehicles a crash throws off the rails tumble with physics for a few seconds " +
                                 "(docs/TrainCollisions.md). Off: they are only posed beside the track.")]
        private bool wreckPhysics = true;

        /// <summary>Whether derailed vehicles tumble with physics (needs the world's colliders), or are only posed.</summary>
        public bool WreckPhysics { get => wreckPhysics; set => wreckPhysics = value; }

        /// <summary>Whether trains collide and are damaged (docs/TrainCollisions.md).</summary>
        public bool Accidents { get => accidents; set => accidents = value; }

        private VoxelWorld world;
        private readonly Dictionary<Vector3Int, Joint> joints = new Dictionary<Vector3Int, Joint>();
        // Keyed by piece instance and route, so a piece keeps its Segment object across rebuilds.
        private readonly Dictionary<(GameObject, int), Segment> segments = new Dictionary<(GameObject, int), Segment>();
        // World column -> segments whose piece covers it (for nearest-point queries).
        private readonly Dictionary<Vector2Int, List<Segment>> byColumn = new Dictionary<Vector2Int, List<Segment>>();
        private readonly List<OpenEnd> openEnds = new List<OpenEnd>();
        private readonly List<Junction> junctions = new List<Junction>();
        private int builtOccupancyVersion = -1;
        private int builtStopVersion = -1;
        private int builtSignalVersion = -1;
        // Signals attached to each segment, for the router and the trains.
        private readonly Dictionary<Segment, List<TrackSignal>> signalsOn = new Dictionary<Segment, List<TrackSignal>>();
        private bool warnedBranch;

        private readonly List<Vector2Int> columnBuffer = new List<Vector2Int>();
        private readonly HashSet<(GameObject, int)> seen = new HashSet<(GameObject, int)>();
        private readonly List<(GameObject, int)> gone = new List<(GameObject, int)>();
        private readonly HashSet<Segment> candidates = new HashSet<Segment>();
        private readonly HashSet<Vector2Int> visited = new HashSet<Vector2Int>();
        private readonly List<(Segment, float, float)> nearest = new List<(Segment, float, float)>();
        private readonly List<(Segment, float, float, float)> hits = new List<(Segment, float, float, float)>();

        /// <summary>Goes up on every rebuild.</summary>
        public int Version { get; private set; }
        /// <summary>Raised after a rebuild.</summary>
        public event Action Changed;

        public VoxelWorld World => world != null ? world : (world = GetComponent<VoxelWorld>());

        public IReadOnlyCollection<Segment> Segments
        {
            get { EnsureBuilt(); return segments.Values; }
        }

        public IReadOnlyCollection<Joint> Joints
        {
            get { EnsureBuilt(); return joints.Values; }
        }

        /// <summary>Every joint with an open side (rebuilt with the network).</summary>
        public IReadOnlyList<OpenEnd> OpenEnds
        {
            get { EnsureBuilt(); return openEnds; }
        }

        private RailRouter router;

        /// <summary>The A* route finder over this network.</summary>
        public RailRouter Router => router ?? (router = new RailRouter(this));

        /// <summary>Every joint side with more than one way on (rebuilt with the network).</summary>
        public IReadOnlyList<Junction> Junctions
        {
            get { EnsureBuilt(); return junctions; }
        }

        /// <summary>The segment of one route of a placed piece, or null.</summary>
        public Segment GetSegment(GameObject instance, int route)
        {
            EnsureBuilt();
            return instance != null && segments.TryGetValue((instance, route), out Segment s) ? s : null;
        }

        /// <summary>Whether a segment's piece is a tunnel (ground over every tile of it).</summary>
        public bool IsTunnel(Segment segment) =>
            segment != null && segment.IsValid && TrackPlacement.IsTunnel(segment.Block, segment.Placed);

        private float VoxelSize => World != null ? World.VoxelSize : 1f;

        private void OnEnable()
        {
            builtOccupancyVersion = -1;
            CrashWarmup.Run(); // so the first crash doesn't compile its code on the spot (Editor only)
        }

        private void LateUpdate()
        {
            NoticeDeletedTrack();
            EnsureBuilt();
            TickSignals(Time.deltaTime);
            TickCrashes();
            TickPlaybacks(Time.deltaTime * CrashConstants.CrashTimeScale);
        }

        /// <summary>Track deleted by hand (in the Hierarchy) doesn't tell the occupancy map; this does.</summary>
        private void NoticeDeletedTrack()
        {
            foreach (Segment s in segments.Values)
            {
                if (s.Instance != null) continue;
                World.Occupancy.MarkDirty();
                return;
            }
        }

        #region Ground edits

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
#endif
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void HookGroundEdits() => VoxelTerrain.GroundEditCheck = CheckGroundEdit;

        /// <summary>
        /// The terrain edit rule (docs/TrackBuilding.md section 7): an edit that would leave a track over the column
        /// inside the ground, under water or without enough cover is refused.
        /// </summary>
        private static string CheckGroundEdit(VoxelTerrain block, int x, int z, int[] corners, int water) =>
            TrackPlacement.CheckGroundChange(block, new TrackPlacement.GroundChange
            {
                column = block.ColumnOrigin + new Vector2Int(x, z),
                corners = corners,
                water = water,
            });

        #endregion

        #region Building

        /// <summary>Rebuilds the graph if the placed objects (or the set of stops) may have changed.</summary>
        public void EnsureBuilt()
        {
            if (World == null) return;
            VoxelOccupancy occupancy = World.Occupancy;
            if (occupancy.IsStale) occupancy.Rebuild(World.Blocks);
            if (occupancy.Version == builtOccupancyVersion && TrackStop.RegistryVersion == builtStopVersion &&
                TrackSignal.RegistryVersion == builtSignalVersion) return;

            Build();
            DropInvalidIntervals();
            builtOccupancyVersion = occupancy.Version;
            builtStopVersion = TrackStop.RegistryVersion;
            builtSignalVersion = TrackSignal.RegistryVersion;
            Version++;
            AttachStops();
            AttachSignals();
            Changed?.Invoke();
        }

        private void Build()
        {
            joints.Clear();
            byColumn.Clear();
            seen.Clear();

            foreach (VoxelTerrain block in World.Blocks)
            {
                if (block == null || !block.isActiveAndEnabled) continue;
                Vector2Int origin = block.ColumnOrigin;
                foreach (VoxelTerrain.PlacedObject p in block.PlacedObjects)
                {
                    if (p == null) continue;
                    // The category test skips the thousands of decorations without touching their objects.
                    if (p.prefab != null && p.prefab.Category != VoxelPlaceableCategory.Track) continue;
                    if (p.instance == null || !p.instance.TryGetComponent(out TrackPiece piece)) continue;
                    AddPiece(block, p, piece, origin + new Vector2Int(p.x, p.z));
                }
            }

            gone.Clear();
            foreach (var kv in segments)
                if (!seen.Contains(kv.Key)) gone.Add(kv.Key);
            foreach (var key in gone)
            {
                segments[key].IsValid = false;
                segments.Remove(key);
            }

            junctions.Clear();
            foreach (Joint joint in joints.Values)
                for (int side = -1; side <= 1; side += 2)
                {
                    List<SegmentEnd> ends = side > 0 ? joint.Plus : joint.Minus;
                    if (ends.Count < 2) continue;
                    var junction = new Junction { Joint = joint, Side = side, Piece = ends[0].Segment.Instance };
                    junction.Ends.AddRange(ends);
                    junctions.Add(junction);
                }

            openEnds.Clear();
            foreach (Joint joint in joints.Values)
            {
                bool plus = joint.Plus.Count > 0, minus = joint.Minus.Count > 0;
                if (plus == minus) continue;
                openEnds.Add(new OpenEnd
                {
                    joint = joint,
                    end = plus ? joint.Plus[0] : joint.Minus[0],
                    point = new Vector2(joint.Key.x, joint.Key.y) * 0.5f,
                    level = joint.Level,
                    dir = plus ? new Vector2Int(-joint.Axis.x, -joint.Axis.y) : joint.Axis,
                    worldPosition = joint.Position,
                });
            }
        }

        private void AddPiece(VoxelTerrain block, VoxelTerrain.PlacedObject p, TrackPiece piece, Vector2Int column)
        {
            block.GetFootprintColumns(p.prefab, p.x, p.z, p.slot, p.rotation, columnBuffer);

            for (int i = 0; i < piece.Routes.Count; i++)
            {
                var key = (p.instance, i);
                if (!segments.TryGetValue(key, out Segment segment))
                {
                    segment = new Segment();
                    segments.Add(key, segment);
                }
                seen.Add(key);
                segment.Instance = p.instance;
                segment.Block = block;
                segment.Placed = p;
                segment.Piece = piece;
                segment.Route = i;
                segment.Path = piece.CreatePath(i);
                segment.Length = segment.Path.Length;
                segment.IsValid = true;

                TrackRoute route = piece.Routes[i];
                int level = p.hasLevel ? p.level : block.GetHeight(p.x, p.z);
                AddEnd(segment, 0, piece.Ends[route.from], column, p.rotation, level);
                AddEnd(segment, 1, piece.Ends[route.to], column, p.rotation, level);

                foreach (Vector2Int c in columnBuffer)
                {
                    if (!byColumn.TryGetValue(c, out List<Segment> list))
                    {
                        list = new List<Segment>(1);
                        byColumn.Add(c, list);
                    }
                    list.Add(segment);
                }
            }
        }

        /// <summary>
        /// The joint key of a piece end: its tile edge midpoint in doubled world-grid coordinates, and its level
        /// (the piece's level plus the end's rise). An edge midpoint has one whole coordinate (the edge line, even
        /// once doubled) and one half coordinate.
        /// </summary>
        public static Vector3Int JointKey(Vector2Int column, TrackEnd end, int rotation, int level)
        {
            Vector2 q = TrackPaths.Rotate(end.point, rotation);
            return new Vector3Int(Mathf.RoundToInt(2f * (column.x + 0.5f + q.x)),
                                  Mathf.RoundToInt(2f * (column.y + 0.5f + q.y)), level + end.rise);
        }

        /// <summary>The crossing axis of a joint: the one along its even key coordinate.</summary>
        public static Vector2Int JointAxis(Vector3Int key) => (key.x & 1) == 0 ? Vector2Int.right : Vector2Int.up;

        private void AddEnd(Segment segment, int end, TrackEnd data, Vector2Int column, int rotation, int level)
        {
            Vector3Int key = JointKey(column, data, rotation, level);
            Vector2Int outward = VoxelPlaceable.RotateCell(data.outward, rotation);
            if (!joints.TryGetValue(key, out Joint joint))
            {
                joint = new Joint { Key = key, Axis = JointAxis(key) };
                segment.Sample(end == 0 ? 0f : segment.Length, out joint.Position, out _);
                joints.Add(key, joint);
            }
            Vector2Int inward = new Vector2Int(-outward.x, -outward.y);
            if (outward != joint.Axis && inward != joint.Axis)
                Debug.LogWarning($"RailNetwork: '{segment.Instance.name}' leaves its joint {key} along {outward}, " +
                                 $"not along its axis {joint.Axis}. Check the piece's TrackPiece ends.", segment.Instance);
            (inward == joint.Axis ? joint.Plus : joint.Minus).Add(new SegmentEnd { Segment = segment, End = end });
            segment.Joints[end] = joint;
        }

        private void AttachStops()
        {
            foreach (TrackStop stop in TrackStop.All)
            {
                if (stop == null) continue;
                VoxelWorld owner = stop.GetComponentInParent<VoxelWorld>();
                if (owner != null && owner != World) continue; // another world's stop

                // Only track on the stop's own tile counts.
                Vector2Int column = ColumnOf(stop.transform.position);
                stop.StableKey = new Vector3Int(column.x, column.y, SlotOf(stop.transform.position, column));
                if (byColumn.TryGetValue(column, out List<Segment> list) &&
                    TryGetNearestIn(list, stop.transform.position, StopSnapDistance, null, out TrackPosition pos))
                    stop.Attach(pos);
                else
                    stop.Detach();
            }
        }

        private const float SignalSnapDistance = 0.75f;

        /// <summary>
        /// Attaches every signal to the track on its own tile (docs/RailNetwork.md section 6.2), facing the trains it
        /// governs. A tile with a multi-route piece leaves it unattached ("Not on a switch").
        /// </summary>
        private void AttachSignals()
        {
            signalsOn.Clear();
            foreach (TrackSignal signal in TrackSignal.All)
            {
                if (signal == null) continue;
                VoxelWorld owner = signal.GetComponentInParent<VoxelWorld>();
                if (owner != null && owner != World) continue;

                Vector2Int column = ColumnOf(signal.transform.position);
                signal.StableKey = new Vector3Int(column.x, column.y, SlotOf(signal.transform.position, column));

                if (!byColumn.TryGetValue(column, out List<Segment> list) || list.Count == 0)
                {
                    signal.Detach("Needs track");
                    continue;
                }
                bool onSwitch = false;
                foreach (Segment s in list)
                    if (s.IsValid && s.Piece.Routes.Count > 1) onSwitch = true;
                if (onSwitch)
                {
                    signal.Detach("Not on a switch");
                    continue;
                }
                // It faces oncoming trains: the governed direction is against its +Z.
                if (!TryGetNearestIn(list, signal.transform.position, SignalSnapDistance, -signal.transform.forward,
                                     out TrackPosition pos))
                {
                    signal.Detach("Needs track");
                    continue;
                }
                signal.Attach(pos);
                if (!signalsOn.TryGetValue(pos.Segment, out List<TrackSignal> on))
                    signalsOn.Add(pos.Segment, on = new List<TrackSignal>(1));
                on.Add(signal);
            }
        }

        /// <summary>The slot (as <see cref="VoxelSlot"/> numbers) a world point lies in on its column.</summary>
        private int SlotOf(Vector3 worldPoint, Vector2Int column)
        {
            Vector3 local = World.transform.InverseTransformPoint(worldPoint) / VoxelSize;
            float fx = local.x - column.x, fz = local.z - column.y;
            return fz < 0.25f ? 1 : fx > 0.75f ? 2 : fz > 0.75f ? 3 : fx < 0.25f ? 4 : 0;
        }

        /// <summary>Whether the tile under a world point has a piece with several routes (a switch or crossing).</summary>
        public bool HasSwitchAt(Vector3 worldPoint)
        {
            EnsureBuilt();
            if (!byColumn.TryGetValue(ColumnOf(worldPoint), out List<Segment> list)) return false;
            foreach (Segment s in list)
                if (s.IsValid && s.Piece.Routes.Count > 1) return true;
            return false;
        }

        private static readonly List<TrackSignal> noSignals = new List<TrackSignal>();

        /// <summary>The signals attached to a segment (both directions).</summary>
        public IReadOnlyList<TrackSignal> SignalsOn(Segment segment)
        {
            EnsureBuilt();
            return segment != null && signalsOn.TryGetValue(segment, out List<TrackSignal> list) ? list : noSignals;
        }

        /// <summary>
        /// Whether a train may enter a segment going this way: not against a one-way signal on it
        /// (docs/RailNetwork.md section 5.1).
        /// </summary>
        public bool MayEnter(TrackStep step)
        {
            if (!signalsOn.TryGetValue(step.Segment, out List<TrackSignal> list)) return true;
            foreach (TrackSignal signal in list)
                if (signal != null && signal.OneWay && signal.Attached && signal.Position.Dir != step.Dir) return false;
            return true;
        }

        #endregion

        #region Moving along the network

        /// <summary>
        /// The segment end after leaving <paramref name="from"/> through its end <paramref name="atEnd"/>; false at
        /// an open end. Where there is more than one way on (a switch), it follows the points as set.
        /// </summary>
        public bool TryGetNext(Segment from, int atEnd, out SegmentEnd next)
        {
            EnsureBuilt();
            return Next(from, atEnd, out next);
        }

        /// <summary>Every way on after leaving <paramref name="from"/> through its end <paramref name="atEnd"/>.</summary>
        public void GetNextAll(Segment from, int atEnd, List<SegmentEnd> result)
        {
            EnsureBuilt();
            result.Clear();
            List<SegmentEnd> other = OtherSide(from, atEnd);
            if (other == null) return;
            foreach (SegmentEnd e in other)
                if (e.Segment.IsValid) result.Add(e);
        }

        /// <summary>The junction a train meets when it leaves <paramref name="from"/> through <paramref name="atEnd"/>.</summary>
        public bool TryGetJunction(Segment from, int atEnd, out Junction junction)
        {
            EnsureBuilt();
            junction = null;
            List<SegmentEnd> other = OtherSide(from, atEnd);
            if (other == null || other.Count < 2) return false;
            Joint joint = from.Joints[atEnd];
            int side = other == joint.Plus ? 1 : -1;
            foreach (Junction j in junctions)
                if (j.Joint == joint && j.Side == side)
                {
                    junction = j;
                    return true;
                }
            return false;
        }

        /// <summary>The ends on the far side of the joint at an end of a segment, or null.</summary>
        private static List<SegmentEnd> OtherSide(Segment from, int atEnd)
        {
            Joint joint = from != null && from.IsValid ? from.Joints[atEnd] : null;
            if (joint == null) return null;
            foreach (SegmentEnd e in joint.Plus)
                if (e.Segment == from && e.End == atEnd) return joint.Minus;
            foreach (SegmentEnd e in joint.Minus)
                if (e.Segment == from && e.End == atEnd) return joint.Plus;
            return null;
        }

        private bool Next(Segment from, int atEnd, out SegmentEnd next)
        {
            next = default;
            List<SegmentEnd> other = OtherSide(from, atEnd);
            if (other == null || other.Count == 0) return false;
            if (other.Count == 1)
            {
                next = other[0];
                return next.Segment.IsValid;
            }

            // A switch: the choice whose route the points are set for.
            GameObject piece = other[0].Segment.Instance;
            bool samePiece = true;
            foreach (SegmentEnd e in other) samePiece &= e.Segment.Instance == piece;
            if (!samePiece && !warnedBranch)
            {
                warnedBranch = true;
                Debug.LogWarning($"RailNetwork: ways on from two pieces at joint {from.Joints[atEnd].Key}; taking the first.", this);
            }
            int setting = samePiece && IsPointsReversed(piece) ? 1 : 0;
            next = other[0];
            if (samePiece)
                foreach (SegmentEnd e in other)
                {
                    int needs = e.Segment.Points;
                    if (needs != -1 && needs != setting) continue;
                    next = e;
                    break;
                }
            return next.Segment.IsValid;
        }

        /// <summary>The way a segment end is travelled when entered through it.</summary>
        private static int EntryDir(SegmentEnd e) => e.End == 0 ? 1 : -1;

        #region Points

        /// <summary>Whether a placed piece's points are set to reverse.</summary>
        public bool IsPointsReversed(GameObject piece)
        {
            Segment s = GetSegment(piece, 0);
            return s != null && s.Block != null && s.Block.IsPointsReversed(piece);
        }

        /// <summary>Sets a piece's points (docs/RailNetwork.md section 4.2). No rebuild.</summary>
        public void SetPoints(GameObject piece, bool reverse)
        {
            Segment s = GetSegment(piece, 0);
            if (s == null || s.Block == null || !s.Piece.HasPoints) return;
            s.Block.SetPointsReversed(piece, reverse);
        }

        /// <summary>
        /// Flips a piece's points unless a train holds it; <paramref name="reason"/> then says which
        /// ("Switch is in use by Train N").
        /// </summary>
        public bool TryFlipPoints(GameObject piece, out string reason)
        {
            reason = null;
            Segment s = GetSegment(piece, 0);
            if (s == null || !s.Piece.HasPoints)
            {
                reason = "Not a switch";
                return false;
            }
            TrainController holder = HolderOf(piece); // docs/RailNetwork.md section 6.4
            if (holder != null)
            {
                reason = $"Switch is in use by {holder.TrainName}";
                return false;
            }
            SetPoints(piece, !IsPointsReversed(piece));
            GameSound.Play(SoundIds.TrackPoints, piece.transform.position);
            return true;
        }

        /// <summary>Sets a piece's points for a segment's route, if the route needs a setting.</summary>
        public void SetPointsFor(Segment segment)
        {
            if (segment == null || !segment.IsValid) return;
            int needs = segment.Points;
            if (needs < 0 || IsPointsReversed(segment.Instance) == (needs == 1)) return;
            SetPoints(segment.Instance, needs == 1);
        }

        #endregion

        /// <summary>Steps onto the next segment along the points. False at an open end (nothing changes). With
        /// <paramref name="wiredOnly"/>, track without wires counts as an open end.</summary>
        private bool StepOver(ref TrackPosition pos, bool wiredOnly)
        {
            int index = -1;
            return StepOver(ref pos, wiredOnly, null, ref index);
        }

        private readonly List<SegmentEnd> stepBuffer = new List<SegmentEnd>();

        /// <summary>Steps onto the next segment: the route's next step if it is a way on, else along the points.</summary>
        private bool StepOver(ref TrackPosition pos, bool wiredOnly, TrainRoute route, ref int routeIndex)
        {
            SegmentEnd next = default;
            bool found = false;
            int atEnd = pos.Dir > 0 ? 1 : 0;
            if (route != null && routeIndex >= 0 && routeIndex + 1 < route.Steps.Count)
            {
                TrackStep want = route.Steps[routeIndex + 1];
                List<SegmentEnd> other = OtherSide(pos.Segment, atEnd);
                if (other != null)
                    foreach (SegmentEnd e in other)
                        if (e.Segment == want.Segment && EntryDir(e) == want.Dir && e.Segment.IsValid)
                        {
                            next = e;
                            found = true;
                            break;
                        }
            }

            if (!found && !Next(pos.Segment, atEnd, out next)) return false;
            if (wiredOnly && !next.Segment.Electrified) return false;
            if (route != null) routeIndex = found ? routeIndex + 1 : -1;
            pos.Segment = next.Segment;
            pos.S = next.End == 0 ? 0f : next.Segment.Length;
            pos.Dir = EntryDir(next);
            return true;
        }

        private static float Remaining(TrackPosition pos) => pos.Dir > 0 ? pos.Segment.Length - pos.S : pos.S;

        /// <summary>
        /// Moves <paramref name="pos"/> forward by <paramref name="distance"/> (&gt;= 0). Returns the distance
        /// actually moved: less when it reaches an open end (or, with <paramref name="wiredOnly"/>, where the
        /// wires stop).
        /// </summary>
        public float Advance(ref TrackPosition pos, float distance, bool wiredOnly = false)
        {
            int index = -1;
            return Advance(ref pos, distance, wiredOnly, null, ref index);
        }

        /// <summary>
        /// Moves <paramref name="pos"/> forward like <see cref="Advance(ref TrackPosition,float,bool)"/>, following
        /// <paramref name="route"/> from its step <paramref name="routeIndex"/> (the step <paramref name="pos"/> is
        /// on). At a joint it takes the route's next step when that is one of the ways on; otherwise it follows the
        /// points as set and sets <paramref name="routeIndex"/> to -1 (off the route). Every segment entered is added
        /// to <paramref name="entered"/> when given.
        /// </summary>
        public float Advance(ref TrackPosition pos, float distance, bool wiredOnly, TrainRoute route, ref int routeIndex,
                             List<TrackStep> entered = null)
        {
            EnsureBuilt();
            if (!pos.IsValid || distance <= 0f) return 0f;
            float left = distance;
            for (int i = 0; i < MaxSteps; i++)
            {
                float remaining = Remaining(pos);
                if (left <= remaining)
                {
                    pos.S += pos.Dir * left;
                    return distance;
                }
                left -= remaining;
                if (!StepOver(ref pos, wiredOnly, route, ref routeIndex))
                {
                    pos.S = pos.Dir > 0 ? pos.Segment.Length : 0f;
                    break;
                }
                entered?.Add(new TrackStep(pos.Segment, pos.Dir));
            }
            return distance - left;
        }

        /// <summary>
        /// Distance along the track from <paramref name="from"/> (in its direction) to the point
        /// (<paramref name="target"/>, <paramref name="targetS"/>), up to <paramref name="maxDistance"/>.
        /// </summary>
        public bool TryDistanceTo(TrackPosition from, Segment target, float targetS, float maxDistance, out float distance,
                                  bool wiredOnly = false)
        {
            EnsureBuilt();
            distance = 0f;
            if (!from.IsValid || target == null || !target.IsValid) return false;
            TrackPosition pos = from;
            float total = 0f;
            for (int i = 0; i < MaxSteps; i++)
            {
                if (pos.Segment == target)
                {
                    float ahead = (targetS - pos.S) * pos.Dir;
                    if (ahead >= -0.001f)
                    {
                        float d = total + Mathf.Max(0f, ahead);
                        if (d > maxDistance) return false;
                        distance = d;
                        return true;
                    }
                }
                total += Remaining(pos);
                if (total > maxDistance || !StepOver(ref pos, wiredOnly)) return false;
                // Once round a loop without meeting the target: it isn't on it.
                if (pos.Segment == from.Segment && pos.Dir == from.Dir && pos.Segment != target) return false;
            }
            return false;
        }

        /// <summary>
        /// Distance from <paramref name="from"/> to the open end ahead; false if there is none within
        /// <paramref name="maxDistance"/> (a loop).
        /// </summary>
        public bool TryDistanceToEnd(TrackPosition from, float maxDistance, out float distance, bool wiredOnly = false)
        {
            EnsureBuilt();
            distance = 0f;
            if (!from.IsValid) return false;
            TrackPosition pos = from;
            float total = 0f;
            for (int i = 0; i < MaxSteps; i++)
            {
                total += Remaining(pos);
                if (total > maxDistance) return false;
                if (!StepOver(ref pos, wiredOnly))
                {
                    distance = total;
                    return true;
                }
                if (pos.Segment == from.Segment && pos.Dir == from.Dir) return false; // a loop
            }
            return false;
        }

        #endregion

        #region Nearest point

        /// <summary>The world column a world point is over.</summary>
        private Vector2Int ColumnOf(Vector3 worldPoint)
        {
            Vector3 l = World.transform.InverseTransformPoint(worldPoint) / VoxelSize;
            return new Vector2Int(Mathf.FloorToInt(l.x), Mathf.FloorToInt(l.z));
        }

        /// <summary>
        /// The track point nearest to <paramref name="worldPoint"/> (measured in XZ) within
        /// <paramref name="maxDistance"/> tiles. Where tracks overlap in XZ (a bridge or a ramp over another track),
        /// the one nearest in 3D wins. It heads towards s = Length, or whichever way agrees better with
        /// <paramref name="preferForward"/>.
        /// </summary>
        public bool TryGetNearest(Vector3 worldPoint, float maxDistance, out TrackPosition pos, Vector3? preferForward = null)
        {
            EnsureBuilt();
            pos = default;
            if (World == null) return false;
            Vector2Int column = ColumnOf(worldPoint);
            candidates.Clear();
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
                if (byColumn.TryGetValue(column + new Vector2Int(dx, dz), out List<Segment> list))
                    foreach (Segment s in list) candidates.Add(s);
            return TryGetNearestIn(candidates, worldPoint, maxDistance, preferForward, out pos);
        }

        private bool TryGetNearestIn(IEnumerable<Segment> among, Vector3 worldPoint, float maxDistance,
                                     Vector3? preferForward, out TrackPosition pos)
        {
            pos = default;
            Segment bestSegment = null;
            float bestS = 0f, best = float.PositiveInfinity;
            nearest.Clear();
            foreach (Segment segment in among)
            {
                if (!segment.IsValid) continue;
                int steps = Mathf.Max(1, Mathf.CeilToInt(segment.Length * 16f));
                float step = segment.Length / steps;
                float segmentS = 0f, segmentBest = float.PositiveInfinity;
                for (int i = 0; i <= steps; i++)
                {
                    float d = DistanceXZ(segment, i * step, worldPoint);
                    if (d < segmentBest) { segmentBest = d; segmentS = i * step; }
                }

                // Refine between the neighbouring samples (ternary search).
                float lo = Mathf.Max(0f, segmentS - step), hi = Mathf.Min(segment.Length, segmentS + step);
                for (int i = 0; i < 16; i++)
                {
                    float a = lo + (hi - lo) / 3f, b = hi - (hi - lo) / 3f;
                    if (DistanceXZ(segment, a, worldPoint) <= DistanceXZ(segment, b, worldPoint)) hi = b;
                    else lo = a;
                }
                float refinedS = (lo + hi) * 0.5f;
                float refined = DistanceXZ(segment, refinedS, worldPoint);
                if (refined < segmentBest) { segmentBest = refined; segmentS = refinedS; }

                best = Mathf.Min(best, segmentBest);
                nearest.Add((segment, segmentS, segmentBest));
            }

            if (best > maxDistance * VoxelSize) return false;
            float closest = float.PositiveInfinity;
            foreach (var (segment, s, flat) in nearest)
            {
                if (flat > Mathf.Min(best + OverlapDistance * VoxelSize, maxDistance * VoxelSize)) continue;
                segment.Sample(s, out Vector3 p, out _);
                float distance = (p - worldPoint).sqrMagnitude;
                if (distance < closest) { closest = distance; bestSegment = segment; bestS = s; }
            }
            if (bestSegment == null) return false;
            pos = new TrackPosition { Segment = bestSegment, S = bestS, Dir = 1 };
            if (preferForward.HasValue && Vector3.Dot(pos.Forward, preferForward.Value) < 0f) pos.Dir = -1;
            return true;
        }

        private const float PickRadius = 0.5f;     // tiles between the mouse ray and a centreline
        private const float PickBeyondHit = 64f;   // tiles past the terrain: tracks inside hills are reached
        private const float PickRailHeight = 0.15f;
        private const float PickDepth = 1f;        // tiles along the ray within which the nearest centreline wins

        /// <summary>
        /// The track under a mouse ray (docs/TrackBuilding.md section 6.2): among the segments of the columns the ray
        /// passes over, up to 64 tiles past the terrain it hits, the first along the ray whose centreline comes within
        /// half a tile of it. Pieces about as far along the ray as that one (its neighbours, which come within half
        /// a tile at their ends) are told apart by which centreline the ray passes closest. Tracks inside hills and
        /// under bridges are reached too.
        /// </summary>
        public bool PickSegment(Ray ray, out Segment segment) => PickSegment(ray, out segment, out _);

        public bool PickSegment(Ray ray, out Segment segment, out float s)
        {
            segment = null;
            s = 0f;
            if (World == null || Segments.Count == 0) return false;
            float terrain = World.Raycast(ray, out VoxelHit hit, out _) ? hit.distance : -1f;
            return PickSegment(ray, terrain, out segment, out s);
        }

        /// <summary>
        /// The same, for a caller that has cast the ray at the terrain already: <paramref name="terrainDistance"/>
        /// is the distance to the hit, or negative for a miss.
        /// </summary>
        public bool PickSegment(Ray ray, float terrainDistance, out Segment segment, out float s)
        {
            EnsureBuilt();
            segment = null;
            s = 0f;
            if (World == null || segments.Count == 0) return false;
            float v = VoxelSize;
            float reach = (terrainDistance >= 0f ? terrainDistance : 600f * v) + PickBeyondHit * v;

            candidates.Clear();
            visited.Clear();
            for (float t = 0f; t <= reach; t += 0.5f * v)
            {
                Vector2Int column = ColumnOf(ray.GetPoint(t));
                if (!visited.Add(column)) continue;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                    if (byColumn.TryGetValue(column + new Vector2Int(dx, dz), out List<Segment> list))
                        foreach (Segment c in list) candidates.Add(c);
            }

            hits.Clear();
            float first = float.PositiveInfinity;
            foreach (Segment candidate in candidates)
            {
                if (!candidate.IsValid) continue;
                int steps = Mathf.Max(1, Mathf.CeilToInt(candidate.Length * 16f));
                float closest = float.PositiveInfinity, closestAlong = 0f, closestS = 0f;
                for (int i = 0; i <= steps; i++)
                {
                    float at = candidate.Length * i / steps;
                    candidate.Sample(at, out Vector3 p, out _);
                    p.y += PickRailHeight * v;
                    float along = Mathf.Max(0f, Vector3.Dot(p - ray.origin, ray.direction));
                    float distance = Vector3.Distance(p, ray.GetPoint(along));
                    if (distance < closest) { closest = distance; closestAlong = along; closestS = at; }
                }
                if (closest > PickRadius * v) continue;
                first = Mathf.Min(first, closestAlong);
                hits.Add((candidate, closestS, closest, closestAlong));
            }

            float best = float.PositiveInfinity;
            foreach (var (candidate, at, distance, along) in hits)
            {
                if (along > first + PickDepth * v || distance >= best) continue;
                best = distance;
                segment = candidate;
                s = at;
            }
            return segment != null;
        }

        private static float DistanceXZ(Segment segment, float s, Vector3 point)
        {
            segment.Sample(s, out Vector3 p, out _);
            float dx = p.x - point.x, dz = p.z - point.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        #endregion

        #region Gizmos

        private void OnDrawGizmos()
        {
            if (!Application.isPlaying && !drawInEditor) return;
            NoticeDeletedTrack(); // LateUpdate doesn't run outside Play mode
            EnsureBuilt();
            float v = VoxelSize;

            foreach (Segment segment in segments.Values)
            {
                if (!segment.IsValid) continue;
                Gizmos.color = segment.Electrified ? Color.yellow : Color.cyan;
                int steps = Mathf.Max(1, Mathf.CeilToInt(segment.Length / 0.25f));
                Vector3 last = default;
                for (int i = 0; i <= steps; i++)
                {
                    segment.Sample(segment.Length * i / steps, out Vector3 p, out _);
                    p += segment.Instance.transform.up * (0.2f * v);
                    if (i > 0) Gizmos.DrawLine(last, p);
                    last = p;
                }
            }

            foreach (Joint joint in joints.Values)
            {
                Gizmos.color = joint.IsOpen(1) || joint.IsOpen(-1) ? Color.red : Color.green;
                Gizmos.DrawSphere(joint.Position + Vector3.up * (0.2f * v), 0.08f * v);
            }

            foreach (TrackSignal signal in TrackSignal.All)
            {
                if (signal == null || !signal.Attached || !signal.Position.IsValid) continue;
                Gizmos.color = signal.Aspect == SignalAspect.Clear ? Color.green : Color.red;
                Vector3 at = signal.Position.Position + Vector3.up * (0.25f * v);
                Vector3 f = signal.Position.Forward * (0.4f * v), side = Vector3.Cross(Vector3.up, f) * 0.5f;
                Gizmos.DrawLine(at - f * 0.5f, at + f * 0.5f);
                Gizmos.DrawLine(at + f * 0.5f, at + f * 0.1f + side);
                Gizmos.DrawLine(at + f * 0.5f, at + f * 0.1f - side);
                if (signal.OneWay) Gizmos.DrawWireSphere(at, 0.06f * v);
            }

            foreach (TrackStop stop in TrackStop.All)
            {
                if (stop == null) continue;
                bool attached = stop.Attached && stop.Position.IsValid;
                Gizmos.color = attached ? Color.yellow : Color.grey;
                Vector3 p = attached ? stop.Position.Position : stop.transform.position;
                Gizmos.DrawSphere(p + Vector3.up * (0.2f * v), 0.12f * v);
                if (attached) Gizmos.DrawLine(p + Vector3.up * (0.2f * v), stop.transform.position + Vector3.up * (0.6f * v));
            }

            Gizmos.color = Color.magenta;
            foreach (TrainController train in TrainController.All)
            {
                if (train == null || train.Network != this || !train.TryGetTargetPoint(out Vector3 target)) continue;
                TrainRoute r = train.Route;
                if (r == null || !r.IsValid)
                {
                    Gizmos.DrawLine(train.Front.Position + Vector3.up * (0.3f * v), target + Vector3.up * (0.3f * v));
                    continue;
                }
                // The route as a polyline, from the front to the goal.
                Vector3 last = train.Front.Position;
                for (int i = 0; i < r.Steps.Count; i++)
                {
                    TrackStep step = r.Steps[i];
                    float from = i == 0 && step.Segment == train.Front.Segment ? train.Front.S : (step.Dir > 0 ? 0f : step.Segment.Length);
                    float to = i == r.Steps.Count - 1 ? r.TargetS : (step.Dir > 0 ? step.Segment.Length : 0f);
                    int n = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(to - from) / 0.25f));
                    for (int k = 0; k <= n; k++)
                    {
                        step.Segment.Sample(Mathf.Lerp(from, to, (float)k / n), out Vector3 p, out _);
                        Gizmos.DrawLine(last + Vector3.up * (0.3f * v), p + Vector3.up * (0.3f * v));
                        last = p;
                    }
                }
            }
        }

        #endregion
    }
}
