using UnityEngine;
using static TerrainEditor.VoxelSampleEngines;
using static TerrainEditor.VoxelVehicleParts;

namespace TerrainEditor
{
    /// <summary>
    /// The coal hopper, the two passenger cars (a coach and a dome coach in the style of 1950s streamliners, in an
    /// invented stainless, navy and red livery) and the tank wagon. Same grid and limits as the flatbed: see
    /// <see cref="VoxelVehicleParts"/>.
    /// </summary>
    public static partial class VoxelSampleRollingStock
    {
        #region Coal hopper

        /// <summary>An open-topped ribbed hopper with sloping ends, three discharge bays and a heaped load.</summary>
        private static void BuildHopper(VoxelModel m)
        {
            TwoAxleTrucks(m);
            m.Fill(-1, 1, 5, 6, -17, 17, (x, y, z) => Shade(Slate, 1, x, y, z));
            // End sills and platforms over the trucks.
            foreach (int z in new[] { 16, -17 })
                m.Fill(-5, 5, 5, 6, z, z + 1, (x, y, zz) => Shade(Slate, 2, x, y, zz));
            Couplers(m);
            Steps(m, Yellow[3], Steel[2]);

            // Discharge bays between the trucks: three funnels, narrower towards the doors.
            foreach (int z0 in new[] { -7, -2, 3 })
            {
                m.Fill(-4, 4, 6, 7, z0, z0 + 4, (x, y, z) => Shade(Slate, 3, x, y, z));
                m.Fill(-3, 3, 5, 6, z0, z0 + 4, (x, y, z) => Shade(Slate, 2, x, y, z));
                m.Fill(-3, 3, 4, 5, z0 + 1, z0 + 3, (x, y, z) => Shade(Slate, 1, x, y, z));
                m.Fill(-2, 2, 3, 4, z0 + 1, z0 + 3, (x, y, z) => Black[1]); // door
            }

            // The body: from the sill at y 7 to the rim at y 13. Its ends slope from the rim down to the bolsters.
            for (int y = 7; y <= 13; y++)
            {
                int reach = 16 - Mathf.Max(0, 11 - y); // 12 at the bottom, 16 from y 11 up
                for (int z = -reach - 1; z < reach + 1; z++)
                {
                    bool endWall = z == -reach - 1 || z == reach;
                    for (int x = -4; x < 4; x++)
                    {
                        bool sideWall = x == -4 || x == 3;
                        if (!sideWall && !endWall && y >= 12) continue; // open: the coal shows below the rim
                        m.Set(x, y, z, Shade(Slate, endWall ? 2 : 3, x, y, z));
                    }
                }
            }
            // Ribs outside the walls, the rim, the bottom chord.
            foreach (int x in new[] { -5, 4 })
            {
                for (int z = -15; z <= 14; z += 4)
                    for (int y = 7; y <= 12; y++)
                        if (Mathf.Abs(z + 0.5f) < 16 - Mathf.Max(0, 11 - y)) m.Set(x, y, z, Shade(Slate, 4, x, y, z));
                m.Fill(x, x + 1, 13, 14, -17, 17, (xx, y, z) => Shade(Slate, 5, xx, y, z));
                m.Fill(x, x + 1, 7, 8, -12, 12, (xx, y, z) => Mod(z, 7) == 3 ? Shade(Yellow, 4, xx, y, z) : Shade(Slate, 4, xx, y, z));
            }
            foreach (int z in new[] { 16, -17 })
                m.Fill(-4, 4, 13, 14, z, z + 1, (x, y, zz) => Shade(Slate, 5, x, y, zz));
            // Posts carrying the end slopes down to the end platforms.
            foreach (int z in new[] { 15, -16 })
                foreach (int x in new[] { -4, 3 })
                    for (int y = 6; y <= 10; y++) m.Set(x, y, z, Slate[2]);

            // The load: lumps heaped along the middle, highest between the ends.
            for (int z = -16; z < 16; z++)
                for (int x = -4; x < 4; x++)
                {
                    int fromSide = x < 0 ? x + 4 : 3 - x;             // 0 against a wall
                    int fromEnd = Mathf.Min(z + 16, 15 - z);
                    int heap = 12 + Mathf.Min(Mathf.Min(fromSide, 2), Mathf.Min(fromEnd / 2, 2));
                    int lump = Hash(x, 0, z);
                    if (lump < 70) heap -= 1;
                    else if (lump > 215) heap += 1;
                    for (int y = 12; y <= Mathf.Min(heap, 15); y++)
                    {
                        int h = Hash(x, y, z);
                        Color32 c = h > 244 ? Coal[6] : h > 226 ? Coal[5] : Coal[1 + h % 4];
                        m.Set(x, y, z, c);
                    }
                }
        }

