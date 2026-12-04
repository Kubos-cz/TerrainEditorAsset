using UnityEngine;
using static TerrainEditor.VoxelVehicleParts;

namespace TerrainEditor
{
    /// <summary>
    /// The steam engine: a 2-6-0 in the style of an American Mogul, with its tender built in, in an invented green
    /// and black livery with brass fittings. It is longer than the other vehicles: 46 texels plus the couplers
    /// (48 = 3 tiles), on bogie points 2 tiles apart (see <see cref="MogulTexels"/>). Same grid otherwise: x across
    /// (-5..4), y up from the face (rail tops at 3), the smokebox end on +Z.
    /// </summary>
    public static partial class VoxelSampleEngines
    {
        /// <summary>Coupler face to coupler face, in texels.</summary>
        internal const int MogulTexels = 48;
        /// <summary>The bogie points the train runs on: under the cylinders and under the tender's front truck.</summary>
        internal const float MogulBogieSpacing = 2f;

        // A deep locomotive green, darker and bluer than the road switcher's, and polished brass.
        internal static readonly Color32[] LocoGreen = Ramp(0x0a2619, 0x0e3020, 0x123b27, 0x17472f, 0x1d5538, 0x246442, 0x2f744e);
        internal static readonly Color32[] Brass = Ramp(0x6b4f1c, 0x846224, 0x9c762c, 0xb38a36, 0xc89e44, 0xd9b258, 0xe8c674);

        // Driver centres (z) and their height: three 7-texel drivers on the rails.
        private static readonly int[] DriverZ = { 10, 3, -4 };
        private const int DriverY = 6;

