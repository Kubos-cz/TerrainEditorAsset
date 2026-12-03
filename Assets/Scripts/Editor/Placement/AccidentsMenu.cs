using UnityEditor;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Tools > Voxel Terrain > Accidents and Wreck Physics: the two crash settings of the world's
    /// <see cref="RailNetwork"/> (docs/TrainCollisions.md) without selecting the World. Selecting the World makes the
    /// Scene view compute handles and an outline over every block and decoration under it, which costs about 70 ms a
    /// frame in the sample scene, so these are worth having as menu items.
    /// </summary>
    public static class AccidentsMenu
    {
        private const string AccidentsPath = "Tools/Voxel Terrain/Accidents";
        private const string PhysicsPath = "Tools/Voxel Terrain/Wreck Physics";

        private static RailNetwork Network => Object.FindAnyObjectByType<RailNetwork>();

        [MenuItem(AccidentsPath)]
        private static void ToggleAccidents()
        {
            RailNetwork network = Network;
            if (network == null) return;
            network.Accidents = !network.Accidents;
            Changed(network, $"Accidents {(network.Accidents ? "on" : "off")}");
        }

        [MenuItem(AccidentsPath, true)]
        private static bool AccidentsValid()
        {
            RailNetwork network = Network;
            Menu.SetChecked(AccidentsPath, network != null && network.Accidents);
            return network != null;
        }

        [MenuItem(PhysicsPath)]
        private static void TogglePhysics()
        {
            RailNetwork network = Network;
            if (network == null) return;
            network.WreckPhysics = !network.WreckPhysics;
            Changed(network, $"Wreck physics {(network.WreckPhysics ? "on" : "off")}");
        }

        [MenuItem(PhysicsPath, true)]
        private static bool PhysicsValid()
        {
            RailNetwork network = Network;
            Menu.SetChecked(PhysicsPath, network != null && network.WreckPhysics);
            return network != null;
        }

        private static void Changed(RailNetwork network, string message)
        {
            if (!Application.isPlaying) EditorUtility.SetDirty(network); // a scene setting: saved with it
            Debug.Log($"Voxel Terrain: {message}.");
        }
    }
}
