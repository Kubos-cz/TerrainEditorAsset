using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Tools > Voxel Terrain > Crash Lab (Play mode only; docs/CrashTimeline.md phase R4): stages a crash on a clear flat
    /// stretch of the world so it can be looked at and tuned: head-on, rear-end, on a curve and on a bridge, with a seed and
    /// slow motion. It is for looking at crashes, not part of the game. *Reset* takes it all away again.
    /// </summary>
    public static class CrashLab
    {
        public enum Kind { HeadOn, RearEnd, Curve, Bridge, Freight }

        private const string TrackFolder = "Assets/Prefabs/Placeables/Track";
        private const string EngineFolder = "Assets/Prefabs/Placeables/Trains/Engines";
        private const string WagonFolder = "Assets/Prefabs/Placeables/Trains/RollingStock";

        private static readonly List<(VoxelTerrain block, GameObject piece)> pieces = new List<(VoxelTerrain, GameObject)>();
        private static readonly List<(VoxelTerrain block, int x, int z, int height)> heights = new List<(VoxelTerrain, int, int, int)>();
        private static readonly List<TrainController> trains = new List<TrainController>();

        /// <summary>The trains the lab made (for the window and the checks).</summary>
        public static IReadOnlyList<TrainController> Trains => trains;

        private static void Set(object target, string name, object value) =>
            target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);

        /// <summary>Stages a crash. Returns what it did, or why it couldn't.</summary>
        /// <summary>Cars behind each engine on the straight line crashes (the sample has 4).</summary>
        public static int Cars = 4;

        public static string Build(Kind kind, int seed)
        {
            if (!Application.isPlaying) return "Enter Play mode first.";
            var world = Object.FindAnyObjectByType<VoxelWorld>();
            if (world == null) return "No VoxelWorld in the scene.";
            Reset();

            var network = world.GetComponent<RailNetwork>() ?? world.gameObject.AddComponent<RailNetwork>();
            var structures = world.GetComponent<TrackStructures>() ?? world.gameObject.AddComponent<TrackStructures>();
            // The World's settings stay as the game has them (Generate Colliders off): a crash brings its own ground.
            network.Accidents = true;
            network.CrashSeed = seed;

            // Longer trains need a longer line: about 1.25 tiles a car beyond the 4 of the sample.
            float extra = kind == Kind.Curve ? 0f : Mathf.Max(0, Cars - 4) * 1.25f;
            int length = kind == Kind.Curve ? 8 : 28 + 4 * Mathf.CeilToInt(extra * 2f / 4f), width = kind == Kind.Curve ? 8 : 5;
            if (!FindSite(world, length, width, kind == Kind.Bridge, out VoxelTerrain block, out int x0, out int z0, out int level))
                return "Found no clear flat stretch of ground for it.";

            bool freight = kind == Kind.Freight;
            var engine = AssetDatabase.LoadAssetAtPath<TrainController>($"{EngineFolder}/{(freight ? "Engine_Diesel_BNSF" : "Engine_Diesel_E9")}.prefab");
            var coach = AssetDatabase.LoadAssetAtPath<RollingStock>($"{WagonFolder}/Wagon_Coach.prefab");
            // A freight train: flatbeds, a hopper and a tank, the low, light cars that pile up and cross.
            RollingStock[] consist = freight
                ? new[] { "Wagon_Flatbed", "Wagon_Hopper", "Wagon_Flatbed", "Wagon_Tank" }
                    .Select(n => AssetDatabase.LoadAssetAtPath<RollingStock>($"{WagonFolder}/{n}.prefab")).ToArray()
                : new[] { coach };
            if (engine == null || coach == null || consist.Any(c => c == null)) return "The sample trains are missing (Tools > Voxel Terrain > Create Sample Trains).";

            TrainController a, b2;
            if (kind == Kind.Curve)
            {
                // The sample oval, with its lower left corner at (x0, z0): the trains meet in its top left curve.
                int ox = x0 - 10 + 1, oz = z0 - 8 + 1;
                Place(block, "Track_Curve", 10 + ox, 12 + oz, 0);
                Place(block, "Track_Straight", 13 + ox, 14 + oz, 1);
                Place(block, "Track_Curve", 14 + ox, 14 + oz, 1);
                Place(block, "Track_Straight", 16 + ox, 11 + oz, 2);
                Place(block, "Track_Curve", 16 + ox, 10 + oz, 2);
                Place(block, "Track_Straight", 13 + ox, 8 + oz, 3);
                Place(block, "Track_Curve", 12 + ox, 8 + oz, 3);
                Place(block, "Track_Straight", 10 + ox, 11 + oz, 0);
                network.EnsureBuilt();
                a = Make(world, network, engine, consist, new TrackPosition { Segment = SegmentAt(network, block, 10 + ox, 11 + oz), S = 0.6f, Dir = 1 }, 2, true);
                b2 = Make(world, network, engine, consist, new TrackPosition { Segment = SegmentAt(network, block, 13 + ox, 14 + oz), S = 0.6f, Dir = -1 }, 2, true);
                if (a == null || b2 == null) return "Couldn't put the trains on the oval.";
                Frame(world, a.Front.Position, 10f, 70f, 45f);
            }
            else
            {
                var piece = AssetDatabase.LoadAssetAtPath<GameObject>($"{TrackFolder}/Track_Long.prefab").GetComponent<VoxelPlaceable>();
                if (kind == Kind.Bridge)
                {
                    // Dig the ground away under the middle of the line: the track runs over a bridge.
                    for (int dz = 6; dz < 22; dz++)
                        for (int dx = -4; dx <= 4; dx++)
                        {
                            int x = x0 + dx, z = z0 + dz;
                            GameObject tree = block.GetObject(x, z, VoxelSlot.Center);
                            if (tree != null) block.RemoveObject(tree);
                            heights.Add((block, x, z, block.GetHeight(x, z)));
                            block.SetHeight(x, z, level - 3);
                        }
                    block.Rebuild();
                }
                for (int i = 0; i < length / 4; i++)
                {
                    GameObject go = block.PlaceTrack(piece, x0, z0 + i * 4, 0, level);
                    if (go == null) return "Couldn't lay the track.";
                    pieces.Add((block, go));
                }
                network.EnsureBuilt();
                structures.Refresh();
                int cars = Mathf.Max(1, Cars);
                if (kind == Kind.RearEnd)
                {
                    b2 = Make(world, network, engine, consist, At(network, block, x0, z0, 24.5f + 2f * extra, 1), cars, false);
                    a = Make(world, network, engine, consist, At(network, block, x0, z0, 11.5f + extra, 1), cars, true);
                }
                else
                {
                    a = Make(world, network, engine, consist, At(network, block, x0, z0, 11.5f + extra, 1), cars, true);
                    b2 = Make(world, network, engine, consist, At(network, block, x0, z0, 17.5f + extra, -1), cars, true);
                }
                if (a == null || b2 == null) return "Couldn't put the trains on the track.";
                Frame(world, (a.Front.Position + b2.Front.Position) * 0.5f, 15f, 62f, 32f);
            }
            return $"{kind}: staged, seed {seed}. Slow motion is {(CrashConstants.CrashTimeScale < 1f ? "on" : "off")}.";
        }

        /// <summary>Takes the staged crash away: trains, track and any dug ground.</summary>
        public static void Reset()
        {
            var lines = Object.FindAnyObjectByType<RailLines>();
            foreach (TrainController train in trains.ToArray())
            {
                if (train == null) continue;
                if (lines != null) lines.DeleteTrain(train);
                else Object.Destroy(train.gameObject);
            }
            trains.Clear();
            foreach (var (block, go) in pieces)
                if (block != null && go != null) block.RemoveObject(go);
            pieces.Clear();
            var touched = new HashSet<VoxelTerrain>();
            for (int i = heights.Count - 1; i >= 0; i--)
            {
                var (block, x, z, h) = heights[i];
                if (block == null) continue;
                block.SetHeight(x, z, h);
                touched.Add(block);
            }
            heights.Clear();
            foreach (VoxelTerrain block in touched) block.Rebuild();
        }

        /// <summary>Slow motion for the crash timeline (30 % speed) or normal.</summary>
        public static void SlowMotion(bool on) => CrashConstants.CrashTimeScale = on ? 0.3f : 1f;

        private static void Place(VoxelTerrain block, string name, int x, int z, int rotation)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{TrackFolder}/{name}.prefab").GetComponent<VoxelPlaceable>();
            GameObject go = block.PlaceObject(prefab, x, z, VoxelSlot.Center, rotation);
            if (go != null) pieces.Add((block, go));
        }

        private static Segment SegmentAt(RailNetwork network, VoxelTerrain block, int x, int z)
        {
            GameObject go = block.GetObject(x, z, VoxelSlot.Center);
            foreach (Segment s in network.Segments)
                if (s.Instance == go) return s;
            return null;
        }

        private static TrackPosition At(RailNetwork network, VoxelTerrain block, int x, int z, float along, int dir)
        {
            int i = (int)(along / 4f);
            return new TrackPosition { Segment = network.GetSegment(block.GetObject(x, z + i * 4, VoxelSlot.Center), 0), S = along - i * 4, Dir = dir };
        }

        private static TrainController Make(VoxelWorld world, RailNetwork network, TrainController engine, RollingStock[] consist,
                                            TrackPosition front, int cars, bool running)
        {
            if (!front.IsValid) return null;
            TrainController train = Object.Instantiate(engine, world.transform);
            train.Init(network, front);
            for (int i = 0; i < cars; i++) train.AddCar(consist[i % consist.Length]);
            train.name = train.TrainName;
            if (running) train.StartEngine();
            trains.Add(train);
            return train;
        }

        private static void Frame(VoxelWorld world, Vector3 focus, float distance, float yaw, float pitch)
        {
            var rts = Object.FindAnyObjectByType<VoxelRTSCamera>();
            if (rts == null) return;
            foreach (string n in new[] { "focus", "targetFocus" }) Set(rts, n, focus);
            foreach (string n in new[] { "yaw", "targetYaw" }) Set(rts, n, yaw);
            foreach (string n in new[] { "pitch", "targetPitch" }) Set(rts, n, pitch);
            foreach (string n in new[] { "distance", "targetDistance" }) Set(rts, n, distance);
        }

        /// <summary>A flat, dry, clear stretch of ground; for a bridge, one with room to dig 3 voxels down.</summary>
        private static bool FindSite(VoxelWorld world, int length, int width, bool bridge, out VoxelTerrain found, out int x0, out int z0,
                                     out int level)
        {
            found = null;
            x0 = z0 = level = 0;
            int half = width / 2 + 1;
            foreach (VoxelTerrain block in world.Blocks)
                for (int x = half + 1; x < block.SizeX - half - 1; x++)
                for (int z = 1; z + length + 1 < block.SizeZ; z += 2)
                {
                    int h = block.GetHeight(x, z);
                    if (bridge && h < 4) continue;
                    bool ok = true;
                    for (int dz = 0; dz < length && ok; dz++)
                        for (int dx = -half; dx <= half && ok; dx++)
                        {
                            int cx = x + dx, cz = z + dz;
                            ok = block.GetHeight(cx, cz) == h && !block.HasWater(cx, cz) &&
                                 block.GetObject(cx, cz, VoxelSlot.Center) == null;
                        }
                    if (!ok) continue;
                    found = block;
                    x0 = x;
                    z0 = z;
                    level = h;
                    return true;
                }
            return false;
        }
    }

    /// <summary>The lab's window: the four crashes, a seed, slow motion and reset.</summary>
    public class CrashLabWindow : EditorWindow
    {
        private int seed = 55;
        private bool slow;
        private string status = "";

        [MenuItem("Tools/Voxel Terrain/Crash Lab")]
        private static void Open() => GetWindow<CrashLabWindow>("Crash Lab").Show();

        private void OnGUI()
        {
            EditorGUILayout.HelpBox("Play mode only. Stages a crash on a clear flat stretch of the world (the " +
                                    "world as the game has it) so it can be looked at and tuned.", MessageType.None);
            seed = EditorGUILayout.IntField("Seed", seed);
            CrashLab.Cars = Mathf.Clamp(EditorGUILayout.IntField("Cars per train", CrashLab.Cars), 1, 16);
            bool nowSlow = EditorGUILayout.Toggle("Slow motion (30 %)", slow);
            if (nowSlow != slow)
            {
                slow = nowSlow;
                CrashLab.SlowMotion(slow);
            }
            using (new EditorGUI.DisabledScope(!Application.isPlaying))
            {
                foreach (CrashLab.Kind kind in new[] { CrashLab.Kind.HeadOn, CrashLab.Kind.RearEnd, CrashLab.Kind.Curve, CrashLab.Kind.Bridge, CrashLab.Kind.Freight })
                    if (GUILayout.Button(kind == CrashLab.Kind.HeadOn ? "Head-on" : kind == CrashLab.Kind.RearEnd ? "Rear-end" :
                                         kind == CrashLab.Kind.Curve ? "On a curve" : kind == CrashLab.Kind.Bridge ? "On a bridge" : "Freight head-on"))
                        status = CrashLab.Build(kind, seed);
                if (GUILayout.Button("Reset"))
                {
                    CrashLab.Reset();
                    status = "Reset.";
                }
            }
            EditorGUILayout.LabelField(status, EditorStyles.wordWrappedLabel);

            // The damage constants of docs/CrashCrumple.md, live: they take effect on the next crash.
            damage = EditorGUILayout.Foldout(damage, "Damage", true);
            if (damage)
            {
                CrashConstants.HitScale = EditorGUILayout.FloatField("Hit scale (J)", CrashConstants.HitScale);
                CrashConstants.CrumpleMax = EditorGUILayout.Slider("Crumple max (texels)", CrashConstants.CrumpleMax, 4f, 20f);
                CrashConstants.RateScale = EditorGUILayout.Slider("Crumple rate (texels/s per m/s)", CrashConstants.RateScale, 0.5f, 5f);
                CrashConstants.SprayScale = EditorGUILayout.Slider("Spray speed", CrashConstants.SprayScale, 0.1f, 1f);
                CrashConstants.FlierShare = EditorGUILayout.Slider("Share of fliers", CrashConstants.FlierShare, 0f, 0.5f);
                logDebris = EditorGUILayout.Toggle("Log debris", logDebris);
                if (GUILayout.Button("Defaults"))
                {
                    CrashConstants.HitScale = 2.0e6f;
                    CrashConstants.CrumpleMax = 12f;
                    CrashConstants.RateScale = 1.5f;
                    CrashConstants.SprayScale = 0.35f;
                    CrashConstants.FlierShare = 0.12f;
                }
            }
            CrashDebris.LogPieces = logDebris;
        }

        private bool damage, logDebris;
    }
}
