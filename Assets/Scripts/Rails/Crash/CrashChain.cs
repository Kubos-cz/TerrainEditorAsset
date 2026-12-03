using System;

namespace TerrainEditor
{
    /// <summary>One vehicle of the impact chain. Metres, kilograms, newtons; +x points from train A towards train B.</summary>
    public struct ChainBody
    {
        public float Mass; // kg
        public float Length; // m
        public float Velocity; // m/s
        /// <summary>The -x end: yield force (N) and the most it can crush (m).</summary>
        public float YieldBack, CrushBack, YieldFront, CrushFront;
        /// <summary>Crush (m) each end already has from an earlier crash.</summary>
        public float UsedBack, UsedFront;
        public int Train; // 0 = A, 1 = B
        public int Vehicle;
    }

    /// <summary>What the chain did. The per-body arrays are in the input order; per-link entry i joins i and i + 1.</summary>
    public sealed class ChainResult
    {
        /// <summary>N: the largest compressive force at either end.</summary>
        public float[] PeakForce;
        /// <summary>N: the same without the damping, i.e. what the structure itself carried.</summary>
        public float[] PeakStructureForce;
        /// <summary>m/s.</summary>
        public float[] FinalVelocity, DeltaV;
        /// <summary>m: the crush each end has now, earlier crashes included.</summary>
        public float[] CrushBack, CrushFront;
        /// <summary>J absorbed by crushing in this run, both ends.</summary>
        public float[] Energy;
        /// <summary>Per link: whether it ran out of crush, and the closing speed (m/s) when it did.</summary>
        public bool[] WentSolid;
        public float[] SolidSpeed;
        /// <summary>Per link: a coupler that broke in this run.</summary>
        public bool[] Broken;
    }

    /// <summary>
    /// The impact in one dimension (docs/TrainCollisions.md sections 2.2 and 6.1): the vehicles of both trains as point
    /// masses along the track, joined by buffers that yield and then crush, and couplers that break. No Unity objects,
    /// fixed time step, so the same input always gives the same result.
    /// </summary>
    public static class CrashChain
    {
        /// <param name="bodies">Ordered along +x: A from its far end to its touching end, then B from its touching end.</param>
        /// <param name="coupled">Entry i: bodies i and i + 1 are coupled. Never true between the two trains.</param>
        public static ChainResult Run(ChainBody[] bodies, bool[] coupled)
        {
            int n = bodies.Length, links = Math.Max(0, n - 1);
            double dt = CrashConstants.ChainStep;
            var b = new LinkBody[n];
            var force = new double[n];
            var peak = new double[n];
            var structure = new double[n];
            var stillCoupled = new bool[links];
            var result = new ChainResult
            {
                PeakForce = new float[n], PeakStructureForce = new float[n], FinalVelocity = new float[n], DeltaV = new float[n],
                CrushBack = new float[n], CrushFront = new float[n], Energy = new float[n],
                WentSolid = new bool[links], SolidSpeed = new float[links], Broken = new bool[links],
            };

            for (int i = 0; i < n; i++)
            {
                b[i] = new LinkBody
                {
                    Mass = bodies[i].Mass, Length = bodies[i].Length, V = bodies[i].Velocity,
                    YieldBack = bodies[i].YieldBack, CrushBack = bodies[i].CrushBack,
                    YieldFront = bodies[i].YieldFront, CrushFront = bodies[i].CrushFront,
                    UsedBack = bodies[i].UsedBack, UsedFront = bodies[i].UsedFront,
                };
                // The bodies start touching: ends already crushed are shorter.
                if (i > 0) b[i].X = b[i - 1].X + (b[i - 1].Length + b[i].Length) * 0.5 - b[i - 1].UsedFront - b[i].UsedBack;
            }
            for (int i = 0; i < links; i++) stillCoupled[i] = coupled != null && i < coupled.Length && coupled[i];

            double calm = 0;
            for (double t = dt; t <= CrashConstants.ChainMaxTime + dt * 0.5; t += dt)
            {
                Array.Clear(force, 0, n);
                bool broke = false;
                for (int i = 0; i < links; i++)
                {
                    int j = i + 1;
                    double c = ChainLink.Compression(b[i], b[j]);
                    if (c > 0)
                    {
                        double f = ChainLink.Compress(b[i], b[j], c, out double stru, out bool solid);
                        if (solid && !result.WentSolid[i])
                        {
                            result.WentSolid[i] = true;
                            result.SolidSpeed[i] = (float)(b[i].V - b[j].V);
                        }
                        structure[i] = Math.Max(structure[i], stru);
                        structure[j] = Math.Max(structure[j], stru);
                        force[i] -= f;
                        force[j] += f;
                        peak[i] = Math.Max(peak[i], f);
                        peak[j] = Math.Max(peak[j], f);
                    }
                    else if (c < -CrashConstants.CouplerSlack && stillCoupled[i])
                    {
                        double pull = ChainLink.Pull(b[i], b[j], -c - CrashConstants.CouplerSlack);
                        if (pull > CrashConstants.CouplerBreak)
                        {
                            stillCoupled[i] = false;
                            result.Broken[i] = true;
                            broke = true;
                        }
                        else
                        {
                            force[i] += pull;
                            force[j] -= pull;
                        }
                    }
                }

                for (int i = 0; i < n; i++)
                {
                    b[i].V += force[i] / b[i].Mass * dt;
                    b[i].X += b[i].V * dt;
                }

                bool resting = !broke;
                for (int i = 0; i < links && resting; i++) resting = b[i].V - b[i + 1].V < CrashConstants.ChainRestSpeed;
                calm = resting ? calm + dt : 0;
                if (t > CrashConstants.ChainSettle && calm >= CrashConstants.ChainSettle) break;
            }

            for (int i = 0; i < n; i++)
            {
                result.PeakForce[i] = (float)peak[i];
                result.PeakStructureForce[i] = (float)structure[i];
                result.FinalVelocity[i] = (float)b[i].V;
                result.DeltaV[i] = (float)Math.Abs(b[i].V - bodies[i].Velocity);
                result.CrushBack[i] = (float)b[i].UsedBack;
                result.CrushFront[i] = (float)b[i].UsedFront;
                result.Energy[i] = (float)b[i].Energy;
            }
            return result;
        }
    }
}
