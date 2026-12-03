using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>One committed stroke: every column that changed, before and after. Used by undo (docs/TerrainBrush.md section 7).</summary>
    public sealed class VoxelBrushRecord
    {
        /// <summary>blocks[i] owns column before[i] / after[i].</summary>
        public List<VoxelTerrain> blocks = new List<VoxelTerrain>();
        public List<ColumnEdit> before = new List<ColumnEdit>();
        public List<ColumnEdit> after = new List<ColumnEdit>();
    }

    /// <summary>
    /// A press-and-drag edit of an area of columns (docs/TerrainBrush.md section 3). Begin takes a snapshot of every
    /// column; SetSteps recomputes the area from that snapshot, so dragging up and back down returns the terrain
    /// (and its water) untouched; Commit finishes the stroke; Cancel puts everything back.
    /// </summary>
    public sealed class VoxelBrushStroke
    {
        public enum Kind { Ground, Water }
        public enum Shape { Relative, Level }

        private readonly Kind kind;
        private readonly Shape shape;
        private readonly VoxelHit hit;
        private readonly List<Vector2Int> columns = new List<Vector2Int>();
        private readonly List<VoxelTerrain> blocks = new List<VoxelTerrain>();
        private readonly List<ColumnEdit> baseline = new List<ColumnEdit>();
        private readonly List<bool> refused = new List<bool>();
        private readonly HashSet<VoxelTerrain> rebuild = new HashSet<VoxelTerrain>();
        private bool applied;
        private bool finished;

        public int Steps { get; private set; }
        public IReadOnlyList<Vector2Int> Columns => columns;
        public bool IsRefused(int index) => index >= 0 && index < refused.Count && refused[index];
        public int RefusedCount { get; private set; }
        public string RefusalReason { get; private set; }
        public Vector3 AnchorWorld { get; private set; }
        public Vector2Int AnchorColumn { get; private set; }
        public bool EdgeMode { get; private set; }
        /// <summary>The edge (0-3) selected at the press, or -1.</summary>
        public int Edge => hit.edge;
        public int AnchorHeight { get; private set; }
        public Kind StrokeKind => kind;
        public Shape StrokeShape => shape;
        /// <summary>The block the stroke was pressed on (for sizes / outlines).</summary>
        public VoxelTerrain AnchorBlock { get; private set; }

        private VoxelBrushStroke(Kind kind, Shape shape, VoxelHit hit)
        {
            this.kind = kind;
            this.shape = shape;
            this.hit = hit;
        }

        /// <summary>
        /// Starts a stroke. <paramref name="columns"/> are world columns (ones that do not resolve are dropped);
        /// <paramref name="anchorColumn"/> is the centre column the brush computed. For <see cref="Shape.Level"/>
        /// the area is flattened at once (Δ = 0).
        /// </summary>
        public static VoxelBrushStroke Begin(VoxelWorld world, VoxelTerrain terrain, VoxelHit hit, VoxelTerrain hitBlock,
            Vector2Int anchorColumn, IReadOnlyList<Vector2Int> columns, Kind kind, Shape shape)
        {
            var s = new VoxelBrushStroke(kind, shape, hit);
            s.AnchorWorld = hit.point;
            s.AnchorColumn = anchorColumn;
            s.AnchorBlock = hitBlock;
            for (int i = 0; i < columns.Count; i++)
            {
                VoxelTerrain b = VoxelColumns.Resolve(world, terrain, columns[i], out int lx, out int lz);
                if (b == null) continue;
                s.columns.Add(columns[i]);
                s.blocks.Add(b);
                s.baseline.Add(b.ReadColumn(lx, lz));
                s.refused.Add(false);
            }
            s.EdgeMode = kind == Kind.Ground && s.columns.Count == 1 && hit.isTop && hit.IsEdge;

            VoxelTerrain ab = VoxelColumns.Resolve(world, terrain, anchorColumn, out int ax, out int az);
            if (ab != null)
            {
                ColumnEdit a = ab.ReadColumn(ax, az);
                if (kind == Kind.Ground) s.AnchorHeight = a.Max;
                else s.AnchorHeight = a.water > a.Min ? a.water : a.Min;
            }

            if (shape == Shape.Level) s.SetSteps(0);
            return s;
        }

        /// <summary>Sets the drag distance in voxel steps and recomputes the area from the snapshot.</summary>
        public void SetSteps(int n)
        {
            if (finished) return;
            if (applied && n == Steps) return;
            applied = true;
            RefusalReason = null;
            RefusedCount = 0;
            for (int i = 0; i < columns.Count; i++)
            {
                ColumnEdit target = Target(i, n);
                ColumnEditResult r = blocks[i].ApplyColumn(target, true);
                if (r == ColumnEditResult.Refused)
                {
                    RefusalReason = VoxelTerrain.LastEditRefusal;
                    r = blocks[i].ApplyColumn(baseline[i], false); // back to the press state
                    refused[i] = true;
                    RefusedCount++;
                }
                else refused[i] = false;
                if (r == ColumnEditResult.Changed) blocks[i].AddRebuildSet(baseline[i].x, baseline[i].z, rebuild);
            }
            Steps = n;
            VoxelTerrain.RebuildAll(rebuild);
        }

        /// <summary>
        /// Ends the stroke. Ground only: a column that had water and was raised loses it for good (as TryAddVoxel does).
        /// Returns the record of what changed, or null when nothing did.
        /// </summary>
        public VoxelBrushRecord Commit()
        {
            if (finished) return null;
            finished = true;

            if (kind == Kind.Ground)
            {
                for (int i = 0; i < columns.Count; i++)
                {
                    if (refused[i] || baseline[i].water <= 0) continue;
                    ColumnEdit now = blocks[i].ReadColumn(baseline[i].x, baseline[i].z);
                    bool raised = false;
                    for (int c = 0; c < 4; c++) raised |= now[c] > baseline[i][c];
                    if (!raised || now.water == 0) continue;
                    now.water = 0;
                    if (blocks[i].ApplyColumn(now, true) == ColumnEditResult.Changed)
                        blocks[i].AddRebuildSet(now.x, now.z, rebuild);
                }
                VoxelTerrain.RebuildAll(rebuild);
            }

            VoxelBrushRecord record = null;
            for (int i = 0; i < columns.Count; i++)
            {
                ColumnEdit now = blocks[i].ReadColumn(baseline[i].x, baseline[i].z);
                if (now.SameAs(baseline[i])) continue;
                record ??= new VoxelBrushRecord();
                record.blocks.Add(blocks[i]);
                record.before.Add(baseline[i]);
                record.after.Add(now);
            }
            return record;
        }

        /// <summary>Puts every column back to how it was at the press.</summary>
        public void Cancel()
        {
            if (finished) return;
            finished = true;
            for (int i = 0; i < columns.Count; i++)
                if (blocks[i].ApplyColumn(baseline[i], false) == ColumnEditResult.Changed)
                    blocks[i].AddRebuildSet(baseline[i].x, baseline[i].z, rebuild);
            VoxelTerrain.RebuildAll(rebuild);
        }

        #region Targets

        private ColumnEdit Target(int i, int n)
        {
            ColumnEdit b = baseline[i];
            VoxelTerrain block = blocks[i];
            int max = block.MaxHeight;
            if (kind == Kind.Water) return WaterTarget(b, n, max);

            if (EdgeMode)
            {
                int[] c = { b.c0, b.c1, b.c2, b.c3 };
                for (int k = 0; k < Mathf.Abs(n); k++)
                {
                    bool ok = n > 0 ? VoxelTerrain.RaiseEdge(c, hit.edge, max) : VoxelTerrain.LowerEdge(c, hit.edge);
                    if (!ok) break;
                }
                return WithCorners(b, c);
            }

            if (shape == Shape.Level)
            {
                int h = Mathf.Clamp(AnchorHeight + n, 0, max);
                return WithCorners(b, new[] { h, h, h, h });
            }

            if (n == 0) return b;

            if (columns.Count == 1)
            {
                int[] c = { b.c0, b.c1, b.c2, b.c3 };
                for (int k = 0; k < Mathf.Abs(n); k++)
                    if (!StepFace(c, n > 0, max)) break;
                return WithCorners(b, c);
            }

            return WithCorners(b, new[]
            {
                Mathf.Clamp(b.c0 + n, 0, max), Mathf.Clamp(b.c1 + n, 0, max),
                Mathf.Clamp(b.c2 + n, 0, max), Mathf.Clamp(b.c3 + n, 0, max),
            });
        }

        private static ColumnEdit WithCorners(ColumnEdit b, int[] c)
        {
            b.c0 = c[0]; b.c1 = c[1]; b.c2 = c[2]; b.c3 = c[3];
            return b; // water stays as at the press; Commit removes it
        }

        /// <summary>One step of the old left / right click on a whole face.</summary>
        private static bool StepFace(int[] c, bool up, int max)
        {
            int top = Mathf.Max(Mathf.Max(c[0], c[1]), Mathf.Max(c[2], c[3]));
            int min = Mathf.Min(Mathf.Min(c[0], c[1]), Mathf.Min(c[2], c[3]));
            bool flat = top == min;
            return up ? VoxelTerrain.RaiseTo(c, flat ? top + 1 : top, max) : VoxelTerrain.LowerTo(c, flat ? min - 1 : min);
        }

        private ColumnEdit WaterTarget(ColumnEdit b, int n, int max)
        {
            int min = b.Min;
            int level;
            if (shape == Shape.Level) level = Mathf.Min(AnchorHeight + n, max);
            else
            {
                bool wet = b.water > min;
                int baseLevel = wet ? b.water : min;
                level = Mathf.Min(baseLevel + n, max);
            }
            b.water = level > min ? level : 0;
            return b;
        }

        #endregion

        /// <summary>
        /// Drag distance in steps. pointer / pressOffset / anchorNow / anchorUpNow are in the same space (screen or GUI);
        /// pressOffset = pressPointer - anchorAtPress. <paramref name="fallbackDir"/> is the "up" direction when the
        /// anchor's axis is too short to use (Vector2.up on screen, Vector2.down in GUI space).
        /// </summary>
        public static int StepsFromPointer(Vector2 pointer, Vector2 pressOffset, Vector2 anchorNow, Vector2 anchorUpNow,
            int currentSteps, float minPixels = 12f, float maxPixels = 80f, Vector2? fallbackDir = null)
        {
            Vector2 axis = anchorUpNow - anchorNow;
            Vector2 dir = axis.magnitude < 1f ? (fallbackDir ?? Vector2.up) : axis.normalized;
            float pixelsPerStep = Mathf.Clamp(axis.magnitude, minPixels, maxPixels);
            float travel = Vector2.Dot(pointer - (anchorNow + pressOffset), dir);
            float raw = travel / pixelsPerStep;
            return Mathf.Abs(raw - currentSteps) >= 0.8f ? Mathf.RoundToInt(raw) : currentSteps;
        }
    }
}
