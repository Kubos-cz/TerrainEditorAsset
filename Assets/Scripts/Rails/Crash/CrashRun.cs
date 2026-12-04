using System;
using System.Collections.Generic;

namespace TerrainEditor
{
    /// <summary>What a crash run needs besides the chain's own input. Metres, kilograms, newtons; +x from train A to B.</summary>
    public sealed class RunInput
    {
        /// <summary>As <see cref="CrashChain.Run"/> takes them.</summary>
        public ChainBody[] Bodies;
        public bool[] Coupled;
        /// <summary>Per body: m/s² its brakes hold it back from the impact on (the share of its train's braking).</summary>
        public float[] Braking;
        /// <summary>Per body: how far its centre can move along +x / -x before it runs off the end of the track (m).</summary>
        public float[] RoomPlus, RoomMinus;
        /// <summary>Per link i to i + 1: the angle in degrees between the two vehicles at the start; + bends towards +y,
        /// the right of the +x direction. Zero for a link between two trains.</summary>
        public float[] StartAngle;
        /// <summary>Per body: +1 if the vehicle faces +x (its forward end is its +x end), else -1. Turns a side along +y
        /// into the vehicle's own right or left.</summary>
        public int[] Facing;
        public int Seed;
    }

    public enum RunEventKind { Crush, Derail, Break, Rest, Kink }

    /// <summary>Something that happens in a run, in time order.</summary>
    public struct RunEvent
    {
        public float Time;
        public RunEventKind Kind;
        public int Body;
        /// <summary>Crush: -1 the -x end, +1 the +x end. Override: the end it went over the other with. Break: the link's lower body is <see cref="Body"/>.</summary>
        public int End;
        /// <summary>Crush: the end's depth of damage in texels now. Derail: how far over its threshold it was, at least 1.</summary>
        public float Value;
        public DerailMode Mode;
        /// <summary>Derail: +1 to the vehicle's own right, -1 left.</summary>
        public int Side;
        /// <summary>Derail: its speed along +x (m/s) as it left. Crush: the closing speed (m/s) of the hit that last added to it.</summary>
        public float Speed;
        /// <summary>Crush: how many texels shorter the end is now (at most <see cref="Value"/>, its depth).</summary>
        public float Shorten;
    }

    public sealed class RunResult
    {
        public float Duration;
        public List<RunEvent> Events = new List<RunEvent>();
        public int SampleCount;
        /// <summary>Per sample, per body: centre position along +x relative to its start (m), speed (m/s), still on the line.</summary>
        public List<float[]> X = new List<float[]>(), V = new List<float[]>();
        public List<bool[]> OnLine = new List<bool[]>();
        /// <summary>
        /// Per sample, per body (docs/CrashV2.md 4.3-4.4): half the sum of the angles at its two couplers (degrees, towards
        /// chain +y), its sideways load as a share of what derails it (signed, chain +y), how near an end is to climbing
        /// (closing speed over the override speed, 0 to 1; + its +x end, - its -x end), and the crush used at each end (m).
        /// </summary>
        public List<float[]> Turn = new List<float[]>(), Load = new List<float[]>(), Climb = new List<float[]>(),
                             UsedBack = new List<float[]>(), UsedFront = new List<float[]>();
        public float[] Energy, StructurePeak, Capacity, CrushBack, CrushFront;
        /// <summary>Per body: the work done on each end (J), the depth it is mangled to and how much shorter it is (texels), and the
        /// fraction of the vehicle that is damaged (0 to 1 or more), for its condition.</summary>
        public float[] HitBack, HitFront, DepthBack, DepthFront, ShortenBack, ShortenFront, Damage;
        public bool[] Destroyed;
        public DerailMode[] Mode;
        public float[] FinalSpeed;
        public bool[] Broken;
        /// <summary>J: the initial kinetic energy, and where it went.</summary>
        public double InitialKinetic, FinalKinetic, CrushWork, DampingWork, BrakeWork, PloughWork;
        public const float SampleStep = 1f / 60f;
    }

