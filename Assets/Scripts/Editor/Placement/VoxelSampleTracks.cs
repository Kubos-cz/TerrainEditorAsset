using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Tools > Voxel Terrain > Create Sample Track Pieces: builds the first railroad pieces in
    /// <c>Assets/Prefabs/Placeables/Track</c> as plain <see cref="VoxelPlaceable"/>s of the Track category:
    /// <list type="bullet">
    /// <item><b>Track_Straight</b>: one tile long, runs across its tile along +Z. Allowed on slopes (tilts with them).</item>
    /// <item><b>Track_Long</b>: four tiles long. Starts at the near edge of the tile it is placed on and runs 3 more tiles along +Z.</item>
    /// <item><b>Track_Curve</b>: a quarter circle of radius <see cref="CurveRadius"/> tiles over 3 x 3 tiles. It enters its
    /// tile from -Z heading +Z and leaves the east (+X) edge of the tile 2 right and 2 ahead, heading +X. Four of
    /// them make a full circle 5 tiles across; straights between them stretch it into an oval.</item>
    /// <item><b>Track_Ramp</b>: four tiles like Track_Long, climbing one voxel from the near end to the far one (25 %).</item>
    /// <item><b>Track_CurveWide</b>: the same turn with radius <see cref="WideCurveRadius"/> (one tile more) over 4 x 4 tiles.
    /// Next to a Track_Curve it makes a double-track turn: put the wide curve one tile outside the small one, on the
    /// same starting row; both end on the same column, one tile apart.</item>
    /// </list>
    /// It also gives every <see cref="VoxelWorld"/> in the open scenes (in its prefab when it is a prefab instance,
    /// e.g. World.prefab) the <see cref="TrackTool"/> with the pieces (rail toolbar button, T), and removes the
    /// Track-category <see cref="VoxelObjectPlacer"/> the menu used to add.
    /// It also builds the materials of the bridges, embankments, wires and portals, and the tunnel portal prefab, in
    /// <c>Track/Structures</c>.
    /// <para>
    /// Scale: a track is 12 texels (3/4 voxel) wide with 10-texel sleepers and rails 5 texels apart, so a train
    /// built on it is about half as tall as the sample tree. Same pixel style as the decorations: 16 texels per
    /// voxel, sizes in whole texels, UVs in voxels (<c>VoxelProp_Ballast/Sleeper/Rail</c> textures).
    /// </para>
    /// <para>
    /// Rules: the pieces are tagged <see cref="TrackTag"/>, can't overlap another track and remove decorations on the
    /// tiles they cover. Their footprint (the tiles covered) is worked out from the bed: every tile the 12-texel bed
    /// reaches into by at least one texel. Straight = its tile, Long = 4 tiles ahead, Curve = 7 of its 3 x 3 tiles.
    /// Tracks also get a fine footprint (quarter tiles), which is what two tracks compare, so parallel tracks one
    /// tile apart and the concentric small and wide curves fit side by side.
    /// </para>
    /// </summary>
    public static partial class VoxelSampleTracks
    {
        public const string Folder = "Assets/Prefabs/Placeables/Track";
        public const string RailIconPath = "Assets/Textures/Icons/Icon_Rail.png";
        /// <summary>Unity tag of the track pieces. Tracks can't be laid over objects with it.</summary>
        public const string TrackTag = "Track";
        private const string IconFolder = "Assets/Textures/Icons";

        /// <summary>Radius of the curve's centreline in voxels (tiles).</summary>
        public const float CurveRadius = 2.5f;
        /// <summary>
        /// Radius of the wide curve's centreline: one tile more than <see cref="CurveRadius"/>, so the two make a
        /// concentric double-track turn (tracks one tile apart all the way round).
        /// </summary>
        public const float WideCurveRadius = CurveRadius + 1f;

        private const float Texel = 1f / VoxelSamplePlaceables.TexelsPerVoxel;

        // Cross-section, in voxels (whole texels), measured from the track's centreline and the face it sits on.
        private const float BallastHalfWidth = 6 * Texel;   // 12 texels wide
        private const float BallastHeight = 1 * Texel;
        private const float SleeperHalfLength = 5 * Texel;  // 10 texels long
        private const float SleeperWidth = 2 * Texel;
        private const float SleeperHeight = 1 * Texel;
        private const float RailInner = 2 * Texel;          // rails from 2 to 3 texels either side of the centre
        private const float RailOuter = 3 * Texel;
        private const float RailHeight = 1 * Texel;
        private const float SleeperPitch = 0.25f;           // 4 sleepers per tile
        private const float RailTopV = 0.5f;                // rail tops sample the bright rows of VoxelProp_Rail
        private const int CurveSegments = 32;
        private const int WideCurveSegments = 44; // about the same segment length as the small curve

        [MenuItem("Tools/Voxel Terrain/Create Sample Track Pieces")]
        public static void Create()
        {
            Directory.CreateDirectory(Folder + "/Materials");
            Directory.CreateDirectory(Folder + "/Meshes");
            AssetDatabase.Refresh();
            VoxelSamplePlaceables.EnsureTag(TrackTag);
            VoxelSamplePlaceables.EnsureTag(VoxelSamplePlaceables.DecorationTag);

            Material ballast = VoxelSamplePlaceables.MakeMaterial(Folder, "Ballast", "VoxelProp_Ballast", new Color(0.45f, 0.43f, 0.4f));
            Material sleeper = VoxelSamplePlaceables.MakeMaterial(Folder, "Sleeper", "VoxelProp_Sleeper", new Color(0.3f, 0.22f, 0.16f));
            Material rail = VoxelSamplePlaceables.MakeMaterial(Folder, "Rail", "VoxelProp_Rail", new Color(0.65f, 0.67f, 0.7f));

            var pieces = new[]
            {
                Save("Track_Straight", "Straight track (1 tile)", true, TrackPathKind.Straight, 1f, 1, ballast, sleeper, rail),
                Save("Track_Long", "Straight track (4 tiles)", false, TrackPathKind.Straight, 4f, 1, ballast, sleeper, rail),
                Save("Track_Curve", "Curve (3 x 3 tiles)", false, TrackPathKind.CurveRight, CurveRadius, CurveSegments, ballast, sleeper, rail),
                Save("Track_CurveWide", "Wide curve (4 x 4 tiles)", false, TrackPathKind.CurveRight, WideCurveRadius, WideCurveSegments, ballast, sleeper, rail),
                Save("Track_Ramp", "Ramp (4 tiles, 1 up)", false, TrackPathKind.Ramp, 4f, 1, ballast, sleeper, rail, rise: 1),
            };

            StructureAssets structures = SaveStructures();
            Family[] switches = SaveSwitches(ballast, sleeper, rail);
            var row = new List<VoxelPlaceable>(pieces);
            var left = new List<VoxelPlaceable>(new VoxelPlaceable[pieces.Length]);
            foreach (Family f in switches)
            {
                row.Add(f.right);
                left.Add(f.left);
            }

            AssetDatabase.SaveAssets();
            VoxelSampleTrains.ForEachWorld((go, undo) =>
            {
                SetUpTrackTool(go, row.ToArray(), left.ToArray(), undo);
                SetUpStructures(go, structures, undo);
            });
            Debug.Log($"Voxel Terrain: track pieces created in {Folder}.");
            VoxelSampleTrains.Create(); // and the stops, the engine's controller and the rail components
        }

        #region Structures

        public const string StructureFolder = Folder + "/Structures";
        public const string PortalPath = StructureFolder + "/Track_Portal.prefab";

        /// <summary>The materials of the bridges, embankments, wires and portals.</summary>
        internal struct StructureAssets
        {
            public Material steel, masonry, earth, wire, mast, masonryDark, tunnelDark;
            public GameObject portal;
        }

        private static StructureAssets SaveStructures()
        {
            Directory.CreateDirectory(StructureFolder + "/Materials");
            Directory.CreateDirectory(StructureFolder + "/Meshes");
            AssetDatabase.Refresh();

            var assets = new StructureAssets
            {
                steel = VoxelSamplePlaceables.MakeMaterial(StructureFolder, "Steel", "VoxelProp_Steel", new Color(0.35f, 0.42f, 0.48f)),
                masonry = VoxelSamplePlaceables.MakeMaterial(StructureFolder, "Masonry", "VoxelProp_Masonry", new Color(0.46f, 0.47f, 0.5f)),
                earth = VoxelSamplePlaceables.MakeMaterial(StructureFolder, "Earth", "VoxelProp_Earth", new Color(0.44f, 0.31f, 0.22f)),
                mast = VoxelSamplePlaceables.MakeMaterial(StructureFolder, "Mast", "VoxelProp_Mast", new Color(0.72f, 0.74f, 0.76f)),
                masonryDark = VoxelSamplePlaceables.MakeMaterial(StructureFolder, "MasonryDark", "VoxelProp_Masonry", new Color(0.3f, 0.3f, 0.33f)),
            };
            Tint(assets.masonryDark, new Color(0.62f, 0.62f, 0.66f));
            assets.wire = PlainMaterial("Wire", "Universal Render Pipeline/Lit", new Color32(0x34, 0x37, 0x3b, 0xff));
            assets.tunnelDark = PlainMaterial("VoxelTunnelDark", "Universal Render Pipeline/Unlit", Color.black);
            assets.portal = SavePortal(assets);
            return assets;
        }

        private static void Tint(Material material, Color color)
        {
            material.SetColor("_BaseColor", color);
            material.SetColor("_Color", color);
            EditorUtility.SetDirty(material);
        }

        private static Material PlainMaterial(string name, string shaderName, Color color)
        {
            string path = $"{StructureFolder}/Materials/{name}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(Shader.Find(shaderName) ?? Shader.Find("Standard"));
                AssetDatabase.CreateAsset(material, path);
            }
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0f);
            if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", 0f);
            Tint(material, color);
            return material;
        }

        private const int PortalHalfWidth = 8;    // texels either side of the track
        private const int PortalHeight = 32;      // the 2-voxel minimum cover
        private const int PortalOpening = 6;      // half width of the opening, and the arch's radius
        private const int PortalWall = 16;        // the straight sides of the opening

        /// <summary>Height of the portal's opening over texel column x (x .. x + 1), or 0 beside it.</summary>
        private static int OpeningHeight(int x)
        {
            float c = x + 0.5f;
            if (Mathf.Abs(c) >= PortalOpening) return 0;
            return PortalWall + Mathf.FloorToInt(Mathf.Sqrt(PortalOpening * PortalOpening - c * c) + 0.5f);
        }

        private static bool InOpening(int x, int y) => y >= 0 && y < OpeningHeight(x);

        private static bool OnArchRing(int x, int y)
        {
            if (InOpening(x, y)) return false;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if (InOpening(x + dx, y + dy)) return true;
            return false;
        }

        /// <summary>
        /// The tunnel portal (docs/TrackBuilding.md section 2.4). Pivot on the joint at track level, +Z out of the
        /// hill, the wall at z = 0: a masonry face with an arched opening, a darker arch ring and keystone, a
        /// cornice, and an unlit black quad that swallows whatever goes in.
        /// </summary>
        private static GameObject SavePortal(StructureAssets assets)
        {
            Vector3 P(float x, float y, float z) => new Vector3(x, y, z) * Texel;
            var face = new TrackMeshData();
            var trim = new TrackMeshData();
            var dark = new TrackMeshData();

            const int top = PortalHeight - 2; // the cornice is the top 2 texels
            for (int x = -PortalHalfWidth; x < PortalHalfWidth;)
            {
                int bottom = OpeningHeight(x), end = x + 1;
                while (end < PortalHalfWidth && OpeningHeight(end) == bottom) end++;
                face.Block(P(x, bottom, 0), P(end, top, 3));
                x = end;
            }
            face.Block(P(-PortalHalfWidth - 1, top, 0), P(PortalHalfWidth + 1, PortalHeight, 4));

            for (int x = -PortalHalfWidth; x < PortalHalfWidth; x++)
                for (int y = 0; y < top;)
                {
                    if (!OnArchRing(x, y)) { y++; continue; }
                    int end = y + 1;
                    while (end < top && OnArchRing(x, end)) end++;
                    trim.Block(P(x, y, 3), P(x + 1, end, 4));
                    y = end;
                }
            int crown = OpeningHeight(0);
            trim.Block(P(-1, crown, 3), P(1, crown + 3, 4.25f)); // keystone, a hair prouder than the ring

            for (int x = -PortalOpening; x < PortalOpening; x++)
            {
                float h = OpeningHeight(x);
                dark.Quad(P(x, 0, 0.5f), P(x + 1, 0, 0.5f), P(x + 1, h, 0.5f), P(x, h, 0.5f),
                          Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward,
                          Vector2.zero, Vector2.right, Vector2.one, Vector2.up);
            }

            var root = new GameObject("Track_Portal");
            Part(root.transform, "Face", SaveMesh(face, $"{StructureFolder}/Meshes/Track_Portal_Face.asset"), assets.masonry);
            Part(root.transform, "Arch", SaveMesh(trim, $"{StructureFolder}/Meshes/Track_Portal_Arch.asset"), assets.masonryDark);
            Part(root.transform, "Darkness", SaveMesh(dark, $"{StructureFolder}/Meshes/Track_Portal_Darkness.asset"), assets.tunnelDark);
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, PortalPath);
            Object.DestroyImmediate(root);
            return saved;
        }

        #endregion

        #region Track tool

        /// <summary>Gives a world the <see cref="TrackStructures"/> (bridges, embankments, portals).</summary>
        private static void SetUpStructures(GameObject go, StructureAssets assets, bool undo)
        {
            if (!go.TryGetComponent(out TrackStructures structures))
                structures = undo ? Undo.AddComponent<TrackStructures>(go) : go.AddComponent<TrackStructures>();
            var so = new SerializedObject(structures);
            so.FindProperty("steel").objectReferenceValue = assets.steel;
            so.FindProperty("masonry").objectReferenceValue = assets.masonry;
            so.FindProperty("earth").objectReferenceValue = assets.earth;
            so.FindProperty("wire").objectReferenceValue = assets.wire;
            so.FindProperty("mast").objectReferenceValue = assets.mast;
            so.FindProperty("portalPrefab").objectReferenceValue = assets.portal;
            if (undo) so.ApplyModifiedProperties();
            else so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(structures);
        }

        /// <summary>Gives a world the Track tool with the pieces, in place of the old Track placer.</summary>
        private static void SetUpTrackTool(GameObject go, VoxelPlaceable[] pieces, VoxelPlaceable[] leftPieces, bool undo)
        {
            foreach (VoxelObjectPlacer placer in go.GetComponents<VoxelObjectPlacer>())
            {
                if (placer.Category != VoxelPlaceableCategory.Track) continue;
                if (undo) Undo.DestroyObjectImmediate(placer);
                else Object.DestroyImmediate(placer);
            }

            if (!go.TryGetComponent(out TrackTool tool))
                tool = undo ? Undo.AddComponent<TrackTool>(go) : go.AddComponent<TrackTool>();
            var so = new SerializedObject(tool);
            SerializedProperty list = so.FindProperty("pieces");
            list.arraySize = pieces.Length;
            for (int i = 0; i < pieces.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = pieces[i];
            SerializedProperty left = so.FindProperty("leftPieces");
            left.arraySize = leftPieces.Length;
            for (int i = 0; i < leftPieces.Length; i++) left.GetArrayElementAtIndex(i).objectReferenceValue = leftPieces[i];
            so.FindProperty("toolbarIcon").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Sprite>(RailIconPath);
            so.FindProperty("snapIcon").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<Sprite>($"{IconFolder}/Icon_Snap.png") ??
                AssetDatabase.LoadAssetAtPath<Sprite>(RailIconPath);
            so.FindProperty("electricIcon").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<Sprite>($"{IconFolder}/Icon_Electric.png");
            so.FindProperty("overlayShader").objectReferenceValue = Shader.Find(TrackOverlay.ShaderName);
            if (undo) so.ApplyModifiedProperties();
            else so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(tool);
        }

        #endregion

        #region Prefabs

        private static VoxelPlaceable Save(string name, string displayName, bool allowSlopes, TrackPathKind kind, float size,
                                          int segments, Material ballast, Material sleeper, Material rail, int rise = 0)
        {
            ITrackPath path = TrackPaths.Create(kind, size, rise);
            var ballastMesh = new TrackMeshData();
            TrackMeshBuilder.Sweep(ballastMesh, path, segments, -BallastHalfWidth, BallastHalfWidth, 0f, BallastHeight, 0f);

            var sleeperMesh = new TrackMeshData();
            int count = Mathf.Max(1, Mathf.RoundToInt(path.Length / SleeperPitch));
            float pitch = path.Length / count; // half a pitch at each end, so pieces join with even spacing
            var sleeperSize = new Vector3(2f * SleeperHalfLength, SleeperHeight, SleeperWidth);
            for (int i = 0; i < count; i++)
            {
                path.Sample(pitch * (i + 0.5f), out Vector3 pos, out Vector3 fwd);
                sleeperMesh.Box(pos + Vector3.up * (BallastHeight + SleeperHeight * 0.5f), Quaternion.LookRotation(fwd, Vector3.up), sleeperSize);
            }

            var railMesh = new TrackMeshData();
            float railBottom = BallastHeight + SleeperHeight;
            TrackMeshBuilder.Sweep(railMesh, path, segments, -RailOuter, -RailInner, railBottom, railBottom + RailHeight, RailTopV);
            TrackMeshBuilder.Sweep(railMesh, path, segments, RailInner, RailOuter, railBottom, railBottom + RailHeight, RailTopV);

            var root = new GameObject(name);
            root.tag = TrackTag;
            var placeable = root.AddComponent<VoxelPlaceable>();
            placeable.DisplayName = displayName;
            placeable.Category = VoxelPlaceableCategory.Track;
            placeable.Icon = AssetDatabase.LoadAssetAtPath<Sprite>($"{IconFolder}/Icon_{name}.png");
            placeable.Slots = VoxelSlotMask.Center;
            placeable.AllowSlopes = allowSlopes;
            placeable.AlignToSurface = true;
            placeable.Water = VoxelWaterRule.LandOnly;
            placeable.Footprint = ComputeFootprint(path);
            placeable.FineFootprint = ComputeFineFootprint(path);
            placeable.BlockedByTags = new[] { TrackTag };                              // no track over track
            placeable.ClearsTags = new[] { VoxelSamplePlaceables.DecorationTag };      // trees make way
            AddTrackPiece(root, path, kind, size, rise);

            Part(root.transform, "Ballast", SaveMesh(ballastMesh, $"{Folder}/Meshes/{name}_Ballast.asset"), ballast);
            Part(root.transform, "Sleepers", SaveMesh(sleeperMesh, $"{Folder}/Meshes/{name}_Sleepers.asset"), sleeper);
            Part(root.transform, "Rails", SaveMesh(railMesh, $"{Folder}/Meshes/{name}_Rails.asset"), rail);

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, $"{Folder}/{name}.prefab");
            Object.DestroyImmediate(root);
            return saved.GetComponent<VoxelPlaceable>();
        }

        /// <summary>
        /// The connection data: end 0 where the path starts (the near edge of the pivot tile), end 1 where it ends,
        /// rounded to the half-tile point on the edge and the axis it leaves along.
        /// </summary>
        private static void AddTrackPiece(GameObject root, ITrackPath path, TrackPathKind kind, float size, int rise)
        {
            path.Sample(path.Length, out Vector3 pos, out Vector3 fwd);
            var ends = new[]
            {
                new TrackEnd { point = new Vector2(0f, -0.5f), outward = new Vector2Int(0, -1) },
                new TrackEnd
                {
                    point = new Vector2(Mathf.Round(pos.x * 2f) * 0.5f, Mathf.Round(pos.z * 2f) * 0.5f),
                    outward = new Vector2Int(Mathf.RoundToInt(fwd.x), Mathf.RoundToInt(fwd.z)),
                    rise = rise,
                },
            };
            var routes = new[] { TrackRoute.Plain(0, 1, kind, size) };
            routes[0].speedLimit = SpeedLimit(routes[0]);
            root.AddComponent<TrackPiece>().Set(ends, routes);
        }

        /// <summary>
        /// The speed limit of a route (docs/RailNetwork.md section 11), tiles per second: 2.0 on the small curve, 2.5
        /// on the wide one, 1.5 on the diverging route of a switch, junction or crossover, none elsewhere.
        /// </summary>
        internal static float SpeedLimit(TrackRoute route)
        {
            if (route.Points == 1) return 1.5f;
            if (route.kind == TrackPathKind.CurveRight || route.kind == TrackPathKind.CurveLeft)
                return route.size <= CurveRadius + 0.01f ? 2f : 2.5f;
            return 0f;
        }

        /// <summary>
        /// The tiles the bed covers, as offsets from the pivot tile (without (0, 0), which is always covered).
        /// The bed (centreline +-6 texels) is sampled on a fine grid; a tile counts when some point of the bed lies
        /// at least <see cref="FootprintMinDepth"/> inside it, so a bed that only grazes a tile's corner or edge
        /// doesn't claim it. Tile (i, j) spans i - 0.5 .. i + 0.5 across and j - 0.5 .. j + 0.5 ahead.
        /// </summary>
        internal static List<Vector2Int> ComputeFootprint(params ITrackPath[] paths)
        {
            List<Vector2Int> cells = BedCells(paths, 1, 0.5f);
            cells.Remove(Vector2Int.zero);
            return cells;
        }

        /// <summary>
        /// The quarter-tile cells the bed covers (<see cref="VoxelPlaceable.FineFootprint"/>), counted from the pivot
        /// tile's centre: cell (i, j) spans i/4 .. (i+1)/4 across and j/4 .. (j+1)/4 ahead. Same 1-texel rule as the
        /// tiles. Tracks then block each other only where these cells meet, not whenever they share a tile: the
        /// 4-texel gap between two tracks one tile apart (and between the beds of the two concentric curves) is
        /// wider than what two beds can reach into one 4-texel cell, so close tracks never clash by accident.
        /// </summary>
        internal static List<Vector2Int> ComputeFineFootprint(params ITrackPath[] paths) =>
            BedCells(paths, VoxelPlaceable.FineCellsPerTile, 0f);

        /// <summary>
        /// The <see cref="TrackRoute.conflicts"/> masks of a piece's routes: two routes conflict when their fine
        /// footprints share a cell (docs/RailNetwork.md section 3.3).
        /// </summary>
        internal static void ComputeConflicts(TrackRoute[] routes, TrackEnd[] ends)
        {
            var cells = new HashSet<Vector2Int>[routes.Length];
            for (int i = 0; i < routes.Length; i++)
                cells[i] = new HashSet<Vector2Int>(ComputeFineFootprint(TrackPiece.CreatePath(routes[i], ends)));
            for (int i = 0; i < routes.Length; i++)
            {
                routes[i].conflicts = 0;
                for (int j = 0; j < routes.Length; j++)
                    if (j != i && cells[i].Overlaps(cells[j])) routes[i].conflicts |= 1 << j;
            }
        }

        /// <summary>
        /// Samples the bed (centreline +-6 texels) on a 1/64 voxel grid and returns the cells of a grid with
        /// <paramref name="cellsPerTile"/> cells per voxel (cell = floor(p * cellsPerTile + shift)) that some bed point
        /// lies at least <see cref="FootprintMinDepth"/> inside, sorted by row then column.
        /// </summary>
        private static List<Vector2Int> BedCells(ITrackPath[] paths, int cellsPerTile, float shift)
        {
            const float step = 1f / 64f;
            var depth = new Dictionary<Vector2Int, float>();
            foreach (ITrackPath path in paths)
            {
            int along = Mathf.Max(1, Mathf.CeilToInt(path.Length / step));
            int across = Mathf.CeilToInt(2f * BallastHalfWidth / step);
            for (int i = 0; i < along; i++)
            {
                path.Sample(path.Length * (i + 0.5f) / along, out Vector3 pos, out Vector3 fwd);
                Vector3 right = Vector3.Cross(Vector3.up, fwd);
                for (int j = 0; j < across; j++)
                {
                    Vector3 p = pos + right * (-BallastHalfWidth + 2f * BallastHalfWidth * (j + 0.5f) / across);
                    float gx = p.x * cellsPerTile + shift, gz = p.z * cellsPerTile + shift;
                    var cell = new Vector2Int(Mathf.FloorToInt(gx), Mathf.FloorToInt(gz));
                    float d = Mathf.Min(Mathf.Min(gx - cell.x, cell.x + 1 - gx), Mathf.Min(gz - cell.y, cell.y + 1 - gz)) / cellsPerTile;
                    if (!depth.TryGetValue(cell, out float best) || d > best) depth[cell] = d;
                }
            }
            }

            var cells = new List<Vector2Int>();
            foreach (var kv in depth)
                if (kv.Value >= FootprintMinDepth) cells.Add(kv.Key);
            cells.Sort((a, b) => a.y != b.y ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x));
            return cells;
        }

        /// <summary>How far (in voxels) the bed must reach into a cell (tile or quarter tile) for it to count: 1 texel.</summary>
        private const float FootprintMinDepth = Texel;

        private static void Part(Transform parent, string name, Mesh mesh, Material mat)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }

        #endregion

        #region Mesh assets

        /// <summary>Saves as a mesh asset, updating it in place if it exists (prefabs keep their reference).</summary>
        private static Mesh SaveMesh(TrackMeshData data, string path)
        {
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool isNew = mesh == null;
            if (isNew) mesh = new Mesh();
            TrackMeshBuilder.Fill(mesh, data);
            mesh.name = Path.GetFileNameWithoutExtension(path);
            if (isNew) AssetDatabase.CreateAsset(mesh, path);
            else EditorUtility.SetDirty(mesh);
            return mesh;
        }

        #endregion
    }
}
