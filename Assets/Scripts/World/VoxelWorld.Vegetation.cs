using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Random vegetation: after the terrain and water are generated, trees, pines, bushes and rocks are put into the
    /// slots of the top faces. It is a separate pass with its own random numbers, all derived from the world seed and
    /// each column's world position, so the same seed always grows the same forest (also when blocks are rebuilt on
    /// load with Save Blocks off), and changing vegetation settings never changes the terrain.
    ///
    /// Woods: a low-frequency "woods" noise decides where forests are. Above <see cref="VegetationSettings.woodsThreshold"/>
    /// the ground is forest, below it is open field with only a few lone trees, bushes and rocks, so there is room to
    /// build. Rules: nothing on water or snow; trees only on grass; pines take over from broadleaf trees higher up;
    /// rocks are more common on steep ground and on mountains.
    /// </summary>
    public partial class VoxelWorld
    {
        [System.Serializable]
        public class VegetationSettings
        {
            [Tooltip("Grow trees, bushes and rocks when the world is generated.")]
            public bool enabled = true;

            [Header("Objects")]
            [Tooltip("Broadleaf tree for low ground (centre slot).")]
            public VoxelPlaceable tree;
            [Tooltip("Conifer for higher ground (centre slot).")]
            public VoxelPlaceable pine;
            [Tooltip("Small bush, used in the edge slots.")]
            public VoxelPlaceable bush;
            [Tooltip("Rock, any slot.")]
            public VoxelPlaceable rock;

            [Header("Amount")]
            [Tooltip("Multiplies every chance below. 0 = nothing, 1 = as set, 2 = twice as much.")]
            [Range(0f, 3f)] public float density = 1f;

            [Header("Woods")]
            [Tooltip("Size of the woods noise. Smaller = bigger woods and bigger open fields.")]
            [Range(0.002f, 0.1f)] public float woodsScale = 0.018f;
            [Tooltip("Woods noise above this is forest. Higher = fewer, smaller woods and more open field for building.")]
            [Range(0f, 1f)] public float woodsThreshold = 0.58f;
            [Tooltip("Width of the soft border between field and forest, in woods-noise units.")]
            [Range(0.005f, 0.3f)] public float woodsEdge = 0.06f;
            [Tooltip("Chance of a tree on a face deep inside a wood.")]
            [Range(0f, 1f)] public float forestTrees = 0.4f;
            [Tooltip("Chance of a bush in a free edge slot inside a wood (undergrowth).")]
            [Range(0f, 1f)] public float forestBushes = 0.05f;
            [Tooltip("Extra bush chance along the border of a wood.")]
            [Range(0f, 1f)] public float edgeBushes = 0.18f;

            [Header("Open Fields")]
            [Tooltip("Chance of a lone tree on an open-field face. Keep low to leave flat land free for building.")]
            [Range(0f, 0.2f)] public float fieldTrees = 0.004f;
            [Tooltip("Chance of a bush on an open-field face.")]
            [Range(0f, 0.2f)] public float fieldBushes = 0.006f;
            [Tooltip("Chance of a rock on an open-field face.")]
            [Range(0f, 0.2f)] public float fieldRocks = 0.003f;

            [Header("Height And Slope")]
            [Tooltip("Pines start to appear among the trees at this height (voxels).")]
            [Min(0)] public int pineStartHeight = 9;
            [Tooltip("From this height up, all trees are pines.")]
            [Min(0)] public int pineFullHeight = 16;
            [Tooltip("Rock chance on steep ground (next to a step of 4 or more voxels).")]
            [Range(0f, 1f)] public float slopeRocks = 0.15f;
            [Tooltip("Rock chance on mountains, reached just below the snow line.")]
            [Range(0f, 1f)] public float mountainRocks = 0.12f;
            [Tooltip("Woods thin out on steep ground: tree chance is multiplied by this next to a big step.")]
            [Range(0f, 1f)] public float steepTreeFactor = 0.4f;
        }

        [Header("Vegetation")]
        [SerializeField] private VegetationSettings vegetation = new VegetationSettings();

        public VegetationSettings Vegetation => vegetation;

        // Different "salts" give independent random numbers for the same column.
        private const uint SaltTree = 0x1u, SaltPine = 0x2u, SaltBush = 0x3u, SaltBushSlot = 0x4u,
                           SaltRock = 0x5u, SaltRockSlot = 0x6u, SaltRotation = 0x7u, SaltUnder = 0x8u, SaltWoods = 0x9u;

        /// <summary>Number of objects the last vegetation pass placed.</summary>
        public int VegetationCount { get; private set; }

        /// <summary>
        /// Puts vegetation on the freshly generated blocks. <paramref name="top"/>, <paramref name="low"/> and
        /// <paramref name="water"/> are the whole world's column heights (highest / lowest corner) and water levels.
        /// </summary>
        private void GrowVegetation(int[,] top, int[,] low, int[,] water, int worldX, int worldZ)
        {
            VegetationCount = 0;
            VegetationSettings v = vegetation;
            if (v == null || !v.enabled || v.density <= 0f) return;
            if (v.tree == null && v.pine == null && v.bush == null && v.rock == null) return;

            Vector2[] woodsOffsets = WoodsOffsets();
            int snow = snowHeight > 0 ? snowHeight : int.MaxValue;
            float d = v.density;

            for (int gz = 0; gz < worldZ; gz++)
            for (int gx = 0; gx < worldX; gx++)
            {
                int h = top[gx, gz];
                if (h <= 0 || h >= snow) continue;                 // no face, or snow
                if (water[gx, gz] > low[gx, gz]) continue;         // under water

                VoxelTerrain block = blocks[gx / blockSize + (gz / blockSize) * blockCount.x];
                int x = gx % blockSize, z = gz % blockSize;

                // Steepness: the biggest height step to a neighbouring column (1 = gentle ramp, 4+ = cliff).
                int step = 0;
                foreach (Vector2Int dir in Dir4)
                {
                    int nx = gx + dir.x, nz = gz + dir.y;
                    if (nx < 0 || nz < 0 || nx >= worldX || nz >= worldZ) continue;
                    step = Mathf.Max(step, Mathf.Abs(top[nx, nz] - h));
                }
                float steep = Mathf.Clamp01((step - 1) / 3f);

                float woods = WoodsNoise(gx, gz, woodsOffsets);
                float forest = Mathf.Clamp01(Mathf.InverseLerp(v.woodsThreshold - v.woodsEdge, v.woodsThreshold + v.woodsEdge, woods));
                float border = forest * (1f - forest) * 4f; // 1 right on the border of a wood, 0 inside and outside
                float mountain = Mathf.Clamp01(Mathf.InverseLerp(v.pineFullHeight, snow == int.MaxValue ? maxHeight : snow, h));

                bool centreTaken = false;

                // Trees: centre slot, on grass (snow and lake beds are already skipped).
                float treeChance = Mathf.Lerp(v.fieldTrees, v.forestTrees, forest) * Mathf.Lerp(1f, v.steepTreeFactor, steep) * d;
                if (Rand(gx, gz, SaltTree) < treeChance)
                {
                    float pineShare = v.pineFullHeight > v.pineStartHeight
                        ? Mathf.Clamp01((h - v.pineStartHeight) / (float)(v.pineFullHeight - v.pineStartHeight))
                        : (h >= v.pineStartHeight ? 1f : 0f);
                    VoxelPlaceable kind = Rand(gx, gz, SaltPine) < pineShare ? v.pine : v.tree;
                    if (kind == null) kind = v.tree != null ? v.tree : v.pine;
                    centreTaken = Place(block, kind, x, z, VoxelSlot.Center, gx, gz);
                }

                // Bushes: an edge slot, along wood borders, as undergrowth and a few in the fields.
                float bushChance = (v.fieldBushes + v.forestBushes * forest + v.edgeBushes * border) * (1f - mountain) * d;
                if (v.bush != null && Rand(gx, gz, SaltBush) < bushChance)
                {
                    VoxelSlot slot = VoxelTerrain.EdgeSlot((int)(Rand(gx, gz, SaltBushSlot) * 4f) & 3);
                    Place(block, v.bush, x, z, slot, gx, gz);
                    // Under trees, sometimes a second bush on the opposite edge.
                    if (centreTaken && Rand(gx, gz, SaltUnder) < 0.3f)
                        Place(block, v.bush, x, z, VoxelTerrain.EdgeSlot((VoxelTerrain.SlotEdge(slot) + 2) & 3), gx, gz);
                }

                // Rocks: steep ground and mountains, a few in the fields. Centre if free, otherwise an edge slot.
                float rockChance = (v.fieldRocks + v.slopeRocks * steep + v.mountainRocks * mountain) * d;
                if (v.rock != null && Rand(gx, gz, SaltRock) < rockChance)
                {
                    int r = (int)(Rand(gx, gz, SaltRockSlot) * 5f);
                    VoxelSlot slot = centreTaken ? VoxelTerrain.EdgeSlot(r & 3) : (VoxelSlot)Mathf.Min(r, 4);
                    if (!Place(block, v.rock, x, z, slot, gx, gz) && slot != VoxelSlot.Center)
                        Place(block, v.rock, x, z, VoxelTerrain.EdgeSlot((VoxelTerrain.SlotEdge(slot) + 1) & 3), gx, gz);
                }
            }
        }

        private bool Place(VoxelTerrain block, VoxelPlaceable prefab, int x, int z, VoxelSlot slot, int gx, int gz)
        {
            if (block == null || prefab == null || !block.CanPlace(prefab, x, z, slot)) return false;
            int rotation = (int)(Rand(gx, gz, SaltRotation + (uint)slot * 16u) * 4f) & 3;
            if (block.PlaceObject(prefab, x, z, slot, rotation) == null) return false;
            VegetationCount++;
            return true;
        }

        /// <summary>Two-octave Perlin noise for the woods, 0..1, at its own seeded offset.</summary>
        private float WoodsNoise(int gx, int gz, Vector2[] offsets)
        {
            float f = vegetation.woodsScale;
            float n = Mathf.PerlinNoise((gx + offset.x) * f + offsets[0].x, (gz + offset.y) * f + offsets[0].y) * 0.7f
                    + Mathf.PerlinNoise((gx + offset.x) * f * 2.7f + offsets[1].x, (gz + offset.y) * f * 2.7f + offsets[1].y) * 0.3f;
            return Mathf.Clamp01(n);
        }

        private Vector2[] WoodsOffsets()
        {
            // Small offsets (not +-100000) keep enough float precision for the low-frequency noise.
            var rng = new System.Random(unchecked(seed * 31 + (int)SaltWoods));
            return new[]
            {
                new Vector2(rng.Next(-5000, 5000) + 0.37f, rng.Next(-5000, 5000) + 0.61f),
                new Vector2(rng.Next(-5000, 5000) + 0.13f, rng.Next(-5000, 5000) + 0.89f),
            };
        }

        /// <summary>Random 0..1 for a column, from the seed, its world position and a salt. Same inputs, same number.</summary>
        private float Rand(int gx, int gz, uint salt)
        {
            unchecked
            {
                uint h = (uint)seed * 0x9E3779B1u ^ salt * 0x85EBCA77u;
                h ^= (uint)gx * 0xC2B2AE3Du; h = (h << 13) | (h >> 19); h *= 5u; h += 0xE6546B64u;
                h ^= (uint)gz * 0x27D4EB2Fu; h = (h << 13) | (h >> 19); h *= 5u; h += 0xE6546B64u;
                // MurmurHash3 finaliser.
                h ^= h >> 16; h *= 0x85EBCA6Bu; h ^= h >> 13; h *= 0xC2B2AE35u; h ^= h >> 16;
                return (h >> 8) * (1f / 16777216f);
            }
        }

#if UNITY_EDITOR
        /// <summary>Editor: fills empty vegetation slots with the sample placeables (Tree, Pine, Bush, Rock) if they exist.</summary>
        private void AutoAssignVegetation()
        {
            if (vegetation == null) vegetation = new VegetationSettings();
            if (vegetation.tree == null) vegetation.tree = FindPlaceable("Tree");
            if (vegetation.pine == null) vegetation.pine = FindPlaceable("Pine");
            if (vegetation.bush == null) vegetation.bush = FindPlaceable("Bush");
            if (vegetation.rock == null) vegetation.rock = FindPlaceable("Rock");
        }

        private static VoxelPlaceable FindPlaceable(string prefabName)
        {
            foreach (string guid in UnityEditor.AssetDatabase.FindAssets(prefabName + " t:Prefab"))
            {
                string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
                if (System.IO.Path.GetFileNameWithoutExtension(path) != prefabName) continue;
                var p = UnityEditor.AssetDatabase.LoadAssetAtPath<VoxelPlaceable>(path);
                if (p != null) return p;
            }
            return null;
        }
#endif
    }
}