    /// <summary>
    /// A whole crash in time (docs/CrashTimeline.md section 3): every vehicle keeps its own speed, brakes, and is checked
    /// every millisecond for leaving the rails; a derailed one only ploughs and is pushed aside, and the cars behind
    /// close up and hit the pile. Pure C#, deterministic for a seed.
    /// </summary>
    public static class CrashRun
    {
        private sealed class Link
        {
            public bool Coupled, Broken, WentSolid;
            public double Start, Imperfection, Breaker = 1.0, Push;
        }

        /// <summary>Steps taken by the last run, and how many of them were the fine step (for tuning the cost).</summary>
        public static int LastSteps, LastFineSteps;

        public static RunResult Run(RunInput input)
        {
            LastSteps = LastFineSteps = 0;
            ChainBody[] def = input.Bodies;
            int n = def.Length;
            double fine = CrashConstants.TimelineStep, dt = fine;
            var result = new RunResult
            {
                Energy = new float[n], StructurePeak = new float[n], Capacity = new float[n], CrushBack = new float[n],
                CrushFront = new float[n], Destroyed = new bool[n],
                HitBack = new float[n], HitFront = new float[n], DepthBack = new float[n], DepthFront = new float[n],
                ShortenBack = new float[n], ShortenFront = new float[n], Damage = new float[n], Mode = new DerailMode[n], FinalSpeed = new float[n],
                Broken = new bool[Math.Max(0, n - 1)],
            };
            var random = new Random(unchecked(input.Seed * 15485863 + 17));

            // Bodies, with each one's seeded build.
            var b = new LinkBody[n];
            var build = new VehicleBuild[n];
            for (int i = 0; i < n; i++)
            {
                build[i] = VehicleBuild.For(input.Seed, i);
                b[i] = new LinkBody
                {
                    Mass = def[i].Mass, Length = def[i].Length, V = def[i].Velocity,
                    YieldBack = def[i].YieldBack * build[i].Strength, YieldFront = def[i].YieldFront * build[i].Strength,
                    CrushBack = def[i].CrushBack * build[i].Crush, CrushFront = def[i].CrushFront * build[i].Crush,
                    UsedBack = def[i].UsedBack, UsedFront = def[i].UsedFront,
                };
                if (i > 0) b[i].X = b[i - 1].X + (b[i - 1].Length + b[i].Length) * 0.5 - b[i - 1].UsedFront - b[i].UsedBack;
                result.Capacity[i] = (float)(2.0 * (b[i].YieldBack * b[i].CrushBack + b[i].YieldFront * b[i].CrushFront));
                result.InitialKinetic += 0.5 * b[i].Mass * b[i].V * b[i].V;
            }
            var x0 = new double[n];
            for (int i = 0; i < n; i++) x0[i] = b[i].X;

            // Links between neighbours, made when first needed.
            var links = new Dictionary<long, Link>();
            Link LinkOf(int i, int j)
            {
                long key = (long)i * n + j;
                if (links.TryGetValue(key, out Link link)) return link;
                link = new Link();
                var seeded = new Random(unchecked(input.Seed * 104729 + i * 131 + j));
                // Normal, with its own sign (Box-Muller).
                double u1 = 1.0 - seeded.NextDouble(), u2 = seeded.NextDouble();
                link.Imperfection = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2) * CrashConstants.Imperfection;
                link.Breaker = 0.7 + 0.6 * seeded.NextDouble();
                if (j == i + 1)
                {
                    link.Coupled = input.Coupled != null && i < input.Coupled.Length && input.Coupled[i];
                    link.Start = input.StartAngle != null && i < input.StartAngle.Length ? input.StartAngle[i] : 0.0;
                    link.Start = Math.Max(-CrashConstants.MaxCouplerAngle, Math.Min(CrashConstants.MaxCouplerAngle, link.Start));
                }
                links[key] = link;
                return link;
            }

