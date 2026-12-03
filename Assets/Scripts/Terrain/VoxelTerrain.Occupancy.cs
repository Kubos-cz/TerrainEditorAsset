using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Footprints and tag rules of placed objects (no physics). Every placed object covers its own tile plus the
    /// tiles of its <see cref="VoxelPlaceable.Footprint"/>, turned with it. A <see cref="VoxelOccupancy"/> map says
    /// which objects cover which column, so <see cref="CanPlace(VoxelPlaceable,int,int,VoxelSlot,int,out string)"/>
    /// can apply the placeable's <see cref="VoxelPlaceable.BlockedByTags"/> and <see cref="VoxelPlaceable.ClearsTags"/>
    /// by looking at the few tiles it would cover.
    ///
    /// Columns are counted in "occupancy space": world columns for a block of a <see cref="VoxelWorld"/> (the block's
    /// <see cref="ColumnOrigin"/> plus its own column), the terrain's own columns for a standalone terrain.
    /// </summary>
    public partial class VoxelTerrain
    {
        [System.NonSerialized] private VoxelOccupancy ownOccupancy; // standalone terrains only
        private static readonly List<Vector2Int> footprintBuffer = new List<Vector2Int>();
        private static readonly List<Vector2Int> fineBuffer = new List<Vector2Int>();
        private static readonly List<VoxelOccupancy.Entry> entryBuffer = new List<VoxelOccupancy.Entry>();
        private static readonly List<VoxelObjectRef> clearBuffer = new List<VoxelObjectRef>();

        /// <summary>
        /// First column of this block in world columns (its position in the world divided by the voxel size).
        /// (0, 0) for a standalone terrain.
        /// </summary>
        public Vector2Int ColumnOrigin
        {
            get
            {
                if (world == null || transform.parent != world.transform) return Vector2Int.zero;
                Vector3 p = transform.localPosition / Mathf.Max(voxelSize, 1e-4f);
                return new Vector2Int(Mathf.RoundToInt(p.x), Mathf.RoundToInt(p.z));
            }
        }

        /// <summary>The shared occupancy map (the world's, or this terrain's own), rebuilt first if it is stale.</summary>
        internal VoxelOccupancy Occupancy
        {
            get
            {
                if (world != null)
                {
                    VoxelOccupancy shared = world.Occupancy;
                    if (shared.IsStale) shared.Rebuild(world.Blocks);
                    return shared;
                }
                if (ownOccupancy == null) ownOccupancy = new VoxelOccupancy();
                if (ownOccupancy.IsStale) ownOccupancy.Rebuild(new[] { this });
                return ownOccupancy;
            }
        }

        /// <summary>Asks for the occupancy map to be rebuilt before its next use (e.g. after objects changed by hand).</summary>
        public void MarkOccupancyDirty()
        {
            if (world != null) world.Occupancy.MarkDirty();
            else ownOccupancy?.MarkDirty();
        }

        /// <summary>Total quarter turns of the slot itself, as in GetSlotPose: centre and +Z edge 0, +X 1, -Z 2, -X 3.</summary>
        public static int SlotQuarterTurns(VoxelSlot slot)
        {
            switch (slot)
            {
                case VoxelSlot.EdgeNegZ: return 2;
                case VoxelSlot.EdgePosX: return 1;
                case VoxelSlot.EdgeNegX: return 3;
                default: return 0;
            }
        }

        /// <summary>
        /// The columns (occupancy space) a placeable would cover in a slot of tile (x, z) with a placement
        /// rotation, written into <paramref name="result"/>. The first one is the tile itself.
        /// </summary>
        public void GetFootprintColumns(VoxelPlaceable prefab, int x, int z, VoxelSlot slot, int rotation, List<Vector2Int> result)
        {
            Vector2Int origin = ColumnOrigin + new Vector2Int(x, z);
            if (prefab == null)
            {
                result.Clear();
                result.Add(origin);
                return;
            }
            prefab.GetFootprintCells(SlotQuarterTurns(slot) + rotation, result);
            for (int i = 0; i < result.Count; i++) result[i] += origin;
        }

        internal void GetFootprintColumns(PlacedObject p, List<Vector2Int> result) =>
            GetFootprintColumns(p.prefab, p.x, p.z, p.slot, p.rotation, result);

        /// <summary>
        /// The fine (quarter-tile) cells, in occupancy space, a placeable with a fine footprint would cover in tile
        /// (x, z): fine cell = column * 4 + 2 + the turned cell offset (the tile centre is a corner of 4 fine cells).
        /// Empty when the placeable has no fine footprint.
        /// </summary>
        public void GetFineFootprintCells(VoxelPlaceable prefab, int x, int z, VoxelSlot slot, int rotation, List<Vector2Int> result)
        {
            result.Clear();
            if (prefab == null || !prefab.HasFineFootprint) return;
            prefab.GetFineFootprintCells(SlotQuarterTurns(slot) + rotation, result);
            const int n = VoxelPlaceable.FineCellsPerTile;
            Vector2Int origin = (ColumnOrigin + new Vector2Int(x, z)) * n + new Vector2Int(n / 2, n / 2);
            for (int i = 0; i < result.Count; i++) result[i] += origin;
        }

        internal void GetFineFootprintCells(PlacedObject p, List<Vector2Int> result) =>
            GetFineFootprintCells(p.prefab, p.x, p.z, p.slot, p.rotation, result);

        /// <summary>Called by <see cref="VoxelOccupancy.Rebuild"/>: enters every placed object of this terrain.</summary>
        internal void AddAllToOccupancy(VoxelOccupancy occupancy)
        {
            if (placedObjects == null) return;
            foreach (PlacedObject p in placedObjects)
                if (p != null && p.instance != null) occupancy.Add(this, p);
        }

        /// <summary>
        /// The terrain that owns a column given in occupancy space, and the column in its own coordinates.
        /// Null outside the world (or outside a standalone terrain).
        /// </summary>
        public VoxelTerrain ResolveColumn(Vector2Int column, out int lx, out int lz)
        {
            if (world != null) return world.BlockAtColumn(column, out lx, out lz);
            lx = column.x;
            lz = column.y;
            return InBounds(lx, lz) ? this : null;
        }

        /// <summary>
        /// Every placed object that would be removed by placing <paramref name="prefab"/> here: objects with one of
        /// its <see cref="VoxelPlaceable.ClearsTags"/> on any tile of its footprint. Doesn't check whether the placement
        /// is allowed. The scene brush uses this to remove them with Undo before placing.
        /// </summary>
        public void CollectClears(VoxelPlaceable prefab, int x, int z, VoxelSlot slot, int rotation, List<VoxelObjectRef> result)
        {
            if (IsTrack(prefab))
            {
                CollectTrackClears(prefab, x, z, rotation, GetHeight(x, z), result);
                return;
            }
            result.Clear();
            if (prefab == null || prefab.ClearsTags == null || prefab.ClearsTags.Length == 0) return;
            GetFootprintColumns(prefab, x, z, slot, rotation, footprintBuffer);
            foreach (Vector2Int c in footprintBuffer) CollectClearsOn(prefab, c, result);
        }

        /// <summary>What laying a track piece at a level would remove: its clears tags, except over its tunnel tiles.</summary>
        public void CollectTrackClears(VoxelPlaceable prefab, int x, int z, int rotation, int level,
                                       List<VoxelObjectRef> result)
        {
            result.Clear();
            if (prefab == null || prefab.ClearsTags == null || prefab.ClearsTags.Length == 0) return;
            var tiles = new List<TrackTile>();
            TrackPlacement.Evaluate(this, prefab, x, z, rotation, level, true, tiles, out _);
            foreach (TrackTile tile in tiles)
                if (tile.type != TrackTileClass.Tunnel) CollectClearsOn(prefab, tile.column, result);
        }

        private void CollectClearsOn(VoxelPlaceable prefab, Vector2Int column, List<VoxelObjectRef> result)
        {
            foreach (VoxelOccupancy.Entry e in Occupancy.At(column))
            {
                if (e.placed.instance == null || !HasAnyTag(e.placed, prefab.ClearsTags)) continue;
                bool seen = false;
                foreach (VoxelObjectRef r in result) if (r.instance == e.placed.instance) { seen = true; break; }
                if (!seen) result.Add(ToRef(e));
            }
        }

        /// <summary>
        /// Checks every tile of the footprint against the occupancy map: each must be on the map with a top face
        /// that the placeable's water/slope rules accept, and must not hold an object with one of its
        /// <see cref="VoxelPlaceable.BlockedByTags"/> (objects it clears never block). When both this placeable and
        /// the other object have a fine footprint (two tracks), sharing a tile is fine: they block only if they share
        /// a fine (quarter-tile) cell, so parallel tracks and concentric curves can sit close together.
        /// </summary>
        private bool CheckFootprint(VoxelPlaceable prefab, int x, int z, VoxelSlot slot, int rotation, out string reason)
        {
            reason = null;
            VoxelOccupancy occupancy = Occupancy;
            bool fine = prefab.HasFineFootprint;
            GetFootprintColumns(prefab, x, z, slot, rotation, footprintBuffer);
            for (int i = 0; i < footprintBuffer.Count; i++)
            {
                Vector2Int c = footprintBuffer[i];
                if (i > 0) // the own tile was checked by CanPlace already
                {
                    VoxelTerrain owner = ResolveColumn(c, out int lx, out int lz);
                    if (owner == null || owner.GetHeight(lx, lz) <= 0) { reason = "Off the map"; return false; }
                    if (!owner.FaceAllows(prefab, lx, lz, out reason)) return false;
                }

                if (prefab.BlockedByTags == null || prefab.BlockedByTags.Length == 0) continue;
                foreach (VoxelOccupancy.Entry e in occupancy.At(c))
                {
                    if (fine && e.placed.prefab != null && e.placed.prefab.HasFineFootprint) continue; // checked below
                    if (Blocks(prefab, e, out reason)) return false;
                }
            }

            if (!fine || prefab.BlockedByTags == null || prefab.BlockedByTags.Length == 0) return true;
            GetFineFootprintCells(prefab, x, z, slot, rotation, fineBuffer);
            foreach (Vector2Int f in fineBuffer)
                foreach (VoxelOccupancy.Entry e in occupancy.AtFine(f))
                    if (Blocks(prefab, e, out reason)) return false;
            return true;
        }

        /// <summary>
        /// The blocked-by rule for a track piece: every object on its tiles that blocks it. Two tracks (both with a
        /// fine footprint) only meet where their fine cells do and their levels are less than 2 apart. Tunnel tiles
        /// ignore the objects on the face above.
        /// </summary>
        private bool CheckTrackBlockers(VoxelPlaceable prefab, int x, int z, int rotation, int level,
                                        List<TrackTile> tiles, out string reason)
        {
            reason = null;
            if (prefab.BlockedByTags == null || prefab.BlockedByTags.Length == 0) return true;
            VoxelOccupancy occupancy = Occupancy;
            bool fine = prefab.HasFineFootprint;
            foreach (TrackTile tile in tiles)
            {
                if (tile.type == TrackTileClass.Tunnel) continue;
                foreach (VoxelOccupancy.Entry e in occupancy.At(tile.column))
                {
                    if (IsTrack(e.placed.prefab)) continue; // checked below
                    if (Blocks(prefab, e, out reason)) return false;
                }
            }

            if (!fine) return true;
            GetFineFootprintCells(prefab, x, z, VoxelSlot.Center, rotation, fineBuffer);
            foreach (Vector2Int f in fineBuffer)
                foreach (VoxelOccupancy.Entry e in occupancy.AtFine(f))
                {
                    if (IsTrack(e.placed.prefab) &&
                        !TrackPlacement.LevelsMeet(prefab, level, e.placed.prefab, e.placed.level)) continue;
                    if (Blocks(prefab, e, out reason)) return false;
                }
            return true;
        }

        /// <summary>Whether an entry is a tunnel piece, which the face above it ignores.</summary>
        private static bool IsBuried(VoxelOccupancy.Entry e) =>
            e.placed.hasLevel && TrackPlacement.IsTunnel(e.terrain, e.placed);

        /// <summary>Whether an existing object blocks the placeable (by its Blocked By tags, unless it would be cleared).</summary>
        private static bool Blocks(VoxelPlaceable prefab, VoxelOccupancy.Entry e, out string reason)
        {
            reason = null;
            if (e.placed.instance == null || HasAnyTag(e.placed, prefab.ClearsTags)) return false;
            if (!IsTrack(prefab) && IsBuried(e)) return false; // nothing on the face is blocked by a tunnel
            foreach (string tag in prefab.BlockedByTags)
            {
                if (string.IsNullOrEmpty(tag) || !HasAnyTag(e.placed, tag)) continue;
                reason = $"{tag} in the way";
                return true;
            }
            return false;
        }

        /// <summary>The requires-tags rule: an object with one of them must cover the tile ("Needs track").</summary>
        private bool CheckRequires(VoxelPlaceable prefab, int x, int z, out string reason)
        {
            reason = null;
            if (prefab.RequiresTags == null || prefab.RequiresTags.Length == 0) return true;
            foreach (VoxelOccupancy.Entry e in Occupancy.At(ColumnOrigin + new Vector2Int(x, z)))
                if (e.placed.instance != null && HasAnyTag(e.placed, prefab.RequiresTags) && OnGround(e, x, z)) return true;
            reason = "Needs " + string.Join(" or ", prefab.RequiresTags).ToLowerInvariant();
            return false;
        }

        /// <summary>
        /// Whether an object counts as being on tile (x, z) for the requires rule. A track piece only on its Ground
        /// tiles: not where it is on a bridge or an embankment, in a tunnel or floating.
        /// </summary>
        private bool OnGround(VoxelOccupancy.Entry e, int x, int z)
        {
            if (!e.placed.hasLevel) return true;
            TrackPlacement.LevelRange(e.placed.prefab, e.placed.level, out int min, out int max);
            return min == max && IsFlat(x, z) && GetHeight(x, z) == e.placed.level && !HasWater(x, z);
        }

        private int ClearTrackFootprint(VoxelPlaceable prefab, int x, int z, int rotation, int level)
        {
            var clears = new List<VoxelObjectRef>();
            CollectTrackClears(prefab, x, z, rotation, level, clears);
            foreach (VoxelObjectRef r in clears) r.terrain.RemoveObject(r.instance);
            return clears.Count;
        }

        /// <summary>Removes (and destroys) every object the placement would clear. Returns how many.</summary>
        private int ClearFootprint(VoxelPlaceable prefab, int x, int z, VoxelSlot slot, int rotation)
        {
            CollectClears(prefab, x, z, slot, rotation, clearBuffer);
            int n = clearBuffer.Count;
            foreach (VoxelObjectRef r in clearBuffer)
                r.terrain.RemoveObject(r.instance);
            clearBuffer.Clear();
            return n;
        }

        /// <summary>
        /// The object to remove for a click on a top face: the nearest occupied slot of that face, or else an object
        /// from another tile whose footprint covers it (e.g. the start of a long track piece).
        /// </summary>
        public bool FindObjectToRemove(VoxelHit hit, out VoxelObjectRef target)
        {
            target = default;
            if (!hit.isTop || hit.isGround || !InBounds(hit.column.x, hit.column.y)) return false;
            if (FindOccupiedSlot(hit, out VoxelSlot slot))
            {
                target = new VoxelObjectRef { terrain = this, column = hit.column, slot = slot, instance = GetObject(hit.column.x, hit.column.y, slot) };
                return true;
            }
            entryBuffer.Clear();
            entryBuffer.AddRange(Occupancy.At(ColumnOrigin + hit.column));
            foreach (VoxelOccupancy.Entry e in entryBuffer)
            {
                if (e.placed.instance == null || IsBuried(e)) continue; // a click on a hill leaves its tunnel
                target = ToRef(e);
                entryBuffer.Clear();
                return true;
            }
            entryBuffer.Clear();
            return false;
        }

        /// <summary>All objects whose footprint covers a tile of this terrain (including ones placed on other tiles).</summary>
        public void GetObjectsCovering(int x, int z, List<VoxelObjectRef> result)
        {
            result.Clear();
            foreach (VoxelOccupancy.Entry e in Occupancy.At(ColumnOrigin + new Vector2Int(x, z)))
                if (e.placed.instance != null) result.Add(ToRef(e));
        }

        /// <summary>
        /// Whether a placed object has one of the tags: its instance's tag, or its prefab's. The prefab counts too
        /// because objects placed before their prefab got a tag (e.g. a world grown with older sample prefabs and not
        /// saved with prefab links) keep the old tag on the instance.
        /// </summary>
        internal static bool HasAnyTag(PlacedObject p, string[] tags) =>
            p != null && (VoxelPlaceable.HasAnyTag(p.instance, tags) ||
                          (p.prefab != null && VoxelPlaceable.HasAnyTag(p.prefab.gameObject, tags)));

        private static readonly string[] oneTag = new string[1];

        private static bool HasAnyTag(PlacedObject p, string tag)
        {
            oneTag[0] = tag;
            return HasAnyTag(p, oneTag);
        }

        private static VoxelObjectRef ToRef(VoxelOccupancy.Entry e) => new VoxelObjectRef
        {
            terrain = e.terrain,
            column = new Vector2Int(e.placed.x, e.placed.z),
            slot = e.placed.slot,
            instance = e.placed.instance,
        };
    }
}