        #endregion

        #region Passenger cars

        private const int DomeFrom = -7, DomeTo = 7; // the dome's z range, end exclusive

        /// <summary>A fluted stainless coach: a navy window band over a red stripe, a rounded roof, vestibule doors
        /// at both ends, equipment boxes under the floor.</summary>
        private static void BuildCoach(VoxelModel m)
        {
            TwoAxleTrucks(m);
            // Centre sill and underfloor boxes.
            m.Fill(-1, 1, 5, 6, -17, 17, (x, y, z) => Black[2]);
            foreach ((int a, int b) in new[] { (-7, -2), (-1, 3), (4, 7) })
                m.Fill(-4, 4, 4, 6, a, b, (x, y, z) => Shade(Black, y == 5 ? 3 : 2, x, y, z));
            m.Fill(-4, 4, 3, 4, -1, 3, (x, y, z) => Black[1]);
            Couplers(m);

            // Body.
            m.Fill(-5, 5, 6, 14, -16, 16, (x, y, z) => CoachPaint(x, y, z));
            // Rounded roof.
            m.Fill(-4, 4, 14, 15, -16, 16, (x, y, z) => Shade(Stainless, 2, x, y, z));
            m.Fill(-3, 3, 15, 16, -15, 15, (x, y, z) => Mod(z, 6) == 0 ? Stainless[1] : Shade(Stainless, 3, x, y, z));

            // Diaphragms at the ends, and a red tail lamp either side.
            foreach (int z in new[] { 16, -17 })
            {
                m.Fill(-2, 2, 6, 14, z, z + 1, (x, y, zz) => x == -2 || x == 1 || y == 13 ? Black[1] : Black[3]);
                m.Set(-3, 13, z < 0 ? z + 1 : z - 1, Red[6]);
                m.Set(2, 13, z < 0 ? z + 1 : z - 1, Red[6]);
            }

            foreach (int x in new[] { -5, 4 })
            {
                // Windows two texels wide, a post between them.
                for (int z = -11; z <= 10; z++)
                    if (Mod(z + 11, 3) != 2)
                        for (int y = 10; y <= 11; y++)
                            m.Set(x, y, z, Shade(Glass, y == 11 ? 5 : 3, x, y, z, 0));
                // Vestibule doors with a small window, and the steps under them.
                foreach (int z0 in new[] { -15, 13 })
                {
                    for (int z = z0; z < z0 + 2; z++)
                    {
                        for (int y = 6; y <= 12; y++) m.Set(x, y, z, Shade(Stainless, y >= 10 ? 2 : 3, x, y, z, 0));
                        m.Set(x, 11, z, Glass[3]);
                        m.Set(x, 5, z, Steel[2]);
                        m.Set(x, 4, z, Black[2]);
                    }
                    m.Set(x, 9, z0 - 1, Steel[6]); // grab rail
                    m.Set(x, 9, z0 + 2, Steel[6]);
                }
            }
        }

        private static Color32 CoachPaint(int x, int y, int z)
        {
            if (y >= 9 && y <= 12) return Shade(Navy, 4, x, y, z);
            if (y == 8) return Shade(Red, 4, x, y, z);
            if (y == 13) return Shade(Stainless, 5, x, y, z);
            return Shade(Stainless, y == 7 ? 5 : 3, x, y, z, 0); // fluting
        }

        /// <summary>The coach with a glazed dome over its middle third. The dome's top is at y 17, well under the
        /// contact wire.</summary>
        private static void BuildDomeCoach(VoxelModel m)
        {
            BuildCoach(m);
            // Glass sides between stainless posts, sloping ends, a glazed crown.
            for (int y = 15; y <= 17; y++)
            {
                int step = y - 15;
                int half = y == 17 ? 3 : 4;
                int a = DomeFrom + step, b = DomeTo - step;
                m.Fill(-half, half, y, y + 1, a, b, (x, yy, z) =>
                {
                    bool post = Mod(z - DomeFrom, 4) == 0 || z == b - 1;
                    if (yy == 17)
                        return post || x == -1 || x == 0 ? Shade(Stainless, 5, x, yy, z) : Shade(Glass, 5, x, yy, z, 0);
                    return post ? Shade(Stainless, 4, x, yy, z) : Shade(Glass, yy == 16 ? 5 : 3, x, yy, z, 0);
                });
            }
            // The dome's base meets the roof in a stainless band.
            foreach (int x in new[] { -5, 4 })
                m.Fill(x, x + 1, 14, 15, DomeFrom, DomeTo, (xx, y, z) => Shade(Stainless, 4, xx, y, z));
        }

