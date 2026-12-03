using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace TerrainEditor
{
    /// <summary>
    /// Tools > Voxel Terrain > Render Rolling Stock Images (also run by Create Sample Trains): renders the side view
    /// of every prefab with a <see cref="RollingStock"/> under <c>Placeables/Trains</c> into
    /// <c>Textures/RollingStock/Side_{prefab}.png</c> and assigns it as the prefab's side image.
    /// <para>
    /// The camera is orthographic, on the -X side, so the A (cab) end is on the left. The scale is 4 pixels per texel
    /// (64 per tile), the width is the vehicle's length and the height 24 texels from face height up.
    /// </para>
    /// </summary>
    public static class RollingStockImages
    {
        public const string Folder = "Assets/Textures/RollingStock";
        public const int PixelsPerTile = 64;
        public const int Height = 96; // 24 texels

        // One light from the camera's side and a little ambient: side faces come out close to their palette colours.
        private static readonly Vector3 LightDirection = new Vector3(1f, -0.45f, 0.2f);
        private const float LightIntensity = 1.1f;
        private static readonly Color Ambient = new Color(0.45f, 0.45f, 0.45f);

        public static string PathFor(string prefabName) => $"{Folder}/Side_{prefabName}.png";

        [MenuItem("Tools/Voxel Terrain/Render Rolling Stock Images")]
        public static void RenderAll()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Voxel Terrain: run Render Rolling Stock Images with Play mode stopped.");
                return;
            }
            Directory.CreateDirectory(Folder);
            AssetDatabase.Refresh();

            int rendered = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { VoxelSampleEngines.TrainsFolder }))
            {
                string prefabPath = AssetDatabase.GUIDToAssetPath(guid);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab == null || !prefab.TryGetComponent(out RollingStock stock)) continue;

                string imagePath = PathFor(prefab.name);
                Render(prefab, Mathf.RoundToInt(stock.length * PixelsPerTile), Height, imagePath);
                Sprite sprite = Import(imagePath);

                GameObject contents = PrefabUtility.LoadPrefabContents(prefabPath);
                contents.GetComponent<RollingStock>().sideImage = sprite;
                PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
                PrefabUtility.UnloadPrefabContents(contents);
                rendered++;
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"Voxel Terrain: rendered {rendered} rolling stock image(s) into {Folder}.");
        }

        /// <summary>Renders a copy of the prefab's meshes, alone in a preview scene, to a PNG.</summary>
        private static void Render(GameObject prefab, int width, int height, string path)
        {
            Scene scene = EditorSceneManager.NewPreviewScene();
            var target = new RenderTexture(new RenderTextureDescriptor(width, height, RenderTextureFormat.ARGB32, 24)
            {
                sRGB = true,
                msaaSamples = 1,
            }) { filterMode = FilterMode.Point };
            Texture2D image = null;
            RenderTexture previous = RenderTexture.active;
            bool lighting = false;
            try
            {
                GameObject model = Object.Instantiate(prefab);
                SceneManager.MoveGameObjectToScene(model, scene);
                model.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                Strip(model);

                var lightGo = new GameObject("Light");
                SceneManager.MoveGameObjectToScene(lightGo, scene);
                lightGo.transform.rotation = Quaternion.LookRotation(LightDirection);
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Directional;
                light.color = Color.white;
                light.intensity = LightIntensity;
                light.shadows = LightShadows.None;

                var cameraGo = new GameObject("Camera");
                SceneManager.MoveGameObjectToScene(cameraGo, scene);
                cameraGo.transform.SetPositionAndRotation(
                    new Vector3(-10f, height * 0.5f / PixelsPerTile, 0f), Quaternion.LookRotation(Vector3.right, Vector3.up));
                var camera = cameraGo.AddComponent<Camera>();
                camera.enabled = false;
                camera.scene = scene;
                camera.cameraType = CameraType.Game;
                camera.orthographic = true;
                camera.orthographicSize = height * 0.5f / PixelsPerTile;
                camera.aspect = (float)width / height;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 30f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0f, 0f, 0f, 0f);
                camera.allowMSAA = false;
                camera.allowHDR = false;
                UniversalAdditionalCameraData data = camera.GetUniversalAdditionalCameraData();
                data.renderPostProcessing = false;
                data.antialiasing = AntialiasingMode.None;
                data.renderShadows = false;

                // The preview scene's own lighting settings, not those of the open scene.
                lighting = Unsupported.SetOverrideLightingSettings(scene);
                if (lighting)
                {
                    RenderSettings.ambientMode = AmbientMode.Flat;
                    RenderSettings.ambientLight = Ambient;
                    RenderSettings.fog = false;
                }

                var request = new RenderPipeline.StandardRequest { destination = target };
                if (RenderPipeline.SupportsRenderRequest(camera, request)) RenderPipeline.SubmitRenderRequest(camera, request);
                else
                {
                    camera.targetTexture = target;
                    camera.Render();
                    camera.targetTexture = null;
                }

                RenderTexture.active = target;
                image = new Texture2D(width, height, TextureFormat.RGBA32, false);
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                image.Apply();

                // Hard edges only: a pixel is either the vehicle or nothing.
                Color32[] pixels = image.GetPixels32();
                for (int i = 0; i < pixels.Length; i++)
                    pixels[i] = pixels[i].a < 128 ? new Color32(0, 0, 0, 0) : new Color32(pixels[i].r, pixels[i].g, pixels[i].b, 255);
                FlattenTexels(pixels, width, height);
                image.SetPixels32(pixels);
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally
            {
                if (lighting) Unsupported.RestoreOverrideLightingSettings();
                RenderTexture.active = previous;
                if (image != null) Object.DestroyImmediate(image);
                EditorSceneManager.ClosePreviewScene(scene);
                target.Release();
                Object.DestroyImmediate(target);
            }
        }

        /// <summary>The lighting shades a face a few levels unevenly: every texel (4 x 4 pixels) that is wholly
        /// covered gets one colour. Blocks off the texel grid (the placeholder's cubes) are left as they are.</summary>
        private static void FlattenTexels(Color32[] pixels, int width, int height)
        {
            const int size = PixelsPerTile / 16; // pixels per texel (16 texels per tile)
            for (int by = 0; by + size <= height; by += size)
                for (int bx = 0; bx + size <= width; bx += size)
                {
                    Color32 sample = pixels[(by + 1) * width + bx + 1];
                    bool whole = true;
                    for (int y = by; y < by + size; y++)
                        for (int x = bx; x < bx + size; x++)
                            whole &= pixels[y * width + x].a == sample.a;
                    if (!whole) continue;
                    for (int y = by; y < by + size; y++)
                        for (int x = bx; x < bx + size; x++)
                            pixels[y * width + x] = sample;
                }
        }

        /// <summary>Leaves only the meshes, so no scripts run and nothing else shows.</summary>
        private static void Strip(GameObject model)
        {
            // The controller first: it requires the RollingStock, which can't be removed while it is there.
            foreach (TrainController controller in model.GetComponentsInChildren<TrainController>(true))
                Object.DestroyImmediate(controller);
            foreach (Component component in model.GetComponentsInChildren<Component>(true))
                if (component != null && !(component is Transform || component is MeshFilter || component is MeshRenderer))
                    Object.DestroyImmediate(component);
        }

        private static Sprite Import(string path)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.textureType = TextureImporterType.Sprite;
            settings.spriteMode = (int)SpriteImportMode.Single;
            settings.spritePixelsPerUnit = PixelsPerTile;
            settings.spriteAlignment = (int)SpriteAlignment.BottomCenter;
            settings.spritePivot = new Vector2(0.5f, 0f);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.filterMode = FilterMode.Point;
            settings.wrapMode = TextureWrapMode.Clamp;
            settings.mipmapEnabled = false;
            settings.alphaIsTransparency = true;
            settings.npotScale = TextureImporterNPOTScale.None;
            importer.SetTextureSettings(settings);
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }
    }
}
