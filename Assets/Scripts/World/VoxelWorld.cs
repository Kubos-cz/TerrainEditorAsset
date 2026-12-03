using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// A world made of many <see cref="VoxelTerrain"/> blocks (chunks) laid out in a grid.
    ///
    /// Why blocks: each block is its own small mesh, so an edit only rebuilds one block (plus a neighbour at
    /// a border), Unity can skip blocks outside the camera view (frustum culling), and no single mesh
    /// gets huge. Blocks know their neighbours, so walls aren't built between them and edits cross borders.
    ///
    /// Heights come from layered Perlin noise (fractal / fBm noise). The same seed always gives the same map.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public partial class VoxelWorld : MonoBehaviour
    {
        [Header("Layout")]
        [Tooltip("Number of blocks along X and Z.")]
        [SerializeField] private Vector2Int blockCount = new Vector2Int(4, 4);
        [Tooltip("Voxels per block side. 32 keeps each block's mesh small and fast to rebuild.")]
        [SerializeField, Min(1)] private int blockSize = 32;
        [SerializeField, Min(1)] private int maxHeight = 48;
        [SerializeField, Min(0.01f)] private float voxelSize = 1f;

        [Header("Blocks")]
        [Tooltip("Template for each block (e.g. your Terrain_Block prefab). Must have a VoxelTerrain. " +
                 "If empty, plain blocks are created.")]
        [SerializeField] private VoxelTerrain blockPrefab;
        [Tooltip("Material for every block. If empty, the block prefab's material is kept.")]
        [SerializeField] private Material material;
        [SerializeField] private bool generateColliders = true;
        [Tooltip("Store the generated blocks in the scene/prefab. Off: blocks are not saved and are rebuilt from " +
                 "the seed and settings when the world loads (small files, but hand edits are lost on reload).")]
        [SerializeField] private bool saveBlocks = true;

        [Header("Texture Atlas (applies to all blocks)")]
        [SerializeField] private bool atlasGridFromTexture = true;
        [SerializeField] private Vector2Int atlasGrid = new Vector2Int(3, 1);
        [SerializeField] private Vector2Int topTile = new Vector2Int(0, 0);
        [SerializeField] private Vector2Int sideTile = new Vector2Int(1, 0);
        [SerializeField] private Vector2Int snowTile = new Vector2Int(2, 0);
        [SerializeField] private Vector2Int rockTile = new Vector2Int(3, 0);
        [Tooltip("Top faces at or above this many voxels use the snow tile, and side faces of voxels " +
                 "reaching that height use the rock tile. 0 = off.")]
        [SerializeField, Min(0)] private int snowHeight = 18;
        [Tooltip("Atlas tile used on top faces that are completely under water (lake beds).")]
        [SerializeField] private Vector2Int bedTile = new Vector2Int(1, 0);

        [Header("Water (applies to all blocks)")]
        [Tooltip("Material for water surfaces. If empty, a plain transparent blue one is created.")]
        [SerializeField] private Material waterMaterial;
        [Tooltip("How far below its level the water surface sits, in voxels, so shores show a small lip.")]
        [SerializeField, Range(0f, 0.5f)] private float waterSurfaceOffset = 0.15f;

        [Header("Object Slots")]
        [Tooltip("How far the 4 edge slots sit in from the face border, as a fraction of the face (0 = on the edge).")]
        [SerializeField, Range(0f, 0.45f)] private float edgeSlotInset = 0.2f;

        [Header("Brush")]
        [SerializeField, Range(0f, 0.5f)] private float edgeSelectWidth = 0.25f;

        [Header("Perlin Noise")]
        [Tooltip("Same seed = same map.")]
        [SerializeField] private int seed = 12345;
        [Tooltip("Size of the hills. Smaller = wider, smoother hills (this is the noise frequency per voxel).")]
        [SerializeField, Range(0.001f, 0.3f)] private float noiseScale = 0.035f;
        [Tooltip("Layers of noise added together. More = more small detail on top of the big shapes.")]
        [SerializeField, Range(1, 8)] private int octaves = 4;
        [Tooltip("How much each extra octave contributes (0.5 = half as strong as the previous one).")]
        [SerializeField, Range(0f, 1f)] private float persistence = 0.5f;
        [Tooltip("How much finer each extra octave is (2 = twice the frequency of the previous one).")]
        [SerializeField, Range(1f, 4f)] private float lacunarity = 2f;
        [Tooltip("Shifts the noise to show a different area of the same map.")]
        [SerializeField] private Vector2 offset;
        [Tooltip("Lowest terrain height, in voxels.")]
        [SerializeField, Min(0)] private int baseHeight = 2;
        [Tooltip("How many voxels the noise adds on top of the base height at its highest.")]
        [SerializeField, Min(0)] private int heightRange = 24;
        [Tooltip("Reshapes the noise (0..1 in, 0..1 out). E.g. a curve that stays low then rises gives flat valleys and steep mountains.")]
        [SerializeField] private AnimationCurve heightCurve = AnimationCurve.Linear(0, 0, 1, 1);
        [Tooltip("Use 1-voxel slopes where the terrain rises gently, instead of only flat cube tops.")]
        [SerializeField] private bool generateSlopes = true;

        [Header("Water Generation")]
        [Tooltip("Fill the hollows of the terrain with lakes: water rises in each basin until it would spill over the rim.")]
        [SerializeField] private bool generateLakes = true;
        [Tooltip("Lakes smaller than this many columns are left dry (removes puddles).")]
        [SerializeField, Min(1)] private int minLakeSize = 8;
        [Tooltip("Lakes shallower than this many voxels at their deepest point are left dry.")]
        [SerializeField, Min(1)] private int minLakeDepth = 1;
        [Tooltip("Every column whose ground is below this height is under water up to it (sea / flooded lowlands). 0 = off.")]
        [SerializeField, Min(0)] private int seaLevel;

        [Header("Play Mode")]
        [Tooltip("Generate a new world when the game starts (otherwise the blocks saved in the scene are used).")]
        [SerializeField] private bool generateOnStart;
        [Tooltip("With Generate On Start: pick a random seed each time, so every game gets a new map.")]
        [SerializeField] private bool randomSeedOnStart;

        // Blocks in row-major order: index = x + z * blockCount.x. Only filled (and saved) with Save Blocks on.
        // FormerlySerializedAs keeps the block lists of worlds saved before Save Blocks existed.
        [UnityEngine.Serialization.FormerlySerializedAs("blocks")]
        [SerializeField, HideInInspector] private VoxelTerrain[] savedBlocks = new VoxelTerrain[0];
        [UnityEngine.Serialization.FormerlySerializedAs("builtBlockCount")]
        [SerializeField, HideInInspector] private Vector2Int savedBlockCount;

        // With Save Blocks off the blocks live only in memory (HideFlags.DontSave), so they're listed here instead.
        [System.NonSerialized] private VoxelTerrain[] liveBlocks = new VoxelTerrain[0];
        [System.NonSerialized] private Vector2Int liveBlockCount;
#if UNITY_EDITOR
        [System.NonSerialized] private bool autoGenerateQueued;
#endif
        // Which placed objects cover which world column (footprint rules); rebuilt from the blocks when stale.
        [System.NonSerialized] private VoxelOccupancy occupancy;

        private VoxelTerrain[] blocks
        {
            get => saveBlocks ? savedBlocks : liveBlocks;
            set { if (saveBlocks) savedBlocks = value; else liveBlocks = value; }
        }

        private Vector2Int builtBlockCount
        {
            get => saveBlocks ? savedBlockCount : liveBlockCount;
            set { if (saveBlocks) savedBlockCount = value; else liveBlockCount = value; }
        }

        public int Seed { get => seed; set => seed = value; }
        public float VoxelSize => voxelSize;
        public int MaxHeight => maxHeight;
        public IReadOnlyList<VoxelTerrain> Blocks => blocks;
        public VoxelTerrain BlockPrefab => blockPrefab;
        /// <summary>Whether generated blocks are stored in the scene/prefab (off: rebuilt from the seed on load).</summary>
        public bool SaveBlocks => saveBlocks;

        // Settings read by every block when it builds its mesh.
        public bool AtlasGridFromTexture => atlasGridFromTexture;
        public Vector2Int AtlasGrid => atlasGrid;
        public Vector2Int TopTile => topTile;
        public Vector2Int SideTile => sideTile;
        public Vector2Int SnowTile => snowTile;
        public Vector2Int RockTile => rockTile;
        public int SnowHeight => snowHeight;
        public float EdgeSelectWidth => edgeSelectWidth;
        public bool GenerateColliders => generateColliders;
        public Vector2Int BedTile => bedTile;
        public Material WaterMaterial => waterMaterial;
        public float WaterSurfaceOffset => waterSurfaceOffset;
        public float EdgeSlotInset => edgeSlotInset;

        /// <summary>The occupancy map shared by all blocks (keys are world columns). Use it through the blocks.</summary>
        internal VoxelOccupancy Occupancy => occupancy ?? (occupancy = new VoxelOccupancy());

        #region Unity callbacks

        private void OnEnable()
        {
            Occupancy.MarkDirty();
            SyncSaveMode();
            LinkBlocks();
            if (!saveBlocks && LiveBlockCount() == 0) RequestAutoGenerate();
        }

        private void OnValidate()
        {
            blockCount = Vector2Int.Max(blockCount, Vector2Int.one);
#if UNITY_EDITOR
            // Pick up the project's water material automatically, so new worlds have nice water without setup.
            if (waterMaterial == null)
            {
                foreach (string guid in UnityEditor.AssetDatabase.FindAssets("VoxelWater t:Material"))
                {
                    waterMaterial = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid));
                    if (waterMaterial != null) break;
                }
            }
            AutoAssignVegetation();
