using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// The pieces with several routes (docs/RailNetwork.md section 3): switches to a parallel track, junctions to a
    /// 90° branch, the diamond crossing and crossovers, left and right handed. Built like the plain pieces (swept
    /// along their paths), with the beds of routes 1+ a hair lower, shared sleepers, the rails of the first 1.5 tiles
    /// at each toe in <c>Points_Normal</c> / <c>Points_Reverse</c> children, and a switch stand at each toe.
    /// </summary>
    public static partial class VoxelSampleTracks
    {
        private const float PointsLength = 1.5f;            // tiles of rail at a toe that move with the points
        private const float BedDrop = 0.25f * Texel;        // routes 1+ sweep their bed this much lower
        private const float SharedSleeperReach = 6 * Texel; // sleepers this near an earlier route's centreline are shared

        /// <summary>A piece family in the Track tool's row: its right-hand prefab and its left-hand one (or null).</summary>
        internal struct Family
        {
            public VoxelPlaceable right, left;
        }

        /// <summary>The switch families, in row order after the plain pieces: switch, junction, crossing, crossover.</summary>
        private static Family[] SaveSwitches(Material ballast, Material sleeper, Material rail)
        {
            Material stand = PlainMaterial("SwitchStand", "Universal Render Pipeline/Lit", new Color32(0x3a, 0x3d, 0x42, 0xff));
            Material green = PlainMaterial("SwitchTargetGreen", "Universal Render Pipeline/Lit", new Color32(0x3c, 0xb4, 0x4a, 0xff));
            Material yellow = PlainMaterial("SwitchTargetYellow", "Universal Render Pipeline/Lit", new Color32(0xf2, 0xc6, 0x2e, 0xff));
            var mats = new SwitchMaterials { ballast = ballast, sleeper = sleeper, rail = rail, stand = stand, green = green, yellow = yellow };

            var families = new List<Family>();
            families.Add(new Family
            {
                right = SaveMulti("Track_Switch_R", "Icon_Track_Switch", "Switch, right (2 x 4 tiles)", SwitchData(1), mats),
                left = SaveMulti("Track_Switch_L", "Icon_Track_Switch_L", "Switch, left (2 x 4 tiles)", SwitchData(-1), mats),
            });
            families.Add(new Family
            {
                right = SaveMulti("Track_Junction_R", "Icon_Track_Junction", "Junction, right (3 x 3 tiles)", JunctionData(1), mats),
                left = SaveMulti("Track_Junction_L", "Icon_Track_Junction_L", "Junction, left (3 x 3 tiles)", JunctionData(-1), mats),
            });
            families.Add(new Family
            {
                right = SaveMulti("Track_Crossing", "Icon_Track_Crossing", "Crossing (1 tile)", CrossingData(), mats),
            });
            families.Add(new Family
            {
                right = SaveMulti("Track_Crossover_R", "Icon_Track_Crossover", "Crossover, right (2 x 4 tiles)", CrossoverData(1), mats),
                left = SaveMulti("Track_Crossover_L", "Icon_Track_Crossover_L", "Crossover, left (2 x 4 tiles)", CrossoverData(-1), mats),
            });
            families.Add(new Family
            {
                right = SaveMulti("Track_Scissors", "Icon_Track_Scissors", "X crossing: scissors crossover (2 x 4 tiles)", ScissorsData(), mats),
            });
            return families.ToArray();
        }

        #region Piece data (docs/RailNetwork.md section 3.1)

        private static TrackEnd End(float x, float y, int ox, int oy) =>
            new TrackEnd { point = new Vector2(x, y), outward = new Vector2Int(ox, oy) };

        private static TrackRoute Route(int from, int to, TrackPathKind kind, float size, int points)
        {
            TrackRoute r = TrackRoute.Plain(from, to, kind, size);
            r.Points = points;
            return r;
        }

        /// <summary>A switch to a parallel track one tile to the right (hand +1) or left (-1).</summary>
        internal static (TrackEnd[], TrackRoute[]) SwitchData(int hand)
        {
            var ends = new[] { End(0f, -0.5f, 0, -1), End(0f, 3.5f, 0, 1), End(hand, 3.5f, 0, 1) };
            TrackRoute diverging = Route(0, 2, TrackPathKind.SCurve, 4f, 1);
            diverging.lateral = hand;
            return (ends, new[] { Route(0, 1, TrackPathKind.Straight, 4f, 0), diverging });
        }

        /// <summary>A junction to a 90° branch on the small curve, right (hand +1) or left (-1).</summary>
        internal static (TrackEnd[], TrackRoute[]) JunctionData(int hand)
        {
            var ends = new[] { End(0f, -0.5f, 0, -1), End(0f, 2.5f, 0, 1), End(hand * CurveRadius, 2f, hand, 0) };
            TrackPathKind curve = hand > 0 ? TrackPathKind.CurveRight : TrackPathKind.CurveLeft;
            return (ends, new[] { Route(0, 1, TrackPathKind.Straight, 3f, 0), Route(0, 2, curve, CurveRadius, 1) });
        }

        /// <summary>The diamond crossing: two straights across one tile, no points.</summary>
        internal static (TrackEnd[], TrackRoute[]) CrossingData()
        {
            var ends = new[] { End(0f, -0.5f, 0, -1), End(0f, 0.5f, 0, 1), End(-0.5f, 0f, -1, 0), End(0.5f, 0f, 1, 0) };
            TrackRoute across = Route(2, 3, TrackPathKind.Straight, 1f, -1);
            across.turn = 1;
            return (ends, new[] { Route(0, 1, TrackPathKind.Straight, 1f, -1), across });
        }

        /// <summary>A crossover from the track at x 0 to the parallel one at x = hand.</summary>
        internal static (TrackEnd[], TrackRoute[]) CrossoverData(int hand)
        {
            var ends = new[] { End(0f, -0.5f, 0, -1), End(0f, 3.5f, 0, 1), End(hand, -0.5f, 0, -1), End(hand, 3.5f, 0, 1) };
            TrackRoute second = Route(2, 3, TrackPathKind.Straight, 4f, 0);
            second.shift = new Vector2(hand, 0f);
            TrackRoute cross = Route(0, 3, TrackPathKind.SCurve, 4f, 1);
            cross.lateral = hand;
            return (ends, new[] { Route(0, 1, TrackPathKind.Straight, 4f, 0), second, cross });
        }

        /// <summary>
        /// The X crossing (scissors crossover): two parallel tracks a tile apart with both diagonals between them, which
        /// cross in the middle. Normal: both straights; reverse: both diagonals.
        /// </summary>
        internal static (TrackEnd[], TrackRoute[]) ScissorsData()
        {
            var ends = new[] { End(0f, -0.5f, 0, -1), End(0f, 3.5f, 0, 1), End(1f, -0.5f, 0, -1), End(1f, 3.5f, 0, 1) };
            TrackRoute second = Route(2, 3, TrackPathKind.Straight, 4f, 0);
            second.shift = new Vector2(1f, 0f);
            TrackRoute up = Route(0, 3, TrackPathKind.SCurve, 4f, 1);
            up.lateral = 1f;
            TrackRoute back = Route(2, 1, TrackPathKind.SCurve, 4f, 1);
            back.lateral = -1f;
            back.shift = new Vector2(1f, 0f);
            return (ends, new[] { Route(0, 1, TrackPathKind.Straight, 4f, 0), second, up, back });
        }

        #endregion

        #region Building

        private struct SwitchMaterials
        {
            public Material ballast, sleeper, rail, stand, green, yellow;
        }

        /// <summary>A stretch of another path, from <c>s0</c> to <c>s1</c>.</summary>
        private sealed class SubPath : ITrackPath
        {
            private readonly ITrackPath inner;
            private readonly float start;

            public SubPath(ITrackPath inner, float s0, float s1)
            {
                this.inner = inner;
                start = s0;
                Length = Mathf.Max(0f, s1 - s0);
            }

            public float Length { get; }
            public void Sample(float s, out Vector3 position, out Vector3 forward) => inner.Sample(start + s, out position, out forward);
            public float LengthScale(float across) => inner.LengthScale(across);
        }

        /// <summary>Ends used by more than one route: the toes, where the points are.</summary>
        private static HashSet<int> Toes(TrackRoute[] routes)
        {
            var count = new Dictionary<int, int>();
            foreach (TrackRoute r in routes)
            {
                if (r.Points < 0) continue;
                count[r.from] = count.TryGetValue(r.from, out int a) ? a + 1 : 1;
                count[r.to] = count.TryGetValue(r.to, out int b) ? b + 1 : 1;
            }
            var toes = new HashSet<int>();
            foreach (var kv in count) if (kv.Value > 1) toes.Add(kv.Key);
            return toes;
        }

        private static float DistanceToPath(ITrackPath path, Vector3 point)
        {
            int steps = Mathf.Max(1, Mathf.CeilToInt(path.Length * 64f));
            float best = float.PositiveInfinity;
            for (int i = 0; i <= steps; i++)
            {
                path.Sample(path.Length * i / steps, out Vector3 p, out _);
                best = Mathf.Min(best, Vector2.Distance(new Vector2(p.x, p.z), new Vector2(point.x, point.z)));
            }
            return best;
        }

        private static void SweepRails(TrackMeshData data, ITrackPath path, int segments)
        {
            if (path.Length < 1e-4f) return;
            float railBottom = BallastHeight + SleeperHeight;
            TrackMeshBuilder.Sweep(data, path, segments, -RailOuter, -RailInner, railBottom, railBottom + RailHeight, RailTopV);
            TrackMeshBuilder.Sweep(data, path, segments, RailInner, RailOuter, railBottom, railBottom + RailHeight, RailTopV);
        }

        private static int StepsFor(TrackRoute r, ITrackPath path, float length) =>
            Mathf.Max(1, Mathf.RoundToInt(TrackMeshBuilder.Segments(r.kind, r.size, path.Length) * length / Mathf.Max(path.Length, 1e-4f)));

        /// <summary>
        /// Saves a piece with several routes: its TrackPiece (with the conflict masks), the union footprints, the
        /// meshes and, for pieces with points, the points children, switch stands and a <see cref="TrackSwitchView"/>.
        /// </summary>
        private static VoxelPlaceable SaveMulti(string name, string iconName, string displayName,
                                                (TrackEnd[] ends, TrackRoute[] routes) data, SwitchMaterials m)
        {
            TrackEnd[] ends = data.ends;
            TrackRoute[] routes = data.routes;
            ComputeConflicts(routes, ends);
            for (int i = 0; i < routes.Length; i++) routes[i].speedLimit = SpeedLimit(routes[i]);
            var paths = new ITrackPath[routes.Length];
            for (int i = 0; i < routes.Length; i++) paths[i] = TrackPiece.CreatePath(routes[i], ends);
            HashSet<int> toes = Toes(routes);

            var ballastMesh = new TrackMeshData();
            var sleeperMesh = new TrackMeshData();
            var railMesh = new TrackMeshData();
            var normalMesh = new TrackMeshData();
            var reverseMesh = new TrackMeshData();
            var sleeperSize = new Vector3(2f * SleeperHalfLength, SleeperHeight, SleeperWidth);

            for (int i = 0; i < routes.Length; i++)
            {
                ITrackPath path = paths[i];
                TrackRoute r = routes[i];
                int segments = TrackMeshBuilder.Segments(r.kind, r.size, path.Length);
                float drop = BedDrop * i; // each later route a hair lower, so crossing beds don't flicker
                TrackMeshBuilder.Sweep(ballastMesh, path, segments, -BallastHalfWidth, BallastHalfWidth, -drop, BallastHeight - drop, 0f);

                int count = Mathf.Max(1, Mathf.RoundToInt(path.Length / SleeperPitch));
                float pitch = path.Length / count;
                for (int k = 0; k < count; k++)
                {
                    path.Sample(pitch * (k + 0.5f), out Vector3 pos, out Vector3 fwd);
                    bool shared = false;
                    for (int j = 0; j < i && !shared; j++)
                        shared = DistanceToPath(paths[j], pos) < SharedSleeperReach - 1e-4f;
                    if (shared) continue;
                    sleeperMesh.Box(pos + Vector3.up * (BallastHeight + SleeperHeight * 0.5f), Quaternion.LookRotation(fwd, Vector3.up), sleeperSize);
                }

                // Rails: the stretch within PointsLength of a toe goes with the points.
                float lo = 0f, hi = path.Length;
                if (r.Points >= 0 && toes.Contains(r.from)) lo = Mathf.Min(PointsLength, path.Length);
                if (r.Points >= 0 && toes.Contains(r.to)) hi = Mathf.Max(lo, path.Length - PointsLength);
                TrackMeshData points = r.Points == 1 ? reverseMesh : normalMesh;
                if (lo > 0f) SweepRails(points, new SubPath(path, 0f, lo), StepsFor(r, path, lo));
                if (hi < path.Length) SweepRails(points, new SubPath(path, hi, path.Length), StepsFor(r, path, path.Length - hi));
                SweepRails(railMesh, new SubPath(path, lo, hi), StepsFor(r, path, hi - lo));
            }

            var root = new GameObject(name);
            root.tag = TrackTag;
            var placeable = root.AddComponent<VoxelPlaceable>();
            placeable.DisplayName = displayName;
            placeable.Category = VoxelPlaceableCategory.Track;
            placeable.Icon = AssetDatabase.LoadAssetAtPath<Sprite>($"{IconFolder}/{iconName}.png");
            placeable.Slots = VoxelSlotMask.Center;
            placeable.AllowSlopes = false;
            placeable.AlignToSurface = true;
            placeable.Water = VoxelWaterRule.LandOnly;
            placeable.Footprint = ComputeFootprint(paths);
            placeable.FineFootprint = ComputeFineFootprint(paths);
            placeable.BlockedByTags = new[] { TrackTag };
            placeable.ClearsTags = new[] { VoxelSamplePlaceables.DecorationTag };
            root.AddComponent<TrackPiece>().Set(ends, routes);

            Part(root.transform, "Ballast", SaveMesh(ballastMesh, $"{Folder}/Meshes/{name}_Ballast.asset"), m.ballast);
            Part(root.transform, "Sleepers", SaveMesh(sleeperMesh, $"{Folder}/Meshes/{name}_Sleepers.asset"), m.sleeper);
            Part(root.transform, "Rails", SaveMesh(railMesh, $"{Folder}/Meshes/{name}_Rails.asset"), m.rail);

            bool hasPoints = root.GetComponent<TrackPiece>().HasPoints;
            if (hasPoints)
            {
                Part(root.transform, TrackSwitchView.NormalName, SaveMesh(normalMesh, $"{Folder}/Meshes/{name}_PointsNormal.asset"), m.rail);
                Part(root.transform, TrackSwitchView.ReverseName, SaveMesh(reverseMesh, $"{Folder}/Meshes/{name}_PointsReverse.asset"), m.rail);
                AddStands(root.transform, name, ends, routes, paths, toes, m);
                root.AddComponent<TrackSwitchView>();
            }

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, $"{Folder}/{name}.prefab");
            Object.DestroyImmediate(root);
            return saved.GetComponent<VoxelPlaceable>();
        }

        /// <summary>
        /// A switch stand at every toe: a small box on the toe tile 9 texels to the side away from the diverging
        /// route, with a target on a post, green for normal and yellow for reverse.
        /// </summary>
        private static void AddStands(Transform root, string name, TrackEnd[] ends, TrackRoute[] routes, ITrackPath[] paths,
                                      HashSet<int> toes, SwitchMaterials m)
        {
            var standMesh = new TrackMeshData();
            var targetMesh = new TrackMeshData();
            foreach (int toe in toes)
            {
                // The diverging route through this toe, and which way it leaves it.
                int diverging = -1;
                for (int i = 0; i < routes.Length; i++)
                    if (routes[i].Points == 1 && (routes[i].from == toe || routes[i].to == toe)) diverging = i;
                if (diverging < 0) continue;
                bool atStart = routes[diverging].from == toe;
                ITrackPath path = paths[diverging];
                path.Sample(atStart ? 0f : path.Length, out Vector3 at, out Vector3 inward);
                path.Sample(atStart ? PointsLength : path.Length - PointsLength, out Vector3 further, out _);
                if (!atStart) inward = -inward;
                Vector3 right = Vector3.Cross(Vector3.up, inward).normalized;
                float side = Vector3.Dot(further - at, right) > 0f ? -1f : 1f; // away from the diverging route

                Vector3 centre = at + inward * 0.5f + right * (side * 9 * Texel);
                standMesh.Box(centre + Vector3.up * (2 * Texel), Quaternion.LookRotation(inward), new Vector3(3, 4, 3) * Texel);
                standMesh.Box(centre + Vector3.up * (5 * Texel), Quaternion.LookRotation(inward), new Vector3(1, 2, 1) * Texel);
                targetMesh.Box(centre + Vector3.up * (7.5f * Texel), Quaternion.LookRotation(inward), new Vector3(3, 3, 1) * Texel);
            }
            Part(root, "SwitchStand", SaveMesh(standMesh, $"{Folder}/Meshes/{name}_Stand.asset"), m.stand);
            Mesh target = SaveMesh(targetMesh, $"{Folder}/Meshes/{name}_Target.asset");
            Part(root, TrackSwitchView.TargetNormalName, target, m.green);
            Part(root, TrackSwitchView.TargetReverseName, target, m.yellow);
        }

        #endregion
    }
}
