using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>What a tile under a track piece is, from its ground and the piece's level.</summary>
    public enum TrackTileClass
    {
        /// <summary>Flat dry ground at the track's level: ordinary track (the only tiles a stop counts).</summary>
        Ground,
        /// <summary>The track is at or above the ground: an embankment or a bridge.</summary>
        Raised,
        /// <summary>At least <see cref="TrackPlacement.Cover"/> voxels of ground above the track.</summary>
        Tunnel,
        /// <summary>Ground a little too high: dug flat to the track when the piece is laid.</summary>
        Cut,
        /// <summary>The piece can't go here.</summary>
        Blocked,
    }

    /// <summary>One footprint tile of a track piece.</summary>
    public struct TrackTile
    {
        /// <summary>World column (occupancy space).</summary>
        public Vector2Int column;
        public TrackTileClass type;
        /// <summary>Lowest and highest deck height over the tile, in voxels.</summary>
        public float low, high;
        /// <summary>The ground's lowest and highest corner.</summary>
        public int min, max;
        /// <summary>The water level, 0 when the column is dry.</summary>
        public int water;
        /// <summary>The height a Cut tile is dug down to.</summary>
        public int CutTo => Mathf.FloorToInt(low + 0.001f);
    }

    /// <summary>
    /// The tile classes and the terrain rules of track pieces (docs/TrackBuilding.md sections 2.2 and 2.3). The
    /// rules about other objects are in <see cref="VoxelTerrain.CanPlaceTrack(VoxelPlaceable,int,int,int,int,out string)"/>.
    /// </summary>
    public static class TrackPlacement
    {
        /// <summary>Voxels of ground above a tunnel, and between two tracks that cross.</summary>
        public const int Cover = 2;
        /// <summary>Tallest bridge pier, in voxels.</summary>
        public const int MaxPierHeight = 16;
        private const float Epsilon = 0.001f;

        /// <summary>Ground that is about to change: one world column with new corners and water level.</summary>
        public struct GroundChange
        {
            public Vector2Int column;
            public int[] corners;
            public int water;
        }

        private static readonly List<Vector2Int> localCells = new List<Vector2Int>();
        private static readonly List<Vector2Int> tunnelCells = new List<Vector2Int>();

        /// <summary>The lowest and highest level a piece reaches when its pivot is at <paramref name="level"/>.</summary>
        public static void LevelRange(VoxelPlaceable prefab, int level, out int min, out int max)
        {
            min = max = level;
            if (prefab == null || !prefab.TryGetComponent(out TrackPiece piece) || piece.Ends.Count == 0) return;
            int low = piece.Ends[0].rise, high = low;
            foreach (TrackEnd end in piece.Ends)
            {
                low = Mathf.Min(low, end.rise);
                high = Mathf.Max(high, end.rise);
            }
            min = level + low;
            max = level + high;
        }

        /// <summary>Whether two tracks are too close in height to pass over each other.</summary>
        public static bool LevelsMeet(VoxelPlaceable a, int levelA, VoxelPlaceable b, int levelB)
        {
            LevelRange(a, levelA, out int aMin, out int aMax);
            LevelRange(b, levelB, out int bMin, out int bMax);
            return aMin < bMax + Cover && bMin < aMax + Cover;
        }

        /// <summary>
        /// The lowest and highest deck height, above the piece's level, over the footprint tile at
        /// <paramref name="cell"/> (offset from the pivot tile at rotation 0). Only ramps differ between tiles:
        /// they are straight along +Z, so tile j spans distances j .. j + 1 along the path.
        /// </summary>
        private static void DeckSpan(TrackPiece piece, Vector2Int cell, out float low, out float high)
        {
            // Pieces with several routes are flat (they go on the ground only), so route 0 tells it all.
            if (piece == null || piece.Routes.Count == 0)
            {
                low = high = 0f;
                return;
            }
            TrackRoute route = piece.Routes[0];
            int from = piece.Ends[route.from].rise, to = piece.Ends[route.to].rise;
            if (from == to)
            {
                low = high = from;
                return;
            }
            float length = Mathf.Max(route.size, Epsilon);
            float a = Mathf.Lerp(from, to, cell.y / length), b = Mathf.Lerp(from, to, (cell.y + 1) / length);
            low = Mathf.Min(a, b);
            high = Mathf.Max(a, b);
        }

        /// <summary>The footprint tiles of a piece on pivot tile (x, z), with their deck heights (not classified).</summary>
        private static void Tiles(VoxelTerrain terrain, VoxelPlaceable prefab, int x, int z, int rotation, int level,
                                  List<TrackTile> result)
        {
            result.Clear();
            var piece = prefab.GetComponent<TrackPiece>();
            Vector2Int origin = terrain.ColumnOrigin + new Vector2Int(x, z);
            prefab.GetFootprintCells(0, localCells);
            foreach (Vector2Int cell in localCells)
            {
                DeckSpan(piece, cell, out float low, out float high);
                result.Add(new TrackTile
                {
                    column = origin + VoxelPlaceable.RotateCell(cell, rotation),
                    low = level + low,
                    high = level + high,
                });
            }
        }

        /// <summary>The class of a tile over ground with these heights and water.</summary>
        public static TrackTileClass Classify(int min, int max, int water, bool flatPiece, float low, float high,
                                              bool autoCut)
        {
            if (min >= high + Cover - Epsilon) return TrackTileClass.Tunnel; // water on the hill doesn't matter
            if (water > 0 && water > low + Epsilon) return TrackTileClass.Blocked; // below the water
            if (flatPiece && water == 0 && min == max && Mathf.Abs(max - low) < Epsilon) return TrackTileClass.Ground;
            if (max <= low + Epsilon) return TrackTileClass.Raised;
            return autoCut ? TrackTileClass.Cut : TrackTileClass.Blocked;
        }

        /// <summary>
        /// Classifies the tiles of a piece laid on tile (x, z) of <paramref name="terrain"/> and applies the terrain
        /// rules: on the map, nothing blocked, all tunnel or none, no bridge too high. All tiles are written into
        /// <paramref name="result"/> (also when it fails, for the preview). With <paramref name="change"/> one column
        /// is judged as it would be after an edit.
        /// </summary>
        public static bool Evaluate(VoxelTerrain terrain, VoxelPlaceable prefab, int x, int z, int rotation, int level,
                                    bool autoCut, List<TrackTile> result, out string reason,
                                    GroundChange? change = null)
        {
            reason = null;
            result.Clear();
            if (terrain == null || !VoxelTerrain.IsTrack(prefab)) { reason = "Not a track piece"; return false; }
            Tiles(terrain, prefab, x, z, rotation, level, result);
            LevelRange(prefab, level, out int lowest, out int highest);
            bool flat = lowest == highest;

            bool offMap = false, underWater = false, ground = false, tooHigh = false, offGround = false;
            int tunnel = 0;
            for (int i = 0; i < result.Count; i++)
            {
                TrackTile tile = result[i];
                VoxelTerrain owner = terrain.ResolveColumn(tile.column, out int lx, out int lz);
                if (owner == null)
                {
                    offMap = true;
                    tile.type = TrackTileClass.Blocked;
                    result[i] = tile;
                    continue;
                }
                if (change.HasValue && change.Value.column == tile.column)
                {
                    int[] c = change.Value.corners;
                    tile.min = Mathf.Min(Mathf.Min(c[0], c[1]), Mathf.Min(c[2], c[3]));
                    tile.max = Mathf.Max(Mathf.Max(c[0], c[1]), Mathf.Max(c[2], c[3]));
                    tile.water = change.Value.water > tile.min ? change.Value.water : 0;
                }
                else
                {
                    tile.min = owner.GetMinHeight(lx, lz);
                    tile.max = owner.GetHeight(lx, lz);
                    tile.water = owner.HasWater(lx, lz) ? owner.GetWater(lx, lz) : 0;
                }
                tile.type = Classify(tile.min, tile.max, tile.water, flat, tile.low, tile.high, autoCut);
                result[i] = tile;

                if (tile.type == TrackTileClass.Tunnel) tunnel++;
                if (tile.type != TrackTileClass.Ground && tile.type != TrackTileClass.Cut) offGround = true;
                if (tile.type == TrackTileClass.Blocked)
                {
                    if (tile.water > 0 && tile.water > tile.low + Epsilon) underWater = true;
                    else ground = true;
                }
                if (tile.type == TrackTileClass.Raised && tile.low - tile.min > MaxPierHeight + Epsilon) tooHigh = true;
            }

            if (offMap) reason = "Off the map";
            else if (underWater) reason = "Below the water";
            else if (ground) reason = "Ground in the way";
            else if (offGround && IsSwitch(prefab)) reason = "Switches go on the ground";
            else if (tunnel > 0 && tunnel < result.Count) reason = "Tunnel must start at a piece end";
            else if (tooHigh) reason = "Too high for a bridge";
            return reason == null;
        }

        /// <summary>
        /// Whether a piece has points or more than one route (a switch, junction, crossing or crossover): those go
        /// only on Ground and Cut tiles (docs/RailNetwork.md section 2).
        /// </summary>
        public static bool IsSwitch(VoxelPlaceable prefab) =>
            prefab != null && prefab.TryGetComponent(out TrackPiece piece) && (piece.HasPoints || piece.Routes.Count > 1);

        private static readonly List<TrackTile> editTiles = new List<TrackTile>();

        /// <summary>
        /// Whether a change to one column's ground would break a track over it: a piece that fits now would no
        /// longer pass the rules (without digging). Returns "Track in the way", or null when the change is fine.
        /// </summary>
        internal static string CheckGroundChange(VoxelTerrain block, GroundChange change)
        {
            var covering = block.Occupancy.At(change.column);
            for (int i = 0; i < covering.Count; i++)
            {
                VoxelOccupancy.Entry e = covering[i];
                VoxelTerrain.PlacedObject p = e.placed;
                if (p.instance == null || !p.hasLevel || !VoxelTerrain.IsTrack(p.prefab)) continue;
                if (!Evaluate(e.terrain, p.prefab, p.x, p.z, p.rotation, p.level, false, editTiles, out _))
                    continue; // already broken (e.g. changed by a script): don't lock the ground for good
                if (!Evaluate(e.terrain, p.prefab, p.x, p.z, p.rotation, p.level, false, editTiles, out _, change))
                    return "Track in the way";
            }
            return null;
        }

        /// <summary>Whether a placed track piece is a tunnel: every tile has the full cover over it.</summary>
        internal static bool IsTunnel(VoxelTerrain block, VoxelTerrain.PlacedObject p)
        {
            if (block == null || p == null || !p.hasLevel || !VoxelTerrain.IsTrack(p.prefab)) return false;
            var piece = p.prefab.GetComponent<TrackPiece>();
            Vector2Int origin = block.ColumnOrigin + new Vector2Int(p.x, p.z);
            // Its own buffer: this is called while the shared one is in use (and often, so it doesn't allocate).
            p.prefab.GetFootprintCells(0, tunnelCells);
            foreach (Vector2Int cell in tunnelCells)
            {
                DeckSpan(piece, cell, out _, out float high);
                VoxelTerrain owner = block.ResolveColumn(origin + VoxelPlaceable.RotateCell(cell, p.rotation),
                                                         out int lx, out int lz);
                if (owner == null || owner.GetMinHeight(lx, lz) < p.level + high + Cover - Epsilon) return false;
            }
            return true;
        }
    }
}
