using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Ambience (docs/SoundSystem.md section 8): samples the world round the camera focus (water, trees, open
    /// ground, height) and mixes wind, meadow, forest and water beds from it, plus birds in trees, fish splashes
    /// and gusts. Added by the <see cref="SoundManager"/> to itself. Sampling is spread over frames.
    /// </summary>
    public class AmbienceController : MonoBehaviour
    {
        public const int Area = 48, Step = 3;
        private const int Side = Area / Step;           // 16 x 16 = 256 samples
        private const int PerFrame = 64;
        private static readonly string[] TreeNames = { "Tree", "Pine" };

        public float sampleInterval = 0.5f;
        public float smoothing = 2f;
        [Tooltip("Not used yet (no day/night cycle).")]
        public float TimeOfDay01 = 0.5f;
        [Tooltip("Not used yet (no weather).")]
        public float Rain01 = 0f;

        private readonly System.Random rng = new System.Random(5505);
        private VoxelWorld world;
        private VoxelRTSCamera rts;

        // Sweep state.
        private int sweepIndex = Side * Side;
        private float nextSweep;
        private Vector2Int sweepCentre;
        private int nWater, nForest, nOpen, nSamples;
        private float sumHeight, sweepMs;
        private Vector3 waterSum;
        private readonly List<Vector3> waterSpots = new List<Vector3>(), sweepWater = new List<Vector3>();
        private readonly List<Vector3> treeSpots = new List<Vector3>(), sweepTrees = new List<Vector3>();

        // Trees per block, cached when a block is rebuilt.
        private readonly Dictionary<VoxelTerrain, HashSet<Vector2Int>> trees = new Dictionary<VoxelTerrain, HashSet<Vector2Int>>();

        private LoopHandle wind, windHigh, meadow, forest, water;
        private Vector3 waterCentroid;

        public float WaterShare { get; private set; }
        public float ForestShare { get; private set; }
        public float OpenShare { get; private set; }
        public float HeightShare { get; private set; }
        public float Zoom01 { get; private set; }
        /// <summary>Milliseconds of the most expensive sampling frame of the last sweep.</summary>
        public float LastSampleMs { get; private set; }
        public int TreesInArea => treeSpots.Count;
        public Vector3 LastBirdPosition { get; private set; }
        public float WindVolume => wind != null ? wind.Volume : 0f;
        public float WindHighVolume => windHigh != null ? windHigh.Volume : 0f;
        public float MeadowVolume => meadow != null ? meadow.Volume : 0f;
        public float ForestVolume => forest != null ? forest.Volume : 0f;
        public float WaterVolume => water != null ? water.Volume : 0f;

        private void OnEnable() => VoxelTerrain.Rebuilt += OnRebuilt;
        private void OnDisable()
        {
            VoxelTerrain.Rebuilt -= OnRebuilt;
            foreach (LoopHandle h in new[] { wind, windHigh, meadow, forest, water }) h?.Stop(0.5f);
            wind = windHigh = meadow = forest = water = null;
        }

        private void OnRebuilt(VoxelTerrain block) => trees.Remove(block);

        private void Start()
        {
            world = FindAnyObjectByType<VoxelWorld>();
            rts = FindAnyObjectByType<VoxelRTSCamera>();
            wind = GameSound.StartLoop(SoundIds.AmbWind, this);
            windHigh = GameSound.StartLoop(SoundIds.AmbWindHigh, this);
            meadow = GameSound.StartLoop(SoundIds.AmbMeadow, this);
            forest = GameSound.StartLoop(SoundIds.AmbForest, this);
            water = GameSound.StartLoop(SoundIds.AmbWater, this);
            foreach (LoopHandle h in new[] { wind, windHigh, meadow, forest, water }) if (h != null) h.Volume = 0f;
        }

        private void Update()
        {
            if (world == null || rts == null) return;
            float dt = Time.unscaledDeltaTime;
            Sample();

            float k = 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, smoothing));
            if (nSamplesDone > 0)
            {
                WaterShare += (targetWater - WaterShare) * k;
                ForestShare += (targetForest - ForestShare) * k;
                OpenShare += (targetOpen - OpenShare) * k;
                HeightShare += (targetHeight - HeightShare) * k;
            }
            Zoom01 = SoundListenerRig.Zoom01(rts);
            Mix(dt);
        }

        private float targetWater, targetForest, targetOpen, targetHeight;
        private int nSamplesDone;

        private void Sample()
        {
            if (sweepIndex >= Side * Side)
            {
                if (Time.unscaledTime < nextSweep) return;
                nextSweep = Time.unscaledTime + sampleInterval;
                sweepIndex = 0;
                float vs = Mathf.Max(0.001f, world.VoxelSize);
                Vector3 f = rts.Focus / vs;
                sweepCentre = new Vector2Int(Mathf.FloorToInt(f.x), Mathf.FloorToInt(f.z));
                nWater = nForest = nOpen = nSamples = 0;
                sumHeight = 0f;
                waterSum = Vector3.zero;
                sweepWater.Clear();
                sweepTrees.Clear();
                sweepMs = 0f;
            }

            var watch = System.Diagnostics.Stopwatch.StartNew();
            int end = Mathf.Min(Side * Side, sweepIndex + PerFrame);
            for (; sweepIndex < end; sweepIndex++)
            {
                int ix = sweepIndex % Side, iz = sweepIndex / Side;
                var col = new Vector2Int(sweepCentre.x - Area / 2 + ix * Step + 1, sweepCentre.y - Area / 2 + iz * Step + 1);
                VoxelTerrain block = world.BlockAtColumn(col, out int lx, out int lz);
                if (block == null) continue;
                nSamples++;
                int h = block.GetHeight(lx, lz);
                sumHeight += h;
                if (block.HasWater(lx, lz))
                {
                    nWater++;
                    var p = new Vector3(block.GetSlotPosition(lx, lz, VoxelSlot.Center).x, block.WaterSurfaceWorldY(lx, lz),
                                        block.GetSlotPosition(lx, lz, VoxelSlot.Center).z);
                    waterSum += p;
                    sweepWater.Add(p);
                    continue;
                }
                HashSet<Vector2Int> t = TreesOf(block);
                bool tree = false;
                for (int dx = -1; dx <= 1 && !tree; dx++)
                    for (int dz = -1; dz <= 1 && !tree; dz++)
                        if (t.Contains(new Vector2Int(lx + dx, lz + dz)))
                        {
                            tree = true;
                            sweepTrees.Add(block.GetSlotPosition(lx + dx, lz + dz, VoxelSlot.Center));
                        }
                if (tree) nForest++;
                else if (Mathf.Abs(block.GetHeight(Mathf.Min(lx + 1, block.SizeX - 1), lz) - h) <= 1 &&
                         Mathf.Abs(block.GetHeight(lx, Mathf.Min(lz + 1, block.SizeZ - 1)) - h) <= 1) nOpen++;
            }
            watch.Stop();
            sweepMs = Mathf.Max(sweepMs, (float)watch.Elapsed.TotalMilliseconds);

            if (sweepIndex >= Side * Side)
            {
                LastSampleMs = sweepMs;
                float n = Mathf.Max(1, nSamples);
                targetWater = nWater / n;
                targetForest = nForest / n;
                targetOpen = nOpen / n;
                float snow = world.SnowHeight > 0 ? world.SnowHeight : 18f;
                float mean = sumHeight / n;
                targetHeight = Mathf.Clamp01((mean - snow * 0.6f) / (snow * 0.4f));
                if (nWater > 0) waterCentroid = waterSum / nWater;
                waterSpots.Clear(); waterSpots.AddRange(sweepWater);
                treeSpots.Clear(); treeSpots.AddRange(sweepTrees);
                if (nSamplesDone == 0)
                {
                    WaterShare = targetWater; ForestShare = targetForest; OpenShare = targetOpen; HeightShare = targetHeight;
                }
                nSamplesDone++;
            }
        }

        private HashSet<Vector2Int> TreesOf(VoxelTerrain block)
        {
            if (trees.TryGetValue(block, out HashSet<Vector2Int> set)) return set;
            set = new HashSet<Vector2Int>();
            foreach (VoxelTerrain.PlacedObject p in block.PlacedObjects)
            {
                if (p == null || p.prefab == null) continue;
                string name = p.prefab.name;
                foreach (string t in TreeNames)
                    if (name.StartsWith(t)) { set.Add(new Vector2Int(p.x, p.z)); break; }
            }
            trees[block] = set;
            return set;
        }

        private void Mix(float dt)
        {
            float z = Zoom01;
            Set(wind, Mathf.Min(1f, 0.35f + 0.4f * HeightShare + 0.3f * z));
            Set(windHigh, Mathf.Max(HeightShare, z) * 0.8f);
            Set(meadow, OpenShare * (1f - z));
            Set(forest, ForestShare * (1f - z));
            if (water != null)
            {
                water.Volume = Mathf.Min(1f, WaterShare * 2f) * (1f - 0.5f * z);
                water.Position = waterCentroid;
            }

            if (z >= 0.6f) return;
            if (treeSpots.Count > 0 && rng.NextDouble() < dt * 0.6f * ForestShare)
            {
                Vector3 at = treeSpots[rng.Next(treeSpots.Count)] + Vector3.up * 1.5f;
                if (GameSound.Play(SoundIds.AmbBird, at)) LastBirdPosition = at;
            }
            if (waterSpots.Count > 0 && rng.NextDouble() < dt * 0.05f * WaterShare)
                GameSound.Play(SoundIds.AmbSplash, waterSpots[rng.Next(waterSpots.Count)]);
            if (rng.NextDouble() < dt * 0.08f * HeightShare)
                GameSound.PlayUI(SoundIds.AmbGust);
        }

        private static void Set(LoopHandle h, float v)
        {
            if (h != null) h.Volume = Mathf.Clamp01(v);
        }
    }
}
