using UnityEngine;
using static TerrainEditor.VoxelVehicleParts;

namespace TerrainEditor
{
    /// <summary>
    /// The engines in the styles of classic American types, in invented liveries: a four-axle road switcher (RS-1
    /// style, green and cream), a streamlined passenger diesel (E9 style) and a double-ended electric with
    /// pantographs (E60 style), the last two in the passenger cars' stainless, navy and red. Same grid and limits as
    /// the road diesel: see <see cref="VoxelVehicleParts"/>.
    /// </summary>
    public static partial class VoxelSampleEngines
    {
        #region Road switcher (RS-1 style)

        /// <summary>A narrow hood with walkways either side: the long hood behind, the cab, a short hood in front.</summary>
        private static void BuildRoadSwitcher(VoxelModel m)
        {
            TwoAxleTrucks(m);

            // Fuel tank and air tanks between the trucks.
            m.Fill(-3, 3, 3, 6, -6, 6, (x, y, z) => Shade(Black, y == 5 ? 3 : 2, x, y, z));
            m.Fill(-4, -3, 4, 5, -5, 5, (x, y, z) => Shade(Steel, 2, x, y, z));
            m.Fill(3, 4, 4, 5, -5, 5, (x, y, z) => Shade(Steel, 2, x, y, z));

            // Frame with a cream edge; plain end beams with chevrons below.
            m.Fill(-5, 5, 6, 7, -17, 17, (x, y, z) =>
                x == -5 || x == 4 || z == -17 || z == 16 ? Shade(Cream, 4, x, y, z) : Shade(Black, 3, x, y, z));
            foreach (int z in new[] { 16, -17 })
                m.Fill(-5, 5, 4, 6, z, z + 1, (x, y, zz) =>
                    Mod((x < 0 ? -x - 1 : x) + y, 4) < 2 ? Shade(Cream, 4, x, y, zz) : Shade(Green, 2, x, y, zz));
            Couplers(m);
            Steps(m, Cream[3], Black[1]);

            // Long hood: green with door seams, a cream band, a darker roof with rounded shoulders.
            m.Fill(-3, 3, 7, 12, -15, 3, (x, y, z) => SwitcherPaint(x, y, z, seams: true));
            m.Fill(-2, 2, 12, 13, -15, 3, (x, y, z) => Shade(Green, 2, x, y, z));
            // Radiator at the far end: shutters on the sides and the end, a fan in the roof.
            m.Fill(-3, 3, 8, 12, -15, -11, (x, y, z) =>
            {
                bool outside = x == -3 || x == 2 || z == -15;
                if (!outside) return Shade(Green, 3, x, y, z);
                if (y == 9) return Shade(Cream, 4, x, y, z);
                return y % 2 == 0 ? Black[0] : Steel[1];
            });
            m.Fill(-2, 2, 12, 13, -14, -12, (x, y, z) => x == -1 && z == -13 ? Steel[3] : Black[0]);
            // Exhaust stack.
            m.Fill(-1, 1, 13, 15, -2, 0, (x, y, z) => Shade(Black, y == 14 ? 1 : 2, x, y, z));

            // Cab: wider than the hoods, windows all round, a black roof with a low crown.
            m.Fill(-4, 4, 7, 14, 3, 10, (x, y, z) =>
            {
                if (y == 11 || y == 12)
                {
                    bool side = (x == -4 || x == 3) && z >= 4 && z <= 8 && z != 6;
                    bool end = (z == 3 || z == 9) && (x == -3 || x == 2);
                    if (side || end) return Shade(Glass, y == 12 ? 4 : 2, x, y, z, 0);
                    return Shade(Green, 4, x, y, z);
                }
                return SwitcherPaint(x, y, z, seams: false);
            });
            m.Fill(-4, 4, 14, 15, 3, 10, (x, y, z) => Shade(Black, 3, x, y, z));
            m.Fill(-2, 2, 15, 16, 3, 10, (x, y, z) => Shade(Black, 4, x, y, z));
            m.Set(1, 16, 5, Steel[4]); // horn
            m.Set(1, 16, 4, Steel[2]);

            // Short hood in front.
            m.Fill(-3, 3, 7, 11, 10, 15, (x, y, z) => SwitcherPaint(x, y, z, seams: false));
            m.Fill(-2, 2, 11, 12, 10, 15, (x, y, z) => Shade(Green, 2, x, y, z));

            // Headlights at the top of both hood ends, a bell on the long hood.
            m.Set(-1, 11, 14, Lamp[6]);
            m.Set(0, 11, 14, Lamp[6]);
            m.Set(-1, 11, -15, Lamp[5]);
            m.Set(0, 11, -15, Lamp[5]);
            m.Set(-1, 13, -8, Yellow[4]);

            // Handrails along both walkways and across the ends.
            foreach (int x in new[] { -5, 4 })
                for (int z = -17; z < 17; z++)
                {
                    bool end = z == -17 || z == 16;
                    if (z > -16 && z < 15) m.Set(x, 9, z, Steel[2]);
                    if (Mod(z, 5) == 0 && !end) { m.Set(x, 7, z, Steel[1]); m.Set(x, 8, z, Steel[1]); }
                    if (end) for (int y = 7; y <= 9; y++) m.Set(x, y, z, Cream[5]);
                }
            foreach (int z in new[] { -17, 16 })
                for (int x = -4; x < 4; x++)
                {
                    m.Set(x, 9, z, Steel[2]);
                    if (x == -2 || x == 1) { m.Set(x, 7, z, Steel[1]); m.Set(x, 8, z, Steel[1]); }
                }
        }