            var chain = new List<int>(n);
            for (int i = 0; i < n; i++) chain.Add(i);
            var chainLinks = new List<Link>(n); // chainLinks[k] joins chain[k] and chain[k + 1]
            void RebuildLinks()
            {
                chainLinks.Clear();
                for (int k = 0; k + 1 < chain.Count; k++) chainLinks.Add(LinkOf(chain[k], chain[k + 1]));
            }
            RebuildLinks();
            var leaving = new List<int>();
            var lastUsed = new double[n, 2];
            var onLine = new bool[n];
            var exited = new bool[n];
            for (int i = 0; i < n; i++) onLine[i] = true;
            var lastLateral = new double[n];
            // The kink each end of a vehicle has once its neighbour on that side has derailed: direction and size (deg).
            var kinkDir = new int[n, 2]; // [body, 0 = -x end, 1 = +x end]
            var kinkSize = new double[n, 2];
            var lateral = new double[n];
            var force = new double[n];
            var structure = new double[n];
            var lastTexels = new int[n, 2];
            // The work done on each end (J), and the closing speed of the hit that last added to it.
            var hit = new double[n, 2];
            var hitSpeed = new double[n, 2];
            var lastDepth = new int[n, 2];
            var lastUsedEnd = new double[n, 2];
            var endChanged = new bool[n, 2]; // an end whose depth may have changed since the last check
            var lastShorten = new int[n, 2];
            // An engine's cab end is twice as strong (its yield is): it crumples less deep for the same hit.
            var cab = new double[n, 2];
            for (int i = 0; i < n; i++)
            {
                cab[i, 0] = Math.Max(1.0, Math.Round(def[i].YieldBack / CrashConstants.EndYield));
                cab[i, 1] = Math.Max(1.0, Math.Round(def[i].YieldFront / CrashConstants.EndYield));
            }

            // The work of a link, shared between its two facing ends (docs/CrashCrumple.md section 3.2).
            void AddHit(int i, int j, double work, double closing)
            {
                if (work <= 0) return;
                double toI, toJ;
                if (onLine[i] && onLine[j])
                {
                    double wi = 1.0 / b[i].YieldFront, wj = 1.0 / b[j].YieldBack; // the weaker end takes more
                    toI = work * wi / (wi + wj);
                    toJ = work - toI;
                }
                else if (onLine[i]) { toI = work * CrashConstants.PileShare; toJ = 0; }
                else if (onLine[j]) { toI = 0; toJ = work * CrashConstants.PileShare; }
                else { toI = toJ = work * 0.5; }
                hit[i, 1] += toI; hitSpeed[i, 1] = closing; endChanged[i, 1] = true;
                hit[j, 0] += toJ; hitSpeed[j, 0] = closing; endChanged[j, 0] = true;
            }

            // The depth an end is mangled to by what it has been hit with. A destroyed vehicle is mangled to the most, at both ends.
            double DepthOf(int body, int end)
            {
                if (result.Destroyed[body]) return CrashConstants.CrumpleMax + 4.0;
                double max = cab[body, end] > 1.5 ? CrashConstants.CabCrumpleMax : CrashConstants.CrumpleMax;
                double scale = CrashConstants.HitScale * build[body].Strength * cab[body, end];
                double factor = end == 0 ? build[body].EndFactorBack : build[body].EndFactorFront;
                double felt = Math.Max(0.0, hit[body, end] - CrashConstants.HitThreshold);
                return max * (1.0 - Math.Exp(-felt / scale)) * build[body].Crush * factor;
            }
            double nextSample = 0, time = 0;
            var buckleTime = new double[n];
            bool impact = true; // whether a link is closing at speed: then the step is the fine one
            int offLine = 0, tick = 0;

