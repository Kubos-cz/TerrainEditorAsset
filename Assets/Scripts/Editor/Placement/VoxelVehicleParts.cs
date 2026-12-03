using UnityEngine;
using static TerrainEditor.VoxelSampleEngines;

namespace TerrainEditor
{
    /// <summary>
    /// Parts and colours the voxel vehicles share (docs/ContentPipeline.md sections 3 and 4). Texel units: x across
    /// (-5..4), y up from the face (rail tops at 3), z along (-17..16 plus the couplers), the A end on +Z. Trucks are
    /// centred on z = ±11 and the wheels are on the rails at x = -3 and 2.
    /// </summary>
    internal static class VoxelVehicleParts
    {
        // The invented livery of the passenger consist: stainless steel, a deep navy and a warm red.
        internal static readonly Color32[] Stainless = Ramp(0x666c74, 0x7b828a, 0x9299a1, 0xa6adb5, 0xb9c0c7, 0xcbd1d7, 0xdde2e6);
        internal static readonly Color32[] Navy = Ramp(0x0f1730, 0x141f40, 0x192851, 0x1f3263, 0x263d76, 0x2f4a89, 0x3b5a9c);
        internal static readonly Color32[] Red = Ramp(0x62131a, 0x7c1820, 0x961e26, 0xae262c, 0xc23032, 0xd23e3a, 0xe05046);
        // The road switcher's green and cream.
        internal static readonly Color32[] Green = Ramp(0x10261c, 0x153022, 0x1a3b2a, 0x204833, 0x28563e, 0x32654a, 0x3f7658);
        internal static readonly Color32[] Cream = Ramp(0x8f8260, 0xa89a72, 0xbfb184, 0xd2c496, 0xe0d3a8, 0xeadfb8, 0xf3eaca);
        // Freight: the hopper's slate grey, coal (the two top steps are its glints) and the tank's white.
        internal static readonly Color32[] Slate = Ramp(0x34373d, 0x40444b, 0x4c5159, 0x585e66, 0x656b74, 0x737a83, 0x828a93);
        internal static readonly Color32[] Coal = Ramp(0x09090b, 0x0f0f12, 0x151519, 0x1c1c21, 0x24242a, 0x3a3b45, 0x565968);
        internal static readonly Color32[] White = Ramp(0x8c9094, 0xa3a7aa, 0xbabdbd, 0xcdd0ce, 0xdcdeda, 0xe8e9e4, 0xf3f3ee);

        /// <summary>Two three-axle trucks (six-axle engines): wheels under dark frames with journal boxes.</summary>
        internal static void ThreeAxleTrucks(VoxelModel m)
        {
            foreach (int z0 in new[] { 8, -14 })
            {
                foreach (int wx in new[] { -3, 2 })
                    m.Fill(wx, wx + 1, 3, 5, z0, z0 + 6, (x, y, z) => Steel[(z - z0) % 2 == 0 ? 3 : 1]);
                m.Fill(-2, 2, 4, 6, z0, z0 + 6, (x, y, z) => Black[0]);
                foreach (int fx in new[] { -4, 3 })
                    m.Fill(fx, fx + 1, 4, 6, z0, z0 + 6, (x, y, z) =>
                        y == 4 && (z - z0) % 2 == 0 ? Steel[3] : Shade(Black, y == 5 ? 3 : 2, x, y, z));
            }
        }

        /// <summary>Two two-axle trucks: two wheelsets, side frames with a spring nest and bearings, a bolster.</summary>
        internal static void TwoAxleTrucks(VoxelModel m)
        {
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
        }

        /// <summary>The couplers every vehicle has: 2 × 1 at y 4, one texel past each end.</summary>
        internal static void Couplers(VoxelModel m)
        {
            m.Fill(-1, 1, 4, 5, 17, 18, (x, y, z) => Steel[2]);
            m.Fill(-1, 1, 4, 5, -18, -17, (x, y, z) => Steel[2]);
        }

        /// <summary>Sill steps at the four corners: two treads hanging from y 5.</summary>
        internal static void Steps(VoxelModel m, Color32 upper, Color32 lower)
        {
            foreach (int z in new[] { 15, -16 })
                foreach (int x in new[] { -5, 4 })
                {
                    m.Set(x, 4, z, upper);
                    m.Set(x, 3, z, lower);
                }
        }
    }
}
