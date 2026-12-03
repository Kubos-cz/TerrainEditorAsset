using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Runs the crash code once on tiny made-up data when Play starts. The Editor compiles each method the first time it
    /// runs (Mono's JIT), so the first crash after a script change used to cost about 100 ms spread over its first frames;
    /// done here it is paid at the start of Play instead. A built player compiles ahead of time and gets nothing from this
    /// but a fraction of a millisecond.
    /// </summary>
    public static class CrashWarmup
    {
        private static bool done;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Forget() => done = false;

        public static void Run()
        {
            if (done || !Application.isPlaying) return;
            done = true;

            // The model: a head-on of two short trains, and the older chain.
            ChainBody Body(float v, int train) => new ChainBody
            {
                Mass = 40000f, Length = 20f, Velocity = v, YieldBack = CrashConstants.EndYield, CrushBack = CrashConstants.EndCrush,
                YieldFront = CrashConstants.EndYield, CrushFront = CrashConstants.EndCrush, Train = train,
            };
            var bodies = new[] { Body(27f, 0), Body(27f, 0), Body(-27f, 1), Body(-27f, 1) };
            var input = new RunInput
            {
                Bodies = bodies, Coupled = new[] { true, false, true }, Braking = new[] { 5f, 5f, 5f, 5f },
                RoomPlus = new[] { 1e4f, 1e4f, 1e4f, 1e4f }, RoomMinus = new[] { 1e4f, 1e4f, 1e4f, 1e4f },
                StartAngle = new float[3], Facing = new[] { 1, 1, -1, -1 }, Seed = 55,
            };
            CrashRun.Run(input);
            CrashChain.Run(bodies, input.Coupled);

            // The damage and the debris, on a model of a few cells.
            var cells = new System.Collections.Generic.Dictionary<Vector3Int, int>();
            var grid = ScriptableObject.CreateInstance<VoxelVehicleGrid>();
            var list = new System.Collections.Generic.List<Vector3Int>();
            for (int x = 0; x < 4; x++)
                for (int y = 0; y < 4; y++)
                    for (int z = -8; z < 8; z++) list.Add(new Vector3Int(x, y, z));
            grid.cells = list.ToArray();
            grid.colours = new byte[list.Count];
            grid.paletteCount = 2;
            foreach (Vector3Int c in list) cells[c] = 0;
            var mesh = new Mesh();
            VoxelMesher.Build(cells, 2, mesh);

            var host = new GameObject("Crash warm-up");
            try
            {
                var body = new GameObject("Body", typeof(MeshFilter), typeof(MeshRenderer));
                body.transform.SetParent(host.transform, false);
                var stock = host.AddComponent<RollingStock>();
                stock.voxelGrid = grid;
                var damage = host.AddComponent<VehicleDamage>();
                if (damage.Setup(stock, 1))
                {
                    damage.CrushTo(1, 2);
                    damage.Chip(Vector3.zero, 3);
                    damage.Dent(Vector3.zero, Vector3.forward);
                    damage.BreakUp();
                    damage.Rebuild();
                    var debris = host.AddComponent<CrashDebris>();
                    debris.Setup(null, body.GetComponent<MeshRenderer>().sharedMaterial, 2);
                    foreach (VehicleDamage.Piece piece in damage.TakeLoose())
                        if (!debris.Add(Vector3.zero, Vector3.up, piece.Colour)) break;
                    debris.Step(0.016f);
                    debris.Step(0.016f);
                }
            }
            finally
            {
                Object.Destroy(host);
                Object.Destroy(grid);
                Object.Destroy(mesh);
            }
        }
    }
}
