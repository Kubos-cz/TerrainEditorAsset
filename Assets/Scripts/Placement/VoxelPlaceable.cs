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

    /// <summary>What an object is for. Placement UIs show one category at a time (the toolbar's box button shows decorations).</summary>
    public enum VoxelPlaceableCategory
    {
        /// <summary>Scenery with no game function: trees, bushes, rocks.</summary>
        Decoration,
        /// <summary>Railway pieces: rails, signals, bridges.</summary>
        Track,
        Building,
        Other,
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

        public string DisplayName => string.IsNullOrEmpty(displayName) ? name : displayName;
        public Sprite Icon { get => icon; set => icon = value; }
        public VoxelPlaceableCategory Category { get => category; set => category = value; }
        public VoxelSlotMask Slots { get => slots; set => slots = value; }
        public bool AllowSlopes { get => allowSlopes; set => allowSlopes = value; }
        public bool AlignToSurface { get => alignToSurface; set => alignToSurface = value; }
        public VoxelWaterRule Water { get => water; set => water = value; }
        public float HeightOffset { get => heightOffset; set => heightOffset = value; }

        /// <summary>True if this object fits the given slot kind (centre or edge).</summary>
        public bool Fits(VoxelSlot slot) =>
            (slots & (slot == VoxelSlot.Center ? VoxelSlotMask.Center : VoxelSlotMask.Edges)) != 0;
    }
}
