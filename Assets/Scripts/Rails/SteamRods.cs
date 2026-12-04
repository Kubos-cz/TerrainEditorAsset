using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Moves a steam engine's rods as it runs (docs/RailSystem.md section 6.1): the drivers turn by the distance the
    /// engine travels, each coupling rod goes round its crank circle, and each main rod slides with the crosshead and
    /// rocks to follow the crank pin. The right side leads the left by a quarter turn, as on a real engine. It only
    /// watches the transform, so it works for any way the engine is moved.
    /// </summary>
    [DisallowMultipleComponent]
    public class SteamRods : MonoBehaviour
    {
        [Tooltip("Left, right: the coupling rods, which go round the crank circle.")]
        public Transform[] couplingRods = new Transform[0];
        [Tooltip("Left, right: the main rods, pivoted at the crosshead.")]
        public Transform[] mainRods = new Transform[0];
        [Tooltip("Driver radius in texels (1/16 tile).")]
        public float wheelRadiusTexels = 2.5f;
        [Tooltip("Crank throw in texels.")]
        public float crankTexels = 1f;
        [Tooltip("Main rod length, crosshead to crank pin, in texels.")]
        public float mainRodTexels = 7.5f;

        private Vector3[] couplingBase, mainBase;
        private Vector3 lastPosition;
        private bool started;

        /// <summary>Crank angle of the left side, radians.</summary>
        public float Angle { get; private set; }

        private void OnEnable()
        {
            if (couplingBase == null) couplingBase = Bases(couplingRods); // the drawn poses, once
            if (mainBase == null) mainBase = Bases(mainRods);
            lastPosition = transform.position;
            started = true;
            Pose();
        }

        private static Vector3[] Bases(Transform[] ts)
        {
            var b = new Vector3[ts.Length];
            for (int i = 0; i < ts.Length; i++) if (ts[i] != null) b[i] = ts[i].localPosition;
            return b;
        }

        private void LateUpdate()
        {
            if (!started) return;
            if (TryGetComponent(out VehicleDamage damage) && (damage.BrokenUp || damage.CellCount < damage.InitialCount))
            {
                Hide(); // crumpled in a crash: the body mesh no longer has the rods' shape, so the rods go with it
                return;
            }
            Vector3 delta = transform.position - lastPosition;
            lastPosition = transform.position;
            if (delta.sqrMagnitude > 1f) return; // placed or teleported, not driven
            float travelled = Vector3.Dot(delta, transform.forward);
            if (Mathf.Abs(travelled) < 1e-6f) return;
            Advance(travelled);
        }

        private void Hide()
        {
            foreach (Transform t in couplingRods) if (t != null) t.gameObject.SetActive(false);
            foreach (Transform t in mainRods) if (t != null) t.gameObject.SetActive(false);
            started = false;
        }

        /// <summary>Turns the drivers by a distance in tiles (forwards positive) and poses the rods.</summary>
        public void Advance(float tiles)
        {
            // Rolling forwards, the top of a wheel moves forwards: the angle (measured from the front, towards the
            // top) goes down.
            Angle = Mathf.Repeat(Angle - tiles / Mathf.Max(0.01f, wheelRadiusTexels * VoxelMesher.Texel), Mathf.PI * 2f);
            Pose();
        }

        private void Pose()
        {
            float r = crankTexels * VoxelMesher.Texel;
            for (int side = 0; side < 2; side++)
            {
                float a = Angle + (side == 1 ? Mathf.PI * 0.5f : 0f);
                float c = Mathf.Cos(a), s = Mathf.Sin(a);
                // The rods are drawn with the crank pins on the axles; they go round circles centred there.
                if (side < couplingRods.Length && couplingRods[side] != null)
                    couplingRods[side].localPosition = couplingBase[side] + new Vector3(0f, r * s, r * c);
                if (side < mainRods.Length && mainRods[side] != null)
                {
                    mainRods[side].localPosition = mainBase[side] + new Vector3(0f, 0f, r * c);
                    float tilt = Mathf.Asin(Mathf.Clamp(crankTexels * s / Mathf.Max(0.1f, mainRodTexels), -1f, 1f));
                    mainRods[side].localRotation = Quaternion.Euler(tilt * Mathf.Rad2Deg, 0f, 0f);
                }
            }
        }
    }
}
