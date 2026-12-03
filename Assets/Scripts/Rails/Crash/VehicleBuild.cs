using System;

namespace TerrainEditor
{
    /// <summary>
    /// One vehicle's seeded variation (docs/CrashTimeline.md section 3.2): real cars differ in load, wear and wheels,
    /// which is what makes one car stay upright and the next roll over.
    /// </summary>
    public struct VehicleBuild
    {
        /// <summary>Multiplies both ends' yield force and the force that destroys it.</summary>
        public float Strength;
        /// <summary>Multiplies both ends' crush length.</summary>
        public float Crush;
        /// <summary>Multiplies the buckling threshold: how hard it is to push off the rails.</summary>
        public float Grip;
        /// <summary>Multiplies the override speed.</summary>
        public float Climb;
        /// <summary>Multiplies the speed at which it rolls over.</summary>
        public float Roll;
        /// <summary>Multiplies the ploughing deceleration.</summary>
        public float Slide;
        /// <summary>Per end (0 the -x end, 1 the +x end): how deep it crumples, and how fast.</summary>
        public float EndFactorBack, EndFactorFront, RateFactorBack, RateFactorFront;

        public static VehicleBuild For(int seed, int index)
        {
            var random = new Random(unchecked(seed * 7919 + index));
            float Pick(float low, float high) => low + (high - low) * (float)random.NextDouble();
            // Drawn in this order, and the newer ones last, so that nothing drawn before changes.
            var build = new VehicleBuild
            {
                Strength = Pick(0.8f, 1.2f), Crush = Pick(0.8f, 1.2f), Grip = Pick(0.75f, 1.25f),
                Climb = Pick(0.8f, 1.3f), Roll = Pick(0.6f, 1.4f), Slide = Pick(0.7f, 1.3f),
            };
            build.EndFactorBack = Pick(1f - CrashConstants.EndVariation, 1f + CrashConstants.EndVariation);
            build.EndFactorFront = Pick(1f - CrashConstants.EndVariation, 1f + CrashConstants.EndVariation);
            build.RateFactorBack = Pick(0.8f, 1.2f);
            build.RateFactorFront = Pick(0.8f, 1.2f);
            return build;
        }

        /// <summary>The same build for a build with all factors 1 (no variation).</summary>
        public static VehicleBuild Plain => new VehicleBuild { Strength = 1f, Crush = 1f, Grip = 1f, Climb = 1f, Roll = 1f, Slide = 1f,
            EndFactorBack = 1f, EndFactorFront = 1f, RateFactorBack = 1f, RateFactorFront = 1f };
    }
}