        /// <summary>Front to back: pilot, pony truck, cylinders and smokebox, the boiler over three drivers, the cab,
        /// then the tender on two two-axle trucks.</summary>
        private static void BuildMogul(VoxelModel m)
        {
            // Couplers one texel past the pilot and the tender's back.
            m.Fill(-1, 1, 4, 5, 23, 24, (x, y, z) => Steel[2]);
            m.Fill(-1, 1, 4, 5, -24, -23, (x, y, z) => Steel[2]);

            // Pilot: a slatted cowcatcher sloping back from the rail tops, under a black beam.
            m.Fill(-3, 3, 3, 5, 22, 23, (x, y, z) => Slat(x, y, z));
            m.Fill(-4, 4, 3, 6, 21, 22, (x, y, z) => Slat(x, y, z));
            m.Fill(-5, 5, 6, 8, 21, 23, (x, y, z) => Shade(Black, y == 7 ? 3 : 2, x, y, z));
            m.Set(-5, 7, 22, Lamp[4]); // class lamps on the beam ends
            m.Set(4, 7, 22, Lamp[4]);
            // Saddle under the smokebox, between the beam and the boiler.
            m.Fill(-3, 3, 8, 11, 19, 22, (x, y, z) => Shade(Black, 2, x, y, z));

            // Pony truck: one small axle behind the pilot.
            foreach (int wx in new[] { -3, 2 })
                m.Fill(wx, wx + 1, 3, 5, 18, 20, (x, y, z) => Steel[z == 18 ? 3 : 1]);
            m.Fill(-2, 2, 4, 6, 18, 20, (x, y, z) => Black[0]);

            // Frame between the wheels, and the ash pan under the cab.
            m.Fill(-2, 2, 5, 10, -10, 21, (x, y, z) => Shade(Black, 1, x, y, z));

            // Drivers on the rails, with steel tyres, a hub and a counterweight.
            foreach (int zc in DriverZ)
                foreach (int wx in new[] { -3, 2 })
                    for (int dy = -3; dy <= 3; dy++)
                        for (int dz = -3; dz <= 3; dz++)
                        {
                            int r2 = dy * dy + dz * dz;
                            if (r2 > 12) continue;
                            Color32 c;
                            if (r2 > 6) c = Shade(Steel, dy > 0 ? 5 : 4, wx, DriverY + dy, zc + dz, 0);  // tyre
                            else if (r2 == 0) c = Steel[6];                                               // hub
                            else if (dy >= 1 && Mathf.Abs(dz) <= 1) c = Black[4];                         // counterweight
                            else c = (dy == 0 || dz == 0) ? Steel[2] : Steel[0];                          // spokes
                            m.Set(wx, DriverY + dy, zc + dz, c);
                        }

            // Cylinders either side under the smokebox, with the steam chest on top and steel heads.
            foreach (int x0 in new[] { -5, 3 })
            {
                m.Fill(x0, x0 + 2, 5, 9, 15, 19, (x, y, z) =>
                    z == 15 || z == 18 ? Steel[y == 8 ? 4 : 3] : Shade(Black, y == 8 ? 3 : 2, x, y, z));
                m.Fill(x0, x0 + 2, 9, 10, 15, 19, (x, y, z) => Shade(Black, 3, x, y, z));
            }

            // Running gear: crosshead guide, main rod to the middle crank pin (outermost), side rod joining the
            // three drivers' crank pins.
            foreach (int side in new[] { -1, 1 })
            {
                int rodX = side < 0 ? -4 : 3, mainX = side < 0 ? -5 : 4;
                for (int z = DriverZ[2]; z <= DriverZ[0]; z++) m.Set(rodX, DriverY, z, Steel[5]);
                foreach (int zc in DriverZ) m.Set(rodX, DriverY, zc, Steel[6]);
                for (int z = DriverZ[1]; z <= 14; z++) m.Set(mainX, z >= 9 ? 7 : 6, z, Steel[4]);
                m.Set(mainX, 7, 14, Steel[6]);            // crosshead
                for (int z = 11; z <= 14; z++) m.Set(mainX, 8, z, Steel[2]); // guide bar
            }

            // Running board along both sides, steps up to it at the front and at the cab.
            m.Fill(-5, 5, 10, 11, -10, 21, (x, y, z) =>
                x == -5 || x == 4 ? Shade(Black, 4, x, y, z) : Shade(Black, 2, x, y, z));
            foreach (int x in new[] { -5, 4 })
            {
                m.Set(x, 9, 20, Steel[3]);
                m.Set(x, 8, 20, Steel[2]);
                m.Set(x, 9, -9, Steel[3]);
                m.Set(x, 7, -9, Steel[3]);
                m.Set(x, 8, -9, Steel[1]);
            }

            // Boiler: round in section (4, 6, 6, 6, 6, 4 wide from y 11 to 16), green with brass bands, the black
            // smokebox in front.
            for (int y = 11; y <= 16; y++)
            {
                int x0 = y == 11 || y == 16 ? -2 : -3, x1 = y == 11 || y == 16 ? 2 : 3;
                m.Fill(x0, x1, y, y + 1, -2, 22, (x, yy, z) => BoilerPaint(x, yy, z));
            }
            // Smokebox door: a lighter ring with a hinge and a brass number plate.
            foreach (int y in new[] { 12, 13, 14, 15 })
                foreach (int x in new[] { -3, 2 })
                    m.Set(x, y, 21, Shade(Black, 4, x, y, 21, 0));
            m.Set(-1, 13, 21, Brass[5]);
            m.Set(0, 13, 21, Brass[5]);
            m.Set(-1, 12, 21, Steel[3]);

            // Boiler handrails.
            foreach (int x in new[] { -4, 3 })
                for (int z = 0; z <= 19; z++) m.Set(x, 15, z, Steel[z % 5 == 0 ? 2 : 4]);

            // Stack with a flared top, and the headlight on the smokebox front.
            m.Fill(-1, 1, 17, 19, 17, 19, (x, y, z) => Shade(Black, 2, x, y, z));
            m.Fill(-2, 2, 19, 20, 16, 20, (x, y, z) =>
                (x == -1 || x == 0) && (z == 17 || z == 18) ? Black[0] : Shade(Black, 4, x, y, z));
            m.Fill(-1, 1, 17, 19, 20, 22, (x, y, z) => Shade(Black, y == 18 ? 4 : 3, x, y, z));
            m.Set(-1, 17, 21, Lamp[6]);
            m.Set(0, 17, 21, Lamp[6]);

            // Sand dome, bell and steam dome along the top, brass caps; whistle and safety valve by the cab.
            Dome(m, 8);
            Dome(m, 1);
            m.Fill(-1, 1, 17, 18, 5, 6, (x, y, z) => Brass[5]);
            m.Set(-1, 18, 5, Brass[4]);
            m.Set(0, 18, 5, Brass[6]);
            m.Set(0, 17, -1, Brass[6]);
            m.Set(0, 18, -1, Brass[5]);
            m.Set(-1, 17, -1, Brass[4]);

            // Cab: green with windows in the sides and either side of the boiler, a black roof overhanging it.
            m.Fill(-5, 5, 11, 18, -10, -1, (x, y, z) =>
            {
                bool sideWindow = (x == -5 || x == 4) && (y == 14 || y == 15) && (z == -8 || z == -7 || z == -5 || z == -4);
                bool frontWindow = z == -2 && (y == 14 || y == 15) && (x == -5 || x == -4 || x == 3 || x == 4);
                if (sideWindow || frontWindow) return Shade(Glass, y == 15 ? 4 : 2, x, y, z, 0);
                if (y == 11) return Shade(Black, 3, x, y, z);
                if (y == 12 && (x == -5 || x == 4)) return Shade(Brass, 3, x, y, z);
                return Shade(LocoGreen, y == 17 ? 3 : 4, x, y, z);
            });
            m.Fill(-5, 5, 18, 19, -11, 0, (x, y, z) => Shade(Black, z == -11 || z == -1 ? 2 : 3, x, y, z));

            // Drawbar and fall plate between the engine and the tender.
            m.Fill(-3, 3, 9, 11, -11, -10, (x, y, z) => Shade(Black, 1, x, y, z));

            // Tender: two two-axle trucks under a frame, a green tank lined in brass, coal heaped at the front.
            foreach (int z0 in new[] { -17, -23 }) TenderTruck(m, z0);
            m.Fill(-5, 5, 6, 7, -23, -11, (x, y, z) => Shade(Black, 2, x, y, z));
            m.Fill(-5, 5, 7, 15, -23, -11, (x, y, z) => TenderPaint(x, y, z));
            // A brass herald in the middle of each side.
            foreach (int x in new[] { -5, 4 })
                foreach ((int y, int z) in new[] { (10, -18), (11, -18), (10, -17), (11, -17) })
                    m.Set(x, y, z, Brass[y == 11 ? 5 : 3]);
            // Coal boards and the coal.
            foreach (int x in new[] { -5, 4 })
                for (int z = -17; z <= -12; z++) m.Set(x, 15, z, Shade(Black, 3, x, 15, z));
            m.Fill(-4, 4, 15, 16, -17, -11, (x, y, z) => CoalLump(x, y, z));
            m.Fill(-3, 3, 16, 17, -16, -12, (x, y, z) => CoalLump(x, y, z));
            // Water hatch, tool box, back-up light and grab irons at the back.
            m.Fill(-2, 2, 15, 16, -22, -19, (x, y, z) => x == -2 || x == 1 || z == -22 || z == -20 ? Black[3] : Black[1]);
            m.Set(-1, 12, -23, Lamp[5]);
            m.Set(0, 12, -23, Lamp[5]);
            foreach (int x in new[] { -5, 4 })
                for (int y = 8; y <= 13; y++) m.Set(x, y, -23, y % 2 == 0 ? Steel[3] : Shade(LocoGreen, 3, x, y, -23));
            foreach (int x in new[] { -5, 4 })
            {
                m.Set(x, 5, -23, Steel[3]);
                m.Set(x, 4, -23, Steel[2]);
            }
        }

