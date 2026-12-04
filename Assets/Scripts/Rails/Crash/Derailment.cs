using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>Why a vehicle left the rails. None: it stays on them.</summary>
    public enum DerailMode { None, Destroyed, Override, Buckle, RanOff }

    /// <summary>One vehicle going into the derailment decision. List each train's vehicles together, engine first.</summary>
    public struct DerailInput
    {
        /// <summary>Tonnes.</summary>
        public float Mass;
        /// <summary>Which way it faced at the moment of the crash (towards its engine's end).</summary>
        public Vector3 Forward;
        /// <summary>After the crash's damage.</summary>
        public float Condition;
        /// <summary>0 = train A, 1 = train B.</summary>
        public int Train;
        /// <summary>Its body in the chain, or -1 if it wasn't in it.</summary>
        public int ChainIndex;
        /// <summary>Of a train that had already crashed: it is weighed against, but its pose doesn't change.</summary>
        public bool Fixed;
    }

    public struct DerailOutcome
    {
        public bool Derails;
        public DerailMode Mode;
        /// <summary>+1: towards the vehicle's right, -1: its left.</summary>
        public int Side;
        /// <summary>m/s: how much the crash changed its speed.</summary>
        public float Severity;
        /// <summary>An override: the vehicle it climbed, and which of its own ends went over (+1 its A end, local +z).</summary>
        public RollingStock Climbed;
        public int ClimbEnd;
    }

    /// <summary>Which vehicles leave the rails in a crash (docs/TrainCollisions.md sections 2.3 and 6.2).</summary>
    public static class Derailment
    {
        private const float CurveAngle = 0.5f; // degrees: above this the track under two vehicles counts as curved

        public static DerailOutcome[] Decide(IReadOnlyList<DerailInput> vehicles, ChainResult chain, int seed)
        {
            var random = new System.Random(seed);
            int start = random.NextDouble() < 0.5 ? 1 : -1;
            var result = new DerailOutcome[vehicles.Count];
            int first = 0; // the first vehicle (the engine) of the current train

            for (int i = 0; i < vehicles.Count; i++)
            {
                DerailInput v = vehicles[i];
                if (i > 0 && vehicles[i - 1].Train != v.Train) first = i;
                float peak = v.ChainIndex >= 0 ? chain.PeakForce[v.ChainIndex] : 0f;

                bool buckles = false;
                foreach (int n in new[] { i - 1, i + 1 })
                {
                    if (n < 0 || n >= vehicles.Count || vehicles[n].Train != v.Train) continue;
                    float angle = Mathf.Min(Vector3.Angle(v.Forward, vehicles[n].Forward), CrashConstants.MaxCouplerAngle) +
                                  CrashConstants.Imperfection * (0.5f + (float)random.NextDouble());
                    float lateral = peak * Mathf.Sin(angle * Mathf.Deg2Rad) /
                                    (Mathf.Max(1f, v.Mass) * 1000f * CrashConstants.Gravity);
                    buckles |= lateral > CrashConstants.BuckleLV;
                }

                // Towards the inside of the curve where there is one, else in a zigzag along the train.
                int side = (i - first) % 2 == 0 ? start : -start;
                bool hasAhead = i > first;
                int other = hasAhead ? i - 1 : i + 1;
                if (other < vehicles.Count && vehicles[other].Train == v.Train &&
                    Vector3.Angle(v.Forward, vehicles[other].Forward) > CurveAngle)
                {
                    Vector3 turn = hasAhead
                        ? Vector3.Cross(v.Forward, vehicles[other].Forward)
                        : Vector3.Cross(vehicles[other].Forward, v.Forward);
                    if (Mathf.Abs(turn.y) > 1e-5f) side = turn.y > 0f ? 1 : -1;
                }

                DerailMode mode = DerailMode.None;
                if (v.Condition <= 0f) mode = DerailMode.Destroyed;
                else if (Overrides(vehicles, i, chain)) mode = DerailMode.Override;
                else if (buckles) mode = DerailMode.Buckle;
                if (v.Fixed) mode = DerailMode.None;

                result[i] = new DerailOutcome
                {
                    Derails = mode != DerailMode.None,
                    Mode = mode,
                    Side = side,
                    Severity = v.ChainIndex >= 0 ? chain.DeltaV[v.ChainIndex] : 0f,
                };
            }
            return result;
        }

        /// <summary>Whether it is the lighter vehicle of a link that ran out of crush while still closing fast.</summary>
        private static bool Overrides(IReadOnlyList<DerailInput> vehicles, int i, ChainResult chain)
        {
            DerailInput v = vehicles[i];
            if (v.ChainIndex < 0) return false;
            for (int link = v.ChainIndex - 1; link <= v.ChainIndex; link++)
            {
                if (link < 0 || link >= chain.WentSolid.Length || !chain.WentSolid[link] ||
                    chain.SolidSpeed[link] <= CrashConstants.OverrideSpeed) continue;
                int partner = link == v.ChainIndex ? link + 1 : link;
                foreach (DerailInput o in vehicles)
                    if (o.ChainIndex == partner && (v.Mass < o.Mass || (v.Mass == o.Mass && v.Train > o.Train)))
                        return true;
            }
            return false;
        }
    }
}
