using UnityEngine;
using static TerrainEditor.VoxelVehicleParts;

namespace TerrainEditor
{
    /// <summary>
    /// The steam engine: a 2-6-0 in the style of an American Mogul, with its tender built in, in an invented green
    /// and black livery with brass fittings. Compressed to the standard size so it sits with the other vehicles:
    /// 34 texels plus the couplers, its top at y 15 like the diesel's. The rods are separate parts that
    /// <see cref="SteamRods"/> moves as the engine runs. Same grid as the others: x across (-5..4), y up from the face
    /// (rail tops at 3), z along (-17..16), the smokebox end on +Z.
    /// </summary>
    public static partial class VoxelSampleEngines
    {
        // A deep locomotive green, darker and bluer than the road switcher's, and polished brass.
        internal static readonly Color32[] LocoGreen = Ramp(0x0a2619, 0x0e3020, 0x123b27, 0x17472f, 0x1d5538, 0x246442, 0x2f744e);
        internal static readonly Color32[] Brass = Ramp(0x6b4f1c, 0x846224, 0x9c762c, 0xb38a36, 0xc89e44, 0xd9b258, 0xe8c674);

        // Driver centres (z) and their height: three 5-texel drivers on the rails.
        private static readonly int[] DriverZ = { 7, 2, -3 };
        private const int DriverY = 5;
        /// <summary>Driver radius and crank throw in texels, and the main rod's length (crosshead to crank pin).</summary>
        internal const float MogulWheelRadius = 2.5f, MogulCrank = 1f, MogulMainRod = 7.5f;
        /// <summary>The crosshead, where each main rod pivots (texel coordinates, y and z).</summary>
        private const float CrossheadY = 6.5f, CrossheadZ = 9.5f;

