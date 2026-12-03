using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace TerrainEditor
{
    internal static class RTSToolbarMenu
    {
        [MenuItem("GameObject/UI/RTS Toolbar", false, 2100)]
        private static void CreateToolbar(MenuCommand command)
        {
            var go = new GameObject("RTS Toolbar");
            GameObjectUtility.SetParentAndAlign(go, command.context as GameObject);
            go.AddComponent<RTSToolbar>();
            Undo.RegisterCreatedObjectUndo(go, "Create RTS Toolbar");
            Selection.activeObject = go;
        }

        /// <summary>Sets every toolbar of the open scenes back to the default buttons (undoable).</summary>
        [MenuItem("Tools/Voxel Terrain/Reset Toolbar Buttons")]
        internal static void ResetButtons()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Voxel Terrain: run Reset Toolbar Buttons with Play mode stopped.");
                return;
            }
            RTSToolbar[] toolbars = Object.FindObjectsByType<RTSToolbar>(FindObjectsInactive.Include);
            foreach (RTSToolbar toolbar in toolbars)
            {
                Undo.RecordObject(toolbar, "Reset Toolbar Buttons");
                toolbar.ResetIconsToDefaults();
                EditorUtility.SetDirty(toolbar);
                if (PrefabUtility.IsPartOfPrefabInstance(toolbar))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(toolbar);
                EditorSceneManager.MarkSceneDirty(toolbar.gameObject.scene);
            }
            Debug.Log($"Voxel Terrain: reset the buttons of {toolbars.Length} toolbar(s).");
        }
    }
}
