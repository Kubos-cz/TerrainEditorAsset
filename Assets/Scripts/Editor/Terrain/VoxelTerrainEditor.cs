using UnityEditor;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Inspector + Scene view brush for a single <see cref="VoxelTerrain"/>.
    /// For a block that belongs to a <see cref="VoxelWorld"/>, the brush works across the whole world.
    /// </summary>
    [CustomEditor(typeof(VoxelTerrain))]
    public class VoxelTerrainEditor : Editor
    {
        private VoxelTerrain terrain;
        private bool toolsWereHidden;

        private void OnEnable()
        {
            terrain = (VoxelTerrain)target;
            toolsWereHidden = Tools.hidden;
            Undo.undoRedoPerformed += OnUndoRedo;
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= OnUndoRedo;
            Tools.hidden = toolsWereHidden;
        }

        private void OnUndoRedo()
        {
            if (terrain == null) return;
            // Water floods can reach any block of the world, so rebuild them all.
            if (terrain.World != null)
            {
                foreach (VoxelTerrain b in terrain.World.Blocks)
                    if (b != null) b.Rebuild();
                return;
            }
            terrain.Rebuild();
        }

        public override void OnInspectorGUI()
        {
            if (terrain.World != null)
            {
                EditorGUILayout.HelpBox(
                    $"This is a block of the world '{terrain.World.name}'. Texture, snow, brush and collider " +
                    "settings come from the world; size and noise are set there and applied with Generate.",
                    MessageType.Info);
                if (GUILayout.Button("Select World"))
                    Selection.activeObject = terrain.World.gameObject;
                EditorGUILayout.Space();
            }

            DrawDefaultInspector();
            VoxelSceneBrush.DrawInspectorControls();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Flatten to Height"))
            {
                Undo.RecordObjects(terrain.GetSelfAndNeighbours(), "Flatten Voxel Terrain");
                terrain.Fill(terrain.Height);
                foreach (VoxelTerrain t in terrain.GetSelfAndNeighbours()) t.Rebuild();
            }
            if (GUILayout.Button("Clear Water"))
            {
                Undo.RecordObject(terrain, "Clear Voxel Water");
                terrain.ClearWater();
                foreach (VoxelTerrain t in terrain.GetSelfAndNeighbours()) t.Rebuild();
            }
            if (GUILayout.Button("Rebuild Mesh"))
                terrain.Rebuild();
            EditorGUILayout.EndHorizontal();
        }

        private void OnSceneGUI()
        {
            if (terrain == null) return;

            if (terrain.World != null)
                VoxelSceneBrush.OnSceneGUI(terrain.World.Raycast);
            else
                VoxelSceneBrush.OnSceneGUI(RaycastSelf);
        }

        private bool RaycastSelf(Ray ray, out VoxelHit hit, out VoxelTerrain block)
        {
            block = terrain;
            return terrain.Raycast(ray, out hit);
        }
    }
}
