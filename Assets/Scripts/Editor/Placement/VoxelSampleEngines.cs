using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Tools > Voxel Terrain > Create Sample Engines (also run by Create Sample Trains): builds the engines in
    /// <c>Placeables/Trains/Engines</c> (listed in <see cref="Specs"/>; the RS-1, E9 and E60 style ones are modelled
    /// in <c>VoxelSampleEngines.Classics.cs</c>) and offers them in every <see cref="TrainTool"/>.
    /// <c>Engine_Diesel_BNSF.prefab</c> is a six-axle American road diesel (ES44-like: long hood
    /// with radiator wings at the rear, cab and short nose at the front) in an orange, yellow and black livery.
    /// <para>
    /// Pixel style: the model is made of small voxels exactly one texel (1/16 tile) in size, so every face shows
    /// one square pixel of the same size as the terrain's and the placeable textures'. Each small voxel gets one
    /// colour from a 7-step shade ramp (built like the <c>VoxelProp_*</c> ramps), with a little noise and darker
    /// panel seams. The colours are written to a small palette texture (<c>VoxelPalette_EngineDiesel.png</c>,
    /// point filtered) and each face's UVs point into its colour's pixel, so the engine uses one URP Lit material.
    /// </para>
    /// <para>
    /// Size: 10 × 15 × 34 texels (0.63 × 0.94 × 2.13 tiles, couplers not counted), on the scale of the placeholder <c>Train_Engine</c>
    /// and the track (rails 4 texels apart, rail tops 3 texels above the face). The two trucks are centred
    /// 1 tile apart (the <see cref="RollingStock.bogieSpacing"/> of every sample vehicle).
    /// The root pivot is on the track centreline at face height, front (cab end) on +Z.
    /// </para>
    /// </summary>
    public static partial class VoxelSampleEngines
    {
        /// <summary>Everything that runs on the rails: the placeholder engine, <c>Engines/</c> and <c>RollingStock/</c>.</summary>
        public const string TrainsFolder = "Assets/Prefabs/Placeables/Trains";
        public const string Folder = TrainsFolder + "/Engines";
        public const string DieselName = "Engine_Diesel_BNSF";
        public const string DieselPath = Folder + "/" + DieselName + ".prefab";

        /// <summary>One engine: how it is built and its figures.</summary>
        private sealed class EngineSpec
        {
            public string Name, Palette, DisplayName;
            public System.Action<VoxelModel> Build;
            public float Mass, Power;
            public TractionKind Traction;
            public Color Fallback;
            /// <summary>Coupler face to coupler face in texels, and the bogie points' spacing in tiles.</summary>
            public int Texels = 36;
            public float BogieSpacing = 1f;
        }

        public const string RoadSwitcherPath = Folder + "/Engine_Diesel_RS1.prefab";
        public const string StreamlinerPath = Folder + "/Engine_Diesel_E9.prefab";
        public const string ElectricPath = Folder + "/Engine_Electric_E60.prefab";
        public const string SteamPath = Folder + "/Engine_Steam_Mogul.prefab";

        /// <summary>The engines, in the order of the Engines tool's buttons (the first is the default).</summary>
        private static EngineSpec[] Specs => new[]
        {
            new EngineSpec { Name = DieselName, Palette = "VoxelPalette_EngineDiesel", DisplayName = "BNSF Diesel",
                Build = BuildDiesel, Mass = 195f, Power = 3300f, Fallback = new Color(0.9f, 0.45f, 0.15f) },
            new EngineSpec { Name = "Engine_Diesel_RS1", Palette = "VoxelPalette_EngineDieselRS1", DisplayName = "RS-1 Switcher",
                Build = BuildRoadSwitcher, Mass = 110f, Power = 750f, Fallback = new Color(0.13f, 0.28f, 0.2f) },
            new EngineSpec { Name = "Engine_Diesel_E9", Palette = "VoxelPalette_EngineDieselE9", DisplayName = "E9 Streamliner",
                Build = BuildStreamliner, Mass = 142f, Power = 1790f, Fallback = new Color(0.7f, 0.73f, 0.76f) },
            new EngineSpec { Name = "Engine_Electric_E60", Palette = "VoxelPalette_EngineElectricE60", DisplayName = "E60 Electric",
                Build = BuildElectric, Mass = 176f, Power = 4400f, Traction = TractionKind.Electric,
                Fallback = new Color(0.7f, 0.73f, 0.76f) },
            new EngineSpec { Name = "Engine_Steam_Mogul", Palette = "VoxelPalette_EngineSteamMogul", DisplayName = "Mogul Steam",
                Build = BuildMogul, Mass = 90f, Power = 1000f, Traction = TractionKind.Steam,
                Fallback = new Color(0.11f, 0.33f, 0.22f) },
        };
        internal const float Texel = 1f / VoxelSamplePlaceables.TexelsPerVoxel;
        private const int PaletteWidth = 16;

        [MenuItem("Tools/Voxel Terrain/Create Sample Engines")]
        public static void Create()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Voxel Terrain: run Create Sample Engines with Play mode stopped.");
                return;
            }
            List<TrainController> engines = SaveAll();
            AssetDatabase.SaveAssets();
            VoxelSampleTrains.AddEngines(engines);
            Selection.activeObject = engines.Count > 0 ? engines[0].gameObject : null;
            Debug.Log($"Voxel Terrain: {engines.Count} engine(s) created in {Folder}.");
        }

        #region Prefab

        /// <summary>Each engine's prefab name and how many small voxels its model has (for the self-test).</summary>
        internal static List<(string name, int voxels)> ModelSizes()
        {
            var sizes = new List<(string, int)>();
            foreach (EngineSpec spec in Specs)
            {
                var grid = new VoxelModel();
                spec.Build(grid);
                sizes.Add((spec.Name, grid.Voxels.Count));
            }
            return sizes;
        }

        /// <summary>Builds and saves every engine. Returns their train controllers in <see cref="Specs"/> order.</summary>
        internal static List<TrainController> SaveAll()
        {
            var engines = new List<TrainController>();
            foreach (EngineSpec spec in Specs)
            {
                TrainController engine = Save(spec);
                if (engine != null) engines.Add(engine);
            }
            return engines;
        }

        /// <summary>Builds the model, its palette and material, and saves the prefab. Returns its train controller.</summary>
        private static TrainController Save(EngineSpec spec)
        {
            var grid = new VoxelModel();
            spec.Build(grid);
            GameObject root = BuildVoxelObject(grid, Folder, spec.Name, spec.Palette, spec.Fallback, out VoxelVehicleGrid gridAsset);
            var controller = root.AddComponent<TrainController>();
            var placeholder = AssetDatabase.LoadAssetAtPath<TrainController>(VoxelSampleTrains.EnginePath);
            if (placeholder != null) EditorUtility.CopySerialized(placeholder, controller); // speeds, end margin...
            else Debug.LogWarning($"Voxel Terrain: {VoxelSampleTrains.EnginePath} not found, {spec.Name} keeps the TrainController defaults.");
            RollingStock stock = SetStock(root, spec.DisplayName, RollingStockKind.Engine, spec.Mass, power: spec.Power, traction: spec.Traction);
            stock.voxelGrid = gridAsset;
            stock.length = spec.Texels * Texel;
            stock.bogieSpacing = spec.BogieSpacing;
            SetUpRods(root);

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, $"{Folder}/{spec.Name}.prefab");
            Debug.Log($"Voxel Terrain: {spec.Name}: {grid.Voxels.Count} voxels, " +
                      $"{saved.GetComponentInChildren<MeshFilter>().sharedMesh.vertexCount / 4} quads.");
            Object.DestroyImmediate(root);
            return saved != null ? saved.GetComponent<TrainController>() : null;
        }

        /// <summary>Gives a vehicle its <see cref="RollingStock"/> data: 36 texels long with its couplers, with bogie
        /// points 1 tile apart (the steam engine then sets its own, longer, figures).</summary>
        internal static RollingStock SetStock(GameObject root, string displayName, RollingStockKind kind, float mass,
                                              float power = 0f, string cargoType = "", float capacity = 0f,
                                              TractionKind traction = TractionKind.Diesel)
        {
            if (!root.TryGetComponent(out RollingStock stock)) stock = root.AddComponent<RollingStock>();
            stock.displayName = displayName;
            stock.kind = kind;
            stock.length = 36f * Texel;
            stock.bogieSpacing = 1f;
            stock.emptyMass = mass;
            stock.power = power;
            stock.traction = traction;
            stock.icon = AssetDatabase.LoadAssetAtPath<Sprite>($"Assets/Textures/Icons/Icon_{root.name}.png");
            stock.cargoType = cargoType;
            stock.capacity = capacity;
            // Keep the rendered side view when a prefab is rebuilt (Render Rolling Stock Images redraws it).
            stock.sideImage = AssetDatabase.LoadAssetAtPath<Sprite>(RollingStockImages.PathFor(root.name));
            return stock;
        }

        /// <summary>
        /// Writes the model's palette (<c>Textures/Placeables/{paletteName}.png</c>), mesh (<c>{folder}/Meshes/{name}.asset</c>)
        /// and material (<c>{folder}/Materials/{name}.mat</c>), and returns a new, unsaved root object named
        /// <paramref name="name"/> with a <c>Body</c> child showing it. The caller adds its components and saves it.
        /// </summary>
        internal static GameObject BuildVoxelObject(VoxelModel grid, string folder, string name, string paletteName, Color fallback,
                                                    out VoxelVehicleGrid gridAsset)
        {
            Directory.CreateDirectory(folder + "/Materials");
            Directory.CreateDirectory(folder + "/Meshes");
            AssetDatabase.Refresh();

            List<Color32> palette = grid.Palette();
            Texture2D texture = SavePalette(palette, $"{VoxelSamplePlaceables.TextureFolder}/{paletteName}.png");
            Mesh mesh = SaveMesh(grid.Voxels, palette, $"{folder}/Meshes/{name}.asset");
            gridAsset = SaveGrid(grid, palette, $"{folder}/Meshes/{name}_Grid.asset");
            Material material = VoxelSamplePlaceables.MakeMaterial(folder, name, paletteName, fallback);
            if (texture != null) material.SetTexture("_BaseMap", texture);

            var root = new GameObject(name);
            var body = new GameObject("Body", typeof(MeshFilter), typeof(MeshRenderer));
            body.transform.SetParent(root.transform, false);
            body.GetComponent<MeshFilter>().sharedMesh = mesh;
            body.GetComponent<MeshRenderer>().sharedMaterial = material;

            // Moving parts: a mesh each, under a pivot child of the body (not in the crash grid).
            foreach (KeyValuePair<string, Dictionary<Vector3Int, Color32>> part in grid.Parts)
            {
                Mesh partMesh = SaveMesh(part.Value, palette, $"{folder}/Meshes/{name}_{part.Key}.asset");
                Vector3 pivot = grid.Pivots.TryGetValue(part.Key, out Vector3 p) ? p * Texel : Vector3.zero;
                var holder = new GameObject(part.Key);
                holder.transform.SetParent(body.transform, false);
                holder.transform.localPosition = pivot;
                var shape = new GameObject("Mesh", typeof(MeshFilter), typeof(MeshRenderer));
                shape.transform.SetParent(holder.transform, false);
                shape.transform.localPosition = -pivot;
                shape.GetComponent<MeshFilter>().sharedMesh = partMesh;
                shape.GetComponent<MeshRenderer>().sharedMaterial = material;
            }
            return root;
        }

        /// <summary>
        /// The model as data for the crash damage (docs/TrainCollisions.md section 6.4), saved next to the mesh and updated
        /// in place so the prefab keeps its reference.
        /// </summary>
        private static VoxelVehicleGrid SaveGrid(VoxelModel grid, List<Color32> palette, string path)
        {
            var index = new Dictionary<Color32, int>();
            for (int i = 0; i < palette.Count; i++) index[palette[i]] = i;
            var asset = AssetDatabase.LoadAssetAtPath<VoxelVehicleGrid>(path);
            bool isNew = asset == null;
            if (isNew) asset = ScriptableObject.CreateInstance<VoxelVehicleGrid>();
            asset.cells = new Vector3Int[grid.Voxels.Count];
            asset.colours = new byte[grid.Voxels.Count];
            int n = 0;
            foreach (KeyValuePair<Vector3Int, Color32> voxel in grid.Voxels)
            {
                asset.cells[n] = voxel.Key;
                asset.colours[n++] = (byte)index[voxel.Value];
            }
            asset.paletteCount = palette.Count;
            if (isNew) AssetDatabase.CreateAsset(asset, path);
            else EditorUtility.SetDirty(asset);
            return asset;
        }

        private static Texture2D SavePalette(List<Color32> palette, string path)
        {
            int height = Mathf.Max(1, (palette.Count + PaletteWidth - 1) / PaletteWidth);
            var tex = new Texture2D(PaletteWidth, height, TextureFormat.RGBA32, false);
            var pixels = new Color32[PaletteWidth * height];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = i < palette.Count ? palette[i] : new Color32(255, 0, 255, 255);
            tex.SetPixels32(pixels);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate); // PixelTextureImporter: point, clamp, uncompressed
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>
        /// One quad per exposed small-voxel face (no merging, so every face keeps its own colour), saved as a mesh
        /// asset (updated in place, so the prefab keeps its reference). UVs are a small square inside the colour's
        /// palette pixel.
        /// </summary>
        private static Mesh SaveMesh(Dictionary<Vector3Int, Color32> voxels, List<Color32> palette, string path)
        {
            var index = new Dictionary<Color32, int>();
            for (int i = 0; i < palette.Count; i++) index[palette[i]] = i;
            var cells = new Dictionary<Vector3Int, int>();
            foreach (KeyValuePair<Vector3Int, Color32> voxel in voxels) cells[voxel.Key] = index[voxel.Value];

            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool isNew = mesh == null;
            if (isNew) mesh = new Mesh();
            VoxelMesher.Build(cells, palette.Count, mesh); // the one mesher, shared with the crash damage
            mesh.name = Path.GetFileNameWithoutExtension(path);
            if (isNew) AssetDatabase.CreateAsset(mesh, path);
            else EditorUtility.SetDirty(mesh);
            return mesh;
        }

        /// <summary>A steam engine's moving rods: gives the prefab a <see cref="SteamRods"/> wired to its rod parts.</summary>
        private static void SetUpRods(GameObject root)
        {
            Transform body = root.transform.Find("Body");
            Transform rodL = body != null ? body.Find("RodL") : null;
            if (rodL == null) return;
            var rods = root.AddComponent<SteamRods>();
            rods.couplingRods = new[] { rodL, body.Find("RodR") };
            rods.mainRods = new[] { body.Find("MainL"), body.Find("MainR") };
            rods.wheelRadiusTexels = MogulWheelRadius;
            rods.crankTexels = MogulCrank;
            rods.mainRodTexels = MogulMainRod;
        }

        #endregion

        #region Colours

        // 7-step ramps, dark to light, spaced like the VoxelProp_* textures (about +12 per step, warmer when lighter).
        internal static readonly Color32[] Orange = Ramp(0x7a2e14, 0x94381a, 0xad451e, 0xc45322, 0xd86226, 0xe8722e, 0xf2863c);
        internal static readonly Color32[] Black = Ramp(0x161518, 0x1d1c20, 0x252428, 0x2d2c31, 0x36353a, 0x403e44, 0x4b494f);
        internal static readonly Color32[] Yellow = Ramp(0x8c6c14, 0xa8841a, 0xc29c20, 0xd6b028, 0xe4c234, 0xeed246, 0xf6e060);
        internal static readonly Color32[] Steel = Ramp(0x3e3a38, 0x4a4442, 0x55504c, 0x5f5955, 0x8a8e96, 0xa3a8b0, 0xbfc3c9); // like VoxelProp_Rail
        internal static readonly Color32[] Glass = Ramp(0x121c28, 0x182636, 0x203246, 0x2a4056, 0x385268, 0x4a6680, 0x66849e);
        internal static readonly Color32[] Lamp = Ramp(0xb8a060, 0xd0b870, 0xe4cc80, 0xf0dc94, 0xf8e8a8, 0xfff2c0, 0xfffadc);

        internal static Color32[] Ramp(params int[] rgb)
        {
            var ramp = new Color32[rgb.Length];
            for (int i = 0; i < rgb.Length; i++)
                ramp[i] = new Color32((byte)(rgb[i] >> 16), (byte)(rgb[i] >> 8), (byte)rgb[i], 255);
            return ramp;
        }

        /// <summary>Stable per-voxel hash, 0..255.</summary>
        internal static int Hash(int x, int y, int z)
        {
            unchecked
            {
                uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(z * 83492791);
                h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
                return (int)(h & 0xff);
            }
        }

        /// <summary>A shade of the ramp: <paramref name="level"/> with now and then one step of noise, like painted metal.</summary>
        internal static Color32 Shade(Color32[] ramp, int level, int x, int y, int z, int noise = 1)
        {
            int h = Hash(x, y, z);
            if (noise > 0)
            {
                if (h < 26) level -= 1;
                else if (h > 238) level += 1;
            }
            return ramp[Mathf.Clamp(level, 0, ramp.Length - 1)];
        }

        #endregion

        #region Model

        /// <summary>
        /// Small voxels in texel units: x across (-5..4), y up from the face (rail tops at 3), z along (-17..16),
        /// front (cab and short nose) on +Z. Later fills overwrite earlier ones.
        /// </summary>
        private static void BuildDiesel(VoxelModel m)
        {
            // Trucks: three axles each, centred on z = ±11. Wheels on the rails (x = -3 and 2), side frames outside
            // them, a bolster between. The bogie points the train runs on are 1 tile apart (±8): drawing the trucks
            // further out gives the long body realistic proportions and only puts them about a texel off the rails
            // on the tightest curve.
            foreach (int z0 in new[] { 8, -14 })
            {
                m.Fill(-3, -2, 3, 5, z0, z0 + 6, (x, y, z) => Shade(Steel, (z - z0) % 2 == 0 ? 3 : 1, x, y, z, 0));
                m.Fill(2, 3, 3, 5, z0, z0 + 6, (x, y, z) => Shade(Steel, (z - z0) % 2 == 0 ? 3 : 1, x, y, z, 0));
                m.Fill(-2, 2, 4, 6, z0, z0 + 6, (x, y, z) => Black[0]);
                m.Fill(-4, -3, 4, 6, z0, z0 + 6, (x, y, z) => TruckFrame(x, y, z, z0));
                m.Fill(3, 4, 4, 6, z0, z0 + 6, (x, y, z) => TruckFrame(x, y, z, z0));
            }

            // Fuel tank between the trucks, with air reservoirs along its top edge.
            m.Fill(-4, 4, 4, 6, -7, 7, (x, y, z) => y == 5 ? Shade(Black, 3, x, y, z) : Shade(Black, 2, x, y, z));
            m.Fill(-4, -3, 5, 6, -7, 7, (x, y, z) => Shade(Steel, 2, x, y, z));
            m.Fill(3, 4, 5, 6, -7, 7, (x, y, z) => Shade(Steel, 2, x, y, z));
            m.Set(-4, 4, 0, Steel[4]); // filler cap

            // Frame: one texel thick, black walkway on top, yellow reflective dashes along the sills.
            m.Fill(-5, 5, 6, 7, -17, 17, (x, y, z) =>
                (x == -5 || x == 4) && Mod(z, 4) == 1 ? Shade(Yellow, 4, x, y, z) : Shade(Black, x == -5 || x == 4 ? 2 : 3, x, y, z));

            // Pilots with yellow and black safety stripes, couplers, ditch lights at the front.
            m.Fill(-5, 5, 3, 6, 16, 17, (x, y, z) => Stripe(x, y, z));
            m.Fill(-5, 5, 3, 6, -17, -16, (x, y, z) => Stripe(-x - 1, y, z));
            m.Fill(-1, 1, 4, 5, 17, 18, (x, y, z) => Shade(Steel, 2, x, y, z, 0));
            m.Fill(-1, 1, 4, 5, -18, -17, (x, y, z) => Shade(Steel, 2, x, y, z, 0));
            m.Set(-5, 5, 16, Lamp[6]);
            m.Set(4, 5, 16, Lamp[6]);

            // Steps at the four corners.
            foreach (int z in new[] { 15, -16 })
                foreach (int x in new[] { -5, 4 })
                {
                    m.Set(x, 5, z, Black[1]);
                    m.Set(x, 4, z, Yellow[3]);
                    m.Set(x, 3, z, Black[1]);
                }

            // Long hood: orange, a yellow pinstripe, black upper sides and roof. Door seams every 4 texels.
            m.Fill(-3, 3, 7, 13, -16, 7, (x, y, z) => Livery(x, y, z, seams: true));

            // Radiator wings at the rear: wider than the hood, with grilles and two roof fans.
            m.Fill(-4, 4, 11, 13, -16, -9, (x, y, z) =>
            {
                bool side = x == -4 || x == 3;
                if (side) return Mod(z, 2) == 0 ? Black[0] : Steel[1];
                if (y == 11) return Shade(Yellow, 4, x, y, z);
                if (y == 12)
                {
                    bool fan = (z == -15 || z == -14 || z == -12 || z == -11) && (x == -2 || x == -1 || x == 0 || x == 1);
                    bool hub = (z == -15 || z == -12) && x == -1;
                    if (hub) return Steel[3];
                    if (fan) return Black[0];
                }
                return Shade(Black, 3, x, y, z);
            });

            // Dynamic brake hatch and exhaust stack on the roof.
            m.Fill(-2, 2, 13, 14, -7, -4, (x, y, z) => Mod(z, 2) == 0 ? Black[1] : Steel[1]);
            m.Fill(-1, 1, 13, 14, 1, 3, (x, y, z) => Black[0]);
            m.Set(-1, 14, 1, Black[1]);

            // Rear: headlight pair in the hood end, under the stripe.
            m.Set(-1, 10, -16, Lamp[5]);
            m.Set(0, 10, -16, Lamp[5]);

            // Cab: full width but for one-texel walkways, orange with the windows above the stripe, black roof with a horn.
            m.Fill(-4, 4, 7, 14, 7, 12, (x, y, z) =>
            {
                Color32 c = y == 12 ? Shade(Orange, 4, x, y, z) : Livery(x, y, z, seams: false);
                if (y == 11 || y == 12)
                {
                    bool sideWindow = (x == -4 || x == 3) && z >= 8 && z <= 10 && z != 9;
                    bool windshield = z == 11 && (x == -3 || x == -2 || x == 1 || x == 2);
                    if (sideWindow || windshield) return Shade(Glass, y == 12 ? 4 : 2, x, y, z, 0);
                }
                if (y == 13) return Shade(Black, 3, x, y, z);
                return c;
            });
            m.Fill(-1, 1, 14, 15, 8, 9, (x, y, z) => Steel[4]); // horn

            // Short nose: the stripe wraps round it a row lower, headlight pair at the top of its front,
            // number boards either side.
            m.Fill(-3, 3, 7, 11, 12, 16, (x, y, z) =>
            {
                if (z == 15 && y == 10 && (x == -1 || x == 0)) return Lamp[6];
                if (z == 15 && y == 10 && (x == -3 || x == 2)) return Steel[5];
                if (y == 9) return Shade(Yellow, 4, x, y, z);
                return Shade(Orange, y == 7 ? 3 : 4, x, y, z);
            });

            // Handrails along the walkways: dark posts every 4 texels and a top rail; yellow grab irons at the ends.
            foreach (int x in new[] { -5, 4 })
            {
                foreach ((int a, int b) in new[] { (-16, 7), (12, 16) })
                {
                    for (int z = a; z < b; z++)
                    {
                        bool end = z == a || z == b - 1;
                        m.Set(x, 8, z, end ? Yellow[4] : Steel[2]);
                        if (Mod(z - a, 4) == 0 || end) m.Set(x, 7, z, end ? Yellow[3] : Steel[1]);
                    }
                }
            }
            // End handrails across the nose and the rear deck.
            for (int x = -5; x < 5; x++)
            {
                m.Set(x, 8, 16, x == -5 || x == 4 ? Yellow[4] : Steel[2]);
                if (x == -5 || x == -1 || x == 0 || x == 4) m.Set(x, 7, 16, x == -5 || x == 4 ? Yellow[3] : Steel[1]);
                m.Set(x, 8, -17, x == -5 || x == 4 ? Yellow[4] : Steel[2]);
                if (x == -5 || x == -1 || x == 0 || x == 4) m.Set(x, 7, -17, x == -5 || x == 4 ? Yellow[3] : Steel[1]);
            }
        }

        internal static int Mod(int a, int n) => ((a % n) + n) % n;

        /// <summary>Body paint: orange (bottom row a step darker), yellow pinstripe at y = 11, black roof above.</summary>
        private static Color32 Livery(int x, int y, int z, bool seams)
        {
            if (y >= 12) return Shade(Black, 3, x, y, z);
            if (y == 11) return Shade(Yellow, 4, x, y, z);
            if (seams && y >= 8 && Mod(z, 4) == 0) return Orange[2];
            return Shade(Orange, y == 7 ? 3 : 4, x, y, z);
        }

        private static Color32 Stripe(int x, int y, int z) =>
            y == 5 ? Shade(Black, 2, x, y, z) : (Mod(x + y, 4) < 2 ? Shade(Yellow, 4, x, y, z) : Shade(Black, 1, x, y, z));

        private static Color32 TruckFrame(int x, int y, int z, int z0)
        {
            int i = z - z0;
            if (y == 4 && (i == 0 || i == 2 || i == 4)) return Steel[3]; // journal boxes
            return Shade(Black, y == 5 ? 3 : 2, x, y, z);
        }

        /// <summary>A sparse grid of coloured small voxels.</summary>
        internal sealed class VoxelModel
        {
            public readonly Dictionary<Vector3Int, Color32> Voxels = new Dictionary<Vector3Int, Color32>();
            /// <summary>Moving parts (a steam engine's rods): drawn as meshes of their own, not in the crash grid.</summary>
            public readonly Dictionary<string, Dictionary<Vector3Int, Color32>> Parts = new Dictionary<string, Dictionary<Vector3Int, Color32>>();
            /// <summary>Where a part turns, in texel coordinates (none: the origin).</summary>
            public readonly Dictionary<string, Vector3> Pivots = new Dictionary<string, Vector3>();

            public void SetPart(string part, int x, int y, int z, Color32 c)
            {
                if (!Parts.TryGetValue(part, out Dictionary<Vector3Int, Color32> cells)) Parts[part] = cells = new Dictionary<Vector3Int, Color32>();
                cells[new Vector3Int(x, y, z)] = c;
            }

            public bool Has(Vector3Int p) => Voxels.ContainsKey(p);
            public void Set(int x, int y, int z, Color32 c) => Voxels[new Vector3Int(x, y, z)] = c;

            /// <summary>Fills x0..x1-1, y0..y1-1, z0..z1-1.</summary>
            public void Fill(int x0, int x1, int y0, int y1, int z0, int z1, System.Func<int, int, int, Color32> paint)
            {
                for (int x = x0; x < x1; x++)
                    for (int y = y0; y < y1; y++)
                        for (int z = z0; z < z1; z++)
                            Set(x, y, z, paint(x, y, z));
            }

            /// <summary>The distinct colours, sorted dark to light (stable, so the palette PNG only changes with the model).</summary>
            public List<Color32> Palette()
            {
                var set = new HashSet<Color32>(Voxels.Values);
                foreach (Dictionary<Vector3Int, Color32> part in Parts.Values) set.UnionWith(part.Values);
                var list = new List<Color32>(set);
                list.Sort((a, b) =>
                {
                    int sa = a.r + a.g + a.b, sb = b.r + b.g + b.b;
                    if (sa != sb) return sa.CompareTo(sb);
                    return ((a.r << 16) | (a.g << 8) | a.b).CompareTo((b.r << 16) | (b.g << 8) | b.b);
                });
                return list;
            }
        }

        #endregion
    }
}
