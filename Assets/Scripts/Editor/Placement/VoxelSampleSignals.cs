using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Tools > Voxel Terrain > Create Sample Signals (also run by Create Sample Trains): the semaphore signals of
    /// docs/RailNetwork.md section 6.1 in <c>Assets/Prefabs/Placeables/Signal</c>, built of boxes (method B, sizes in
    /// texels), and the <see cref="SignalTool"/> on every world. The pivot is at the slot on the face with +Z facing
    /// the trains it governs and +X towards the track. Run with Play mode stopped: it adds the Signal tag.
    /// </summary>
    public static class VoxelSampleSignals
    {
        public const string Folder = "Assets/Prefabs/Placeables/Signal";
        public const string SignalPath = Folder + "/Signal_Semaphore.prefab";
        public const string OneWayPath = Folder + "/Signal_SemaphoreOneWay.prefab";
        public const string SignalTag = "Signal";
        private const float T = 1f / 16f;

        [MenuItem("Tools/Voxel Terrain/Create Sample Signals")]
        public static void Create()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Voxel Terrain: run Create Sample Signals with Play mode stopped (tags added in Play mode are lost).");
                return;
            }
            var (signal, oneWay) = SaveAll();
            AssetDatabase.SaveAssets();
            VoxelSampleTrains.ForEachWorld((go, undo) => SetUpTool(go, signal, oneWay, undo));
            Debug.Log($"Voxel Terrain: signals created in {Folder}.");
        }

        /// <summary>Builds both prefabs; returns (signal, one-way signal).</summary>
        internal static (VoxelPlaceable, VoxelPlaceable) SaveAll()
        {
            VoxelSamplePlaceables.EnsureTag(SignalTag);
            Directory.CreateDirectory(Folder + "/Materials");
            AssetDatabase.Refresh();
            var m = new Materials
            {
                masonry = AssetDatabase.LoadAssetAtPath<Material>(VoxelSampleTracks.StructureFolder + "/Materials/Masonry.mat"),
                mast = AssetDatabase.LoadAssetAtPath<Material>(VoxelSampleTracks.StructureFolder + "/Materials/Mast.mat"),
                red = Plain("SignalRed", "Universal Render Pipeline/Lit", new Color32(0xc4, 0x2a, 0x22, 0xff)),
                white = Plain("SignalWhite", "Universal Render Pipeline/Lit", new Color32(0xee, 0xec, 0xe4, 0xff)),
                dark = Plain("SignalDark", "Universal Render Pipeline/Lit", new Color32(0x26, 0x27, 0x2b, 0xff)),
                lampRed = Plain("SignalLampRed", "Universal Render Pipeline/Unlit", new Color32(0xff, 0x3a, 0x26, 0xff)),
                lampGreen = Plain("SignalLampGreen", "Universal Render Pipeline/Unlit", new Color32(0x4c, 0xff, 0x6a, 0xff)),
            };
            return (Save("Signal_Semaphore", "Signal", false, m), Save("Signal_SemaphoreOneWay", "One-way signal", true, m));
        }

        private struct Materials
        {
            public Material masonry, mast, red, white, dark, lampRed, lampGreen;
        }

        private static Material Plain(string name, string shaderName, Color color)
        {
            string path = $"{Folder}/Materials/{name}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(Shader.Find(shaderName) ?? Shader.Find("Standard"));
                AssetDatabase.CreateAsset(material, path);
            }
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0f);
            material.SetColor("_BaseColor", color);
            material.SetColor("_Color", color);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static VoxelPlaceable Save(string name, string displayName, bool oneWay, Materials m)
        {
            var root = new GameObject(name) { tag = SignalTag };
            var placeable = root.AddComponent<VoxelPlaceable>();
            placeable.DisplayName = displayName;
            placeable.Category = VoxelPlaceableCategory.Signal;
            placeable.Icon = AssetDatabase.LoadAssetAtPath<Sprite>(oneWay ? SignalTool.OneWayIconPath : SignalTool.SignalIconPath);
            placeable.Slots = VoxelSlotMask.Edges;
            placeable.AllowSlopes = true;
            placeable.AlignToSurface = false;
            placeable.Water = VoxelWaterRule.LandOnly;
            placeable.Footprint = new List<Vector2Int>();
            placeable.BlockedByTags = new string[0];
            placeable.ClearsTags = new string[0];
            placeable.RequiresTags = new[] { VoxelSampleTracks.TrackTag };
            var signal = root.AddComponent<TrackSignal>();
            var so = new SerializedObject(signal);
            so.FindProperty("oneWay").boolValue = oneWay;
            so.ApplyModifiedPropertiesWithoutUndo();

            Transform r = root.transform;
            Box(r, "Base", new Vector3(0f, 0.5f, 0f), new Vector3(3f, 1f, 3f), m.masonry);
            Box(r, "Mast", new Vector3(0f, 14f, 0f), new Vector3(1f, 26f, 1f), m.mast);
            Box(r, "Finial", new Vector3(0f, 27.5f, 0f), new Vector3(1f, 1f, 1f), m.dark);

            // The arm pivots on the mast at y 23, in front of it, pointing at the track (+X).
            var arm = new GameObject(TrackSignal.ArmName).transform;
            arm.SetParent(r, false);
            arm.localPosition = new Vector3(0f, 23f, 1f) * T;
            Box(arm, "Blade", new Vector3(3f, 0f, 0f), new Vector3(5f, 2f, 1f), m.red);
            Box(arm, "Band", new Vector3(6f, 0f, 0f), new Vector3(1f, 2f, 1f), m.white);
            Box(arm, "Tip", new Vector3(7f, 0f, 0f), new Vector3(1f, 2f, 1f), m.red);
            Box(arm, "Spectacle", new Vector3(-1f, 0f, 0f), new Vector3(2f, 2f, 1f), m.dark);
            Box(arm, TrackSignal.StopLampName, new Vector3(-1f, 0f, 0.75f), new Vector3(1f, 1f, 0.5f), m.lampRed);
            Box(arm, TrackSignal.ClearLampName, new Vector3(-1f, 0f, 0.75f), new Vector3(1f, 1f, 0.5f), m.lampGreen)
                .SetActive(false);

            if (oneWay)
            {
                // A white arrow on the outer side of the mast, pointing the governed way (-Z).
                Box(r, "Arrow", new Vector3(-1f, 12f, 0f), new Vector3(1f, 1f, 3f), m.white);
                Box(r, "ArrowHead", new Vector3(-1f, 12f, -1.5f), new Vector3(1f, 3f, 1f), m.white);
            }

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, $"{Folder}/{name}.prefab");
            Object.DestroyImmediate(root);
            return saved.GetComponent<VoxelPlaceable>();
        }

        /// <summary>A box, its centre and size in texels.</summary>
        private static GameObject Box(Transform parent, string name, Vector3 centre, Vector3 size, Material material)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = centre * T;
            go.transform.localScale = size * T;
            if (material != null) go.GetComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        /// <summary>Gives a world the Signals tool with both signals.</summary>
        internal static void SetUpTool(GameObject go, VoxelPlaceable signal, VoxelPlaceable oneWay, bool undo)
        {
            if (!go.TryGetComponent(out SignalTool tool))
                tool = undo ? Undo.AddComponent<SignalTool>(go) : go.AddComponent<SignalTool>();
            var so = new SerializedObject(tool);
            so.FindProperty("signalPrefab").objectReferenceValue = signal;
            so.FindProperty("oneWayPrefab").objectReferenceValue = oneWay;
            so.FindProperty("signalIcon").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Sprite>(SignalTool.SignalIconPath);
            so.FindProperty("oneWayIcon").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Sprite>(SignalTool.OneWayIconPath);
            so.FindProperty("overlayShader").objectReferenceValue = Shader.Find(TrackOverlay.ShaderName);
            if (undo) so.ApplyModifiedProperties();
            else so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(tool);
        }
    }
}
