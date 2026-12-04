using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Carves a damaged vehicle's small-voxel model (docs/CrashCrumple.md section 3): an end is mangled to a depth by how
    /// hard it was hit and shortened by what the physics crushed, column by column, so it is deeper on one side and bulges
    /// out of the outline; it unfolds over time, a texel at a time; a hard-hit car may kink; a point can be dented. Works on
    /// a copy of the vehicle's <see cref="VoxelVehicleGrid"/>. Every cell stays, moves or becomes a loose piece for the
    /// debris: none are lost.
    /// </summary>
    [AddComponentMenu("")]
    public class VehicleDamage : MonoBehaviour
    {
        /// <summary>Texels of visible crush per texel of real crush (the physics crush zones are exaggerated).</summary>
        public const float VisualCrush = 3f;
        public const int MaxCrush = 10;
        private const float DestroyedScatter = 0.15f;
        private const int FloorY = 6; // below it the underframe, above it the body
        private const int MaxZone = 24; // texels from an end that can be mangled
        private int zoneDepth = MaxZone;

        /// <summary>A cell that came off, with what the debris needs to send it flying.</summary>
        public struct Piece
        {
            /// <summary>The cell, in texels.</summary>
            public Vector3Int Cell;
            public int Colour;
            /// <summary>The end it came off: +1 the A end (+Z), -1 the B end, 0 a point or the surface.</summary>
            public int End;
            /// <summary>m/s: the closing speed of the hit that did it.</summary>
            public float Speed;
            /// <summary>Which way it should fly, in the vehicle's frame (zero: out of its end).</summary>
            public Vector3 Out;
        }

        private struct ZoneCell
        {
            public int X, Y, Z0, E0, Colour, Id;
            public Vector3Int At;
            public bool Placed, Lost;
        }

        private sealed class Column
        {
            public int X, Y, Face0, D = -1, S = -1;
            public readonly List<int> Cells = new List<int>(); // indexes into the end's zone, inside first
        }

        private sealed class End
        {
            public int Sign; // +1 the A end, -1 the B end
            public bool Started;
            public float TargetD, TargetS, ShownD, ShownS, Rate, Speed;
            public int Role; // 0 none, 1 climbed over, 2 climbed
            public int Side; // +1 deeper on the +x side, -1 on the -x side, 0 not known
            public float TiltX, TiltY, RateFactor;
            public readonly List<ZoneCell> Zone = new List<ZoneCell>();
            public readonly List<Column> Columns = new List<Column>();
        }

        private struct Shear
        {
            public int Zb, Dir, Sx;
            public float Tan;
        }

        private readonly Dictionary<Vector3Int, int> cells = new Dictionary<Vector3Int, int>();
        private readonly List<Piece> loose = new List<Piece>();
        private readonly List<Shear> shears = new List<Shear>();
        private readonly End endA = new End { Sign = 1 }, endB = new End { Sign = -1 };
        private readonly End[] ends;
        private int seed, paletteCount, initialCount, looseTotal;
        private Vector3Int outMin, outMax; // the original outline
        private bool broken, dirty, queued, drawnLate;
        private Mesh mesh;
        private MeshFilter body;
        private float nextRedraw;
        private Vector3 along;

        public VehicleDamage() { ends = new[] { endA, endB }; }

        /// <summary>Raised after the model is drawn: the pieces that came off since the last time can fly.</summary>
        public System.Action<VehicleDamage> Drawn;

        /// <summary>Counts the times the model was drawn anew: a collision shape made from it is stale once this moves on.</summary>
        public int Version { get; private set; }

        /// <summary>The cells left, by texel and palette index.</summary>
        public IReadOnlyDictionary<Vector3Int, int> Cells => cells;
        public int CellCount => cells.Count;
        /// <summary>Cells the model had to begin with.</summary>
        public int InitialCount => initialCount;
        /// <summary>Cells that have come off since, taken by the debris or not yet.</summary>
        public int LooseTotal => looseTotal;
        public IReadOnlyList<Piece> Loose => loose;
        public int PaletteCount => paletteCount;
        public bool IsDirty => dirty || queued;
        public bool BrokenUp => broken;
        /// <summary>The vehicle's velocity when the last hit came (for the debris).</summary>
        public Vector3 Along { get => along; set => along = value; }
        /// <summary>The depth an end (+1 the A end, -1 the B end) is drawn to now, and is to reach.</summary>
        public float ShownDepth(int end) => (end > 0 ? endA : endB).ShownD;
        /// <summary>The texels an end is drawn shortened by now.</summary>
        public float ShownShortening(int end) => (end > 0 ? endA : endB).ShownS;
        public float TargetDepth(int end) => (end > 0 ? endA : endB).TargetD;
        /// <summary>The z of the face of the model at an end (the furthest cell).</summary>
        public int FaceZ(int end)
        {
            int face = end > 0 ? int.MinValue : int.MaxValue;
            foreach (Vector3Int c in cells.Keys) face = end > 0 ? Mathf.Max(face, c.z) : Mathf.Min(face, c.z);
            return face;
        }

        /// <summary>Starts from the vehicle's grid. False if it has none.</summary>
        public bool Setup(RollingStock vehicle, int crashSeed)
        {
            if (vehicle.voxelGrid == null) return false;
            VoxelVehicleGrid grid = vehicle.voxelGrid;
            cells.Clear();
            outMin = new Vector3Int(int.MaxValue, int.MaxValue, int.MaxValue);
            outMax = new Vector3Int(int.MinValue, int.MinValue, int.MinValue);
            for (int i = 0; i < grid.cells.Length; i++)
            {
                cells[grid.cells[i]] = grid.colours[i];
                outMin = Vector3Int.Min(outMin, grid.cells[i]);
                outMax = Vector3Int.Max(outMax, grid.cells[i]);
            }
            initialCount = cells.Count;
            zoneDepth = Mathf.Max(1, Mathf.Min(MaxZone, (outMax.z - outMin.z + 1) / 2)); // the two zones never meet
            looseTotal = 0;
            paletteCount = grid.paletteCount;
            seed = crashSeed;
            foreach (End e in ends)
            {
                e.RateFactor = 0.8f + 0.4f * Unit(Hash(seed, e.Sign, 11));
                e.TiltX = (Unit(Hash(seed, e.Sign, 21)) * 2f - 1f) * 0.35f;
                e.TiltY = (Unit(Hash(seed, e.Sign, 22)) * 2f - 1f) * 0.35f;
            }
            Transform child = vehicle.transform.Find("Body");
            body = child != null ? child.GetComponent<MeshFilter>() : vehicle.GetComponentInChildren<MeshFilter>();
            return body != null;
        }

        #region Hashes

        private static int Hash(int a, int b, int c)
        {
            unchecked
            {
                uint h = (uint)a * 374761393u + (uint)b * 668265263u + (uint)c * 2147483647u;
                h = (h ^ (h >> 13)) * 1274126177u;
                return (int)(h ^ (h >> 16));
            }
        }

        private static float Unit(int hash) => (hash & 0xFFFFFF) / (float)0x1000000;

        #endregion

        #region Setting what an end is to become

        /// <summary>The side an end's vehicle is thrown to (own frame: +1 right, +x): the crumple goes deeper that side.</summary>
        public void SetSide(int end, int side)
        {
            End e = end > 0 ? endA : endB;
            if (!e.Started) e.Side = side;
        }

        /// <summary>Which vehicle of an override it is: 1 the one climbed over (its upper body crumples deeper), 2 the climber.</summary>
        public void SetRole(int end, int role) => (end > 0 ? endA : endB).Role = role;

        /// <summary>
        /// An end is to be mangled to <paramref name="depth"/> texels and shortened by <paramref name="shorten"/>, hit at
        /// <paramref name="speed"/> m/s: it crumples a texel at a time at a rate that follows the speed, and gets there
        /// within <paramref name="within"/> seconds at the latest.
        /// </summary>
        public void SetTarget(int end, float depth, float shorten, float speed, float within)
        {
            End e = end > 0 ? endA : endB;
            float grew = Mathf.Max(0f, depth - Mathf.Max(e.TargetD, e.ShownD));
            e.TargetD = Mathf.Max(e.TargetD, depth);
            e.TargetS = Mathf.Max(e.TargetS, Mathf.Min(shorten, e.TargetD));
            e.Speed = speed;
            // Eased out (docs/CrashV2.md 4.4): 40 % of what it grew by at once, the rest at the rate.
            if (grew > 0f && ShorteningFromRun && EasedDepth)
            {
                float before = e.ShownD;
                e.ShownD = Mathf.Min(e.TargetD, e.ShownD + 0.4f * grew);
                if (Mathf.FloorToInt(e.ShownD) != Mathf.FloorToInt(before)) { Crumple(e); RequestRedraw(false); }
            }
            float rate = Mathf.Clamp(CrashConstants.RateScale * speed, CrashConstants.RateMin, CrashConstants.RateMax) * e.RateFactor;
            float needed = (e.TargetD - e.ShownD) / Mathf.Max(0.05f, within);
            e.Rate = Mathf.Max(rate, needed);
        }

        /// <summary>
        /// Whether the shortening of an end follows the run's samples (<see cref="SetShortening"/>, docs/CrashV2.md 4.4)
        /// rather than its own rate, and the depth is eased out. A switch for comparing in the lab.
        /// </summary>
        public static bool ShorteningFromRun { get; set; } = true;

        /// <summary>Whether 40 % of a new depth is drawn at once (docs/CrashV2.md 4.4). A switch for the lab.</summary>
        public static bool EasedDepth { get; set; } = true;

        /// <summary>The playback's clock (s), for when a step was due and when it was drawn.</summary>
        public static float Now { get; set; }

        /// <summary>The latest a shortening step of this vehicle was drawn after it was due, in 60 Hz frames.</summary>
        public float LateFrames { get; private set; }
        private float due = -1f;

        /// <summary>
        /// The run has an end shortened by <paramref name="shorten"/> texels now: drawn so (and at least as deep), so that the
        /// ends fold exactly as the cars close up.
        /// </summary>
        public void SetShortening(int end, float shorten)
        {
            End e = end > 0 ? endA : endB;
            shorten = Mathf.Min(shorten, CrashConstants.CrumpleMax + 4f);
            if (Mathf.FloorToInt(shorten) <= Mathf.FloorToInt(e.ShownS)) return;
            e.TargetS = Mathf.Max(e.TargetS, shorten);
            e.TargetD = Mathf.Max(e.TargetD, shorten);
            e.ShownS = shorten;
            e.ShownD = Mathf.Max(e.ShownD, shorten);
            if (e.Rate <= 0f) e.Rate = CrashConstants.RateMin * e.RateFactor;
            Crumple(e);
            if (due < 0f) due = Now;
            RequestRedraw(false);
        }

        /// <summary>Lets the crumple go on by <paramref name="dt"/> seconds: whole texels passed are drawn, together.</summary>
        public void Advance(float dt)
        {
            bool any = false;
            foreach (End e in ends)
            {
                if (e.ShownD >= e.TargetD && e.ShownS >= e.TargetS) continue;
                int before = Mathf.FloorToInt(e.ShownD) * 100 + Mathf.FloorToInt(e.ShownS);
                float share = e.TargetD > 0f ? e.TargetS / e.TargetD : 0f;
                e.ShownD = Mathf.Min(e.TargetD, e.ShownD + e.Rate * dt);
                // With the shortening from the run, this only brings in what the run's samples don't give (an end with nothing
                // facing it shortens further than the crush it used): the samples push it ahead as the cars close.
                e.ShownS = Mathf.Min(e.TargetS, Mathf.Max(e.ShownS, e.ShownD * share));
                if (Mathf.FloorToInt(e.ShownD) * 100 + Mathf.FloorToInt(e.ShownS) == before) continue;
                Crumple(e);
                any = true;
            }
            if (any) RequestRedraw(false);
        }

        /// <summary>Brings every end to its target at once (the crash is over) and draws.</summary>
        public void FinishNow()
        {
            foreach (End e in ends)
            {
                if (e.ShownD >= e.TargetD && e.ShownS >= e.TargetS) continue;
                e.ShownD = e.TargetD;
                e.ShownS = e.TargetS;
                Crumple(e);
                dirty = true;
            }
            if (dirty) Rebuild();
            else if (loose.Count > 0) Drawn?.Invoke(this);
        }

        /// <summary>A destroyed vehicle breaks up: both ends mangled to the most at the fastest rate, a kink in the middle, and
        /// some of what is left on its surface comes away. Once.</summary>
        public void BreakUp()
        {
            if (broken) return;
            broken = true;
            foreach (End e in ends)
            {
                float d = CrashConstants.CrumpleMax + 4f;
                e.TargetD = Mathf.Max(e.TargetD, d);
                e.TargetS = Mathf.Max(e.TargetS, d * 0.5f);
                e.Rate = CrashConstants.RateMax;
            }
            Kink(1, true);
            Scatter();
            RequestRedraw(false);
        }

        #endregion

        #region The crumple of an end

        private float Weight(End e, int x, int y)
        {
            float cx = (outMin.x + outMax.x) * 0.5f, cy = (outMin.y + outMax.y) * 0.5f;
            float hx = Mathf.Max(1f, (outMax.x - outMin.x) * 0.5f), hy = Mathf.Max(1f, (outMax.y - outMin.y) * 0.5f);
            float tilt = 1f + e.TiltX * (x - cx) / hx + e.TiltY * (y - cy) / hy;
            // Value noise on a 3-texel grid, +-0.25.
            float fx = x / 3f, fy = y / 3f;
            int ix = Mathf.FloorToInt(fx), iy = Mathf.FloorToInt(fy);
            float tx = fx - ix, ty = fy - iy;
            int s = seed * 7 + e.Sign;
            float N(int a, int b) => Unit(Hash(s, a, b)) * 2f - 1f;
            float noise = Mathf.Lerp(Mathf.Lerp(N(ix, iy), N(ix + 1, iy), tx), Mathf.Lerp(N(ix, iy + 1), N(ix + 1, iy + 1), tx), ty) * 0.25f;
            float role = e.Role == 1 ? (y >= FloorY ? 0.5f : -0.3f) : e.Role == 2 ? (y < FloorY ? 0.4f : -0.3f) : 0f;
            return Mathf.Clamp(tilt + noise + role, 0.5f, 1.4f);
        }

        /// <summary>Takes the end's pristine cells, by column (before anything is kinked or crumpled there).</summary>
        private void Start(End e)
        {
            e.Started = true;
            if (e.Side != 0) e.TiltX = Mathf.Abs(e.TiltX) * e.Side; // deeper on the side it is thrown to
            int mid = (outMin.z + outMax.z) / 2;
            var columns = new Dictionary<int, Column>();
            var faces = new Dictionary<int, int>();
            foreach (Vector3Int c in cells.Keys)
            {
                int key = (c.x + 64) * 256 + (c.y + 64);
                int z = e.Sign * c.z;
                if (!faces.TryGetValue(key, out int f) || z > f) faces[key] = z;
            }
            foreach (var pair in cells)
            {
                Vector3Int c = pair.Key;
                int key = (c.x + 64) * 256 + (c.y + 64);
                int face = faces[key] * e.Sign; // the far z of the column
                int e0 = e.Sign * (face - c.z);
                if (e0 >= zoneDepth || (e.Sign > 0 ? c.z <= mid : c.z > mid)) continue; // the nearer end's, never both
                if (!columns.TryGetValue(key, out Column col))
                {
                    col = new Column { X = c.x, Y = c.y, Face0 = face };
                    columns[key] = col;
                    e.Columns.Add(col);
                }
                e.Zone.Add(new ZoneCell { X = c.x, Y = c.y, Z0 = c.z, E0 = e0, Colour = pair.Value, Id = Hash(c.x, c.y, c.z), At = c, Placed = true });
                col.Cells.Add(e.Zone.Count - 1);
            }
            // Columns in a fixed order, and the cells of each from the inside out: nothing depends on how the dictionary lists them.
            e.Columns.Sort((p, q) => p.X != q.X ? p.X.CompareTo(q.X) : p.Y.CompareTo(q.Y));
            foreach (Column col in e.Columns) col.Cells.Sort((p, q) => e.Zone[q].E0.CompareTo(e.Zone[p].E0));
        }

        /// <summary>Applies an end's current depth and shortening, column by column, from its pristine cells.</summary>
        private void Crumple(End e)
        {
            if (cells.Count == 0) return;
            foreach (End x in ends) if (!x.Started) Start(x); // both ends, from the model as it is before either crumples
            foreach (Column col in e.Columns)
            {
                float w = Weight(e, col.X, col.Y);
                int d = Mathf.RoundToInt(e.ShownD * w), s = Mathf.Min(d, Mathf.RoundToInt(e.ShownS * w));
                if (d == col.D && s == col.S) continue;
                col.D = d;
                col.S = s;
                // Take the column's cells out, and put them back squeezed into what is left of the zone.
                foreach (int index in col.Cells)
                {
                    ZoneCell z = e.Zone[index];
                    if (z.Placed && !z.Lost) cells.Remove(z.At);
                    z.Placed = false;
                    e.Zone[index] = z;
                }
                foreach (int index in col.Cells)
                {
                    ZoneCell z = e.Zone[index];
                    if (z.Lost) continue;
                    int e1 = z.E0;
                    if (z.E0 < d && d > 0)
                    {
                        e1 = s + Mathf.RoundToInt(z.E0 * (d - s) / (float)d) + (Hash(seed, z.Id, 5) % 3 + 3) % 3 - 1;
                        e1 = Mathf.Max(Mathf.Max(0, s - 1), e1);
                    }
                    Vector3Int at = Sheared(new Vector3Int(z.X, z.Y, col.Face0 - e.Sign * e1));
                    if (!TryPlace(ref at, z.Colour, z.Id))
                    {
                        z.Lost = true;
                        loose.Add(new Piece { Cell = new Vector3Int(z.X, z.Y, z.Z0), Colour = z.Colour, End = e.Sign, Speed = e.Speed });
                        looseTotal++;
                    }
                    else { z.Placed = true; z.At = at; }
                    e.Zone[index] = z;
                }
            }
            dirty = true;
        }

        /// <summary>Puts a cell at <paramref name="at"/>, or, if that is taken, in a bulge out of the outline; false if there is no room.</summary>
        private bool TryPlace(ref Vector3Int at, int colour, int id)
        {
            if (!cells.ContainsKey(at))
            {
                cells[at] = colour;
                return true;
            }
            float cx = (outMin.x + outMax.x) * 0.5f;
            int slack = CrashConstants.OutlineSlack;
            int dirX = at.x < cx ? -1 : 1;
            bool outer = at.x <= outMin.x + 2 || at.x >= outMax.x - 2, top = at.y >= outMax.y - 1;
            bool upFirst = (Hash(seed, id, 9) & 1) == 0;
            for (int pass = 0; pass < 2; pass++)
            {
                bool up = (pass == 0) == upFirst;
                if (up ? !top : !outer) continue;
                for (int k = 1; k <= slack; k++)
                {
                    Vector3Int p = up ? new Vector3Int(at.x, at.y + k, at.z) : new Vector3Int(at.x + dirX * k, at.y, at.z);
                    if (p.x < outMin.x - slack || p.x > outMax.x + slack || p.y > outMax.y + slack) break;
                    if (cells.ContainsKey(p)) continue;
                    cells[p] = colour;
                    at = p;
                    return true;
                }
            }
            return false;
        }

        #endregion

        #region Kink, a point, the surface

        /// <summary>
        /// A hard-hit car folds in the middle: at a seeded z in its middle third the cells beyond it shift sideways by up to 3
        /// texels. With the chance <see cref="CrashConstants.KinkOdds"/> (always when <paramref name="force"/>); once. A display
        /// change: the collider stays as it was.
        /// </summary>
        public void Kink(int side, bool force = false)
        {
            if (shears.Count > 0 || cells.Count == 0) return;
            if (!force && Unit(Hash(seed, 77, 3)) >= CrashConstants.KinkOdds) return;
            foreach (End e in ends) if (!e.Started) Start(e); // the ends are taken as they are before it
            int length = outMax.z - outMin.z;
            var shear = new Shear
            {
                Zb = outMin.z + length / 3 + Mathf.FloorToInt(Unit(Hash(seed, 78, 3)) * Mathf.Max(1, length / 3)),
                Dir = Hash(seed, 79, 3) % 2 == 0 ? 1 : -1,
                Tan = Mathf.Tan((4f + 6f * Unit(Hash(seed, 80, 3))) * Mathf.Deg2Rad),
                Sx = side >= 0 ? 1 : -1,
            };
            shears.Add(shear);
            // Every z slice moves as one (the shift depends only on z), so no two cells meet.
            var moved = new Dictionary<Vector3Int, int>(cells.Count);
            foreach (var pair in cells) moved[Shifted(pair.Key, shear)] = pair.Value;
            cells.Clear();
            foreach (var pair in moved) cells[pair.Key] = pair.Value;
            foreach (End e in ends)
                for (int i = 0; i < e.Zone.Count; i++)
                {
                    ZoneCell z = e.Zone[i];
                    if (!z.Placed || z.Lost) continue;
                    z.At = Shifted(z.At, shear);
                    e.Zone[i] = z;
                }
            dirty = true;
        }

        private static Vector3Int Shifted(Vector3Int p, Shear s)
        {
            int beyond = (p.z - s.Zb) * s.Dir;
            return beyond > 0 ? new Vector3Int(p.x + s.Sx * Mathf.Min(3, Mathf.RoundToInt(beyond * s.Tan)), p.y, p.z) : p;
        }

        /// <summary>Tells the ends' columns where cells went when something other than a crumple moved or took them.</summary>
        private void SyncZones(Dictionary<Vector3Int, Vector3Int> moved, HashSet<Vector3Int> gone)
        {
            foreach (End e in ends)
                for (int i = 0; i < e.Zone.Count; i++)
                {
                    ZoneCell z = e.Zone[i];
                    if (!z.Placed || z.Lost) continue;
                    if (gone != null && gone.Contains(z.At)) { z.Lost = true; z.Placed = false; }
                    else if (moved != null && moved.TryGetValue(z.At, out Vector3Int to)) z.At = to;
                    else continue;
                    e.Zone[i] = z;
                }
        }

        /// <summary>A position as the kinks put it (those already made).</summary>
        private Vector3Int Sheared(Vector3Int p)
        {
            foreach (Shear s in shears) p = Shifted(p, s);
            return p;
        }

        /// <summary>
        /// Pushes the cells near a point into the vehicle (along -normal) by up to <paramref name="depth"/> texels, less the
        /// further they are from it; the ones that can't go (taken, or out of the outline) come off. A dent, a ground hit, a
        /// pile-up.
        /// </summary>
        public void CrumpleAt(Vector3 localPoint, Vector3 localNormal, int depth, int radius, float speed)
        {
            if (cells.Count == 0 || depth < 1) return;
            Vector3 centre = localPoint / VoxelMesher.Texel, n = localNormal.sqrMagnitude > 0f ? localNormal.normalized : Vector3.up;
            var near = new List<(float depth, Vector3Int cell, float distance)>();
            foreach (Vector3Int c in cells.Keys)
            {
                Vector3 offset = c + new Vector3(0.5f, 0.5f, 0.5f) - centre;
                float d = offset.magnitude;
                if (d <= radius) near.Add((Vector3.Dot(offset, -n), c, d));
            }
            // The deepest first, so that they leave room for the ones behind.
            near.Sort((p, q) => p.depth != q.depth ? q.depth.CompareTo(p.depth) : p.cell.z != q.cell.z ? p.cell.z.CompareTo(q.cell.z)
                      : p.cell.y != q.cell.y ? p.cell.y.CompareTo(q.cell.y) : p.cell.x.CompareTo(q.cell.x));
            int slack = CrashConstants.OutlineSlack;
            var movedTo = new Dictionary<Vector3Int, Vector3Int>();
            var gone = new HashSet<Vector3Int>();
            foreach (var item in near)
            {
                float push = depth * (1f - item.distance / radius);
                Vector3Int to = item.cell + Vector3Int.RoundToInt(-n * push);
                if (to == item.cell) continue;
                int colour = cells[item.cell];
                cells.Remove(item.cell);
                bool inside = to.x >= outMin.x - slack && to.x <= outMax.x + slack && to.y >= outMin.y - slack &&
                              to.y <= outMax.y + slack && to.z >= outMin.z - slack && to.z <= outMax.z + slack;
                if (inside && !cells.ContainsKey(to)) { cells[to] = colour; movedTo[item.cell] = to; }
                else
                {
                    gone.Add(item.cell);
                    loose.Add(new Piece { Cell = item.cell, Colour = colour, End = 0, Speed = speed, Out = n });
                    looseTotal++;
                }
            }
            SyncZones(movedTo, gone);
            dirty = true;
            RequestRedraw(true);
        }

        /// <summary>The cubes of the surface nearest a point (up to <paramref name="count"/>, within 4 texels) come loose.</summary>
        public void Chip(Vector3 localPoint, int count)
        {
            Vector3 centre = localPoint / VoxelMesher.Texel;
            var near = new List<(float distance, Vector3Int cell)>();
            foreach (Vector3Int cell in cells.Keys)
            {
                float d = (cell + new Vector3(0.5f, 0.5f, 0.5f) - centre).sqrMagnitude;
                if (d <= 16f && Exposed(cell)) near.Add((d, cell));
            }
            near.Sort((p, q) => p.distance != q.distance ? p.distance.CompareTo(q.distance) : p.cell.z != q.cell.z ? p.cell.z.CompareTo(q.cell.z)
                      : p.cell.y != q.cell.y ? p.cell.y.CompareTo(q.cell.y) : p.cell.x.CompareTo(q.cell.x));
            var gone = new HashSet<Vector3Int>();
            for (int i = 0; i < near.Count && i < count; i++)
            {
                loose.Add(new Piece { Cell = near[i].cell, Colour = cells[near[i].cell] });
                looseTotal++;
                gone.Add(near[i].cell);
                cells.Remove(near[i].cell);
                dirty = true;
            }
            SyncZones(null, gone);
        }

        /// <summary>A dent of one texel (see <see cref="CrumpleAt"/>).</summary>
        public void Dent(Vector3 localPoint, Vector3 localNormal) => CrumpleAt(localPoint, localNormal, 1, 2, 0f);

        /// <summary>Crushes an end by <paramref name="texels"/> at once (a flat count, for callers that have no run).</summary>
        public void Crush(int end, int texels)
        {
            if (texels <= 0) return;
            End e = end > 0 ? endA : endB;
            e.TargetD = e.ShownD = Mathf.Max(e.ShownD, e.ShownD + texels);
            e.TargetS = e.ShownS = Mathf.Min(e.TargetD, e.ShownS + texels);
            Crumple(e);
            RequestRedraw(false);
        }

        /// <summary>Crushes an end up to a total of <paramref name="texels"/>.</summary>
        public void CrushTo(int end, int texels)
        {
            End e = end > 0 ? endA : endB;
            if (texels > e.ShownD) Crush(end, Mathf.CeilToInt(texels - e.ShownD));
        }

        /// <summary>A destroyed vehicle: some of the cells on its surface come away.</summary>
        private void Scatter()
        {
            var surface = new List<Vector3Int>();
            foreach (Vector3Int cell in cells.Keys)
                if (Exposed(cell)) surface.Add(cell);
            surface.Sort((p, q) => p.z != q.z ? p.z.CompareTo(q.z) : p.y != q.y ? p.y.CompareTo(q.y) : p.x.CompareTo(q.x));
            var gone = new HashSet<Vector3Int>();
            foreach (Vector3Int cell in surface)
            {
                if (Unit(Hash(seed, cell.x * 131 + cell.y, cell.z)) >= DestroyedScatter) continue;
                loose.Add(new Piece { Cell = cell, Colour = cells[cell], End = 0, Speed = 0f });
                looseTotal++;
                gone.Add(cell);
                cells.Remove(cell);
            }
            SyncZones(null, gone);
            dirty = true;
        }

        private static readonly Vector3Int[] Neighbours =
            { Vector3Int.right, Vector3Int.left, Vector3Int.up, Vector3Int.down, Vector3Int.forward, Vector3Int.back };

        private bool Exposed(Vector3Int cell)
        {
            foreach (Vector3Int n in Neighbours)
                if (!cells.ContainsKey(cell + n)) return true;
            return false;
        }

        /// <summary>Visible texels for a crush in metres.</summary>
        public static int Texels(float metres) =>
            Mathf.Clamp(Mathf.RoundToInt(metres / CrashConstants.MetresPerTile * 16f * VisualCrush), 0, MaxCrush);

        /// <summary>Hands the loose pieces over (they leave the list).</summary>
        public List<Piece> TakeLoose()
        {
            var result = new List<Piece>(loose);
            loose.Clear();
            return result;
        }

        #endregion

        #region Drawing, within a budget

        private static readonly List<VehicleDamage> waiting = new List<VehicleDamage>();
        private static int processedFrame = -1;

        /// <summary>When true the redraws are queued and spread over frames, also in Edit mode (the self-test sets it).</summary>
        public static bool QueueRedraws { get; set; }
        /// <summary>The milliseconds the slowest single redraw took (for tuning and the self-test).</summary>
        public static float SlowestRedrawMilliseconds { get; set; }

        private bool Queueing => Application.isPlaying || QueueRedraws;

        /// <summary>Asks for a redraw: now outside Play mode, else at the next frame with budget (a dent waits its gap).</summary>
        public void RequestRedraw(bool dent)
        {
            dirty = true;
            if (!Queueing) { Rebuild(); return; }
            if (dent && Application.isPlaying && Time.time < nextRedraw) { drawnLate = true; return; }
            if (queued) return;
            queued = true;
            waiting.Add(this);
        }

        /// <summary>Redraws the models waiting, oldest first, until the frame's budget is used (at least one).</summary>
        public static void ProcessQueue()
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int done = 0;
            while (waiting.Count > 0 && (done == 0 || watch.Elapsed.TotalMilliseconds < CrashConstants.RedrawBudgetMs))
            {
                VehicleDamage damage = waiting[0];
                waiting.RemoveAt(0);
                if (damage == null) continue;
                damage.queued = false;
                if (damage.dirty) damage.Rebuild();
                done++;
            }
        }

        /// <summary>How many models wait to be redrawn.</summary>
        public static int WaitingCount => waiting.Count;

        private void LateUpdate()
        {
            if (drawnLate && Time.time >= nextRedraw)
            {
                drawnLate = false;
                RequestRedraw(false);
            }
            if (Application.isPlaying && processedFrame != Time.frameCount)
            {
                processedFrame = Time.frameCount;
                ProcessQueue();
            }
        }

        /// <summary>Asks for a redraw as soon as there is budget.</summary>
        public void RebuildSoon() => RequestRedraw(false);

        /// <summary>Draws the model now if it is waiting (the crash is over).</summary>
        public void FlushNow()
        {
            FinishNow();
            waiting.Remove(this);
            queued = false;
        }

        /// <summary>Draws the model as it is now (a new mesh), and lets the pieces that came off fly.</summary>
        public void Rebuild()
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            dirty = false;
            nextRedraw = Application.isPlaying ? Time.time + 0.2f : 0f;
            if (body != null)
            {
                if (mesh == null) mesh = new Mesh { name = "Damaged", hideFlags = HideFlags.HideAndDontSave };
                VoxelMesher.Build(cells, paletteCount, mesh);
                body.sharedMesh = mesh;
            }
            float ms = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000f / System.Diagnostics.Stopwatch.Frequency;
            SlowestRedrawMilliseconds = Mathf.Max(SlowestRedrawMilliseconds, ms);
            if (due >= 0f)
            {
                LateFrames = Mathf.Max(LateFrames, (Now - due) * 60f);
                due = -1f;
            }
            Version++;
            if (TryGetComponent(out WreckPose posed)) posed.Reground();
            Drawn?.Invoke(this);
        }

        private void OnDestroy()
        {
            waiting.Remove(this);
            if (mesh == null) return;
            if (Application.isPlaying) Destroy(mesh);
            else DestroyImmediate(mesh);
        }

        #endregion
    }
}