        private static Color32 SwitcherPaint(int x, int y, int z, bool seams)
        {
            if (y == 9) return Shade(Cream, 4, x, y, z);
            if (seams && y >= 7 && Mod(z, 4) == 0) return Green[2];
            return Shade(Green, y == 7 ? 3 : 4, x, y, z);
        }

        #endregion

        #region Streamliner (E9 style)

        // The nose's profile, per height from y 6: the first z past the body. And the roof ends where the cab begins.
        private static readonly int[] NoseEnd = { 17, 17, 17, 17, 16, 15, 13, 12, 11, 9 };

        /// <summary>A full-width carbody with a rounded roof and a "bulldog" nose, on six-wheel trucks.</summary>
        private static void BuildStreamliner(VoxelModel m)
        {
            ThreeAxleTrucks(m);

            // Underframe tanks between the trucks.
            m.Fill(-4, 4, 4, 6, -6, 6, (x, y, z) => Shade(Black, y == 5 ? 3 : 2, x, y, z));
            m.Fill(-4, -3, 5, 6, -6, 6, (x, y, z) => Shade(Steel, 2, x, y, z));
            m.Fill(3, 4, 5, 6, -6, 6, (x, y, z) => Shade(Steel, 2, x, y, z));
            // Pilot under the nose, a plain beam at the back.
            m.Fill(-4, 4, 3, 6, 15, 16, (x, y, z) => Shade(Navy, y == 3 ? 1 : 3, x, y, z));
            m.Fill(-5, 5, 5, 6, -17, -16, (x, y, z) => Shade(Black, 3, x, y, z));
            Couplers(m);
            Steps(m, Steel[3], Black[1]);

            for (int y = 6; y <= 15; y++)
            {
                int zEnd = NoseEnd[y - 6];
                // The roof rounds off: two narrower layers on top.
                int half = y <= 13 ? 5 : y == 14 ? 4 : 3;
                for (int x = -half; x < half; x++)
                    for (int z = -17; z < zEnd; z++)
                    {
                        // In plan the nose rounds off too.
                        int inward = x < 0 ? x + 5 : 4 - x; // 0 on the outer columns
                        if (z >= 16 && inward < 2) continue;
                        if (z >= 15 && inward < 1) continue;
                        m.Set(x, y, z, StreamlinerPaint(x, y, z, zEnd));
                    }
            }

            // Windshields on the two sloping rows above the nose, either side of a centre post.
            foreach (int y in new[] { 12, 13 })
                foreach (int x in new[] { -4, -3, -2, 1, 2, 3 })
                    m.Set(x, y, NoseEnd[y - 6] - 1, Shade(Glass, y == 13 ? 4 : 2, x, y, 0, 0));
            // Cab side windows.
            foreach (int x in new[] { -5, 4 })
                for (int z = 8; z <= 9; z++)
                    for (int y = 12; y <= 13; y++)
                        m.Set(x, y, z, Shade(Glass, y == 13 ? 4 : 2, x, y, z, 0));

            // Headlight pair on the nose, one above the other, and the number boards.
            m.Set(-1, 10, 16, Lamp[6]);
            m.Set(0, 10, 16, Lamp[6]);
            m.Set(-1, 11, 14, Lamp[5]);
            m.Set(0, 11, 14, Lamp[5]);
            m.Set(-4, 11, 13, White[6]);
            m.Set(3, 11, 13, White[6]);

            // Round portholes and the air intake grilles high on the sides.
            foreach (int x in new[] { -5, 4 })
            {
                foreach (int z in new[] { -11, -4, 3 })
                    for (int dz = 0; dz < 2; dz++)
                        for (int y = 10; y <= 11; y++)
                            m.Set(x, y, z + dz, Shade(Glass, y == 11 ? 5 : 3, x, y, z, 0));
                for (int z = -15; z <= 5; z++)
                    m.Set(x, 13, z, z % 2 == 0 ? Black[2] : Stainless[2]);
            }

            // Roof fans and the horns on the cab.
            foreach (int z0 in new[] { -14, -9, -4, 1 })
                m.Fill(-2, 2, 15, 16, z0, z0 + 3, (x, y, z) =>
                    z == z0 + 1 && (x == -1 || x == 0) ? Steel[3] : Black[1]);
            m.Set(-2, 15, 7, Steel[5]);
            m.Set(1, 15, 7, Steel[5]);

            // The back end matches the passenger cars: a dark diaphragm round the door.
            m.Fill(-2, 2, 7, 13, -17, -16, (x, y, z) => x == -2 || x == 1 || y == 12 ? Black[1] : Black[3]);
            m.Set(-3, 12, -17, Red[5]);
            m.Set(2, 12, -17, Red[5]);
        }

