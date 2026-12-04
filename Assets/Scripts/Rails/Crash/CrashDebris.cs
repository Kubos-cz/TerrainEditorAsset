using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// What a crash knocks off a vehicle (docs/CrashCrumple.md section 4): pieces of one to four 1/16-tile cubes in the
    /// vehicle's colours, drawn as one mesh, flying, tumbling and bouncing on the heightmap (a lookup, no colliders) until
    /// they rest. A single cube is a piece of one cell.
    /// </summary>
    [AddComponentMenu("")]
    public class CrashDebris : MonoBehaviour
    {
        /// <summary>Cells (cubes) one vehicle's debris may hold.</summary>
        public const int MaxCubes = 400;
        public const float RestSeconds = 6f;
        /// <summary>Logs every piece that is added (the crash lab's switch).</summary>
        public static bool LogPieces;
        private const float RestSpeed = 0.05f;
        private const float RestSpin = 0.6f;
        private static readonly Vector3[] axes = { Vector3.right, Vector3.up, Vector3.forward };

        /// <summary>How a piece flies and lands.</summary>
        public struct Motion
        {
            public Vector3 Velocity, Spin;
            /// <summary>Per second, on the horizontal speed in the air.</summary>
            public float Drag;
            /// <summary>Of the vertical speed at a bounce (negative).</summary>
            public float Bounce;
            /// <summary>What is left of the horizontal speed after a touch of the ground.</summary>
            public float Friction;
        }

        private struct Piece
        {
            public Vector3 Position, Velocity, Spin;
            public Quaternion Rotation;
            public float Drag, Bounce, Friction;
            public int First, Count; // its cells in the cell list
            public float LowestOffset; // the lowest cell centre, below the piece's centre (resting, axis-aligned)
            public float Age; // seconds since it came off
            public bool Resting;
            public bool JustRested; // moved to its final place this step: drawn once more
        }

        private struct Cell
        {
            public Vector3 Offset; // from the piece's centre, in its own frame
            public int Colour;
        }

        private readonly List<Piece> pieces = new List<Piece>();
        private readonly List<Cell> cellList = new List<Cell>();
        private VoxelWorld world;
        private Mesh mesh;
        private int paletteCount;
        private float age;
        private bool moving;

        /// <summary>Cubes it holds.</summary>
        public int Count => cellList.Count;
        /// <summary>Pieces it holds (a piece has one to four cubes).</summary>
        public int PieceCount => pieces.Count;
        /// <summary>Whether any piece still moves.</summary>
        public bool Moving => moving;

        /// <summary>Every cube's centre (world), flying or resting.</summary>
        public IEnumerable<Vector3> Positions
        {
            get
            {
                foreach (Piece p in pieces)
                    for (int i = 0; i < p.Count; i++) yield return p.Position + p.Rotation * cellList[p.First + i].Offset;
            }
        }

        /// <summary>Every piece's centre.</summary>
        public IEnumerable<Vector3> PiecePositions
        {
            get
            {
                foreach (Piece p in pieces) yield return p.Position;
            }
        }

        /// <summary>Resting cubes: their centre, for the self-test.</summary>
        public IEnumerable<Vector3> RestingPositions
        {
            get
            {
                foreach (Piece p in pieces)
                    if (p.Resting)
                        for (int i = 0; i < p.Count; i++) yield return p.Position + p.Rotation * cellList[p.First + i].Offset;
            }
        }

        /// <summary>Resting pieces: how many cells each has, and how far its rotation is from the one it started with.</summary>
        public IEnumerable<(int cells, float turned)> RestingPieces(Quaternion start)
        {
            foreach (Piece p in pieces)
                if (p.Resting) yield return (p.Count, Quaternion.Angle(p.Rotation, start));
        }

        /// <summary>One cube knocked off a vehicle: where it was (world), how it flies off, its palette index.</summary>
        public bool Add(Vector3 position, Vector3 velocity, int colour)
        {
            return AddPiece(position, Quaternion.identity, new[] { Vector3.zero }, new[] { colour },
                            new Motion { Velocity = velocity, Drag = 1.5f, Bounce = -0.3f, Friction = 0.6f });
        }

        /// <summary>
        /// A piece of cubes knocked off a vehicle: its centre and orientation (world), where each cube is from the centre in
        /// the piece's own frame (world units), the palette index of each, and how it moves. False if it doesn't fit.
        /// </summary>
        public bool AddPiece(Vector3 position, Quaternion rotation, Vector3[] offsets, int[] colours, Motion motion)
        {
            if (cellList.Count + offsets.Length > MaxCubes) return false;
            float lowest = 0f;
            var piece = new Piece
            {
                Position = position, Rotation = rotation, Velocity = motion.Velocity, Spin = motion.Spin, Drag = motion.Drag,
                Bounce = motion.Bounce, Friction = motion.Friction, First = cellList.Count, Count = offsets.Length,
            };
            for (int i = 0; i < offsets.Length; i++)
            {
                cellList.Add(new Cell { Offset = offsets[i], Colour = colours[i] });
                lowest = Mathf.Min(lowest, offsets[i].y);
            }
            piece.LowestOffset = lowest;
            if (LogPieces) Debug.Log($"[CrashDebris] piece of {offsets.Length} at {position}, velocity {motion.Velocity}, spin {motion.Spin}");
            pieces.Add(piece);
            moving = true;
            return true;
        }

        public void Setup(VoxelWorld owner, Material material, int palette)
        {
            world = owner;
            paletteCount = palette;
            var filter = gameObject.GetComponent<MeshFilter>();
            if (filter == null) filter = gameObject.AddComponent<MeshFilter>();
            var renderer = gameObject.GetComponent<MeshRenderer>();
            if (renderer == null) renderer = gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            mesh = new Mesh { name = "Debris", hideFlags = HideFlags.HideAndDontSave };
            filter.sharedMesh = mesh;
        }

        private void OnDestroy()
        {
            if (mesh == null) return;
            if (Application.isPlaying) Destroy(mesh);
            else DestroyImmediate(mesh);
        }

        private void Update()
        {
            if (moving) Step(Time.deltaTime);
        }

        /// <summary>The nearest orientation with every axis along a world axis (a piece lies flat when it rests).</summary>
        private static Quaternion Snapped(Quaternion q)
        {
            Vector3 x = Snap(q * Vector3.right), y = Snap(q * Vector3.up);
            if (Mathf.Abs(Vector3.Dot(x, y)) > 0.5f) y = Snap(Vector3.Cross(q * Vector3.forward, x));
            Vector3 z = Vector3.Cross(x, y);
            return Quaternion.LookRotation(z, y);
        }

        private static Vector3 Snap(Vector3 v)
        {
            float ax = Mathf.Abs(v.x), ay = Mathf.Abs(v.y), az = Mathf.Abs(v.z);
            if (ax >= ay && ax >= az) return new Vector3(Mathf.Sign(v.x), 0f, 0f);
            return ay >= az ? new Vector3(0f, Mathf.Sign(v.y), 0f) : new Vector3(0f, 0f, Mathf.Sign(v.z));
        }

        /// <summary>The lowest point of a piece's cubes below its centre, at its orientation (cube centres less half a cube).</summary>
        private float LowestBelow(Piece p, float half)
        {
            float lowest = float.MaxValue;
            for (int i = 0; i < p.Count; i++)
            {
                Vector3 o = p.Rotation * cellList[p.First + i].Offset;
                // A cube turned any way reaches at most this far below its centre.
                Vector3 up = p.Rotation * Vector3.up, right = p.Rotation * Vector3.right, fwd = p.Rotation * Vector3.forward;
                float reach = half * (Mathf.Abs(up.y) + Mathf.Abs(right.y) + Mathf.Abs(fwd.y));
                lowest = Mathf.Min(lowest, o.y - reach);
            }
            return lowest;
        }

        /// <summary>Advances every flying piece by <paramref name="dt"/> and redraws.</summary>
        public void Step(float dt)
        {
            if (!moving) return;
            age += dt;
            float half = VoxelMesher.Texel * 0.5f;
            bool any = false;
            for (int i = 0; i < pieces.Count; i++)
            {
                Piece p = pieces[i];
                p.JustRested = false;
                if (p.Resting) { pieces[i] = p; continue; }
                p.Age += dt;
                p.Velocity.y -= CrashConstants.WreckGravity * dt;
                // Small pieces slow down in the air: they come to rest near where they broke off.
                float drag = Mathf.Max(0f, 1f - p.Drag * dt);
                p.Velocity.x *= drag;
                p.Velocity.z *= drag;
                p.Position += p.Velocity * dt;
                float spin = p.Spin.magnitude;
                if (spin > 1e-3f) p.Rotation = Quaternion.AngleAxis(spin * Mathf.Rad2Deg * dt, p.Spin / spin) * p.Rotation;
                if (world != null && WreckPose.TryGround(world, p.Position, out float ground))
                {
                    float below = LowestBelow(p, half);
                    float floor = ground - below; // the lowest the centre may be
                    if (p.Position.y < floor)
                    {
                        p.Position.y = floor;
                        p.Velocity.y *= p.Bounce;
                        p.Velocity.x *= p.Friction;
                        p.Velocity.z *= p.Friction;
                        p.Spin *= 0.6f;
                        if (p.Velocity.magnitude < RestSpeed && p.Spin.magnitude < RestSpin) Rest(ref p, ground, half);
                    }
                }
                // Time up: put down on the ground under it (never left in the air, docs/CrashV2.md V2); stuck in a hole or off
                // the map, it stays where it is.
                if (p.Age > RestSeconds && !p.Resting && world != null && WreckPose.TryGround(world, p.Position, out float under) &&
                    p.Position.y >= under - LowestBelow(p, half) - 1e-4f)
                    Rest(ref p, under, half);
                if (p.Age > RestSeconds && !p.Resting)
                {
                    p.Velocity = Vector3.zero;
                    p.Spin = Vector3.zero;
                    p.Resting = true;
                    p.JustRested = true;
                }
                if (!p.Resting) any = true;
                pieces[i] = p;
            }
            moving = any;
            Redraw();
        }

        /// <summary>Lies the piece flat on the ground.</summary>
        private void Rest(ref Piece p, float ground, float half)
        {
            p.Velocity = Vector3.zero;
            p.Spin = Vector3.zero;
            if (p.Count > 1 || Quaternion.Angle(p.Rotation, Quaternion.identity) > 0.01f) p.Rotation = Snapped(p.Rotation);
            p.Position.y = ground - LowestBelow(p, half);
            p.Resting = true;
            p.JustRested = true;
        }

        // The mesh's fixed parts (triangles, normals, colours) are built when the cube count changes; a redraw only
        // moves the corners of the cubes that moved.
        private Vector3[] vertices;
        private int builtCount = -1;
        private static readonly Vector3[] CubeCorners = MakeCorners();
        private static readonly Vector3[] CubeNormals = MakeNormals();

        private static Vector3[] MakeCorners()
        {
            float h = VoxelMesher.Texel * 0.5f;
            var corners = new Vector3[24];
            int n = 0;
            for (int a = 0; a < 3; a++)
            for (int sign = -1; sign <= 1; sign += 2)
            {
                Vector3 normal = axes[a] * sign, u = axes[(a + 1) % 3], v = axes[(a + 2) % 3];
                Vector3 centre = normal * h;
                corners[n++] = centre - u * h - v * h; corners[n++] = centre - u * h + v * h;
                corners[n++] = centre + u * h + v * h; corners[n++] = centre + u * h - v * h;
            }
            return corners;
        }

        private static Vector3[] MakeNormals()
        {
            var normals = new Vector3[24];
            int n = 0;
            for (int a = 0; a < 3; a++)
            for (int sign = -1; sign <= 1; sign += 2)
                for (int i = 0; i < 4; i++) normals[n++] = axes[a] * sign;
            return normals;
        }

        private void BuildTopology()
        {
            builtCount = cellList.Count;
            int height = Mathf.Max(1, (paletteCount + VoxelMesher.PaletteWidth - 1) / VoxelMesher.PaletteWidth);
            vertices = new Vector3[cellList.Count * 24];
            var normals = new List<Vector3>(cellList.Count * 24);
            var uvs = new List<Vector2>(cellList.Count * 24);
            var tris = new List<int>(cellList.Count * 36);
            for (int c = 0; c < cellList.Count; c++)
            {
                int k = cellList[c].Colour;
                var uv = new Vector2((k % VoxelMesher.PaletteWidth + 0.5f) / VoxelMesher.PaletteWidth,
                                     (k / VoxelMesher.PaletteWidth + 0.5f) / height);
                for (int face = 0; face < 6; face++)
                {
                    int start = c * 24 + face * 4;
                    Vector3 n = CubeNormals[face * 4];
                    for (int i = 0; i < 4; i++) { normals.Add(n); uvs.Add(uv); }
                    bool flip = Vector3.Dot(Vector3.Cross(CubeCorners[face * 4 + 1] - CubeCorners[face * 4],
                                                          CubeCorners[face * 4 + 2] - CubeCorners[face * 4]), n) < 0f;
                    if (!flip) { tris.Add(start); tris.Add(start + 1); tris.Add(start + 2); tris.Add(start); tris.Add(start + 2); tris.Add(start + 3); }
                    else { tris.Add(start); tris.Add(start + 2); tris.Add(start + 1); tris.Add(start); tris.Add(start + 3); tris.Add(start + 2); }
                }
            }
            for (int i = 0; i < pieces.Count; i++) Place(pieces[i]);
            mesh.Clear();
            mesh.indexFormat = vertices.Length > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
        }

        private void Place(Piece p)
        {
            for (int c = 0; c < p.Count; c++)
            {
                int start = (p.First + c) * 24;
                Vector3 at = p.Position + p.Rotation * cellList[p.First + c].Offset;
                for (int i = 0; i < 24; i++) vertices[start + i] = at + p.Rotation * CubeCorners[i];
            }
        }

        private void Redraw()
        {
            if (mesh == null) return;
            if (builtCount != cellList.Count)
            {
                BuildTopology();
            }
            else
            {
                for (int i = 0; i < pieces.Count; i++)
                    if (!pieces[i].Resting || pieces[i].JustRested) Place(pieces[i]);
                mesh.SetVertices(vertices);
            }
            // Bounds from the pieces' extremes (RecalculateBounds would go through every vertex).
            Vector3 low = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), high = -low;
            foreach (Piece p in pieces)
            {
                low = Vector3.Min(low, p.Position);
                high = Vector3.Max(high, p.Position);
            }
            if (pieces.Count > 0) mesh.bounds = new Bounds((low + high) * 0.5f, high - low + Vector3.one * VoxelMesher.Texel * 5f);
        }
    }
}