            void Sample()
            {
                var xs = new float[n]; var vs = new float[n]; var on = new bool[n];
                for (int i = 0; i < n; i++) { xs[i] = (float)(b[i].X - x0[i]); vs[i] = (float)b[i].V; on[i] = onLine[i]; }
                result.X.Add(xs); result.V.Add(vs); result.OnLine.Add(on);
                result.SampleCount++;
                // What the playback shows before an event (read only: the run goes on the same).
                var turn = new float[n]; var load = new float[n]; var climb = new float[n]; var ub = new float[n]; var uf = new float[n];
                for (int i = 0; i < n; i++)
                {
                    ub[i] = (float)b[i].UsedBack;
                    uf[i] = (float)b[i].UsedFront;
                    if (!onLine[i]) continue;
                    double threshold = CrashConstants.BuckleLV * build[i].Grip * b[i].Mass * CrashConstants.Gravity;
                    load[i] = (float)(lateral[i] / threshold);
                }
                for (int k = 0; k + 1 < chain.Count; k++)
                {
                    int i = chain[k], j = chain[k + 1];
                    if (!onLine[i] || !onLine[j]) continue;
                    Link link = chainLinks[k];
                    turn[i] += (float)(0.5 * Angle(i, 1, link));
                    turn[j] += (float)(0.5 * Angle(j, 0, link));
                    double closing = b[i].V - b[j].V;
                    if (ChainLink.Compression(b[i], b[j]) <= 0 || closing <= 0) continue;
                    int lighter = b[i].Mass <= b[j].Mass ? i : j;
                    float share = (float)Math.Min(1.0, closing / (CrashConstants.OverrideSpeed * build[lighter].Climb));
                    float signed = lighter == i ? share : -share;
                    if (Math.Abs(signed) > Math.Abs(climb[lighter])) climb[lighter] = signed;
                }
                // Off the line, a body keeps what it showed last on it: the playback eases between samples, and a build-up
                // easing back to nothing in the frames before the vehicle is let go would be a jump back at the hand-over.
                if (result.Turn.Count > 0)
                {
                    float[] pt = result.Turn[result.Turn.Count - 1], pl = result.Load[result.Load.Count - 1], pc = result.Climb[result.Climb.Count - 1];
                    for (int i = 0; i < n; i++)
                        if (!onLine[i]) { turn[i] = pt[i]; load[i] = pl[i]; climb[i] = pc[i]; }
                }
                result.Turn.Add(turn); result.Load.Add(load); result.Climb.Add(climb); result.UsedBack.Add(ub); result.UsedFront.Add(uf);
            }

            void Derail(int i, DerailMode mode, int sideY, double excess, int overEnd = 0)
            {
                if (!onLine[i]) return;
                onLine[i] = false;
                offLine++;
                result.Mode[i] = mode;
                if (mode == DerailMode.Destroyed) result.Destroyed[i] = true;
                for (int e2 = 0; e2 < 2; e2++) endChanged[i, e2] = true;
                int where = chain.IndexOf(i);
                if (where > 0) { endChanged[chain[where - 1], 1] = true; }
                if (where >= 0 && where + 1 < chain.Count) { endChanged[chain[where + 1], 0] = true; }
                result.Events.Add(new RunEvent
                {
                    Time = (float)time, Kind = RunEventKind.Derail, Body = i, Mode = mode,
                    Side = sideY * (input.Facing != null && input.Facing[i] < 0 ? -1 : 1), End = overEnd,
                    Value = (float)Math.Max(1.0, excess), Speed = (float)b[i].V,
                });
                // The neighbours still on the line now feel a kink at that end: mostly to the other side (a zigzag).
                int at = chain.IndexOf(i);
                foreach (int k in new[] { at - 1, at + 1 })
                {
                    if (k < 0 || k >= chain.Count) continue;
                    int e = chain[k];
                    if (!onLine[e]) continue;
                    int end = k < at ? 1 : 0; // e's +x end faces i when e is behind it in the chain
                    kinkDir[e, end] = random.NextDouble() < CrashConstants.ZigzagOdds ? -sideY : sideY;
                }
            }

