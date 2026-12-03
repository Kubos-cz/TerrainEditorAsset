using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// A placed object as seen from outside its terrain: the block that owns it, its tile (in that block's
    /// coordinates), its slot and its instance. Returned by footprint queries such as
    /// <see cref="VoxelTerrain.CollectClears"/> and <see cref="VoxelTerrain.FindObjectToRemove"/>.
    /// </summary>
    public struct VoxelObjectRef
    {
        public VoxelTerrain terrain;
        public Vector2Int column;
        public VoxelSlot slot;
        public GameObject instance;
    }

    /// <summary>
    /// Which placed objects cover which tiles, so placement rules are checked without physics: a lookup from a
    /// column to the objects whose footprint covers it. A check costs one dictionary lookup per footprint tile,
    /// however many objects the world has.
    ///
    /// One map serves a whole <see cref="VoxelWorld"/> (keys are world columns, so footprints can cross block
    /// borders); a standalone <see cref="VoxelTerrain"/> has its own (keys are its own columns). The map is not
    /// saved: it is rebuilt from the terrains' placed-object lists whenever it may be stale (load, script reload,
    /// Undo/Redo, Generate/Clear, a block enabled or disabled, objects deleted by hand) and kept up to date by
    /// <see cref="VoxelTerrain.PlaceObject"/>, <see cref="VoxelTerrain.RemoveObject"/> and
    /// <see cref="VoxelTerrain.RotateObject"/> in between.
    /// </summary>
    internal sealed class VoxelOccupancy
    {
        internal struct Entry
        {
            public VoxelTerrain terrain;
            public VoxelTerrain.PlacedObject placed;
        }

        private readonly Dictionary<Vector2Int, List<Entry>> cells = new Dictionary<Vector2Int, List<Entry>>();
        // The columns each object was entered under, so it is removed from exactly those (even if its prefab's
        // footprint was edited meanwhile).
        private readonly Dictionary<VoxelTerrain.PlacedObject, Vector2Int[]> cellsOf =
            new Dictionary<VoxelTerrain.PlacedObject, Vector2Int[]>();
        // The same for fine (quarter-tile) cells, only for objects with a fine footprint (e.g. tracks).
        private readonly Dictionary<Vector2Int, List<Entry>> fineCells = new Dictionary<Vector2Int, List<Entry>>();
        private readonly Dictionary<VoxelTerrain.PlacedObject, Vector2Int[]> fineCellsOf =
            new Dictionary<VoxelTerrain.PlacedObject, Vector2Int[]>();
        private static readonly List<Entry> emptyList = new List<Entry>();
        private static readonly List<Vector2Int> cellBuffer = new List<Vector2Int>();

        private bool dirty = true;
        private int builtVersion = -1;

        // Bumped by Undo/Redo in the editor: Undo restores the placed-object lists behind our back.
        private static int globalVersion;

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void HookUndo() => UnityEditor.Undo.undoRedoPerformed += () => globalVersion++;
#endif

        /// <summary>True when the map must be rebuilt before it is used.</summary>
        public bool IsStale => dirty || builtVersion != globalVersion;

        /// <summary>
        /// Goes up whenever the placed objects may have changed (marked dirty, rebuilt, an object added or removed).
        /// Others that mirror the placed objects, like the <see cref="RailNetwork"/>, compare it to see when to update.
        /// </summary>
        public int Version { get; private set; }

        /// <summary>An object changed without moving (e.g. its track flags): only the version goes up.</summary>
        public void Touch() => Version++;

        /// <summary>Asks for a rebuild before the next query.</summary>
        public void MarkDirty()
        {
            dirty = true;
            Version++;
        }

        /// <summary>Rebuilds the whole map from the placed objects of <paramref name="terrains"/>.</summary>
        public void Rebuild(IEnumerable<VoxelTerrain> terrains)
        {
            cells.Clear();
            cellsOf.Clear();
            fineCells.Clear();
            fineCellsOf.Clear();
            Version++;
            dirty = false;
            builtVersion = globalVersion;
            if (terrains == null) return;
            foreach (VoxelTerrain t in terrains)
                if (t != null) t.AddAllToOccupancy(this);
        }

        /// <summary>Enters one object under every column its footprint covers.</summary>
        public void Add(VoxelTerrain terrain, VoxelTerrain.PlacedObject placed)
        {
            if (placed == null || cellsOf.ContainsKey(placed)) return;
            Version++;
            terrain.GetFootprintColumns(placed, cellBuffer);
            var covered = cellBuffer.ToArray();
            cellsOf.Add(placed, covered);
            var entry = new Entry { terrain = terrain, placed = placed };
            Enter(cells, covered, entry);

            if (placed.prefab == null || !placed.prefab.HasFineFootprint) return;
            terrain.GetFineFootprintCells(placed, cellBuffer);
            var fine = cellBuffer.ToArray();
            fineCellsOf.Add(placed, fine);
            Enter(fineCells, fine, entry);
        }

        private static void Enter(Dictionary<Vector2Int, List<Entry>> map, Vector2Int[] keys, Entry entry)
        {
            foreach (Vector2Int c in keys)
            {
                if (!map.TryGetValue(c, out List<Entry> list))
                {
                    list = new List<Entry>(1);
                    map.Add(c, list);
                }
                list.Add(entry);
            }
        }

        private static void Leave(Dictionary<Vector2Int, List<Entry>> map, Vector2Int[] keys, VoxelTerrain.PlacedObject placed)
        {
            foreach (Vector2Int c in keys)
            {
                if (!map.TryGetValue(c, out List<Entry> list)) continue;
                for (int i = list.Count - 1; i >= 0; i--)
                    if (list[i].placed == placed) list.RemoveAt(i);
                if (list.Count == 0) map.Remove(c);
            }
        }

        /// <summary>Takes one object out of the map.</summary>
        public void Remove(VoxelTerrain.PlacedObject placed)
        {
            if (placed == null || !cellsOf.TryGetValue(placed, out Vector2Int[] covered)) return;
            Version++;
            cellsOf.Remove(placed);
            Leave(cells, covered, placed);
            if (!fineCellsOf.TryGetValue(placed, out Vector2Int[] fine)) return;
            fineCellsOf.Remove(placed);
            Leave(fineCells, fine, placed);
        }

        /// <summary>
        /// The objects covering a column (may include entries whose instance was deleted by hand: skip those).
        /// Don't change the map while iterating the returned list.
        /// </summary>
        public List<Entry> At(Vector2Int column) =>
            cells.TryGetValue(column, out List<Entry> list) ? list : emptyList;

        /// <summary>
        /// The objects with a fine footprint covering a fine cell (world fine cells: column * 4 + quarter).
        /// Same rules as <see cref="At"/>.
        /// </summary>
        public List<Entry> AtFine(Vector2Int fineCell) =>
            fineCells.TryGetValue(fineCell, out List<Entry> list) ? list : emptyList;

        /// <summary>Number of columns with at least one object (for tests and debugging).</summary>
        public int CoveredColumnCount => cells.Count;
    }
}