        /// <summary>Front to back: pilot, pony truck, cylinders and smokebox, the boiler over three drivers, the cab,
        /// then the tender on a two-axle truck. The coupling and main rods go into parts of their own.</summary>
        private static void BuildMogul(VoxelModel m)
        {
            Couplers(m);

            // Pilot: a slatted cowcatcher sloping back from the rail tops, under a black beam with class lamps.
            m.Fill(-3, 3, 3, 5, 16, 17, (x, y, z) => Slat(x, y, z));
            m.Fill(-4, 4, 3, 6, 15, 16, (x, y, z) => Slat(x, y, z));
            m.Fill(-5, 5, 6, 8, 15, 17, (x, y, z) => Shade(Black, y == 7 ? 3 : 2, x, y, z));
            m.Set(-5, 7, 16, Lamp[4]);
            m.Set(4, 7, 16, Lamp[4]);
            m.Fill(-3, 3, 8, 9, 15, 16, (x, y, z) => Shade(Black, 2, x, y, z)); // saddle under the smokebox front

            // Pony truck: one small axle behind the pilot.
            foreach (int wx in new[] { -3, 2 })
                m.Fill(wx, wx + 1, 3, 5, 12, 14, (x, y, z) => Steel[z == 12 ? 3 : 1]);
            m.Fill(-2, 2, 4, 6, 12, 14, (x, y, z) => Black[0]);

            // Frame between the wheels, down to the drawbar.
            m.Fill(-2, 2, 4, 8, -8, 15, (x, y, z) => Shade(Black, 1, x, y, z));

            // Drivers on the rails: steel tyres, spokes and a hub.
            foreach (int zc in DriverZ)
                foreach (int wx in new[] { -3, 2 })
                    for (int dy = -2; dy <= 2; dy++)
                        for (int dz = -2; dz <= 2; dz++)
                        {
                            int r2 = dy * dy + dz * dz;
                            if (r2 > 6) continue;
                            Color32 c;
                            if (r2 >= 4) c = Shade(Steel, dy > 0 ? 5 : 4, wx, DriverY + dy, zc + dz, 0); // tyre
                            else if (r2 == 0) c = Steel[6];                                              // hub
                            else c = r2 == 1 ? Steel[2] : Steel[0];                                      // spokes
                            m.Set(wx, DriverY + dy, zc + dz, c);
                        }

            // Cylinders either side under the smokebox, steel heads, and the crosshead guides behind them.
            foreach (int x0 in new[] { -5, 3 })
            {
                m.Fill(x0, x0 + 2, 4, 8, 10, 14, (x, y, z) =>
                    z == 10 || z == 13 ? Steel[y == 7 ? 4 : 3] : Shade(Black, y == 7 ? 3 : 2, x, y, z));
                int gx = x0 < 0 ? -5 : 4;
                for (int z = 7; z <= 9; z++) m.Set(gx, 7, z, Steel[2]);
            }

            // Running board along both sides; steps up to it at the cab.
            m.Fill(-5, 5, 8, 9, -7, 15, (x, y, z) => x == -5 || x == 4 ? Shade(Black, 4, x, y, z) : Shade(Black, 2, x, y, z));
            foreach (int x in new[] { -5, 4 })
            {
                m.Set(x, 7, -7, Steel[3]);
                m.Set(x, 5, -7, Steel[3]);
                m.Set(x, 6, -7, Steel[1]);
            }

            // Boiler: round in section (4, 6, 6, 6, 4 wide from y 9 to 13), green with brass bands, the black
            // smokebox in front.
            for (int y = 9; y <= 13; y++)
            {
                int x0 = y == 9 || y == 13 ? -2 : -3, x1 = y == 9 || y == 13 ? 2 : 3;
                m.Fill(x0, x1, y, y + 1, -1, 16, (x, yy, z) => BoilerPaint(x, yy, z));
            }
            // Smokebox door: a lighter ring, a hinge and a brass number plate.
            foreach (int y in new[] { 10, 11, 12 })
                foreach (int x in new[] { -3, 2 })
                    m.Set(x, y, 15, Shade(Black, 4, x, y, 15, 0));
            m.Set(-1, 11, 15, Brass[5]);
            m.Set(0, 11, 15, Brass[5]);
            m.Set(-1, 10, 15, Steel[3]);

            // Boiler handrails.
            foreach (int x in new[] { -4, 3 })
                for (int z = 0; z <= 13; z++) m.Set(x, 12, z, Steel[z % 5 == 0 ? 2 : 4]);

            // Stack with a flared top, and the headlight on the smokebox front.
            m.Fill(-1, 1, 14, 15, 12, 14, (x, y, z) => Shade(Black, 2, x, y, z));
            m.Fill(-2, 2, 15, 16, 11, 15, (x, y, z) =>
                (x == -1 || x == 0) && (z == 12 || z == 13) ? Black[0] : Shade(Black, 4, x, y, z));
            m.Fill(-1, 1, 14, 15, 14, 16, (x, y, z) => z == 15 ? Lamp[6] : Shade(Black, 3, x, y, z));

            // Sand dome, bell and steam dome along the top, with brass caps; safety valve ahead of the cab.
            Dome(m, 6);
            Dome(m, 1);
            m.Set(-1, 14, 4, Brass[5]);
            m.Set(0, 14, 4, Brass[6]);
            m.Set(0, 14, 9, Brass[6]);

            // Cab: green with windows in the sides and either side of the boiler, a black roof overhanging it.
            m.Fill(-5, 5, 9, 14, -7, 0, (x, y, z) =>
            {
                bool sideWindow = (x == -5 || x == 4) && (y == 11 || y == 12) && (z == -6 || z == -5 || z == -3 || z == -2);
                bool frontWindow = z == -1 && (y == 11 || y == 12) && (x == -5 || x == -4 || x == 3 || x == 4);
                if (sideWindow || frontWindow) return Shade(Glass, y == 12 ? 4 : 2, x, y, z, 0);
                if (y == 9) return Shade(Black, 3, x, y, z);
                if (y == 10 && (x == -5 || x == 4)) return Shade(Brass, 3, x, y, z);
                return Shade(LocoGreen, y == 13 ? 3 : 4, x, y, z);
            });
            m.Fill(-5, 5, 14, 15, -8, 1, (x, y, z) => Shade(Black, z == -8 || z == 0 ? 2 : 3, x, y, z));

            // Drawbar and fall plate between the engine and the tender.
            m.Fill(-3, 3, 7, 9, -8, -7, (x, y, z) => Shade(Black, 1, x, y, z));

            // Tender: a two-axle truck under a frame, a green tank lined in brass, coal heaped at the front.
            TenderTruck(m, -16);
            m.Fill(-5, 5, 5, 6, -17, -8, (x, y, z) => Shade(Black, 2, x, y, z));
            m.Fill(-5, 5, 6, 13, -17, -8, (x, y, z) => TenderPaint(x, y, z));
            foreach (int x in new[] { -5, 4 })
                foreach ((int y, int z) in new[] { (8, -14), (9, -14), (8, -13), (9, -13) })
                    m.Set(x, y, z, Brass[y == 9 ? 5 : 3]); // a brass herald
            foreach (int x in new[] { -5, 4 })
                for (int z = -12; z <= -9; z++) m.Set(x, 13, z, Shade(Black, 3, x, 13, z));
            m.Fill(-4, 4, 13, 14, -12, -8, (x, y, z) => CoalLump(x, y, z));
            m.Fill(-3, 3, 14, 15, -11, -9, (x, y, z) => CoalLump(x, y, z));
            m.Fill(-2, 2, 13, 14, -16, -14, (x, y, z) => x == -2 || x == 1 || z == -16 ? Black[3] : Black[1]); // water hatch
            m.Set(-1, 10, -17, Lamp[5]);
            m.Set(0, 10, -17, Lamp[5]);
            foreach (int x in new[] { -5, 4 })
            {
                for (int y = 7; y <= 11; y++) m.Set(x, y, -17, y % 2 == 1 ? Steel[3] : Shade(LocoGreen, 3, x, y, -17));
                m.Set(x, 4, -17, Steel[3]);
                m.Set(x, 3, -17, Steel[2]);
            }

            // The moving parts, drawn with the crank pins on the axles (SteamRods moves them round). Coupling rods join the three
            // crank pins outside the drivers; the main rods run outermost from the crosshead to the middle pin.
            foreach (int side in new[] { -1, 1 })
            {
                string s = side < 0 ? "L" : "R";
                int rodX = side < 0 ? -4 : 3, mainX = side < 0 ? -5 : 4;
                for (int z = DriverZ[2]; z <= DriverZ[0]; z++)
                    m.SetPart("Rod" + s, rodX, DriverY, z, System.Array.IndexOf(DriverZ, z) >= 0 ? Steel[6] : Steel[5]);
                for (int z = DriverZ[1]; z <= 8; z++) m.SetPart("Main" + s, mainX, z >= 6 ? 6 : 5, z, Steel[4]);
                m.SetPart("Main" + s, mainX, 6, 9, Steel[6]); // crosshead
                m.Pivots["Main" + s] = new Vector3(mainX + 0.5f, CrossheadY, CrossheadZ);
            }
        }

