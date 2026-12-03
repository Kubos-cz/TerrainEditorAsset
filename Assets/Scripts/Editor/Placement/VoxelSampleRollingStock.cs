using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static TerrainEditor.VoxelSampleEngines;

namespace TerrainEditor
{
    /// <summary>
    /// Tools > Voxel Terrain > Create Sample Rolling Stock (also run by Create Sample Trains): builds the wagons in
    /// <c>Placeables/Trains/RollingStock</c>, in the same small-voxel pixel style as the diesel
    /// (<see cref="VoxelSampleEngines"/>: one texel per voxel, shade ramps, a palette texture).
    /// The wagons are listed in <see cref="Specs"/>; all but the flatbed are modelled in
    /// <c>VoxelSampleRollingStock.Cars.cs</c>.
    /// <para>
    /// <c>Wagon_Flatbed.prefab</c>: a plain American flatcar, boxcar red with a wooden deck, a fishbelly centre sill
    /// and two two-axle trucks. 10 × 9 × 34 texels (0.63 × 0.56 × 2.13 tiles, couplers not counted), the same length
    /// as the diesel, with the trucks drawn at the same places (±11 texels) and the couplers at the same height. The pivot is on the
    /// track centreline at face height, midway between the trucks, like the engines'.
    /// </para>
    /// <para>
    /// The prefab has a <see cref="RollingStock"/>. It is added to trains from the train window (docs/RailUI.md).
    /// </para>
    /// </summary>
    public static partial class VoxelSampleRollingStock
    {
        public const string Folder = TrainsFolder + "/RollingStock";
        public const string FlatbedName = "Wagon_Flatbed";
        public const string FlatbedPath = Folder + "/" + FlatbedName + ".prefab";

        /// <summary>One wagon: how it is built and its figures.</summary>
        private sealed class WagonSpec
        {
            public string Name, Palette, DisplayName, Cargo;
            public System.Action<VoxelModel> Build;
            public float Mass, Capacity;
            public Color Fallback;
        }

        /// <summary>The wagons, in the order the train window offers them.</summary>
        private static WagonSpec[] Specs => new[]
        {
            new WagonSpec { Name = FlatbedName, Palette = "VoxelPalette_WagonFlatbed", DisplayName = "Flatbed",
                Build = BuildFlatbed, Mass = 30f, Cargo = "General", Capacity = 80f, Fallback = new Color(0.45f, 0.18f, 0.12f) },
            new WagonSpec { Name = "Wagon_Hopper", Palette = "VoxelPalette_WagonHopper", DisplayName = "Coal Hopper",
                Build = BuildHopper, Mass = 28f, Cargo = "Coal", Capacity = 100f, Fallback = new Color(0.3f, 0.32f, 0.36f) },
            new WagonSpec { Name = "Wagon_Coach", Palette = "VoxelPalette_WagonCoach", DisplayName = "Coach",
                Build = BuildCoach, Mass = 55f, Cargo = "Passengers", Capacity = 6f, Fallback = new Color(0.7f, 0.73f, 0.76f) },
            new WagonSpec { Name = "Wagon_DomeCoach", Palette = "VoxelPalette_WagonDomeCoach", DisplayName = "Dome Coach",
                Build = BuildDomeCoach, Mass = 62f, Cargo = "Passengers", Capacity = 7f, Fallback = new Color(0.7f, 0.73f, 0.76f) },
            new WagonSpec { Name = "Wagon_Tank", Palette = "VoxelPalette_WagonTank", DisplayName = "Tank Wagon",
                Build = BuildTankWagon, Mass = 33f, Cargo = "Liquid", Capacity = 100f, Fallback = new Color(0.85f, 0.86f, 0.84f) },
        };

        // Boxcar red, and the wood of VoxelProp_Bark for the deck.
        internal static readonly Color32[] BoxcarRed = Ramp(0x3a1812, 0x4a1e16, 0x5a251a, 0x6a2c1e, 0x7a3423, 0x8a3d29, 0x9a4830);
        internal static readonly Color32[] Wood = Ramp(0x3a2618, 0x47301f, 0x543a28, 0x61442f, 0x6c4b33, 0x79553a, 0x866043);