        #endregion

        #region Tank wagon

        /// <summary>A modern white tank car: a round tank on saddles over a black frame, a manway with a walkway and
        /// ladders in the middle, hazard placards and reflective dashes.</summary>
        private static void BuildTankWagon(VoxelModel m)
        {
            TwoAxleTrucks(m);
            m.Fill(-1, 1, 4, 6, -17, 17, (x, y, z) => Shade(Black, 2, x, y, z));
            // End platforms and the side sills past the saddles.
            foreach (int z0 in new[] { 13, -17 })
                m.Fill(-5, 5, 5, 6, z0, z0 + 4, (x, y, z) =>
                    x == -5 || x == 4 ? (Mod(z, 2) == 0 ? Shade(Yellow, 4, x, y, z) : Black[2]) : Shade(Black, 3, x, y, z));
            Couplers(m);
            Steps(m, Yellow[3], Steel[2]);

            // The tank: round in section (centre line at y 11), its ends dished in two steps.
            for (int z = -15; z < 15; z++)
            {
                int toEnd = Mathf.Min(z + 15, 14 - z);
                float radius = toEnd == 0 ? 3.4f : toEnd == 1 ? 4.2f : 4.75f;
                for (int x = -5; x < 5; x++)
                    for (int y = 6; y < 16; y++)
                    {
                        float dx = x + 0.5f, dy = y + 0.5f - 11f;
                        if (dx * dx + dy * dy > radius * radius) continue;
                        int level = y >= 14 ? 5 : y >= 10 ? 4 : y >= 8 ? 3 : 2;
                        // Weld seams round the barrel, and a dark band along its widest line.
                        Color32 c = toEnd == 2 || z == -5 || z == 4 ? White[level - 2] : Shade(White, level, x, y, z);
                        if (y == 8 && toEnd > 1) c = Shade(Slate, 1, x, y, z);
                        m.Set(x, y, z, c);
                    }
            }
            // Saddles over the trucks.
            foreach (int z0 in new[] { 9, -12 })
                m.Fill(-4, 4, 6, 8, z0, z0 + 3, (x, y, z) =>
                    y == 7 && (x == -1 || x == 0) ? Black[1] : Shade(Black, 3, x, y, z));
            m.Fill(-1, 1, 6, 7, -12, 12, (x, y, z) => Black[2]);

            // Manway dome, the walkway round it and its railing.
            m.Fill(-3, 3, 16, 17, -3, 3, (x, y, z) => x == -3 || x == 2 || z == -3 || z == 2 ? Steel[2] : Black[2]);
            m.Fill(-1, 1, 17, 18, -1, 1, (x, y, z) => Shade(White, 3, x, y, z));
            foreach (int x in new[] { -3, 2 })
                foreach (int z in new[] { -3, 2 })
                {
                    m.Set(x, 17, z, Steel[3]);
                    m.Set(x, 18, z, Steel[4]);
                }

            foreach (int x in new[] { -5, 4 })
            {
                // Ladders up to the walkway.
                for (int y = 5; y <= 15; y++)
                {
                    m.Set(x, y, -2, Black[3]);
                    m.Set(x, y, 1, Black[3]);
                    if (y % 2 == 1) { m.Set(x, y, -1, Steel[3]); m.Set(x, y, 0, Steel[3]); }
                }
                // Hazard placards: a red diamond with a white centre.
                foreach (int z in new[] { -10, 8 })
                {
                    m.Set(x, 12, z, Red[5]);
                    m.Set(x, 11, z - 1, Red[5]);
                    m.Set(x, 11, z, White[6]);
                    m.Set(x, 11, z + 1, Red[5]);
                    m.Set(x, 10, z, Red[5]);
                }
            }
        }

        #endregion
    }
}