            var kinked = new bool[n];
            // An end's depth and shortening, as they grow by a texel: an event for each, so that every texel has its event.
            void CheckCrush()
            {
                for (int i = 0; i < n; i++)
                    if (!kinked[i] && result.StructurePeak[i] >= CrashConstants.KinkShare * CrashConstants.DestroyForce * build[i].Strength)
                    {
                        kinked[i] = true;
                        result.Events.Add(new RunEvent { Time = (float)time, Kind = RunEventKind.Kink, Body = i });
                    }
                for (int i = 0; i < n; i++)
                    for (int end = 0; end < 2; end++)
                    {
                        if (!endChanged[i, end] && (end == 0 ? b[i].UsedBack : b[i].UsedFront) == lastUsedEnd[i, end]) continue;
                        endChanged[i, end] = false;
                        lastUsedEnd[i, end] = end == 0 ? b[i].UsedBack : b[i].UsedFront;
                        double depth = Math.Min(DepthOf(i, end), CrashConstants.CrumpleMax + 4.0);
                        double used = end == 0 ? b[i].UsedBack : b[i].UsedFront;
                        double shorten = Math.Min(depth, VehicleDamage.Texels((float)used));
                        // An end with nothing on the line facing it may shorten further: no car shows the gap.
                        int at = chain.IndexOf(i);
                        int nb = at < 0 ? -1 : end == 1 ? (at + 1 < chain.Count ? chain[at + 1] : -1) : (at > 0 ? chain[at - 1] : -1);
                        if (at < 0 || (nb >= 0 && !onLine[nb])) shorten = Math.Max(shorten, Math.Min(depth, CrashConstants.FreeShorten * depth));
                        int d = (int)Math.Floor(depth), s = (int)Math.Floor(shorten);
                        if (d <= lastDepth[i, end] && s <= lastShorten[i, end]) continue;
                        lastDepth[i, end] = Math.Max(lastDepth[i, end], d);
                        lastShorten[i, end] = Math.Max(lastShorten[i, end], s);
                        result.Events.Add(new RunEvent
                        {
                            Time = (float)time, Kind = RunEventKind.Crush, Body = i, End = end == 0 ? -1 : 1, Value = (float)depth,
                            Speed = (float)hitSpeed[i, end], Shorten = (float)shorten,
                        });
                    }
            }

