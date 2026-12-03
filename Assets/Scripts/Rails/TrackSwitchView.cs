using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// On every track piece with points (docs/RailNetwork.md section 3.5): shows the rails of the set route at the
    /// toe (the <c>Points_Normal</c> or <c>Points_Reverse</c> child) and the matching target on the switch stands
    /// (<c>Target_Normal</c>, green, or <c>Target_Reverse</c>, yellow). It reads the placed piece's points flag
    /// through its <see cref="VoxelTerrain"/> block when enabled and whenever <see cref="VoxelTerrain.PointsChanged"/>
    /// names it. No Update.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class TrackSwitchView : MonoBehaviour
    {
        public const string NormalName = "Points_Normal";
        public const string ReverseName = "Points_Reverse";
        public const string TargetNormalName = "Target_Normal";
        public const string TargetReverseName = "Target_Reverse";

        private readonly List<GameObject> normal = new List<GameObject>();
        private readonly List<GameObject> reverse = new List<GameObject>();
        private bool found;

        /// <summary>Whether the view shows the reverse route.</summary>
        public bool ShowsReverse { get; private set; }

        private void OnEnable()
        {
            VoxelTerrain.PointsChanged += OnPointsChanged;
            Refresh();
        }

        private void OnDisable() => VoxelTerrain.PointsChanged -= OnPointsChanged;

        private void OnPointsChanged(GameObject instance)
        {
            if (instance == gameObject) Refresh();
        }

        /// <summary>Reads the points flag again and shows the matching children.</summary>
        public void Refresh()
        {
            VoxelTerrain block = GetComponentInParent<VoxelTerrain>();
            Show(block != null && block.IsPointsReversed(gameObject));
        }

        /// <summary>Shows one setting without reading the flag (previews).</summary>
        public void Show(bool reversed)
        {
            if (!found) Find();
            ShowsReverse = reversed;
            foreach (GameObject go in normal) if (go != null) go.SetActive(!reversed);
            foreach (GameObject go in reverse) if (go != null) go.SetActive(reversed);
        }

        private void Find()
        {
            found = true;
            normal.Clear();
            reverse.Clear();
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name == NormalName || t.name == TargetNormalName) normal.Add(t.gameObject);
                else if (t.name == ReverseName || t.name == TargetReverseName) reverse.Add(t.gameObject);
            }
        }
    }
}
