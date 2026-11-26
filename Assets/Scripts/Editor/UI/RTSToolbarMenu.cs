using UnityEditor;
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
    }
}