        private static Color32 Slat(int x, int y, int z) => Mod(x, 2) == 0 ? Shade(Steel, 3, x, y, z) : Shade(Black, 1, x, y, z);

        /// <summary>Green jacket with brass bands every 6 texels; the smokebox (z 15 up) is graphite black.</summary>
        private static Color32 BoilerPaint(int x, int y, int z)
        {
            if (z >= 15) return Shade(Black, y >= 15 ? 4 : 3, x, y, z);
            if (z == 14 || z == 8 || z == 2 || z == -2) return Shade(Brass, y >= 15 ? 4 : 3, x, y, z);
            return Shade(LocoGreen, y >= 15 ? 5 : y <= 11 ? 3 : 4, x, y, z);
        }

        /// <summary>A dome three texels long on the boiler top at z0..z0+2, with a brass cap.</summary>
        private static void Dome(VoxelModel m, int z0)
        {
            m.Fill(-2, 2, 17, 18, z0, z0 + 3, (x, y, z) => Shade(LocoGreen, 5, x, y, z));
            m.Fill(-1, 1, 18, 19, z0, z0 + 3, (x, y, z) => z == z0 + 1 ? Brass[6] : Brass[4]);
        }

        /// <summary>The tender tank: black bottom and top beads, brass lines inside them, green panels.</summary>
        private static Color32 TenderPaint(int x, int y, int z)
        {
            if (y == 7 || y == 14) return Shade(Black, y == 14 ? 4 : 2, x, y, z);
            if (y == 8 || y == 13) return Shade(Brass, 3, x, y, z);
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
            m.Fill(-2, 2, 4, 6, z0 + 1, z0 + 5, (x, y, z) => Black[0]);
            foreach (int fx in new[] { -4, 3 })
                m.Fill(fx, fx + 1, 4, 6, z0, z0 + 6, (x, y, z) =>
                {
                    int i = z - z0;
                    if (y == 4 && (i == 2 || i == 3)) return Steel[4];
                    if (y == 4 && (i == 0 || i == 5)) return Steel[2];
                    return Shade(Black, y == 5 ? 3 : 2, x, y, z);
                });
        }
    }
}
