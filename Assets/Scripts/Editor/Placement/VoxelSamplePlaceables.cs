using System.IO;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Tools > Voxel Terrain > Create Sample Placeables: builds a few simple decoration prefabs from primitives
    /// to try the slot system with (tree, pine, bush, rock). They get their toolbar icon and are added to the palette
    /// of every <see cref="VoxelObjectPlacer"/> in the open scenes. Replace them with real models later; what
    /// matters is the <see cref="VoxelPlaceable"/> component and a pivot at the base of the model.
    /// </summary>
    public static class VoxelSamplePlaceables
    {
        private const string Folder = "Assets/Prefabs/Placeables";
        private const string IconFolder = "Assets/Textures/Icons";

        [MenuItem("Tools/Voxel Terrain/Create Sample Placeables")]
        public static void Create()
        {
            Directory.CreateDirectory(Folder + "/Materials");
            AssetDatabase.Refresh();

            Material wood = MakeMaterial("Wood", new Color(0.45f, 0.3f, 0.18f), 0.1f);
            Material leaves = MakeMaterial("Leaves", new Color(0.2f, 0.55f, 0.2f), 0.05f);
            Material pine = MakeMaterial("PineNeedles", new Color(0.12f, 0.4f, 0.2f), 0.05f);
            Material bush = MakeMaterial("BushLeaves", new Color(0.3f, 0.6f, 0.22f), 0.05f);
            Material stone = MakeMaterial("Stone", new Color(0.5f, 0.5f, 0.53f), 0.2f);

            // Tree: centre slot, upright on any face.
            Save("Tree", VoxelPlaceableCategory.Decoration, VoxelSlotMask.Center, allowSlopes: true, align: false, VoxelWaterRule.LandOnly, root =>
            {
                Box(root, "Trunk", new Vector3(0, 0.25f, 0), new Vector3(0.14f, 0.5f, 0.14f), wood);
                Box(root, "Crown", new Vector3(0, 0.7f, 0), new Vector3(0.55f, 0.5f, 0.55f), leaves);
            });

            // Pine: centre slot, upright. Three tiers of needles getting smaller towards the top.
            Save("Pine", VoxelPlaceableCategory.Decoration, VoxelSlotMask.Center, allowSlopes: true, align: false, VoxelWaterRule.LandOnly, root =>
            {
                Box(root, "Trunk", new Vector3(0, 0.12f, 0), new Vector3(0.12f, 0.24f, 0.12f), wood);
                Box(root, "Tier1", new Vector3(0, 0.36f, 0), new Vector3(0.56f, 0.26f, 0.56f), pine);
                Box(root, "Tier2", new Vector3(0, 0.6f, 0), new Vector3(0.4f, 0.24f, 0.4f), pine);
                Box(root, "Tier3", new Vector3(0, 0.82f, 0), new Vector3(0.22f, 0.22f, 0.22f), pine);
            });

            // Bush: small, fits any slot (several around one face), upright.
            Save("Bush", VoxelPlaceableCategory.Decoration, VoxelSlotMask.Any, allowSlopes: true, align: false, VoxelWaterRule.LandOnly, root =>
            {
                Box(root, "Leaves", new Vector3(0, 0.1f, 0), new Vector3(0.26f, 0.2f, 0.22f), bush);
                Box(root, "Top", new Vector3(0.03f, 0.2f, 0.02f), new Vector3(0.16f, 0.1f, 0.14f), bush, new Vector3(0, 25f, 0));
            });

            // Rock: fits any slot, lies on the slope.
            Save("Rock", VoxelPlaceableCategory.Decoration, VoxelSlotMask.Any, allowSlopes: true, align: true, VoxelWaterRule.LandOnly, root =>
            {
                Box(root, "Stone", new Vector3(0, 0.06f, 0), new Vector3(0.24f, 0.14f, 0.18f), stone, new Vector3(0, 20f, 6f));
                Box(root, "Chip", new Vector3(0.1f, 0.04f, 0.07f), new Vector3(0.1f, 0.08f, 0.09f), stone, new Vector3(10f, 50f, 0));
            });

            AssetDatabase.SaveAssets();
            AddDecorationsToPlacers("Tree", "Pine", "Bush", "Rock");
            Debug.Log($"Voxel Terrain: sample placeables created in {Folder}.");
            Selection.activeObject = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "/Tree.prefab");
        }

        /// <summary>Adds the decoration prefabs to the palette of every VoxelObjectPlacer in the open scenes (undoable).</summary>
        private static void AddDecorationsToPlacers(params string[] names)
        {
            foreach (VoxelObjectPlacer placer in Object.FindObjectsByType<VoxelObjectPlacer>(FindObjectsInactive.Include))
            {
                Undo.RecordObject(placer, "Add Sample Decorations");
                foreach (string n in names)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<VoxelPlaceable>($"{Folder}/{n}.prefab");
                    if (prefab != null) placer.AddToPalette(prefab);
                }
                EditorUtility.SetDirty(placer);
                PrefabUtility.RecordPrefabInstancePropertyModifications(placer);
            }
        }

        private static void Save(string name, VoxelPlaceableCategory category, VoxelSlotMask slots, bool allowSlopes,
                                 bool align, VoxelWaterRule water, System.Action<Transform> build)
        {
            var root = new GameObject(name);
            var placeable = root.AddComponent<VoxelPlaceable>();
            placeable.Category = category;
            placeable.Icon = AssetDatabase.LoadAssetAtPath<Sprite>($"{IconFolder}/Icon_{name}.png"); // null if there is none
            placeable.Slots = slots;
            placeable.AllowSlopes = allowSlopes;
            placeable.AlignToSurface = align;
            placeable.Water = water;
            build(root.transform);
            PrefabUtility.SaveAsPrefabAsset(root, $"{Folder}/{name}.prefab");
            Object.DestroyImmediate(root);
        }

        private static void Box(Transform parent, string name, Vector3 pos, Vector3 size, Material mat, Vector3 euler = default)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localEulerAngles = euler;
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }

        private static Material MakeMaterial(string name, Color color, float smoothness)
        {
            string path = $"{Folder}/Materials/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", color);
            mat.SetColor("_Color", color);
            mat.SetFloat("_Smoothness", smoothness);
            EditorUtility.SetDirty(mat);
            return mat;
        }
    }
}