        private static Color32 Slat(int x, int y, int z) => Mod(x, 2) == 0 ? Shade(Steel, 3, x, y, z) : Shade(Black, 1, x, y, z);

        /// <summary>Green jacket with brass bands; the smokebox (z 10 up) is graphite black.</summary>
        private static Color32 BoilerPaint(int x, int y, int z)
        {
            if (z >= 10) return Shade(Black, y >= 12 ? 4 : 3, x, y, z);
            if (z == 9 || z == 4 || z == -1) return Shade(Brass, y >= 12 ? 4 : 3, x, y, z);
            return Shade(LocoGreen, y >= 12 ? 5 : y <= 9 ? 3 : 4, x, y, z);
        }

        /// <summary>A dome three texels long on the boiler top at z0..z0+2, with a brass cap in the middle.</summary>
        private static void Dome(VoxelModel m, int z0)
        {
            m.Fill(-2, 2, 14, 15, z0, z0 + 3, (x, y, z) =>
                (x == -1 || x == 0) && z == z0 + 1 ? Brass[6] : Shade(LocoGreen, 5, x, y, z));
        }

        /// <summary>The tender tank: black bottom and top beads, brass lines inside them, green panels.</summary>
        private static Color32 TenderPaint(int x, int y, int z)
        {
            if (y == 6 || y == 12) return Shade(Black, y == 12 ? 4 : 2, x, y, z);
            if (y == 7 || y == 11) return Shade(Brass, 3, x, y, z);
            return Shade(LocoGreen, 4, x, y, z);
        }

        private static Color32 CoalLump(int x, int y, int z)
        {
            int h = Hash(x, y, z);
            return Coal[h < 30 ? 6 : h < 70 ? 5 : h < 150 ? 3 : 2];
        }

        /// <summary>A tender truck at z0..z0+5: two wheelsets, side frames with springs, a bolster.</summary>
        private static void TenderTruck(VoxelModel m, int z0)
        {
            foreach (int wx in new[] { -3, 2 })
            {
                m.Fill(wx, wx + 1, 3, 5, z0, z0 + 2, (x, y, z) => Steel[(z - z0) % 2 == 0 ? 3 : 1]);
                m.Fill(wx, wx + 1, 3, 5, z0 + 4, z0 + 6, (x, y, z) => Steel[(z - z0) % 2 == 0 ? 3 : 1]);
            }
            m.Fill(-2, 2, 4, 5, z0 + 1, z0 + 5, (x, y, z) => Black[0]);
            foreach (int fx in new[] { -4, 3 })
                m.Fill(fx, fx + 1, 4, 5, z0, z0 + 6, (x, y, z) =>
                {
                    int i = z - z0;
                    if (i == 2 || i == 3) return Steel[4];
                    if (i == 0 || i == 5) return Steel[2];
                    return Shade(Black, 2, x, y, z);
                });
        }
    }
}
