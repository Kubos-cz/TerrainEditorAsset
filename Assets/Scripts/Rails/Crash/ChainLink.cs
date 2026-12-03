using System;

namespace TerrainEditor
{
    /// <summary>One vehicle of a chain or a crash run: metres, kilograms, newtons, seconds.</summary>
    internal sealed class LinkBody
    {
        public double Mass, Length, X, V;
        /// <summary>The -x and +x ends: yield force and the most they can crush, and the crush they have now.</summary>
        public double YieldBack, YieldFront, CrushBack, CrushFront, UsedBack, UsedFront;
        /// <summary>J absorbed by crushing so far.</summary>
        public double Energy;
    }

    /// <summary>
    /// The law of a link between two neighbouring vehicles (docs/TrainCollisions.md section 6.1 step 10): elastic buffers
    /// that yield and crush on the weaker end with room left, a solid stop once both are crushed up, damping, and a
    /// coupler that pulls and breaks. Shared by <see cref="CrashChain"/> and <see cref="CrashRun"/>.
    /// </summary>
    internal static class ChainLink
    {
        private const double Exhausted = 1e-9;

        /// <summary>How much the facing ends overlap (negative: a gap). Body <paramref name="a"/> is the one with the lower x.</summary>
        public static double Compression(LinkBody a, LinkBody b) =>
            (a.X + a.Length * 0.5 - a.UsedFront) - (b.X - b.Length * 0.5 + b.UsedBack);

        /// <summary>
        /// The compressive force for an overlap <paramref name="c"/> (&gt; 0). Crush that happens is added to the ends
        /// and their energy. <paramref name="structure"/> is the force without the damping; <paramref name="solid"/>
        /// is true when both facing ends are crushed up.
        /// </summary>
        public static double Compress(LinkBody a, LinkBody b, double c, out double structure, out bool solid)
        {
            double yieldA = a.YieldFront, yieldB = b.YieldBack;
            double k = Math.Min(yieldA, yieldB) / CrashConstants.ElasticTravel;
            double roomA = a.CrushFront - a.UsedFront, roomB = b.CrushBack - b.UsedBack;
            double f;
            solid = false;
            if (roomA > Exhausted || roomB > Exhausted)
            {
                // The weaker end with crush left yields first.
                bool aFirst = roomA > Exhausted && (roomB <= Exhausted || yieldA <= yieldB);
                double yielding = aFirst ? yieldA : yieldB;
                f = k * c;
                if (f > yielding)
                {
                    double extra = c - yielding / k;
                    for (int pass = 0; pass < 2 && extra > 0; pass++)
                    {
                        bool onA = (pass == 0) == aFirst;
                        double add = Math.Max(0, Math.Min(extra, onA ? roomA : roomB));
                        if (onA)
                        {
                            a.UsedFront += add;
                            a.Energy += yieldA * add;
                        }
                        else
                        {
                            b.UsedBack += add;
                            b.Energy += yieldB * add;
                        }
                        extra -= add;
                    }
                    f = yielding;
                }
            }
            else
            {
                solid = true;
                f = CrashConstants.SolidFactor * k * c;
            }
            structure = f;
            if (a.V > b.V)
                f += 2.0 * CrashConstants.DampingRatio * Math.Sqrt(k * Math.Min(a.Mass, b.Mass)) * (a.V - b.V);
            return f;
        }

        /// <summary>The pull of a coupler stretched by <paramref name="stretch"/> beyond its slack (&gt; 0).</summary>
        public static double Pull(LinkBody a, LinkBody b, double stretch) =>
            Math.Min(a.YieldFront, b.YieldBack) / CrashConstants.ElasticTravel * stretch;
    }
}
