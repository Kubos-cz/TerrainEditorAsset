using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>A stretch of one segment covered by a vehicle's body, coupler face to coupler face.</summary>
    public struct BodySpan
    {
        public ReserveSpan Span;
        public int Vehicle;
    }

    /// <summary>
    /// Train collisions (docs/TrainCollisions.md section 6.1). With <see cref="Accidents"/> on, every train also
    /// registers where its body is; two bodies that touch bump (slow) or crash: the impact runs through a
    /// <see cref="CrashChain"/> and both trains become crashed trains, which keep their occupancy and block the line.
    /// With it off, nothing here does anything.
    /// </summary>
    public partial class RailNetwork
    {
        /// <summary>Tiles between the points compared on two conflicting routes of a piece.</summary>
        private const float ContactSample = 0.125f;

        private struct Body
        {
            public TrainController Train;
            public BodySpan Span;
        }

        private readonly Dictionary<TrainController, List<BodySpan>> bodies = new Dictionary<TrainController, List<BodySpan>>();
        // Rebuilt by every check, with the lists reused.
        private readonly Dictionary<Segment, List<Body>> bodiesOn = new Dictionary<Segment, List<Body>>();
        private readonly List<List<Body>> bodyLists = new List<List<Body>>();
        private readonly List<TrainController> bodyTrains = new List<TrainController>();
        private readonly List<Segment> bodySegments = new List<Segment>();
        private readonly HashSet<(TrainController, TrainController)> contacts = new HashSet<(TrainController, TrainController)>();
        private readonly List<Vector3> samplesA = new List<Vector3>(), samplesB = new List<Vector3>();

        /// <summary>The seed of the next crash's random choices; each crash takes it and adds one.</summary>
        public int CrashSeed { get; set; } = 55;

        /// <summary>Replaces a train's body (called by the train with its occupancy).</summary>
        public void SetBody(TrainController train, IReadOnlyList<BodySpan> spans)
        {
            if (!bodies.TryGetValue(train, out List<BodySpan> list)) bodies[train] = list = new List<BodySpan>();
            list.Clear();
            foreach (BodySpan span in spans)
                if (span.Span.Segment != null && span.Span.Segment.IsValid) list.Add(span);
        }

        public void ClearBody(TrainController train) => bodies.Remove(train);

        /// <summary>A train's registered body (empty if none).</summary>
        public IReadOnlyList<BodySpan> BodyOf(TrainController train) =>
            bodies.TryGetValue(train, out List<BodySpan> list) ? list : (IReadOnlyList<BodySpan>)System.Array.Empty<BodySpan>();

        /// <summary>
        /// The contact check, after the trains have moved: bodies that touch on one segment, or meet on conflicting
        /// routes of one piece. Called from LateUpdate in Play mode; the self-test calls it itself.
        /// </summary>
        public void TickCrashes()
        {
            if (!Accidents) return;
            EnsureBuilt();

            bodyTrains.Clear();
            foreach (TrainController train in bodies.Keys)
                if (train != null) bodyTrains.Add(train);
            foreach (TrainController train in bodyTrains) train.ClearContactHold();

            foreach (List<Body> list in bodiesOn.Values) bodyLists.Add(list);
            bodiesOn.Clear();
            bodySegments.Clear();
            foreach (TrainController train in bodyTrains)
                foreach (BodySpan span in bodies[train])
                {
                    if (!span.Span.Segment.IsValid) continue;
                    if (!bodiesOn.TryGetValue(span.Span.Segment, out List<Body> list))
                    {
                        if (bodyLists.Count > 0)
                        {
                            list = bodyLists[bodyLists.Count - 1];
                            bodyLists.RemoveAt(bodyLists.Count - 1);
                            list.Clear();
                        }
                        else list = new List<Body>(4);
                        bodiesOn[span.Span.Segment] = list;
                        bodySegments.Add(span.Span.Segment);
                    }
                    list.Add(new Body { Train = train, Span = span });
                }

            contacts.Clear();
            // Collisions change trains but not the bodies, so the maps can be walked while crashing them.
            foreach (Segment segment in bodySegments)
            {
                List<Body> list = bodiesOn[segment];
                for (int i = 0; i < list.Count; i++)
                for (int j = i + 1; j < list.Count; j++)
                {
                    ReserveSpan a = list[i].Span.Span, b = list[j].Span.Span;
                    if (Mathf.Min(a.Hi, b.Hi) - Mathf.Max(a.Lo, b.Lo) < 0f) continue;
                    Contact(list[i], list[j]);
                }
            }

            // Conflicting routes of one piece: switches, crossings and crossovers.
            foreach (Segment segment in bodySegments)
            {
                int mask = segment.RouteData.conflicts;
                if (mask == 0) continue;
                for (int r = segment.Route + 1; r < segment.Piece.Routes.Count; r++)
                {
                    if ((mask & (1 << r)) == 0) continue;
                    Segment other = GetSegment(segment.Instance, r);
                    if (other == null || !bodiesOn.TryGetValue(other, out List<Body> theirs)) continue;
                    foreach (Body a in bodiesOn[segment])
                        foreach (Body b in theirs)
                            if (a.Train != b.Train && Meet(a.Span.Span, b.Span.Span)) Contact(a, b);
                }
            }
        }

        private void Contact(Body a, Body b)
        {
            if (a.Train == b.Train) return;
            if (a.Train.IsCrashed && b.Train.IsCrashed) return;
            if (contacts.Contains((a.Train, b.Train)) || contacts.Contains((b.Train, a.Train))) return;
            contacts.Add((a.Train, b.Train));
            Collide(a.Train, a.Span, b.Train, b.Span);
        }

        /// <summary>Whether two spans on different routes come within a vehicle's width of each other.</summary>
        private bool Meet(ReserveSpan a, ReserveSpan b)
        {
            SamplePoints(a, samplesA);
            SamplePoints(b, samplesB);
            float near = 2f * CrashConstants.VehicleHalfWidth;
            foreach (Vector3 p in samplesA)
                foreach (Vector3 q in samplesB)
                {
                    float x = p.x - q.x, z = p.z - q.z;
                    if (x * x + z * z < near * near) return true;
                }
            return false;
        }

        private static void SamplePoints(ReserveSpan span, List<Vector3> result)
        {
            result.Clear();
            int steps = Mathf.Max(1, Mathf.CeilToInt((span.Hi - span.Lo) / ContactSample));
            for (int i = 0; i <= steps; i++)
            {
                span.Segment.Sample(Mathf.Lerp(span.Lo, span.Hi, i / (float)steps), out Vector3 p, out _);
                result.Add(p);
            }
        }

        private static Vector3 Middle(ReserveSpan span)
        {
            span.Segment.Sample((span.Lo + span.Hi) * 0.5f, out Vector3 p, out _);
            return p;
        }

        /// <summary>One vehicle of the chain being built.</summary>
        private struct ChainSlot
        {
            public TrainController Train;
            public CrashVehicle Entry;
            public ChainBody Body;
            /// <summary>See <see cref="PlayVehicle.Sigma"/>.</summary>
            public int Sigma;
        }

        private readonly List<CrashPlayback> playbacks = new List<CrashPlayback>();

        /// <summary>The run of the latest crash (for the self-tests and the crash lab).</summary>
        public RunResult LastRun { get; private set; }

        /// <summary>Whether a crash is being played back.</summary>
        public bool CrashPlaying => playbacks.Count > 0;

        /// <summary>Plays the crashes on (docs/CrashTimeline.md): called from LateUpdate with the frame's time, and by the self-test.</summary>
        public void TickPlaybacks(float dt)
        {
            for (int i = playbacks.Count - 1; i >= 0; i--)
            {
                playbacks[i].Tick(dt);
                if (playbacks[i].Done) playbacks.RemoveAt(i);
            }
        }

        /// <summary>Two trains touching: they bump or crash.</summary>
        private void Collide(TrainController a, BodySpan spanA, TrainController b, BodySpan spanB)
        {
            Vector3 atA = Middle(spanA.Span), atB = Middle(spanB.Span);
            float approachA = a.Approach(atB, out bool aFront, out float aReach);
            float approachB = b.Approach(atA, out bool bFront, out float bReach);
            float closing = approachA + approachB;

            if (closing <= CrashConstants.BumpSpeed)
            {
                if (aFront) a.Bump();
                if (bFront) b.Bump();
                return;
            }

            // On conflicting routes one train is hit from the side: the one coming in slower (or further off).
            bool side = spanA.Span.Segment != spanB.Span.Segment;
            bool aStrikes = approachA > approachB || (Mathf.Approximately(approachA, approachB) && aReach <= bReach);

            var slots = new List<ChainSlot>();
            var coupled = new List<bool>();
            bool crashedA = a.IsCrashed, crashedB = b.IsCrashed;
            AddSide(slots, coupled, a, spanA.Vehicle, aFront, 0, atB,
                    crashedA || (side && !aStrikes), crashedA || (side && !aStrikes) ? 0f : approachA);
            AddSide(slots, coupled, b, spanB.Vehicle, bFront, 1, atA,
                    crashedB || (side && aStrikes), crashedB || (side && aStrikes) ? 0f : -approachB);

            // The crash as a whole, in time (docs/CrashTimeline.md): every vehicle with its own speed and brakes.
            int n = slots.Count, seed = CrashSeed++;
            var chainBodies = new ChainBody[n];
            for (int i = 0; i < n; i++) chainBodies[i] = slots[i].Body;
            var input = new RunInput
            {
                Bodies = chainBodies, Coupled = coupled.ToArray(), Seed = seed,
                Braking = new float[n], RoomPlus = new float[n], RoomMinus = new float[n], Facing = new int[n],
                StartAngle = new float[Mathf.Max(0, n - 1)],
            };
            for (int i = 0; i < n; i++)
            {
                ChainSlot slot = slots[i];
                input.Braking[i] = slot.Train.Braking * CrashConstants.BrakeShare * CrashConstants.MetresPerTile;
                input.Facing[i] = slot.Entry.AIsFront ? 1 : -1;
                input.RoomPlus[i] = input.RoomMinus[i] = 1e5f;
                if (slot.Sigma == 0) continue;
                slot.Train.Rooms(slot.Entry.Vehicle, out float ahead, out float behind);
                float forward = ahead * CrashConstants.MetresPerTile, back = behind * CrashConstants.MetresPerTile;
                input.RoomPlus[i] = slot.Sigma > 0 ? forward : back;
                input.RoomMinus[i] = slot.Sigma > 0 ? back : forward;
            }
            for (int i = 0; i + 1 < n; i++)
            {
                if (slots[i].Train != slots[i + 1].Train || !coupled[i]) continue;
                // The angle between two neighbouring vehicles, + when the second bends to the right of +x.
                Vector3 d0 = slots[i].Train.Vehicles[slots[i].Entry.Vehicle].transform.forward * input.Facing[i];
                Vector3 d1 = slots[i + 1].Train.Vehicles[slots[i + 1].Entry.Vehicle].transform.forward * input.Facing[i + 1];
                input.StartAngle[i] = Vector3.SignedAngle(d0, d1, Vector3.up);
            }
            RunResult run = LastRun = CrashRun.Run(input);

            var playVehicles = new List<PlayVehicle>(n);
            foreach (ChainSlot slot in slots)
                playVehicles.Add(new PlayVehicle
                {
                    Train = slot.Train, Index = slot.Entry.Vehicle, AIsFront = slot.Entry.AIsFront, Sigma = slot.Sigma,
                });
            var playback = new CrashPlayback(this, input, run, playVehicles, new List<TrainController> { a, b }, seed);
            playbacks.Add(playback);
            playback.Start();
        }

        /// <summary>
        /// Adds one train's side of the chain: A from its far end to its touching end, B the other way round; or, for a
        /// crashed train or one hit from the side, just the touching vehicle, uncoupled. <paramref name="velocity"/> is
        /// in tiles per second along +x.
        /// </summary>
        private static void AddSide(List<ChainSlot> slots, List<bool> coupled, TrainController train, int touching,
                                    bool frontTouches, int which, Vector3 otherContact, bool single, float velocity)
        {
            IReadOnlyList<RollingStock> vehicles = train.Vehicles;
            int count = vehicles.Count;
            // Whether the touching end of the whole train is its engine end (vehicle 0).
            bool engineEnd = frontTouches == train.EngineLeads;
            // A goes far -> touching, B touching -> far: vehicle indices run down for A with the engine touching.
            bool descending = (which == 0) == engineEnd;
            int length = single ? 1 : count;
            for (int k = 0; k < length; k++)
            {
                int index = single ? Mathf.Clamp(touching, 0, count - 1) : descending ? count - 1 - k : k;
                RollingStock vehicle = vehicles[index];

                // Whether the vehicle's A end (+Z, towards the engine) is its +x end in the chain.
                bool aIsFront;
                if (single)
                {
                    Vector3 axis = which == 0
                        ? otherContact - vehicle.transform.position
                        : vehicle.transform.position - otherContact;
                    aIsFront = Vector3.Dot(vehicle.transform.forward, axis) > 0f;
                }
                else aIsFront = descending;

                // The engine's outer end is its cab; an engine without cars has two.
                bool cabA = index == 0, cabB = index == 0 && count == 1;
                float yieldA = cabA ? CrashConstants.CabYield : CrashConstants.EndYield;
                float crushA = cabA ? CrashConstants.CabCrush : CrashConstants.EndCrush;
                float yieldB = cabB ? CrashConstants.CabYield : CrashConstants.EndYield;
                float crushB = cabB ? CrashConstants.CabCrush : CrashConstants.EndCrush;

                var body = new ChainBody
                {
                    Mass = Mathf.Max(1f, vehicle.emptyMass) * 1000f,
                    Length = vehicle.length * CrashConstants.MetresPerTile,
                    Velocity = velocity * CrashConstants.MetresPerTile,
                    YieldFront = aIsFront ? yieldA : yieldB,
                    CrushFront = aIsFront ? crushA : crushB,
                    UsedFront = aIsFront ? vehicle.CrushA : vehicle.CrushB,
                    YieldBack = aIsFront ? yieldB : yieldA,
                    CrushBack = aIsFront ? crushB : crushA,
                    UsedBack = aIsFront ? vehicle.CrushB : vehicle.CrushA,
                    Train = which,
                    Vehicle = index,
                };
                // Coupled to the one before it on the same side; the two trains never are.
                if (slots.Count > 0) coupled.Add(k > 0);
                // Which way chain +x lies along this train: with its front, or against it.
                int sigma = single ? 0 : which == 0 ? (frontTouches ? 1 : -1) : (frontTouches ? -1 : 1);
                slots.Add(new ChainSlot
                {
                    Train = train,
                    Entry = new CrashVehicle { ChainIndex = slots.Count, Vehicle = index, AIsFront = aIsFront },
                    Body = body, Sigma = sigma,
                });
            }
        }
    }
}