        private static Color32 StreamlinerPaint(int x, int y, int z, int zEnd)
        {
            // The nose: navy above, with the red stripe sweeping down to the pilot in a V.
            if (z >= 10)
            {
                int stripe = 9 - Mathf.Clamp(z - 12, 0, 3);
                if (y == stripe || y == stripe - 1) return Shade(Red, 4, x, y, z);
                if (y > stripe) return Shade(Navy, y >= 14 ? 2 : 4, x, y, z);
                return Shade(Stainless, y == 6 ? 2 : 4, x, y, z);
            }
            if (y >= 14) return Shade(Navy, y == 15 ? 2 : 3, x, y, z);
            if (y >= 10 && y <= 12) return Shade(Navy, 4, x, y, z);
            if (y == 9 || y == 8) return Shade(Red, 4, x, y, z);
            if (y == 13) return Shade(Stainless, 5, x, y, z);
            return Shade(Stainless, y == 7 ? 5 : 3, x, y, z, 0); // fluting
        }

        #endregion

        #region Electric (E60 style)

        /// <summary>A boxy double-ended electric on six-wheel trucks. The rear pantograph is raised to the contact
        /// wire (its collector's top is at y 20), the front one folded.</summary>
        private static void BuildElectric(VoxelModel m)
        {
            ThreeAxleTrucks(m);

            // Transformer slung between the trucks, with cooling fins.
            m.Fill(-4, 4, 3, 6, -6, 6, (x, y, z) =>
                (x == -4 || x == 3) && z % 2 == 0 ? Shade(Steel, 2, x, y, z) : Shade(Black, 2, x, y, z));
            foreach (int z in new[] { 16, -17 })
                m.Fill(-5, 5, 3, 6, z, z + 1, (x, y, zz) => y == 5 ? Shade(Black, 3, x, y, zz) : Shade(Black, 1, x, y, zz));
            Couplers(m);
            Steps(m, Yellow[3], Black[1]);

            // Body. Each cab front leans back above the waist.
            for (int y = 6; y <= 13; y++)
            {
                int inset = y <= 10 ? 0 : y <= 12 ? 1 : 2;
                m.Fill(-5, 5, y, y + 1, -17 + inset, 17 - inset, (x, yy, z) => ElectricPaint(x, yy, z, inset));
            }
            // Roof: dark, set in from the sides.
            m.Fill(-4, 4, 14, 15, -14, 14, (x, y, z) => Shade(Black, 4, x, y, z));

            foreach (int end in new[] { 1, -1 })
            {
                // Mirrored: z counted from the cab front (0 = the outermost row at the waist).
                int At(int back) => end > 0 ? 16 - back : -17 + back;
                foreach (int y in new[] { 11, 12 })
                    foreach (int x in new[] { -4, -3, -2, 1, 2, 3 })
                        m.Set(x, y, At(1), Shade(Glass, y == 12 ? 4 : 2, x, y, 0, 0));
                foreach (int x in new[] { -5, 4 })
                    for (int back = 3; back <= 4; back++)
                        for (int y = 11; y <= 12; y++)
                            m.Set(x, y, At(back), Shade(Glass, y == 12 ? 4 : 2, x, y, back, 0));
                // Headlight above, marker lamps at the waist.
                m.Set(-1, 13, At(2), end > 0 ? Lamp[6] : Lamp[4]);
                m.Set(0, 13, At(2), end > 0 ? Lamp[6] : Lamp[4]);
                m.Set(-4, 8, At(0), end > 0 ? Lamp[6] : Red[6]);
                m.Set(3, 8, At(0), end > 0 ? Lamp[6] : Red[6]);
            }

            // Side louvres between the cabs.
            foreach (int x in new[] { -5, 4 })
                foreach (int z0 in new[] { -9, -2, 5 })
                    for (int z = z0; z < z0 + 5; z++)
                        for (int y = 11; y <= 12; y++)
                            m.Set(x, y, z, z % 2 == 0 ? Black[1] : Stainless[2]);

            // Roof gear between the pantographs: resistor boxes and the high-voltage bus on its insulators.
            m.Fill(-3, 3, 15, 16, -4, 3, (x, y, z) => z % 2 == 0 ? Shade(Steel, 2, x, y, z) : Black[1]);
            for (int z = -6; z <= 6; z++) m.Set(2, 17, z, Steel[4]);
            foreach (int z in new[] { -6, -1, 4 }) m.Set(2, 16, z, Red[3]);

            Pantograph(m, centre: -10, raised: true);
            Pantograph(m, centre: 9, raised: false);
        }

