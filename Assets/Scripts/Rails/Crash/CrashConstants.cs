namespace TerrainEditor
{
    /// <summary>
    /// Every tuning number of train crashes (docs/TrainCollisions.md section 6). Tiles and seconds, except what the
    /// <see cref="CrashChain"/> uses: metres, kilograms and newtons.
    /// </summary>
    public static class CrashConstants
    {
        public const float MetresPerTile = 9f;
        /// <summary>m/s², for the chain's lateral force test only.</summary>
        public const float Gravity = 9.81f;

        /// <summary>Tiles per second: at this closing speed or less, trains just stop, couplers touching.</summary>
        public const float BumpSpeed = 0.3f;
        /// <summary>Tiles (5 texels).</summary>
        public const float VehicleHalfWidth = 0.3125f;

        // The engine's outer end, and every other vehicle end: yield force (N) and crush length (m).
        public const float CabYield = 3.0e6f;
        public const float CabCrush = 1.0f;
        public const float EndYield = 1.5e6f;
        public const float EndCrush = 0.6f;

        /// <summary>m of elastic travel (buffers) before an end yields.</summary>
        public const float ElasticTravel = 0.05f;
        /// <summary>Stiffness multiplier once both facing ends are crushed up.</summary>
        public const float SolidFactor = 20f;
        public const float DampingRatio = 0.3f;

        public const float CouplerSlack = 0.02f; // m
        public const float CouplerBreak = 3.0e6f; // N

        public const float ChainStep = 0.0005f; // s
        public const float ChainMaxTime = 1.0f; // s
        public const float ChainSettle = 0.05f; // s
        public const float ChainRestSpeed = 0.01f; // m/s

        /// <summary>N of compression, damping left out, that destroys a vehicle.</summary>
        public const float DestroyForce = 8.0e6f;

        /// <summary>
        /// Limits for thrown vehicles. Bodies that start inside each other (a pile of crushed cars, cars carried through them)
        /// are pushed apart by the physics engine, by default at 10 tiles/s, which flings them across the map.
        /// </summary>
        // Tiles/s at most when pushed out of an overlap. docs/CrashV2.md has 3 from V3 on; at 3 no thrown car rolled over in
        // 10 crashes (the sliced shapes of a car tipping onto its side were pushed back out of the ground), at 1.2 five did.
        public static float WreckPushOut = 1.2f;
        public const float WreckMaxSpeed = 4.5f;     // tiles/s: a train runs at 3, and a kick adds a little
        public static float WreckMaxSpin = 3f;       // rad/s: a car rolls over in about a second, it doesn't cartwheel
        /// <summary>Tiles/s: the most a thrown body may move upwards (with gravity at 3, about a sixth of a tile of jump).</summary>
        public static float WreckMaxRise = 1f;
        /// <summary>Tiles/s: the most one step's contact with a body that can't give (kinematic) may add to a thrown body's speed.</summary>
        public static float WreckMaxShove = 1.5f;
        /// <summary>Seconds of damped physics a crash gets after its time is up while something still moves (docs/CrashV2.md 4.6).</summary>
        public static float SettleSeconds = 2f;
        /// <summary>Texels a vehicle on the rails slews sideways, at most, as its wheels ride up the rail before it buckles off.</summary>
        public static float SlewMax = 1.5f;
        /// <summary>Seconds over which the throw of a vehicle leaving the rails is given, as a force (docs/CrashV2.md 4.3).</summary>
        public static float KickSeconds = 0.2f;
        /// <summary>Whether the vehicles on the rails show the run's build-up before an event (docs/CrashV2.md 4.3). A switch for the lab and the self-test.</summary>
        public static bool ShowBuildUp = true;
        /// <summary>
        /// Tiles/s²: the most a rail guide pushes its vehicle along the track against something the run doesn't know of (a
        /// thrown car, an earlier wreck): the run's own <see cref="PloughPush"/> for a 40 t car (docs/CrashV2.md 4.2).
        /// </summary>
        public static float GuidePush = 1.7f;
        /// <summary>Tiles/s²: the most it pulls when nothing is in the way (it follows the run within a texel).</summary>
        public static float GuideHold = 100f;
        /// <summary>A guided vehicle pushed sideways or up by more than this share of its weight for 3 steps leaves the rails.</summary>
        public static float GuideBreakShare = BuckleLV;

        /// <summary>Tiles per second squared, for derailed vehicles tumbling (real gravity looks floaty at this scale).</summary>
        public const float WreckGravity = 3f;

        // The crash timeline (docs/CrashTimeline.md section 3).
        public const float TimelineStep = 0.001f; // s
        public const float TimelineMax = 8f; // s
        /// <summary>While no link is closing at speed, the run steps this many times as far.</summary>
        public const float QuietStepFactor = 5f;
        /// <summary>m/s: a link closing faster than this keeps the run on its fine step.</summary>
        public const float ImpactSpeed = 6f;
        public const float RestSpeed = 0.02f; // m/s
        /// <summary>Share of a train's braking its vehicles brake with from the impact on.</summary>
        public static float BrakeShare = 0.4f;
        /// <summary>m/s²: what the ground takes off a derailed vehicle.</summary>
        public static float PloughDecel = 4.0f;
        /// <summary>N: the most a vehicle can push a derailed one aside with.</summary>
        public static float PloughPush = 0.6e6f;
        /// <summary>Degrees of kink at a coupler, at most, and per metre a derailed neighbour has been pushed aside.</summary>
        public static float KinkMax = 60f;
        public static float KinkRate = 90f;
        /// <summary>Chance the car behind a derailed one is pushed to the other side (a zigzag).</summary>
        public static float ZigzagOdds = 0.7f;
        /// <summary>Share of its length a derailed vehicle has to be shoved aside before the cars round it close up.</summary>
        public static float ExitTravel = 0.5f;
        /// <summary>Tiles per second: sideways kick of a thrown vehicle per unit over its threshold, and the sideways speed that rolls it.</summary>
        public const float LateralKick = 0.35f;
        public const float OverturnSpeed = 0.6f;
        // Crumple and debris (docs/CrashCrumple.md section 5). Static, so the crash lab can change them.
        /// <summary>Texels of depth a car end, and an engine's cab end, can be mangled to at most.</summary>
        public static float CrumpleMax = 12f, CabCrumpleMax = 9f;
        /// <summary>J of hit that gives 63 % of the maximum depth (times the end's strength).</summary>
        public static float HitScale = 2.0e6f;
        /// <summary>J of hit an end takes without damage (the buffers: a shunt leaves no mark).</summary>
        public static float HitThreshold = 4.0e5f;
        /// <summary>Each end's depth varies by this share, seeded.</summary>
        public static float EndVariation = 0.25f;
        /// <summary>Share of the work of a hit on a derailed vehicle that goes to the end of the one on the line.</summary>
        public static float PileShare = 0.7f;
        /// <summary>How much of its depth an end with no neighbour on the line may shorten by.</summary>
        public static float FreeShorten = 0.5f;
        /// <summary>Texels a second per m/s of closing speed that an end crumples at, and its limits.</summary>
        public static float RateScale = 1.5f, RateMin = 8f, RateMax = 40f;
        /// <summary>Share of its destroy force at which a car may kink, and how often it does.</summary>
        public static float KinkShare = 0.6f, KinkOdds = 0.5f;
        /// <summary>Texels a bulge may go out of the original outline.</summary>
        public static int OutlineSlack = 2;
        /// <summary>Milliseconds of remeshing a frame.</summary>
        public static float RedrawBudgetMs = 2f;
        /// <summary>Debris speed per tile/s of closing speed, and the share of pieces that are fliers.</summary>
        public static float SprayScale = 0.35f, FlierShare = 0.12f;

        /// <summary>Playback speed of a crash (1 = real time; the crash lab slows it).</summary>
        public static float CrashTimeScale = 1f;

        // Statics keep their values across Play sessions when the Editor doesn't reload the domain: back to normal at start.
        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            CrashTimeScale = 1f;
            WreckSimulator.StaticNeighbours = false;
        }

        // The derailment decision (stage 2).
        public const float OverrideSpeed = 2.0f; // m/s
        public const float BuckleLV = 0.8f;
        public const float Imperfection = 1.5f; // degrees
        public const float MaxCouplerAngle = 30f; // degrees
    }
}