            Sample();
            nextSample = RunResult.SampleStep;
            while (time < CrashConstants.TimelineMax)
            {
                // The 1 ms step is for the impacts; while nothing closes at speed, a few times that does as well.
                tick++;
                dt = impact ? fine : fine * CrashConstants.QuietStepFactor;
                LastSteps++;
                if (impact) LastFineSteps++;
                time += dt;
                impact = false;
                Array.Clear(force, 0, n);
                Array.Clear(structure, 0, n);
                Array.Clear(lateral, 0, n);

                // Links between neighbours in the chain.
                for (int k = 0; k + 1 < chain.Count; k++)
                {
                    int i = chain[k], j = chain[k + 1];
                    Link link = chainLinks[k];
                    double c = ChainLink.Compression(b[i], b[j]);
                    if (c > -0.5 && b[i].V - b[j].V > CrashConstants.ImpactSpeed) impact = true;
                    if (c > 0)
                    {
                        double f, stru;
                        if (onLine[i] && onLine[j])
                        {
                            f = ChainLink.Compress(b[i], b[j], c, out stru, out bool solid);
                            double closing = b[i].V - b[j].V;
                            if (closing > 0) result.DampingWork += (f - stru) * closing * dt;
                            if (closing > 0) AddHit(i, j, f * closing * dt, closing);
                            if (solid && !link.WentSolid)
                            {
                                link.WentSolid = true;
                                double needed = CrashConstants.OverrideSpeed;
                                int lighter = b[i].Mass < b[j].Mass ? i : j;
                                bool close = Math.Abs(b[i].Mass - b[j].Mass) < 0.2 * Math.Max(b[i].Mass, b[j].Mass);
                                if (close) lighter = random.NextDouble() < 0.5 ? i : j;
                                if (closing > needed * build[lighter].Climb)
                                    Derail(lighter, DerailMode.Override, random.NextDouble() < 0.5 ? 1 : -1, closing / (needed * build[lighter].Climb),
                                           lighter == i ? 1 : -1);
                            }
                        }
                        else
                        {
                            // A derailed one is only pushed aside, and what it takes it takes without crushing.
                            double cap = CrashConstants.PloughPush * Math.Min(build[i].Strength, build[j].Strength);
                            double k0 = CrashConstants.EndYield / CrashConstants.ElasticTravel;
                            f = Math.Min(k0 * c, cap);
                            stru = f;
                            link.Push = Math.Max(link.Push, c);
                            double closing = b[i].V - b[j].V;
                            if (closing > 0) result.PloughWork += f * closing * dt;
                            if (closing > 0) AddHit(i, j, f * closing * dt, closing);
                        }
                        force[i] -= f;
                        force[j] += f;
                        structure[i] = Math.Max(structure[i], stru);
                        structure[j] = Math.Max(structure[j], stru);
                        // The force bends the line at the coupler: it pushes a vehicle sideways by the angle it makes.
                        // (without the damping, which is a spike of the first millisecond and not a load)
                        if (onLine[i]) lateral[i] += stru * Math.Sin(Angle(i, 1, link) * Math.PI / 180.0);
                        if (onLine[j]) lateral[j] += stru * Math.Sin(Angle(j, 0, link) * Math.PI / 180.0);
                    }
                    else if (c < -CrashConstants.CouplerSlack && link.Coupled && !link.Broken && onLine[i] && onLine[j])
                    {
                        double pull = ChainLink.Pull(b[i], b[j], -c - CrashConstants.CouplerSlack);
                        if (pull > CrashConstants.CouplerBreak * link.Breaker)
                        {
                            link.Broken = true;
                            if (j == i + 1) result.Broken[i] = true;
                            result.Events.Add(new RunEvent { Time = (float)time, Kind = RunEventKind.Break, Body = i });
                        }
                        else
                        {
                            force[i] += pull;
                            force[j] -= pull;
                        }
                    }
                }

                // Brakes hold the vehicles on the line; the ground holds the derailed ones.
                for (int i = 0; i < n; i++)
                {
                    b[i].V += force[i] / b[i].Mass * dt;
                    double decel = onLine[i]
                        ? (input.Braking != null ? input.Braking[i] : 0f)
                        : CrashConstants.PloughDecel * build[i].Slide;
                    double dv = Math.Min(Math.Abs(b[i].V), decel * dt);
                    if (dv > 0)
                    {
                        double before = b[i].V, after = before - Math.Sign(before) * dv;
                        double work = 0.5 * b[i].Mass * (before * before - after * after);
                        if (onLine[i]) result.BrakeWork += work; else result.PloughWork += work;
                        b[i].V = after;
                    }
                    b[i].X += b[i].V * dt;
                    structure[i] = Math.Max(structure[i], 0);
                    result.StructurePeak[i] = (float)Math.Max(result.StructurePeak[i], structure[i]);
                }

                // The kink of an end grows with how far the derailed neighbour has been pushed.
                for (int k = 0; offLine > 0 && k + 1 < chain.Count; k++)
                {
                    int i = chain[k], j = chain[k + 1];
                    Link link = chainLinks[k];
                    double size = Math.Min(CrashConstants.KinkMax, CrashConstants.KinkRate * link.Push);
                    if (onLine[i] && !onLine[j]) kinkSize[i, 1] = Math.Max(kinkSize[i, 1], size);
                    if (onLine[j] && !onLine[i]) kinkSize[j, 0] = Math.Max(kinkSize[j, 0], size);
                }

                // Leaving the rails, for every vehicle still on the line.
                for (int i = 0; i < n; i++)
                {
                    if (!onLine[i]) continue;
                    if (structure[i] > CrashConstants.DestroyForce * build[i].Strength)
                    {
                        int s = lastLateral[i] != 0 ? Math.Sign(lastLateral[i]) : (random.NextDouble() < 0.5 ? 1 : -1);
                        Derail(i, DerailMode.Destroyed, s, structure[i] / (CrashConstants.DestroyForce * build[i].Strength));
                        continue;
                    }
                    double threshold = CrashConstants.BuckleLV * build[i].Grip * b[i].Mass * CrashConstants.Gravity;
                    if (Math.Abs(lateral[i]) > threshold)
                    {
                        lastLateral[i] = lateral[i];
                        buckleTime[i] += dt;
                        if (buckleTime[i] >= 3.0 * fine - 1e-9)
                        {
                            Derail(i, DerailMode.Buckle, lateral[i] > 0 ? 1 : -1, Math.Abs(lateral[i]) / threshold);
                            continue;
                        }
                    }
                    else buckleTime[i] = 0;
                    double moved = b[i].X - x0[i];
                    bool ran = (input.RoomPlus != null && moved > input.RoomPlus[i]) ||
                               (input.RoomMinus != null && -moved > input.RoomMinus[i]);
                    if (ran) Derail(i, DerailMode.RanOff, random.NextDouble() < 0.5 ? 1 : -1, 1.0);
                }

                // A derailed vehicle that has been shoved aside, or has come to rest, leaves the chain.
                leaving.Clear();
                for (int k = 0; offLine > 0 && (tick & 3) == 0 && k < chain.Count; k++)
                {
                    int i = chain[k];
                    if (onLine[i]) continue;
                    bool aside = false, calm = Math.Abs(b[i].V) < CrashConstants.RestSpeed;
                    if (k > 0)
                    {
                        int e = chain[k - 1];
                        if (onLine[e] && chainLinks[k - 1].Push > CrashConstants.ExitTravel * b[i].Length) aside = true;
                        calm &= Math.Abs(b[e].V - b[i].V) < CrashConstants.RestSpeed;
                    }
                    if (k + 1 < chain.Count)
                    {
                        int e = chain[k + 1];
                        if (onLine[e] && chainLinks[k].Push > CrashConstants.ExitTravel * b[i].Length) aside = true;
                        calm &= Math.Abs(b[e].V - b[i].V) < CrashConstants.RestSpeed;
                    }
                    if (aside || calm) leaving.Add(i);
                }
                if (leaving.Count > 0)
                {
                    foreach (int i in leaving) { chain.Remove(i); exited[i] = true; }
                    RebuildLinks();
                }

                if ((tick & 7) == 0) CheckCrush();

                if (time >= nextSample)
                {
                    Sample();
                    nextSample += RunResult.SampleStep;
                }

                // Over when nothing on the line moves and no link is closing.
                bool rest = (tick & 7) == 0;
                for (int i = 0; rest && i < n; i++) if (onLine[i]) rest = Math.Abs(b[i].V) < CrashConstants.RestSpeed;
                for (int k = 0; k + 1 < chain.Count && rest; k++)
                    rest = Math.Abs(b[chain[k]].V - b[chain[k + 1]].V) < CrashConstants.RestSpeed;
                if (rest && time > 0.2) break;
            }