#endif
            // Texture/snow settings live here, so every block needs a new mesh. Layout and noise changes
            // only take effect on Generate, because regenerating would wipe your edits.
            foreach (VoxelTerrain b in blocks)
                if (b != null) b.MarkDirty();

#if UNITY_EDITOR
            // Switching Save Blocks moves the blocks between saved and memory-only; that waits for the next update.
            bool mismatch = saveBlocks ? liveBlocks != null && liveBlocks.Length > 0 : savedBlocks != null && savedBlocks.Length > 0;
            if (!mismatch) return;
            UnityEditor.EditorApplication.delayCall += () =>
            {
                if (this == null) return;
                SyncSaveMode();
                LinkBlocks();
            };
#endif
        }

        private void Start()
        {
            if (!Application.isPlaying || !generateOnStart) return;
            if (randomSeedOnStart) seed = Random.Range(int.MinValue, int.MaxValue);
            Generate();
        }

        #endregion

        #region Save Blocks

        private int LiveBlockCount()
        {
            int n = 0;
            foreach (VoxelTerrain b in blocks)
                if (b != null) n++;
            return n;
        }

        /// <summary>
        /// With Save Blocks off and no blocks yet (the world was just loaded), builds the world from the seed.
        /// In Play mode this happens at once, unless Generate On Start will do it; in the editor it waits for the
        /// next editor update, because objects shouldn't be created while a scene is loading.
        /// </summary>
        private void RequestAutoGenerate()
        {
            if (Application.isPlaying)
            {
                if (!generateOnStart) Generate();
                return;
            }
#if UNITY_EDITOR
            // Prefab assets opened for editing (prefab mode, LoadPrefabContents) aren't rebuilt automatically.
            if (UnityEditor.SceneManagement.EditorSceneManager.IsPreviewScene(gameObject.scene)) return;
            if (autoGenerateQueued) return;
            autoGenerateQueued = true;
            UnityEditor.EditorApplication.delayCall += () =>
            {
                if (this == null) return;
                autoGenerateQueued = false;
                if (saveBlocks || !isActiveAndEnabled || UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode) return;
                if (LiveBlockCount() == 0) Generate();
            };
#endif
        }

        /// <summary>
        /// Puts the blocks where the current Save Blocks setting wants them. Off: blocks get HideFlags.DontSave
        /// (never written to the scene or prefab) and are listed in memory only; after a script reload that list is
        /// rebuilt from the child objects. On: the flags are removed and the blocks are listed in the saved array.
        /// </summary>
        private void SyncSaveMode()
        {
            Occupancy.MarkDirty(); // the block list may change
            if (saveBlocks)
            {
                if (liveBlocks == null || liveBlocks.Length == 0) return;
                savedBlocks = liveBlocks;
                savedBlockCount = liveBlockCount;
                liveBlocks = new VoxelTerrain[0];
                liveBlockCount = Vector2Int.zero;
                foreach (VoxelTerrain b in savedBlocks)
                    if (b != null) SetSaved(b.gameObject, true);
                MarkSceneDirty();
                return;
            }

            if (savedBlocks != null && savedBlocks.Length > 0)
            {
                liveBlocks = savedBlocks;
                liveBlockCount = savedBlockCount;
                savedBlocks = new VoxelTerrain[0];
                savedBlockCount = Vector2Int.zero;
                foreach (VoxelTerrain b in liveBlocks)
                    if (b != null) SetSaved(b.gameObject, false);
                MarkSceneDirty(true);
                return;
            }

            if (liveBlocks != null && liveBlocks.Length > 0) return;

            // After a script reload the memory-only list is empty but the blocks are still there: find them by name.
            var found = new List<(int x, int z, VoxelTerrain t)>();
            Vector2Int n = Vector2Int.zero;
            foreach (GameObject go in FindBlockObjects())
            {
                string[] parts = go.name.Split('_');
                if (parts.Length != 3 || !int.TryParse(parts[1], out int x) || !int.TryParse(parts[2], out int z)) continue;
                found.Add((x, z, go.GetComponent<VoxelTerrain>()));
                n = Vector2Int.Max(n, new Vector2Int(x + 1, z + 1));
            }
            if (found.Count == 0) return;
            liveBlocks = new VoxelTerrain[n.x * n.y];
            liveBlockCount = n;
            foreach (var (x, z, t) in found) liveBlocks[x + z * n.x] = t;
        }

        /// <summary>Sets or clears HideFlags.DontSave on an object and everything under it.</summary>
        internal static void SetSaved(GameObject go, bool saved)
        {
            foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
            {
                GameObject g = t.gameObject;
                g.hideFlags = saved ? g.hideFlags & ~HideFlags.DontSave : g.hideFlags | HideFlags.DontSave;
            }
        }

        #endregion

        #region Generation

        /// <summary>
        /// Removes the current blocks and builds a new world from the noise settings.
        /// Any edits made to the old blocks are lost.
        /// </summary>
        public void Generate()
        {
            Clear();
            Occupancy.MarkDirty();

            int worldX = blockCount.x * blockSize;
            int worldZ = blockCount.y * blockSize;
            int[,] vertexHeights = BuildVertexHeights(worldX, worldZ);

            blocks = new VoxelTerrain[blockCount.x * blockCount.y];
            builtBlockCount = blockCount;

            var cornerData = new int[blockCount.x * blockCount.y][];
            for (int bz = 0; bz < blockCount.y; bz++)
            for (int bx = 0; bx < blockCount.x; bx++)
                cornerData[bx + bz * blockCount.x] = BuildBlockCorners(vertexHeights, bx * blockSize, bz * blockSize);

            int[,] waterLevels = BuildWater(cornerData, worldX, worldZ);

            for (int bz = 0; bz < blockCount.y; bz++)
            for (int bx = 0; bx < blockCount.x; bx++)
            {
                int[] waterData = new int[blockSize * blockSize];
                for (int z = 0; z < blockSize; z++)
                for (int x = 0; x < blockSize; x++)
                    waterData[x + z * blockSize] = waterLevels[bx * blockSize + x, bz * blockSize + z];
                blocks[bx + bz * blockCount.x] = CreateBlock(bx, bz, cornerData[bx + bz * blockCount.x], waterData);
            }

            LinkBlocks();

            // Vegetation goes into the slots of the new blocks, from the seed (so it regrows the same on every load).
            var top = new int[worldX, worldZ];
            var low = new int[worldX, worldZ];
            for (int z = 0; z < worldZ; z++)
            for (int x = 0; x < worldX; x++)
            {
                int[] data = cornerData[x / blockSize + (z / blockSize) * blockCount.x];
                int i = ((x % blockSize) + (z % blockSize) * blockSize) * 4;
                top[x, z] = Mathf.Max(Mathf.Max(data[i], data[i + 1]), Mathf.Max(data[i + 2], data[i + 3]));
                low[x, z] = Mathf.Min(Mathf.Min(data[i], data[i + 1]), Mathf.Min(data[i + 2], data[i + 3]));
            }
            GrowVegetation(top, low, waterLevels, worldX, worldZ);

            // Blocks are created inactive so they're configured and linked before their first mesh build.
            foreach (VoxelTerrain b in blocks) b.gameObject.SetActive(true);

            // Memory-only blocks change nothing that is saved, so the scene stays clean.
            MarkSceneDirty();
        }

        /// <summary>Destroys all blocks this world created.</summary>
        public void Clear()
        {
            var toDestroy = FindBlockObjects();

            foreach (GameObject go in toDestroy)
            {
#if UNITY_EDITOR
                // A block can't be destroyed only when it's saved inside the *world's* prefab (it then belongs to
                // the world's prefab instance). A block that is its own Terrain_Block prefab instance, or was
                // added to the world instance, is fine to destroy.
                if (!Application.isPlaying && UnityEditor.PrefabUtility.IsPartOfPrefabInstance(go)
                    && UnityEditor.PrefabUtility.GetOutermostPrefabInstanceRoot(go) != go
                    && !UnityEditor.PrefabUtility.IsAddedGameObjectOverride(go))
                {
                    Debug.LogWarning($"VoxelWorld: '{go.name}' is saved inside the world prefab and can't be removed " +
                                     "from this instance. Open the prefab (or unpack it) to regenerate.", this);
                    continue;
                }
#endif
                if (Application.isPlaying) Destroy(go);
                else DestroyImmediate(go);
            }

            blocks = new VoxelTerrain[0];
            builtBlockCount = Vector2Int.zero;
            Occupancy.MarkDirty();
        }

        /// <summary>
        /// Every child block of this world, including leftovers that aren't in the block list any more
        /// (for example duplicates from an older version whose Clear skipped them).
        /// </summary>
        private List<GameObject> FindBlockObjects()
        {
            var result = new List<GameObject>();
            foreach (Transform child in transform)
            {
                var t = child.GetComponent<VoxelTerrain>();
                if (t == null) continue;
                bool ours = t.World == this
                            || (blocks != null && System.Array.IndexOf(blocks, t) >= 0)
                            || (t.World == null && child.name.StartsWith("Block_"));
                if (ours) result.Add(child.gameObject);
            }
            return result;
        }

        /// <summary>Number of block objects under this world (what Clear/Generate would replace).</summary>
        public int BlockObjectCount => FindBlockObjects().Count;

        /// <summary>
        /// Fractal Perlin noise at a grid position, 0..1. Several octaves (layers) of Perlin noise are summed:
        /// each one is finer (x lacunarity) and weaker (x persistence) than the one before.
        /// </summary>
        public float SampleNoise(float x, float z, Vector2[] octaveOffsets)
        {
            float amplitude = 1f, frequency = noiseScale, sum = 0f, max = 0f;
            for (int o = 0; o < octaves; o++)
            {
                float nx = (x + offset.x) * frequency + octaveOffsets[o].x;
                float nz = (z + offset.y) * frequency + octaveOffsets[o].y;
                sum += Mathf.PerlinNoise(nx, nz) * amplitude;
                max += amplitude;
                amplitude *= persistence;
                frequency *= lacunarity;
            }
            return max > 0f ? Mathf.Clamp01(sum / max) : 0f;
        }

        /// <summary>Random per-octave offsets from the seed, so each seed looks at a different part of the noise.</summary>
        private Vector2[] OctaveOffsets()
        {
            var rng = new System.Random(seed);
            var result = new Vector2[octaves];
            for (int o = 0; o < octaves; o++)
                result[o] = new Vector2(rng.Next(-100000, 100000), rng.Next(-100000, 100000));
            return result;
        }

        private int NoiseToHeight(float n) =>
            Mathf.Clamp(Mathf.RoundToInt(baseHeight + heightCurve.Evaluate(n) * heightRange), 0, maxHeight);

        /// <summary>
        /// Height at every grid vertex (corner point) of the whole world. Neighbouring columns read the same
        /// vertex, so slopes line up across columns and across blocks.
        /// </summary>
        private int[,] BuildVertexHeights(int worldX, int worldZ)
        {
            Vector2[] offsets = OctaveOffsets();
            var v = new int[worldX + 1, worldZ + 1];
            for (int z = 0; z <= worldZ; z++)
            for (int x = 0; x <= worldX; x++)
                v[x, z] = NoiseToHeight(SampleNoise(x, z, offsets));
            return v;
        }

        /// <summary>Corner heights for one block, in VoxelTerrain's layout (4 per column).</summary>
        private int[] BuildBlockCorners(int[,] v, int startX, int startZ)
        {
            var data = new int[blockSize * blockSize * 4];
            for (int z = 0; z < blockSize; z++)
            for (int x = 0; x < blockSize; x++)
            {
                int gx = startX + x, gz = startZ + z;
                // Corner order matches VoxelTerrain: 0 = (0,0), 1 = (1,0), 2 = (1,1), 3 = (0,1).
                int c0 = v[gx, gz], c1 = v[gx + 1, gz], c2 = v[gx + 1, gz + 1], c3 = v[gx, gz + 1];
                int i = (x + z * blockSize) * 4;

                if (generateSlopes)
                {
                    // Keep every slope one voxel high: corners more than 1 above the lowest are cut down.
                    // Gentle terrain becomes ramps, steep terrain becomes cube steps (walls).
                    int min = Mathf.Min(Mathf.Min(c0, c1), Mathf.Min(c2, c3));
                    data[i] = Mathf.Min(c0, min + 1);
                    data[i + 1] = Mathf.Min(c1, min + 1);
                    data[i + 2] = Mathf.Min(c2, min + 1);
                    data[i + 3] = Mathf.Min(c3, min + 1);
                }
                else
                {
                    // Flat cube tops: round the average of the 4 corners.
                    int h = Mathf.RoundToInt((c0 + c1 + c2 + c3) * 0.25f);
                    data[i] = data[i + 1] = data[i + 2] = data[i + 3] = h;
                }
            }
            return data;
        }

        /// <summary>
        /// Water level for every column of the world (0 = dry).
        ///
        /// Lakes use "priority flood": water drains off the edge of the map, so starting from the border, columns are
        /// visited from the lowest level upward. Each column's level is the higher of its own ground and the level it
        /// was reached from, which is exactly the height water rises to in a basin before spilling over its lowest
        /// rim. Columns whose level ends up above their ground are under water. Small or shallow lakes are then
        /// removed, and finally the optional sea level floods everything below it.
        /// Ground = a column's lowest corner, the same rule the meshing uses to decide where water shows.
        /// </summary>
        private int[,] BuildWater(int[][] cornerData, int worldX, int worldZ)
        {
            var ground = new int[worldX, worldZ];
            for (int z = 0; z < worldZ; z++)
            for (int x = 0; x < worldX; x++)
            {
                int[] data = cornerData[x / blockSize + (z / blockSize) * blockCount.x];
                int i = ((x % blockSize) + (z % blockSize) * blockSize) * 4;
                ground[x, z] = Mathf.Min(Mathf.Min(data[i], data[i + 1]), Mathf.Min(data[i + 2], data[i + 3]));
            }

            var level = new int[worldX, worldZ];
            if (generateLakes) PriorityFlood(ground, level, worldX, worldZ);
            else System.Array.Copy(ground, level, ground.Length);

            if (generateLakes) RemoveSmallLakes(ground, level, worldX, worldZ);

            var water = new int[worldX, worldZ];
            for (int z = 0; z < worldZ; z++)
            for (int x = 0; x < worldX; x++)
            {
                int w = Mathf.Max(level[x, z], seaLevel);
                water[x, z] = w > ground[x, z] ? Mathf.Min(w, maxHeight) : 0;
            }
            return water;
        }

        private static readonly Vector2Int[] Dir4 =
            { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };

        private void PriorityFlood(int[,] ground, int[,] level, int worldX, int worldZ)
        {
            // Heights are small whole numbers, so a bucket queue (one queue per height) replaces a priority queue.
            var buckets = new Queue<Vector2Int>[maxHeight + 1];
            for (int h = 0; h <= maxHeight; h++) buckets[h] = new Queue<Vector2Int>();
            var closed = new bool[worldX, worldZ];

            for (int z = 0; z < worldZ; z++)
            for (int x = 0; x < worldX; x++)
            {
                if (x != 0 && z != 0 && x != worldX - 1 && z != worldZ - 1) continue;
                closed[x, z] = true;
                level[x, z] = ground[x, z];
                buckets[Mathf.Clamp(ground[x, z], 0, maxHeight)].Enqueue(new Vector2Int(x, z));
            }

            for (int h = 0; h <= maxHeight; h++)
            {
                Queue<Vector2Int> q = buckets[h];
                while (q.Count > 0)
                {
                    Vector2Int c = q.Dequeue();
                    foreach (Vector2Int d in Dir4)
                    {
                        int nx = c.x + d.x, nz = c.y + d.y;
                        if (nx < 0 || nz < 0 || nx >= worldX || nz >= worldZ || closed[nx, nz]) continue;
                        closed[nx, nz] = true;
                        int l = Mathf.Clamp(Mathf.Max(ground[nx, nz], h), 0, maxHeight);
                        level[nx, nz] = l;
                        buckets[l].Enqueue(new Vector2Int(nx, nz));
                    }
                }
            }
        }

        /// <summary>Dries up lakes (connected wet columns at the same level) that are too small or too shallow.</summary>
        private void RemoveSmallLakes(int[,] ground, int[,] level, int worldX, int worldZ)
        {
            var seen = new bool[worldX, worldZ];
            var lake = new List<Vector2Int>();
            var queue = new Queue<Vector2Int>();

            for (int z = 0; z < worldZ; z++)
            for (int x = 0; x < worldX; x++)
            {
                if (seen[x, z] || level[x, z] <= ground[x, z]) continue;

                int l = level[x, z], depth = 0;
                lake.Clear();
                queue.Enqueue(new Vector2Int(x, z));
                seen[x, z] = true;
                while (queue.Count > 0)
                {
                    Vector2Int c = queue.Dequeue();
                    lake.Add(c);
                    depth = Mathf.Max(depth, l - ground[c.x, c.y]);
                    foreach (Vector2Int d in Dir4)
                    {
                        int nx = c.x + d.x, nz = c.y + d.y;
                        if (nx < 0 || nz < 0 || nx >= worldX || nz >= worldZ || seen[nx, nz]) continue;
                        if (level[nx, nz] != l || level[nx, nz] <= ground[nx, nz]) continue;
                        seen[nx, nz] = true;
                        queue.Enqueue(new Vector2Int(nx, nz));
                    }
                }

                if (lake.Count >= minLakeSize && depth >= minLakeDepth) continue;
                foreach (Vector2Int c in lake) level[c.x, c.y] = ground[c.x, c.y];
            }
        }

        private VoxelTerrain CreateBlock(int bx, int bz, int[] cornerData, int[] waterData)
        {
            GameObject go;
            if (blockPrefab != null)
            {
#if UNITY_EDITOR
                // In the editor keep the prefab link, so changes to the block prefab still reach every block.
                // Unsaved blocks are plain copies: they are rebuilt on load anyway, and a prefab instance whose
                // changes aren't recorded as overrides would be reset to the prefab by Undo.
                go = !Application.isPlaying && saveBlocks
                    ? (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(blockPrefab.gameObject, transform)
                    : Instantiate(blockPrefab.gameObject, transform);
#else
                go = Instantiate(blockPrefab.gameObject, transform);
#endif
                go.SetActive(false);
            }
            else
            {
                go = new GameObject();
                go.SetActive(false);
                go.transform.SetParent(transform, false);
                go.AddComponent<VoxelTerrain>(); // adds MeshFilter + MeshRenderer through RequireComponent
            }

            go.name = $"Block_{bx}_{bz}";
            if (!saveBlocks) SetSaved(go, false);
            go.layer = gameObject.layer;
            go.transform.localPosition = new Vector3(bx * blockSize * voxelSize, 0f, bz * blockSize * voxelSize);
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;

            // A brush on the block template would fight with the world's brush; the world handles editing.
            foreach (var brush in go.GetComponents<VoxelTerrainBrush>())
                brush.enabled = false;

            var renderer = go.GetComponent<MeshRenderer>();
            if (material != null) renderer.sharedMaterial = material;

            var terrain = go.GetComponent<VoxelTerrain>();
            terrain.ConfigureAsChunk(this, blockSize, blockSize, maxHeight, voxelSize, baseHeight, cornerData, waterData);
            return terrain;
        }

        /// <summary>Tells each block who its neighbours are.</summary>
        private void LinkBlocks()
        {
            if (blocks == null || blocks.Length == 0) return;
            Vector2Int n = builtBlockCount;
            if (n.x * n.y != blocks.Length) return;

            VoxelTerrain At(int x, int z) => x >= 0 && z >= 0 && x < n.x && z < n.y ? blocks[x + z * n.x] : null;

            for (int z = 0; z < n.y; z++)
            for (int x = 0; x < n.x; x++)
            {
                VoxelTerrain b = At(x, z);
                if (b != null) b.SetNeighbours(At(x - 1, z), At(x + 1, z), At(x, z - 1), At(x, z + 1));
            }
        }

        /// <summary>Marks the world changed. Skipped with Save Blocks off (unless forced), since nothing saved changed.</summary>
        private void MarkSceneDirty(bool force = false)
        {
#if UNITY_EDITOR
            if (Application.isPlaying) return;
            if (!force && !saveBlocks) return;
            UnityEditor.EditorUtility.SetDirty(this);
            if (UnityEditor.PrefabUtility.IsPartOfPrefabInstance(this))
                UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(this);
            if (gameObject.scene.IsValid())
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(gameObject.scene);
#endif
        }

        #endregion

        #region Columns

        /// <summary>
        /// The block that owns a world column, and the column in that block's coordinates (lx, lz).
        /// Null outside the world.
        /// </summary>
        public VoxelTerrain BlockAtColumn(Vector2Int column, out int lx, out int lz)
        {
            lx = lz = 0;
            VoxelTerrain[] list = blocks;
            Vector2Int n = builtBlockCount;
            if (list == null || list.Length == 0 || n.x * n.y != list.Length || list[0] == null) return null;
            int sx = list[0].SizeX, sz = list[0].SizeZ; // every block has the same size
            int bx = Mathf.FloorToInt((float)column.x / sx), bz = Mathf.FloorToInt((float)column.y / sz);
            if (bx < 0 || bz < 0 || bx >= n.x || bz >= n.y) return null;
            VoxelTerrain b = list[bx + bz * n.x];
            if (b == null) return null;
            Vector2Int local = column - b.ColumnOrigin;
            lx = local.x;
            lz = local.y;
            return b.InBounds(lx, lz) ? b : null;
        }

        #endregion

        #region Raycast

        /// <summary>Raycasts every block and returns the nearest hit and the block it belongs to.</summary>
        public bool Raycast(Ray worldRay, out VoxelHit hit, out VoxelTerrain block)
        {
            hit = default;
            block = null;
            float best = float.PositiveInfinity;
            foreach (VoxelTerrain b in blocks)
            {
                if (b == null || !b.isActiveAndEnabled) continue;
                if (b.Raycast(worldRay, out VoxelHit h) && h.distance < best)
                {
                    best = h.distance;
                    hit = h;
                    block = b;
                }
            }
            return block != null;
        }

        #endregion
    }
}