        [MenuItem("Tools/Voxel Terrain/Create Sample Rolling Stock")]
        public static void Create()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Voxel Terrain: run Create Sample Rolling Stock with Play mode stopped.");
                return;
            }
            List<RollingStock> wagons = SaveAll();
            AssetDatabase.SaveAssets();
            VoxelSampleTrains.AddWagons(wagons);
            Selection.activeObject = wagons.Count > 0 ? wagons[0].gameObject : null;
            Debug.Log($"Voxel Terrain: {wagons.Count} wagon(s) created in {Folder}.");
        }

        /// <summary>Builds and saves every wagon, in <see cref="Specs"/> order.</summary>
        internal static List<RollingStock> SaveAll()
        {
            var wagons = new List<RollingStock>();
            foreach (WagonSpec spec in Specs) wagons.Add(Save(spec));
            return wagons;
        }

        /// <summary>Each wagon's prefab name and how many small voxels its model has (for the self-test).</summary>
        internal static List<(string name, int voxels)> ModelSizes()
        {
            var sizes = new List<(string, int)>();
            foreach (WagonSpec spec in Specs)
            {
                var grid = new VoxelModel();
                spec.Build(grid);
                sizes.Add((spec.Name, grid.Voxels.Count));
            }
            return sizes;
        }

        private static RollingStock Save(WagonSpec spec)
        {
            var grid = new VoxelModel();
            spec.Build(grid);
            GameObject root = BuildVoxelObject(grid, Folder, spec.Name, spec.Palette, spec.Fallback, out VoxelVehicleGrid gridAsset);
            SetStock(root, spec.DisplayName, RollingStockKind.Wagon, spec.Mass, cargoType: spec.Cargo, capacity: spec.Capacity)
                .voxelGrid = gridAsset;
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, $"{Folder}/{spec.Name}.prefab");
            Object.DestroyImmediate(root);
            Debug.Log($"Voxel Terrain: {spec.Name}: {grid.Voxels.Count} voxels, " +
                      $"{saved.GetComponentInChildren<MeshFilter>().sharedMesh.vertexCount / 4} quads.");
            return saved.GetComponent<RollingStock>();
        }

        /// <summary>Small voxels in texel units, as in the diesel: x -5..4, y up from the face (rail tops at 3), z -17..16.</summary>
        private static void BuildFlatbed(VoxelModel m)
        {
            // Trucks: two axles each (wheels on the rails at x = -3 and 2), side frames with a spring nest in the
            // middle and bearings at the ends, a bolster between. Centred on z = ±11, like the diesel's.
            foreach (int z0 in new[] { 8, -14 })
            {
                foreach (int wx in new[] { -3, 2 })
                {
                    m.Fill(wx, wx + 1, 3, 5, z0, z0 + 2, (x, y, z) => Steel[(z - z0) % 2 == 0 ? 3 : 1]);
                    m.Fill(wx, wx + 1, 3, 5, z0 + 4, z0 + 6, (x, y, z) => Steel[(z - z0) % 2 == 0 ? 3 : 1]);
                }
                m.Fill(-2, 2, 4, 6, z0 + 1, z0 + 5, (x, y, z) => Black[0]);
                foreach (int fx in new[] { -4, 3 })
                    m.Fill(fx, fx + 1, 4, 6, z0, z0 + 6, (x, y, z) =>
                    {
                        int i = z - z0;
                        if (y == 4 && (i == 2 || i == 3)) return Steel[4];          // springs
                        if (y == 4 && (i == 0 || i == 5)) return Steel[2];          // bearings
                        return Shade(Black, y == 5 ? 3 : 2, x, y, z);
                    });
            }

            // Fishbelly centre sill: deepest between the trucks.
            m.Fill(-1, 1, 5, 6, -17, 17, (x, y, z) => Shade(BoxcarRed, 2, x, y, z));
            m.Fill(-1, 1, 4, 5, -8, 8, (x, y, z) => Shade(BoxcarRed, 2, x, y, z));
            m.Fill(-1, 1, 3, 4, -3, 3, (x, y, z) => Shade(BoxcarRed, 1, x, y, z));

            // Side sills with stake pockets every 4 texels and yellow reflective dashes; end sills.
            foreach (int sx in new[] { -5, 4 })
                m.Fill(sx, sx + 1, 5, 6, -17, 17, (x, y, z) =>
                {
                    if (Mod(z, 7) == 3) return Shade(Yellow, 4, x, y, z);
                    if (Mod(z, 4) == 1) return BoxcarRed[1];
                    return Shade(BoxcarRed, 3, x, y, z);
                });
            m.Fill(-5, 5, 5, 6, 16, 17, (x, y, z) => Shade(BoxcarRed, 3, x, y, z));
            m.Fill(-5, 5, 5, 6, -17, -16, (x, y, z) => Shade(BoxcarRed, 3, x, y, z));

            // Deck: wooden planks along the car (every other plank a shade lighter, staggered joints) inside a
            // boxcar red rim.
            m.Fill(-5, 5, 6, 7, -17, 17, (x, y, z) =>
            {
                bool rim = x == -5 || x == 4 || z == -17 || z == 16;
                if (rim) return Shade(BoxcarRed, 4, x, y, z);
                if (Mod(z + x * 5, 11) == 0) return Wood[2];                      // plank joint
                return Shade(Wood, Mod(x, 2) == 0 ? 5 : 4, x, y, z);
            });

            // Couplers, at the diesel's height.
            m.Fill(-1, 1, 4, 5, 17, 18, (x, y, z) => Steel[2]);
            m.Fill(-1, 1, 4, 5, -18, -17, (x, y, z) => Steel[2]);

            // Sill steps at the four corners.
            foreach (int z in new[] { 15, -16 })
                foreach (int x in new[] { -5, 4 })
                {
                    m.Set(x, 4, z, BoxcarRed[2]);
                    m.Set(x, 3, z, Steel[2]);
                }

            // Hand brake on the B end (-Z): a staff and the wheel across the end.
            m.Set(3, 7, -17, Black[2]);
            m.Set(2, 8, -17, Steel[2]);
            m.Set(3, 8, -17, Steel[4]);
            m.Set(4, 8, -17, Steel[2]);
        }
    }
}
