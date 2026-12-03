using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// The 5 object slots of a top face: one in the centre and one near each edge.
    /// Edge slots follow the edge numbering (edge e = slot e + 1): -Z, +X, +Z, -X.
    /// </summary>
    public enum VoxelSlot
    {
        Center = 0,
        EdgeNegZ = 1,
        EdgePosX = 2,
        EdgePosZ = 3,
        EdgeNegX = 4,
    }

    /// <summary>Which kinds of slot an object fits in.</summary>
    [System.Flags]
    public enum VoxelSlotMask
    {
        None = 0,
        Center = 1,
        Edges = 2,
        Any = Center | Edges,
    }

    /// <summary>Where an object may stand with respect to water.</summary>
    public enum VoxelWaterRule
    {
        /// <summary>Only on dry faces.</summary>
        LandOnly,
        /// <summary>Only on water; the object sits on the water surface (boats, bridge pieces, buoys).</summary>
        WaterOnly,
        /// <summary>Anywhere. On water it sits on the water surface.</summary>
        LandOrWater,
    }

    /// <summary>What an object is for. Placement UIs show one category at a time (the toolbar's box button shows decorations, the rail button track pieces).</summary>
    public enum VoxelPlaceableCategory
    {
        /// <summary>Scenery with no game function: trees, bushes, rocks.</summary>
        Decoration,
        /// <summary>Railway pieces: rails, signals, bridges.</summary>
        Track,
        Building,
        Other,
        /// <summary>Train stops, placed beside the track. (Values are saved as numbers: add new ones at the end.)</summary>
        Stop,
        /// <summary>Railway signals, placed beside the track (docs/RailNetwork.md section 6).</summary>
        Signal,
    }

    /// <summary>
    /// Put this on a prefab to make it placeable in the slots of voxel faces (rails, signals, trees, ...).
    /// It only describes where the object fits; placing is done by <see cref="VoxelTerrain.PlaceObject"/>,
    /// the in-game <see cref="VoxelObjectPlacer"/> or the Scene view brush's Objects mode.
    ///
    /// The object's pivot is put on the slot point. Its forward (+Z) axis points along the slot's direction:
    /// +Z of the grid for the centre slot, outward across the edge for an edge slot, then turned by the
    /// placement's rotation (quarter turns).
    /// </summary>
    [DisallowMultipleComponent]
    public class VoxelPlaceable : MonoBehaviour
    {
        [Tooltip("Name shown in placement UIs. If empty, the prefab's name is used.")]
        [SerializeField] private string displayName;

        [Tooltip("Picture for placement UIs, e.g. the toolbar's decoration row. Pixel-art icons named Icon_* import as sprites.")]
        [SerializeField] private Sprite icon;

        [Tooltip("What the object is for. The toolbar's decoration row only lists Decoration objects.")]
        [SerializeField] private VoxelPlaceableCategory category = VoxelPlaceableCategory.Decoration;

        [Tooltip("Slots this object fits in: the face centre, the 4 edge slots, or both.")]
        [SerializeField] private VoxelSlotMask slots = VoxelSlotMask.Center;

        [Tooltip("Whether it can be placed on sloped faces.")]
        [SerializeField] private bool allowSlopes = true;

        [Tooltip("Tilt with the slope (rails, roads). Off = always upright (trees, signals, buildings).")]
        [SerializeField] private bool alignToSurface = true;

        [Tooltip("Whether it goes on land, on water (sitting on the surface), or both.")]
        [SerializeField] private VoxelWaterRule water = VoxelWaterRule.LandOnly;

        [Tooltip("Extra offset along the slot's up direction, in voxels (e.g. to lift a model that has its pivot in the middle).")]
        [SerializeField] private float heightOffset;

        [Header("Footprint and rules")]
        [Tooltip("Extra tiles the object covers, as offsets from the tile it is placed on, before rotation " +
                 "(x = right / +X, y = forward / +Z). Empty = only its own tile. (0, 0) is always included.")]
        [SerializeField] private List<Vector2Int> footprint = new List<Vector2Int>();

        [Tooltip("Optional finer footprint in quarter-tile cells (4 x 4 per tile) at rotation 0, counted from the centre " +
                 "of its own tile: cell (0, 0) is the quarter tile just right of and ahead of the centre, (-1, -1) the one " +
                 "left of and behind it. Used only between two objects that both have one: their Blocked By rule then " +
                 "compares these cells instead of whole tiles, so close parallel tracks fit. Empty = whole tiles only.")]
        [SerializeField] private List<Vector2Int> fineFootprint = new List<Vector2Int>();

        [Tooltip("Can't be placed where the footprint overlaps an object with one of these tags")]
        [SerializeField] private string[] blockedByTags = new string[0];

        [Tooltip("Objects with these tags in the footprint are removed when this is placed")]
        [SerializeField] private string[] clearsTags = new string[0];

        [Tooltip("Only placeable on tiles covered by an object with one of these tags")]
        [SerializeField] private string[] requiresTags = new string[0];

        public string DisplayName { get => string.IsNullOrEmpty(displayName) ? name : displayName; set => displayName = value; }
        public Sprite Icon { get => icon; set => icon = value; }
        public VoxelPlaceableCategory Category { get => category; set => category = value; }
        public VoxelSlotMask Slots { get => slots; set => slots = value; }
        public bool AllowSlopes { get => allowSlopes; set => allowSlopes = value; }
        public bool AlignToSurface { get => alignToSurface; set => alignToSurface = value; }
        public VoxelWaterRule Water { get => water; set => water = value; }
        public float HeightOffset { get => heightOffset; set => heightOffset = value; }

        /// <summary>Tile offsets at rotation 0 (see the Footprint field). The pivot tile (0, 0) is implied.</summary>
        public List<Vector2Int> Footprint { get => footprint; set => footprint = value ?? new List<Vector2Int>(); }
        /// <summary>Quarter-tile cells at rotation 0 (see the Fine Footprint field). Empty = whole tiles only.</summary>
        public List<Vector2Int> FineFootprint { get => fineFootprint; set => fineFootprint = value ?? new List<Vector2Int>(); }
        /// <summary>True when the object has a fine (quarter-tile) footprint.</summary>
        public bool HasFineFootprint => fineFootprint != null && fineFootprint.Count > 0;

        /// <summary>Fine footprint cells per tile side.</summary>
        public const int FineCellsPerTile = 4;
        /// <summary>Tags of objects this one can't overlap (e.g. a track can't be laid over another track).</summary>
        public string[] BlockedByTags { get => blockedByTags; set => blockedByTags = value ?? new string[0]; }
        /// <summary>Tags of objects removed from the footprint when this one is placed (e.g. a track clears trees).</summary>
        public string[] ClearsTags { get => clearsTags; set => clearsTags = value ?? new string[0]; }

        /// <summary>When not empty, the tile it is placed on must be covered by an object with one of these tags.</summary>
        public string[] RequiresTags { get => requiresTags; set => requiresTags = value ?? new string[0]; }

        /// <summary>
        /// The tiles this object covers when placed with <paramref name="quarterTurns"/> total quarter turns
        /// (the slot's own turn plus the placement rotation), as offsets from its tile, written into
        /// <paramref name="cells"/> (cleared first). Always starts with (0, 0); duplicates are skipped.
        /// The turn matches <see cref="VoxelTerrain.GetSlotPose(int,int,VoxelSlot,int,bool,bool,float)"/>: a yaw of
        /// +90 degrees per quarter turn, which turns forward (+Z) into right (+X), so (x, y) becomes (y, -x).
        /// </summary>
        public void GetFootprintCells(int quarterTurns, List<Vector2Int> cells)
        {
            cells.Clear();
            cells.Add(Vector2Int.zero);
            if (footprint == null) return;
            foreach (Vector2Int c in footprint)
            {
                Vector2Int r = RotateCell(c, quarterTurns);
                if (!cells.Contains(r)) cells.Add(r);
            }
        }

        /// <summary>
        /// The fine footprint turned by <paramref name="quarterTurns"/>, written into <paramref name="cells"/> (cleared
        /// first). Cells are counted from the tile centre, so a cell covering [c, c + 1) turns into [-c - 1, -c):
        /// (x, y) becomes (y, -x - 1) per quarter turn (the same direction as <see cref="RotateCell"/>).
        /// </summary>
        public void GetFineFootprintCells(int quarterTurns, List<Vector2Int> cells)
        {
            cells.Clear();
            if (fineFootprint == null) return;
            int turns = ((quarterTurns % 4) + 4) % 4;
            foreach (Vector2Int c in fineFootprint)
            {
                Vector2Int r = c;
                for (int i = 0; i < turns; i++) r = new Vector2Int(r.y, -r.x - 1);
                cells.Add(r);
            }
        }

        /// <summary>Turns a tile offset by quarter turns, clockwise seen from above (the same way as the slot yaw).</summary>
        public static Vector2Int RotateCell(Vector2Int c, int quarterTurns)
        {
            switch (((quarterTurns % 4) + 4) % 4)
            {
                case 1: return new Vector2Int(c.y, -c.x);
                case 2: return new Vector2Int(-c.x, -c.y);
                case 3: return new Vector2Int(-c.y, c.x);
                default: return c;
            }
        }

        /// <summary>
        /// True when <paramref name="target"/>'s tag is in <paramref name="tags"/>. Compares the tag text instead of
        /// using CompareTag, because CompareTag fails with an error for a tag that isn't in the Tag Manager (which
        /// would break every placement check). A rule tag missing from the Tag Manager can never match: in the
        /// editor that is reported once per tag.
        /// </summary>
        public static bool HasAnyTag(GameObject target, string[] tags)
        {
            if (target == null || tags == null || tags.Length == 0) return false;
            string own = target.tag;
            foreach (string t in tags)
            {
                if (string.IsNullOrEmpty(t)) continue;
#if UNITY_EDITOR
                WarnIfUndefined(t);
#endif
                if (own == t) return true;
            }
            return false;
        }

#if UNITY_EDITOR
        private static readonly HashSet<string> checkedTags = new HashSet<string>();

        /// <summary>Logs one warning per session for a rule tag that isn't defined in the Tag Manager.</summary>
        private static void WarnIfUndefined(string tag)
        {
            if (!checkedTags.Add(tag)) return;
            if (System.Array.IndexOf(UnityEditorInternal.InternalEditorUtility.tags, tag) >= 0) return;
            Debug.LogWarning($"VoxelPlaceable: the tag '{tag}' used in a Blocked By / Clears rule is not defined in " +
                             "Project Settings > Tags and Layers, so the rule matches nothing. Add the tag (the sample " +
                             "menus add Track and Decoration).");
        }

        private void OnValidate()
        {
            // Re-check this object's rule tags after edits (the tag may have been added meanwhile).
            if (blockedByTags != null) foreach (string t in blockedByTags) if (!string.IsNullOrEmpty(t)) checkedTags.Remove(t);
            if (clearsTags != null) foreach (string t in clearsTags) if (!string.IsNullOrEmpty(t)) checkedTags.Remove(t);
            if (requiresTags != null) foreach (string t in requiresTags) if (!string.IsNullOrEmpty(t)) checkedTags.Remove(t);
        }
#endif

        /// <summary>True if this object fits the given slot kind (centre or edge).</summary>
        public bool Fits(VoxelSlot slot) =>
            (slots & (slot == VoxelSlot.Center ? VoxelSlotMask.Center : VoxelSlotMask.Edges)) != 0;
    }
}
