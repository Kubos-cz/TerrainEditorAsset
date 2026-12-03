using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>The available rolling stock of a world: the engines the Engines tool places and the wagons the train
    /// window offers. Goes on the World.</summary>
    [DisallowMultipleComponent]
    public class RollingStockCatalog : MonoBehaviour
    {
        [SerializeField] private List<RollingStock> wagons = new List<RollingStock>();
        [SerializeField] private List<TrainController> engines = new List<TrainController>();

        /// <summary>Wagon prefabs, in the order the UI shows them.</summary>
        public IReadOnlyList<RollingStock> Wagons => wagons;

        /// <summary>Engine prefabs, in the order of the Engines tool's buttons.</summary>
        public IReadOnlyList<TrainController> Engines => engines;

        public void Add(RollingStock prefab)
        {
            if (prefab != null && !wagons.Contains(prefab)) wagons.Add(prefab);
        }

        public void AddEngine(TrainController prefab)
        {
            if (prefab != null && !engines.Contains(prefab)) engines.Add(prefab);
        }
    }
}
