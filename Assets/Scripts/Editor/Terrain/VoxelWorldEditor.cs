using UnityEditor;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>Inspector (Generate / New Seed / Clear) and Scene view brush for a <see cref="VoxelWorld"/>.</summary>
    [CustomEditor(typeof(VoxelWorld))]
    public class VoxelWorldEditor : Editor
    {
        private VoxelWorld world;
        private bool toolsWereHidden;

        private void OnEnable()
        {
            world = (VoxelWorld)target;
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
            if (world == null) return;
            foreach (VoxelTerrain b in world.Blocks)
                if (b != null) b.Rebuild();
        }

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Generation", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                $"{world.BlockObjectCount} blocks. Layout and noise settings apply when you press Generate; " +
                "texture, snow, brush and collider settings apply immediately.",
                MessageType.None);
            if (!world.SaveBlocks)
                EditorGUILayout.HelpBox("Save Blocks is off: blocks are rebuilt on load; edits are not saved.", MessageType.Info);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Generate", GUILayout.Height(28)) && ConfirmReplace())
                world.Generate();
            if (GUILayout.Button("New Seed + Generate", GUILayout.Height(28)) && ConfirmReplace())
            {
                Undo.RecordObject(world, "New World Seed");
                world.Seed = Random.Range(int.MinValue, int.MaxValue);
                world.Generate();
            }
            EditorGUILayout.EndHorizontal();

            if (GUILayout.Button("Clear Blocks") && ConfirmReplace())
                world.Clear();

            VoxelSceneBrush.DrawInspectorControls();
        }

        private bool ConfirmReplace()
        {
            if (world.BlockObjectCount == 0) return true;
            return EditorUtility.DisplayDialog("Replace world?",
                "This removes the current blocks, including any edits made to them. It can't be undone.",
                "Replace", "Cancel");
        }

        private void OnSceneGUI()
        {
            if (world != null) VoxelSceneBrush.OnSceneGUI(world.Raycast);
        }

        /// <summary>GameObject > 3D Object > Voxel World: creates a world that uses the first block prefab it finds.</summary>
        [MenuItem("GameObject/3D Object/Voxel World", false, 10)]
        private static void CreateWorld(MenuCommand command)
        {
            var go = new GameObject("Voxel World");
            GameObjectUtility.SetParentAndAlign(go, command.context as GameObject);
            var created = go.AddComponent<VoxelWorld>();

            // Use an existing VoxelTerrain prefab (e.g. Terrain_Block) as the block template, if there is one.
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab"))
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                var block = prefab != null ? prefab.GetComponent<VoxelTerrain>() : null;
                if (block == null) continue;

                var so = new SerializedObject(created);
                so.FindProperty("blockPrefab").objectReferenceValue = block;
                so.ApplyModifiedPropertiesWithoutUndo();
                break;
            }

            Undo.RegisterCreatedObjectUndo(go, "Create Voxel World");
            Selection.activeObject = go;
        }
    }
}
