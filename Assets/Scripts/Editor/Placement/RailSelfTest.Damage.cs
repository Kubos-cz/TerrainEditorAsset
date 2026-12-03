using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>The voxel damage checks of docs/TrainCollisions.md section 6.4.</summary>
    public static partial class RailSelfTest
    {
        private static void RunDamageChecks()
        {
            Check("Damage: a grid is saved for every vehicle", TestGridsSaved);
            Check("Damage: one mesher, the same mesh as the saved one", TestOneMesher);
            Check("Damage: crush keeps every voxel accounted for", TestCrushAccounted);
            Check("Damage: debris settles on the ground", () => WithWorld(TestDebrisSettles));
            Check("Damage: deleting a train removes its debris", () => WithWorld(TestDebrisDeleted));
        }

        private static string TestGridsSaved()
        {
            var sizes = new List<(string name, int voxels)>(VoxelSampleEngines.ModelSizes());
            string[] folders = new string[sizes.Count];
            for (int i = 0; i < folders.Length; i++) folders[i] = VoxelSampleEngines.Folder;
            var wagons = VoxelSampleRollingStock.ModelSizes();
            var all = new List<(string path, int voxels)>();
            foreach (var s in sizes) all.Add(($"{VoxelSampleEngines.Folder}/{s.name}.prefab", s.voxels));
            foreach (var s in wagons) all.Add(($"{VoxelSampleRollingStock.Folder}/{s.name}.prefab", s.voxels));
            foreach (var (path, voxels) in all)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) return $"{path} not found (run Create Sample Trains)";
                RollingStock stock = prefab.GetComponent<RollingStock>();
                if (stock == null || stock.voxelGrid == null) return $"{path} has no voxel grid (run Create Sample Engines / Rolling Stock)";
                if (stock.voxelGrid.cells.Length != voxels || stock.voxelGrid.colours.Length != voxels)
                    return $"{path}: {stock.voxelGrid.cells.Length} cells, the model has {voxels}";
            }
            return null;
        }

        private static RollingStock DieselPrefab() => Vehicle(VoxelSampleEngines.DieselPath);

        private static string TestOneMesher()
        {
            RollingStock diesel = DieselPrefab();
            VoxelVehicleGrid grid = diesel.voxelGrid;
            if (grid == null) return "no grid";
            var cells = new Dictionary<Vector3Int, int>();
            for (int i = 0; i < grid.cells.Length; i++) cells[grid.cells[i]] = grid.colours[i];
            var mesh = new Mesh();
            try
            {
                VoxelMesher.Build(cells, grid.paletteCount, mesh);
                Mesh saved = diesel.GetComponentInChildren<MeshFilter>().sharedMesh;
                return mesh.vertexCount == saved.vertexCount && mesh.vertexCount > 0
                    ? null
                    : $"{mesh.vertexCount} vertices, the saved mesh has {saved.vertexCount}";
            }
            finally { Object.DestroyImmediate(mesh); }
        }

        private static string TestCrushAccounted()
        {
            var host = Object.Instantiate(DieselPrefab());
            try
            {
                var damage = host.gameObject.AddComponent<VehicleDamage>();
                if (!damage.Setup(host, 5)) return "no body to draw";
                int before = damage.CellCount, zEnd = int.MinValue;
                foreach (Vector3Int cell in damage.Cells.Keys) zEnd = Mathf.Max(zEnd, cell.z);
                damage.Crush(1, 4);
                foreach (Vector3Int cell in damage.Cells.Keys)
                    if (cell.z > zEnd - 1) return $"a cell is left at z {cell.z}, the end wasn't shortened";
                if (damage.CellCount + damage.Loose.Count != before)
                    return $"{damage.CellCount} left + {damage.Loose.Count} loose != {before}";
                if (damage.Loose.Count == 0) return "nothing came loose";
                int loose = damage.Loose.Count, lowest = int.MaxValue;
                foreach (Vector3Int cell in damage.Cells.Keys) lowest = Mathf.Min(lowest, cell.z);
                damage.Crush(-1, 3);
                foreach (Vector3Int cell in damage.Cells.Keys)
                    if (cell.z < lowest + 1) return $"the B end isn't crushed: a cell at z {cell.z}";
                if (damage.CellCount + damage.Loose.Count != before) return "the B end lost cells";
                damage.Rebuild();
                return host.GetComponentInChildren<MeshFilter>().sharedMesh.vertexCount > 0 ? null : "an empty mesh";
            }
            finally { Object.DestroyImmediate(host.gameObject); }
        }

        private static string TestDebrisSettles(TestWorld t)
        {
            BuildLine(t);
            string problem = FullSpeed(t, out TrainController a, out TrainController b);
            if (problem != null) return problem;
            int cubes = 0, resting = 0;
            foreach (TrainController train in new[] { a, b })
                foreach (GameObject holder in train.CrashObjects)
                {
                    var debris = holder.GetComponent<CrashDebris>();
                    if (debris == null || debris.Count == 0) continue;
                    for (int i = 0; i < 6 * 60 + 1; i++) debris.Step(1f / 60f);
                    if (debris.Moving) return "debris still moving after 6 s";
                    cubes += debris.Count;
                    foreach (Vector3 at in debris.RestingPositions)
                    {
                        resting++;
                        if (!WreckPose.TryGround(t.World, at, out float ground)) return "a cube is off the map";
                        float above = at.y - ground;
                        if (above < -0.001f || above > VoxelMesher.Texel * 3.6f) return $"a cube rests {above:0.000} above the ground";
                    }
                }
            if (cubes == 0) return "the crash made no debris";
            return resting == cubes ? null : $"{resting} of {cubes} cubes rest";
        }

        private static string TestDebrisDeleted(TestWorld t)
        {
            BuildLine(t);
            string problem = FullSpeed(t, out TrainController a, out TrainController b);
            if (problem != null) return problem;
            var holders = new List<GameObject>();
            foreach (TrainController train in new[] { a, b }) holders.AddRange(train.CrashObjects);
            if (holders.Count == 0) return "no debris made";
            t.Lines.DeleteTrain(a);
            t.Lines.DeleteTrain(b);
            foreach (GameObject holder in holders)
                if (holder != null) return "a debris object is still there";
            return null;
        }
    }
}