            CheckCrush(); // the last texel of every end
            Sample();
            result.Duration = (float)time;
            result.Events.Add(new RunEvent { Time = (float)time, Kind = RunEventKind.Rest });
            for (int i = 0; i < n; i++)
            {
                result.Energy[i] = (float)b[i].Energy;
                result.CrushBack[i] = (float)b[i].UsedBack;
                result.CrushFront[i] = (float)b[i].UsedFront;
                result.FinalSpeed[i] = (float)b[i].V;
                result.CrushWork += b[i].Energy;
                result.HitBack[i] = (float)hit[i, 0];
                result.HitFront[i] = (float)hit[i, 1];
                result.DepthBack[i] = (float)Math.Min(DepthOf(i, 0), CrashConstants.CrumpleMax + 4.0);
                result.DepthFront[i] = (float)Math.Min(DepthOf(i, 1), CrashConstants.CrumpleMax + 4.0);
                double maxBack = cab[i, 0] > 1.5 ? CrashConstants.CabCrumpleMax : CrashConstants.CrumpleMax;
                double maxFront = cab[i, 1] > 1.5 ? CrashConstants.CabCrumpleMax : CrashConstants.CrumpleMax;
                result.Damage[i] = (float)Math.Max((result.DepthBack[i] / maxBack + result.DepthFront[i] / maxFront) * 0.5,
                                                   result.StructurePeak[i] / (CrashConstants.DestroyForce * build[i].Strength));
                result.FinalKinetic += 0.5 * b[i].Mass * b[i].V * b[i].V;
            }
            return result;

            // The angle, in degrees towards +y, a vehicle's end makes with the link it pushes on: the link's own bend and
            // imperfection, and the kink of that end.
            double Angle(int body, int end, Link link)
            {
                double kink = kinkDir[body, end] * kinkSize[body, end];
                return Math.Max(-90.0, Math.Min(90.0, link.Start + link.Imperfection + kink));
            }
        }
    }
}
