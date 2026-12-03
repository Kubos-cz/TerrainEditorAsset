using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace TerrainEditor
{
    /// <summary>
    /// Tools > Voxel Terrain > Create Sample Trains (also run by Create Sample Track Pieces):
    /// <list type="bullet">
    /// <item>gives <c>Train_Engine.prefab</c> its <see cref="TrainController"/>,</item>
    /// <item>builds <c>Placeables/Stop/Stop_Sign.prefab</c>, a <see cref="TrackStop"/> for edge slots of track tiles,</item>
    /// <item>gives every <see cref="VoxelWorld"/> in the open scenes (in its prefab when it is a prefab instance,
    /// e.g. World.prefab) a <see cref="RailNetwork"/>, <see cref="RailLines"/>, a <see cref="RollingStockCatalog"/>
    /// with the sample engines and wagons, the <see cref="TrainTool"/>, the <see cref="RailScreens"/> and a Stop placer with its toolbar
    /// button (U).</item>
    /// </list>
    /// </summary>
    public static class VoxelSampleTrains
    {
        public const string EnginePath = "Assets/Prefabs/Placeables/Trains/Train_Engine.prefab";
        public const string StopFolder = "Assets/Prefabs/Placeables/Stop";
        public const string StopPath = StopFolder + "/Stop_Sign.prefab";
        /// <summary>Unity tag of stop signs.</summary>
        public const string StopTag = "Stop";
        private const string SignMaterialPath = "Assets/Prefabs/Placeables/Trains/Materials/TrainFront.mat";
        private const string StopIconPath = "Assets/Textures/Icons/Icon_Stop.png";

        [MenuItem("Tools/Voxel Terrain/Create Sample Trains")]
        public static void Create()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Voxel Terrain: run Create Sample Trains with Play mode stopped (tags added in Play mode are lost).");
                return;
            }
            VoxelSamplePlaceables.EnsureTag(VoxelSampleTracks.TrackTag);
            VoxelSamplePlaceables.EnsureTag(StopTag);

            TrainController placeholder = SetUpEngine();
            var engines = new List<TrainController>();
            // The voxel engines take their settings from the placeholder; it is only offered if none could be built.
            if (placeholder != null) engines = VoxelSampleEngines.SaveAll();
            if (placeholder != null && engines.Count == 0) engines.Add(placeholder);
            List<RollingStock> wagons = VoxelSampleRollingStock.SaveAll();
            VoxelPlaceable stop = SaveStopSign();
            var (signal, oneWaySignal) = VoxelSampleSignals.SaveAll();
            AssetDatabase.SaveAssets();
            if (stop == null) return;
            SetUpWorlds(stop, engines, wagons);
            ForEachWorld((go, undo) => VoxelSampleSignals.SetUpTool(go, signal, oneWaySignal, undo));
            RTSToolbarMenu.ResetButtons();
            RollingStockImages.RenderAll(); // last: it needs the saved prefabs
            Debug.Log("Voxel Terrain: sample trains and stops set up.");
        }

        private static TrainController SetUpEngine()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(EnginePath);
            if (prefab == null)
            {
                Debug.LogWarning($"Voxel Terrain: {EnginePath} not found, no engine to place.");
                return null;
            }
            // Unity adds a missing RollingStock by itself on load (TrainController requires it), with wagon defaults
            // and unsaved, so the kind is checked too.
            if (!prefab.TryGetComponent(out TrainController _) || !prefab.TryGetComponent(out RollingStock stock) ||
                stock.kind != RollingStockKind.Engine || !File.ReadAllText(EnginePath).Contains("displayName:"))
            {
                GameObject contents = PrefabUtility.LoadPrefabContents(EnginePath);
                VoxelSampleEngines.SetStock(contents, "Placeholder Engine", RollingStockKind.Engine, mass: 195f, power: 3300f);
                if (!contents.TryGetComponent(out TrainController _)) contents.AddComponent<TrainController>();
                PrefabUtility.SaveAsPrefabAsset(contents, EnginePath);
                PrefabUtility.UnloadPrefabContents(contents);
            }
            return AssetDatabase.LoadAssetAtPath<GameObject>(EnginePath).GetComponent<TrainController>();
        }

        /// <summary>
        /// Offers the engines in the <see cref="TrainTool"/> of every <see cref="VoxelWorld"/> in the open scenes (in
        /// its prefab when the world is a prefab instance), through its catalog. Worlds without the tool are left alone.
        /// </summary>
        public static void AddEngines(IReadOnlyList<TrainController> engines)
        {
            ForEachWorld((go, undo) =>
            {
                if (go.TryGetComponent(out TrainTool _)) FillCatalog(go, engines, null, undo);
            });
        }

        /// <summary>Offers the wagons in the train window of every world that has the <see cref="TrainTool"/>.</summary>
        public static void AddWagons(IReadOnlyList<RollingStock> wagons)
        {
            ForEachWorld((go, undo) =>
            {
                if (go.TryGetComponent(out TrainTool _)) FillCatalog(go, null, wagons, undo);
            });
        }

        private static void FillCatalog(GameObject go, IReadOnlyList<TrainController> engines,
                                        IReadOnlyList<RollingStock> wagons, bool undo)
        {
            RollingStockCatalog catalog = Ensure<RollingStockCatalog>(go, undo);
            if (undo) Undo.RecordObject(catalog, "Add Sample Rolling Stock");
            if (engines != null)
                foreach (TrainController engine in engines) catalog.AddEngine(engine);
            if (wagons != null)
                foreach (RollingStock wagon in wagons) catalog.Add(wagon);
            EditorUtility.SetDirty(catalog);
        }

        #region Stop sign

        private static VoxelPlaceable SaveStopSign()
        {
            Directory.CreateDirectory(StopFolder + "/Materials");
            AssetDatabase.Refresh();
            Material pole = PoleMaterial();
            var sign = AssetDatabase.LoadAssetAtPath<Material>(SignMaterialPath);
            if (sign == null) Debug.LogWarning($"Voxel Terrain: {SignMaterialPath} not found.");

            var root = new GameObject("Stop_Sign");
            root.tag = StopTag;
            var placeable = root.AddComponent<VoxelPlaceable>();
            placeable.DisplayName = "Stop";
            placeable.Category = VoxelPlaceableCategory.Stop;
            placeable.Icon = AssetDatabase.LoadAssetAtPath<Sprite>(StopIconPath);
            placeable.Slots = VoxelSlotMask.Edges;
            placeable.AllowSlopes = true;
            placeable.AlignToSurface = false;
            placeable.Water = VoxelWaterRule.LandOnly;
            placeable.Footprint = new List<Vector2Int>();
            placeable.BlockedByTags = new string[0]; // it stands beside the track, on the track's tile
            placeable.ClearsTags = new string[0];
            placeable.RequiresTags = new[] { VoxelSampleTracks.TrackTag };
            root.AddComponent<TrackStop>();

            Box(root.transform, "Pole", new Vector3(0f, 0.3f, 0f), new Vector3(0.06f, 0.6f, 0.06f), pole);
            Box(root.transform, "Sign", new Vector3(0f, 0.6f, 0f), new Vector3(0.32f, 0.22f, 0.04f), sign);

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, StopPath);
            Object.DestroyImmediate(root);
            return saved.GetComponent<VoxelPlaceable>();
        }

        private static Material PoleMaterial()
        {
            const string path = StopFolder + "/Materials/Pole.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            var grey = new Color(0.5f, 0.52f, 0.55f);
            material.SetColor("_BaseColor", grey);
            material.SetColor("_Color", grey);
            material.SetFloat("_Smoothness", 0f);
            material.SetFloat("_Glossiness", 0f);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static void Box(Transform parent, string name, Vector3 position, Vector3 size, Material material)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localScale = size;
            if (material != null) go.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        #endregion

        #region Worlds

        /// <summary>Worlds that are prefab instances are set up in their prefab, so the change isn't a scene override.</summary>
        private static void SetUpWorlds(VoxelPlaceable stop, IReadOnlyList<TrainController> engines,
                                        IReadOnlyList<RollingStock> wagons) =>
            ForEachWorld((go, undo) => SetUpWorld(go, stop, engines, wagons, undo));

        /// <summary>Runs <paramref name="setUp"/> on every world (undo = false inside a prefab, which is saved afterwards).</summary>
        internal static void ForEachWorld(System.Action<GameObject, bool> setUp)
        {
            var owners = new HashSet<GameObject>();
            var prefabPaths = new HashSet<string>();
            foreach (VoxelWorld world in Object.FindObjectsByType<VoxelWorld>(FindObjectsInactive.Include))
            {
                if (PrefabUtility.IsPartOfPrefabInstance(world))
                    prefabPaths.Add(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(world));
                else
                    owners.Add(world.gameObject);
            }
            if (owners.Count == 0 && prefabPaths.Count == 0)
                Debug.LogWarning("Voxel Terrain: no VoxelWorld in the open scenes, so nothing got the rail components.");

            foreach (string path in prefabPaths)
            {
                GameObject contents = PrefabUtility.LoadPrefabContents(path);
                foreach (VoxelWorld world in contents.GetComponentsInChildren<VoxelWorld>(true))
                    setUp(world.gameObject, false);
                PrefabUtility.SaveAsPrefabAsset(contents, path);
                PrefabUtility.UnloadPrefabContents(contents);
            }

            foreach (GameObject go in owners) setUp(go, true);
        }

        private static void SetUpWorld(GameObject go, VoxelPlaceable stop, IReadOnlyList<TrainController> engines,
                                       IReadOnlyList<RollingStock> wagons, bool undo)
        {
            FillCatalog(go, engines, wagons, undo);
            Ensure<RailNetwork>(go, undo);
            Ensure<RailLines>(go, undo);
            SetUpTrainTool(go, engines.Count > 0 ? engines[0] : null, undo);
            SetUpScreens(go, undo);
            SetUpStopPlacer(go, stop, undo);
        }

        private static void SetUpTrainTool(GameObject go, TrainController engine, bool undo)
        {
            TrainTool tool = Ensure<TrainTool>(go, undo);
            var so = new SerializedObject(tool);
            if (engine != null) so.FindProperty("enginePrefab").objectReferenceValue = engine;
            so.FindProperty("trainIcon").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Sprite>(TrainTool.TrainIconPath);
            so.FindProperty("toolbarTooltip").stringValue = "Engines (Y)";
            if (undo) so.ApplyModifiedProperties();
            else so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(tool);
        }

        private static void SetUpScreens(GameObject go, bool undo)
        {
            RailScreens screens = Ensure<RailScreens>(go, undo);
            var so = new SerializedObject(screens);
            so.FindProperty("trainsIcon").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Sprite>(TrainTool.TrainIconPath);
            so.FindProperty("linesIcon").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Sprite>(TrainTool.LineIconPath);
            so.FindProperty("mapIcon").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Textures/Icons/Icon_Map.png");
            if (undo) so.ApplyModifiedProperties();
            else so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(screens);
        }

        private static T Ensure<T>(GameObject go, bool undo) where T : Component
        {
            if (go.TryGetComponent(out T existing)) return existing;
            return undo ? Undo.AddComponent<T>(go) : go.AddComponent<T>();
        }

        private static void SetUpStopPlacer(GameObject go, VoxelPlaceable stop, bool undo)
        {
            VoxelObjectPlacer placer = null;
            foreach (VoxelObjectPlacer p in go.GetComponents<VoxelObjectPlacer>())
                if (p.Category == VoxelPlaceableCategory.Stop) { placer = p; break; }

            if (placer == null)
            {
                placer = undo ? Undo.AddComponent<VoxelObjectPlacer>(go) : go.AddComponent<VoxelObjectPlacer>();
                var so = new SerializedObject(placer);
                so.FindProperty("category").intValue = (int)VoxelPlaceableCategory.Stop;
                so.FindProperty("toolbarButtonId").stringValue = "stop";
                so.FindProperty("toolbarTooltip").stringValue = "Stops (U)";
                so.FindProperty("toolbarIcon").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Sprite>(StopIconPath);
#if ENABLE_INPUT_SYSTEM
                so.FindProperty("toggleKey").intValue = (int)Key.U;
#else
                so.FindProperty("toggleKey").intValue = (int)KeyCode.U;
#endif
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            else if (undo)
            {
                Undo.RecordObject(placer, "Add Sample Stops");
            }

            placer.AddToPalette(stop);
            EditorUtility.SetDirty(placer);
        }

        #endregion
    }
}