        /// <summary>A diamond-frame pantograph centred over a z. Raised, its collector fills y 19, so its top is on
        /// the contact wire's underside; folded, the whole frame lies below y 17.</summary>
        private static void Pantograph(VoxelModel m, int centre, bool raised)
        {
            // Base frame on four insulators.
            foreach (int x in new[] { -3, 2 })
                foreach (int z in new[] { centre - 2, centre + 2 })
                    m.Set(x, 15, z, Red[3]);
            foreach (int x in new[] { -3, 2 })
                for (int z = centre - 2; z <= centre + 2; z++)
                    m.Set(x, 16, z, Steel[1]);

            if (raised)
            {
                // A diamond from the side: out to the knees at y 17, back in to carry the head.
                foreach (int x in new[] { -2, 1 })
                {
                    foreach (int side in new[] { -1, 1 })
                    {
                        m.Set(x, 16, centre + side, Steel[4]);
                        m.Set(x, 17, centre + 2 * side, Steel[6]);
                        m.Set(x, 18, centre + side, Steel[5]);
                    }
                    m.Set(x, 16, centre, Steel[2]);
                }
            }
            else
            {
                for (int z = centre - 2; z <= centre + 2; z++)
                {
                    m.Set(-2, 16, z, Steel[4]);
                    m.Set(1, 16, z, Steel[4]);
                }
            }
            // Collector head: two strips across with turned-down horns.
            int top = raised ? 19 : 17;
            foreach (int z in new[] { centre - 1, centre + 1 })
            {
                for (int x = -4; x < 4; x++) m.Set(x, top, z, x == -4 || x == 3 ? Steel[3] : Steel[6]);
                m.Set(-4, top - 1, z, Steel[2]);
                m.Set(3, top - 1, z, Steel[2]);
            }
            if (raised)
                foreach (int x in new[] { -2, 1 }) m.Set(x, 19, centre, Steel[4]);
        }

        private static Color32 ElectricPaint(int x, int y, int z, int inset)
        {
            // How far in from the nearer cab front.
            int back = Mathf.Min(16 - inset - z, z - (-17 + inset)) + inset;
            if (back <= 0 && y <= 9) return Shade(Red, y == 6 ? 3 : 4, x, y, z);   // the cab fronts below the waist
            if (back <= 5 && y >= 10) return Shade(Navy, y == 13 ? 3 : 4, x, y, z); // navy round the windows
            if (y == 13) return Shade(Black, 4, x, y, z);
            if (y == 9) return Shade(Red, 4, x, y, z);
            if (y == 8) return Shade(Stainless, 6, x, y, z, 0);
            if (y == 7) return Shade(Navy, 4, x, y, z);
            return Shade(Stainless, y == 6 ? 2 : 4, x, y, z);
        }

        #endregion
    }
}
