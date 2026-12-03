using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Tools > Voxel Terrain > Create Sample Placeables: builds a few simple decoration prefabs from primitives
    /// to try the slot system with (tree, pine, bush, rock) in <c>Assets/Prefabs/Placeables/Terrain</c>, then the
    /// railroad pieces (<see cref="VoxelSampleTracks"/>). They get their toolbar icon and are added to the palette
    /// of every <see cref="VoxelObjectPlacer"/> in the open scenes. Replace them with real models later; what
    /// matters is the <see cref="VoxelPlaceable"/> component and a pivot at the base of the model.
    /// <para>
    /// Pixel style: the parts are textured with the 16x16 <c>VoxelProp_*</c> textures in
    /// <c>Assets/Textures/Placeables</c> at the terrain's density (16 texels per voxel). Every part is a box mesh
    /// whose size is snapped to whole texels (1/16 voxel) and whose UVs are measured in voxels from the face
    /// corner, so each face shows whole, square pixels of the same size as the terrain's, never stretched.
    /// </para>
    /// <para>
    /// Rules: the decorations are tagged <see cref="DecorationTag"/> and can't be placed on a tile covered by a track
    /// (blocked by <see cref="VoxelSampleTracks.TrackTag"/>); the tracks clear decorations instead. Both tags are added to
    /// the project's Tag Manager if they're missing.
    /// </para>
    /// </summary>
    public static class VoxelSamplePlaceables
    {
        public const string Folder = "Assets/Prefabs/Placeables/Terrain"; // terrain decorations; track pieces are in Placeables/Track
        private const string IconFolder = "Assets/Textures/Icons";
        public const string TextureFolder = "Assets/Textures/Placeables";
        public const float TexelsPerVoxel = 16f; // same as the 16x16 tiles of VoxelAtlas.png
        /// <summary>Unity tag of the sample decorations (trees, bushes, rocks). Tracks remove objects with it.</summary>
        public const string DecorationTag = "Decoration";

        private static string currentPrefab; // names the mesh assets of the prefab being built

        [MenuItem("Tools/Voxel Terrain/Create Sample Placeables")]
        public static void Create()
        {
            Directory.CreateDirectory(Folder + "/Materials");
            Directory.CreateDirectory(Folder + "/Meshes");
            AssetDatabase.Refresh();
            EnsureTag(DecorationTag);
            EnsureTag(VoxelSampleTracks.TrackTag);

            Material wood = MakeMaterial(Folder, "Wood", "VoxelProp_Bark", new Color(0.45f, 0.3f, 0.18f));
            Material leaves = MakeMaterial(Folder, "Leaves", "VoxelProp_Leaves", new Color(0.2f, 0.55f, 0.2f));
            Material pine = MakeMaterial(Folder, "PineNeedles", "VoxelProp_PineNeedles", new Color(0.12f, 0.4f, 0.2f));
            Material bush = MakeMaterial(Folder, "BushLeaves", "VoxelProp_BushLeaves", new Color(0.3f, 0.6f, 0.22f));
            Material stone = MakeMaterial(Folder, "Stone", "VoxelProp_Stone", new Color(0.5f, 0.5f, 0.53f));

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
            VoxelSampleTracks.Create(); // and the railroad pieces
            Selection.activeObject = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "/Tree.prefab");
        }

        /// <summary>Adds the decoration prefabs to the palette of every decoration VoxelObjectPlacer in the open scenes (undoable).</summary>
        private static void AddDecorationsToPlacers(params string[] names)
        {
            foreach (VoxelObjectPlacer placer in Object.FindObjectsByType<VoxelObjectPlacer>(FindObjectsInactive.Include))
            {
                if (placer.Category != VoxelPlaceableCategory.Decoration) continue; // e.g. the railroad placer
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
            currentPrefab = name;
            var root = new GameObject(name);
            root.tag = DecorationTag;
            var placeable = root.AddComponent<VoxelPlaceable>();
            placeable.Category = category;
            placeable.Icon = AssetDatabase.LoadAssetAtPath<Sprite>($"{IconFolder}/Icon_{name}.png"); // null if there is none
            placeable.Slots = slots;
            placeable.AllowSlopes = allowSlopes;
            placeable.AlignToSurface = align;
            placeable.Water = water;
            placeable.Footprint = new List<Vector2Int>();                       // just its own tile
            placeable.BlockedByTags = new[] { VoxelSampleTracks.TrackTag };    // no trees on the rails
            placeable.ClearsTags = new string[0];
            build(root.transform);
            PrefabUtility.SaveAsPrefabAsset(root, $"{Folder}/{name}.prefab");
            Object.DestroyImmediate(root);
        }

        private static void Box(Transform parent, string name, Vector3 pos, Vector3 size, Material mat, Vector3 euler = default)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localEulerAngles = euler;
            go.GetComponent<MeshFilter>().sharedMesh = PixelBoxMesh($"{currentPrefab}_{name}", size);
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }

        /// <summary>Rounds a length to whole texels (1/16 voxel), at least one texel.</summary>
        private static float SnapToTexels(float length) => Mathf.Max(1f, Mathf.Round(length * TexelsPerVoxel)) / TexelsPerVoxel;

        /// <summary>
        /// A box centred on its origin, saved as <c>Meshes/{assetName}.asset</c> (updated in place if it exists, so
        /// prefabs keep their reference). Its size is snapped to whole texels, and every face's UVs run from 0 at
        /// the face corner in voxels, so a tiling 16x16 texture shows 16 square pixels per voxel, like the terrain.
        /// Side faces have V pointing up, so bark grain stays vertical.
        /// </summary>
        private static Mesh PixelBoxMesh(string assetName, Vector3 size)
        {
            size = new Vector3(SnapToTexels(size.x), SnapToTexels(size.y), SnapToTexels(size.z));
            Vector3 h = size * 0.5f;

            // normal, U axis, V axis
            var faces = new (Vector3 n, Vector3 u, Vector3 v)[]
            {
                (Vector3.right,   Vector3.back,    Vector3.up),
                (Vector3.left,    Vector3.forward, Vector3.up),
                (Vector3.forward, Vector3.right,   Vector3.up),
                (Vector3.back,    Vector3.left,    Vector3.up),
                (Vector3.up,      Vector3.right,   Vector3.forward),
                (Vector3.down,    Vector3.right,   Vector3.back),
            };

            var verts = new List<Vector3>(24);
            var normals = new List<Vector3>(24);
            var uvs = new List<Vector2>(24);
            var tris = new List<int>(36);
            foreach (var (n, u, v) in faces)
            {
                float hu = Mathf.Abs(Vector3.Dot(h, u)), hv = Mathf.Abs(Vector3.Dot(h, v));
                Vector3 centre = Vector3.Scale(n, h);
                int start = verts.Count;
                for (int i = 0; i < 4; i++)
                {
                    float su = i == 0 || i == 1 ? -1f : 1f;
                    float sv = i == 0 || i == 3 ? -1f : 1f;
                    verts.Add(centre + u * (su * hu) + v * (sv * hv));
                    normals.Add(n);
                    uvs.Add(new Vector2((su + 1f) * hu, (sv + 1f) * hv)); // in voxels: 1 UV = one 16 px tile
                }
                // Unity front faces: cross(b - a, c - a) points along the normal.
                bool flip = Vector3.Dot(Vector3.Cross(verts[start + 1] - verts[start], verts[start + 2] - verts[start]), n) < 0f;
                if (!flip) tris.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
                else tris.AddRange(new[] { start, start + 2, start + 1, start, start + 3, start + 2 });
            }

            string path = $"{Folder}/Meshes/{assetName}.asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool isNew = mesh == null;
            if (isNew) mesh = new Mesh();
            mesh.Clear();
            mesh.name = assetName;
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            if (isNew) AssetDatabase.CreateAsset(mesh, path);
            else EditorUtility.SetDirty(mesh);
            return mesh; // stays readable: the merged decoration mesh needs to read it
        }

        /// <summary>
        /// Adds a tag to the project's Tag Manager (ProjectSettings/TagManager.asset) if it isn't there yet. A tag must
        /// exist before an object can get it.
        /// </summary>
        internal static void EnsureTag(string tag)
        {
            Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
            if (assets == null || assets.Length == 0) return;
            var so = new SerializedObject(assets[0]);
            SerializedProperty tags = so.FindProperty("tags");
            for (int i = 0; i < tags.arraySize; i++)
                if (tags.GetArrayElementAtIndex(i).stringValue == tag) return;
            tags.InsertArrayElementAtIndex(tags.arraySize);
            tags.GetArrayElementAtIndex(tags.arraySize - 1).stringValue = tag;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(assets[0]);
            AssetDatabase.SaveAssetIfDirty(assets[0]); // project settings aren't written by SaveAssets unless dirty
            Debug.Log($"Voxel Terrain: added the tag '{tag}' to the Tag Manager.");
            if (EditorApplication.isPlaying)
                Debug.LogWarning($"Voxel Terrain: the tag '{tag}' was added in Play mode. Unity may not save project " +
                                 "settings then: run the menu again after leaving Play mode if the tag disappears.");
        }

        /// <summary>
        /// URP/Lit material <c>{folder}/Materials/{name}.mat</c> with the pixel texture as Base Map (white tint, matte,
        /// like Terrain.mat). If the texture is missing, falls back to a plain colour.
        /// </summary>
        internal static Material MakeMaterial(string folder, string name, string textureName, Color fallbackColor)
        {
            string path = $"{folder}/Materials/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TextureFolder}/{textureName}.png");
            Color color = texture != null ? Color.white : fallbackColor;
            if (texture == null) Debug.LogWarning($"Voxel Terrain: {TextureFolder}/{textureName}.png not found, {name} gets a plain colour.");
            mat.SetTexture("_BaseMap", texture);
            mat.SetTexture("_MainTex", texture);
            mat.SetTextureScale("_BaseMap", Vector2.one);
            mat.SetTextureOffset("_BaseMap", Vector2.zero);
            mat.SetColor("_BaseColor", color);
            mat.SetColor("_Color", color);
            mat.SetFloat("_Smoothness", 0f);
            mat.SetFloat("_Glossiness", 0f);
            EditorUtility.SetDirty(mat);
            return mat;
        }
    }
}
