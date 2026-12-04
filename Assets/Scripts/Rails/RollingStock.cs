using UnityEngine;

namespace TerrainEditor
{
    /// <summary>What a vehicle is. Saved as numbers: add new ones at the end.</summary>
    public enum RollingStockKind { Engine, Wagon }

    /// <summary>How an engine is powered. An electric one only runs on electrified track. Saved as numbers: add new
    /// ones at the end.</summary>
    public enum TractionKind { Diesel, Electric, Steam }

    /// <summary>
    /// The data of one rail vehicle, on the root of every engine and wagon prefab. The root sits on the track
    /// centreline at face height with the A end (the cab end of an engine) on +Z, and the vehicle is centred on it
    /// along Z, so its two bogie points are at plus and minus half of <see cref="bogieSpacing"/>.
    /// </summary>
    [DisallowMultipleComponent]
    public class RollingStock : MonoBehaviour
    {
        [Tooltip("Name shown in the UI.")]
        public string displayName = "Wagon";
        public RollingStockKind kind = RollingStockKind.Wagon;
        [Tooltip("Coupler face to coupler face, in tiles.")]
        [Min(0.1f)] public float length = 2.25f;
        [Tooltip("Distance between the two bogie points, in tiles, centred on the vehicle.")]
        [Min(0f)] public float bogieSpacing = 1f;
        [Tooltip("Tonnes.")]
        [Min(0f)] public float emptyMass = 30f;
        [Tooltip("kW, engines only.")]
        [Min(0f)] public float power = 0f;
        [Tooltip("Engines only. An electric engine only runs on electrified track.")]
        public TractionKind traction = TractionKind.Diesel;
        [Tooltip("Sounds of this vehicle. Empty = the default for its kind and traction (docs/SoundSystem.md).")]
        public VehicleSoundProfile soundProfile;
        [Tooltip("24 x 24 icon: the engine's button in the Engines tool.")]
        public Sprite icon;
        [Tooltip("What it carries, e.g. General. Empty = nothing.")]
        public string cargoType = "";
        [Tooltip("Tonnes of the cargo type.")]
        [Min(0f)] public float capacity = 0f;
        [Tooltip("The model's small voxels, so a crash can carve it (written by the sample engine and rolling stock menus).")]
        public VoxelVehicleGrid voxelGrid;
        [Tooltip("Pre-rendered side view (Tools > Voxel Terrain > Render Rolling Stock Images).")]
        public Sprite sideImage;

        /// <summary>The train this vehicle belongs to (set at runtime).</summary>
        [System.NonSerialized] public TrainController Train;

        /// <summary>0 (destroyed) to 100: what crashes have left of it.</summary>
        [System.NonSerialized] public float Condition = 100f;
        /// <summary>Tiles it has been shoved ahead of where its train's consist puts it, in a crash (negative: back).</summary>
        [System.NonSerialized] public float RailShift;
        /// <summary>True once it has left the rails.</summary>
        [System.NonSerialized] public bool OffTrack;
        /// <summary>Metres crushed off its A (+Z) and B (-Z) ends.</summary>
        [System.NonSerialized] public float CrushA, CrushB;
        /// <summary>Texels of depth its A and B ends are mangled to by what they were hit with (docs/CrashCrumple.md).</summary>
        [System.NonSerialized] public float CrumpleA, CrumpleB;
        /// <summary>m/s: how much its speed changed in the last crash.</summary>
        [System.NonSerialized] public float CrashDeltaV;

        /// <summary>Tiles from an end bogie to the coupler face beyond it.</summary>
        public float Overhang => Mathf.Max(0f, (length - bogieSpacing) * 0.5f);

        private Bounds localBounds;
        private bool hasBounds;

        /// <summary>The box round the vehicle's meshes, in its own space (for picking with the mouse).</summary>
        public Bounds LocalBounds
        {
            get
            {
                if (hasBounds) return localBounds;
                hasBounds = true;
                bool any = false;
                foreach (MeshFilter filter in GetComponentsInChildren<MeshFilter>())
                {
                    if (filter.sharedMesh == null) continue;
                    Matrix4x4 toVehicle = transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                    Bounds mesh = filter.sharedMesh.bounds;
                    for (int corner = 0; corner < 8; corner++)
                    {
                        var sign = new Vector3((corner & 1) * 2 - 1, (corner & 2) - 1, (corner & 4) / 2 - 1);
                        Vector3 point = toVehicle.MultiplyPoint3x4(mesh.center + Vector3.Scale(mesh.extents, sign));
                        if (any) localBounds.Encapsulate(point);
                        else localBounds = new Bounds(point, Vector3.zero);
                        any = true;
                    }
                }
                if (!any) localBounds = new Bounds(new Vector3(0f, 0.4f, 0f), new Vector3(0.65f, 0.8f, length));
                return localBounds;
            }
        }
    }
}
