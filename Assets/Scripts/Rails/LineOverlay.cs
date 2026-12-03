using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace TerrainEditor
{
    /// <summary>
    /// The line map (docs/RailNetwork.md section 9), on the World. With the map on (M) every line's legs are drawn as
    /// ribbons in its colour above the rails, side by side where lines share track, with chevrons the way the trains
    /// run, numbered stop markers and the signals as red or green dots. An open Line window shows its line at full
    /// strength and the others faint (or only that line with the map off); an open train window shows the train's
    /// route ahead, dashed, and the track it holds in white. Everything is drawn on top (the Track tool's overlay
    /// shader), so routes show through hills.
    /// <para>
    /// Each line's ribbons are one cached mesh, rebuilt only when a line or the network changes; the signals and the
    /// train's route and reservation are drawn live.
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    public class LineOverlay : MonoBehaviour
    {
        public const float RibbonWidth = 0.12f;
        public const float RibbonSpacing = 0.13f;
        private const float RibbonHeight = 3f / 16f + 0.02f; // just above the rail tops
        /// <summary>The ribbons' opacity (they are alpha blended anyway, so it costs nothing extra).</summary>
        public const float RibbonAlpha = 0.7f;
        private const float SampleStep = 0.25f;
        private const float ChevronSpacing = 4f;
        private const float LabelRange = 40f; // tiles from the camera's focus
        private const float FaintAlpha = 0.3f;

        [SerializeField] private Shader overlayShader;

        private RailScreens screens;
        private RailLines lines;
        private RailNetwork network;
        private Material material;
        // Each line's ribbons are drawn by a child MeshRenderer (Graphics.RenderMesh drew nothing here); a line is
        // dimmed by rewriting its vertex colours' alpha, only when its strength changes.
        private readonly Dictionary<TrainLine, MeshRenderer> renderers = new Dictionary<TrainLine, MeshRenderer>();
        private readonly Dictionary<TrainLine, float> shownAlpha = new Dictionary<TrainLine, float>();
        private readonly Dictionary<TrainLine, Color[]> baseColors = new Dictionary<TrainLine, Color[]>();
        private MeshRenderer liveRenderer;
        private Mesh liveMesh;
        private readonly List<Vector3> liveVerts = new List<Vector3>();
        private readonly List<Color> liveColors = new List<Color>();
        private readonly List<int> liveTris = new List<int>();
        private static GUIStyle labelStyle;

        private readonly Dictionary<TrainLine, Mesh> meshes = new Dictionary<TrainLine, Mesh>();
        // Per segment, the lines whose legs use it, in line order: the ribbons' side-by-side slots.
        private readonly Dictionary<Segment, List<TrainLine>> usage = new Dictionary<Segment, List<TrainLine>>();
        // Per segment, +1 or -1: which way along it is "forward" for the lanes, the same all along a stretch of track,
        // so a line keeps its side of the track across pieces laid the other way round.
        private readonly Dictionary<Segment, int> orientation = new Dictionary<Segment, int>();
        private readonly List<SegmentEnd> waysBuffer = new List<SegmentEnd>();
        private Vector3 labelCentre, lastCamPosition = new Vector3(float.NaN, 0f, 0f);
        private Quaternion lastCamRotation;
        /// <summary>Milliseconds of the last frame's Update and of its OnGUI labels, smoothed (for profiling).</summary>
        public float UpdateMs { get; private set; }
        public float LabelsMs { get; private set; }
        private float updateCost, labelsCost;
        private int signalHash = int.MinValue;
        private bool liveHadTrain;
        private readonly System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();

        /// <summary>Milliseconds this overlay took last frame (Update and OnGUI), smoothed.</summary>
        public float CostMs { get; private set; }
        private int builtLines = -1, builtNetwork = -1;

        /// <summary>Whether every line is drawn (M).</summary>
        public bool MapOn { get; set; }
        /// <summary>How many times the line meshes were rebuilt (for the self-test).</summary>
        public int RebuildCount { get; private set; }

        public void Init(RailScreens owner, RailLines worldLines, RailNetwork worldNetwork)
        {
            screens = owner;
            lines = worldLines;
            network = worldNetwork;
        }

        private void OnDisable() => Release();

        private void OnDestroy() => Release();

        private void Release()
        {
            foreach (Mesh m in meshes.Values) DestroySafe(m);
            meshes.Clear();
            foreach (MeshRenderer r in renderers.Values) if (r != null) DestroySafe(r.gameObject);
            renderers.Clear();
            shownAlpha.Clear();
            baseColors.Clear();
            if (liveRenderer != null) DestroySafe(liveRenderer.gameObject);
            DestroySafe(liveMesh);
            DestroySafe(material);
            material = null;
            builtLines = builtNetwork = -1;
        }

        private static void DestroySafe(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Object.Destroy(o);
            else Object.DestroyImmediate(o);
        }

        #region Meshes

        /// <summary>Rebuilds the line meshes if a line or the network changed since the last build.</summary>
        public void UpdateMeshes()
        {
            if (lines == null || network == null) return;
            network.EnsureBuilt();
            if (builtLines == lines.Version && builtNetwork == network.Version && meshes.Count == lines.Lines.Count) return;
            builtLines = lines.Version;
            builtNetwork = network.Version;
            RebuildCount++;

            OrientSegments();
            usage.Clear();
            foreach (TrainLine line in lines.Lines)
                foreach (LineLeg leg in lines.GetLegs(line, network))
                    if (leg.Route != null)
                        foreach (TrackStep step in leg.Route.Steps)
                        {
                            if (!usage.TryGetValue(step.Segment, out List<TrainLine> list)) usage[step.Segment] = list = new List<TrainLine>(1);
                            if (!list.Contains(line)) list.Add(line);
                        }

            var gone = new List<TrainLine>();
            foreach (TrainLine line in meshes.Keys) if (!lines.Lines.Contains(line)) gone.Add(line);
            foreach (TrainLine line in gone)
            {
                DestroySafe(meshes[line]);
                meshes.Remove(line);
                if (renderers.TryGetValue(line, out MeshRenderer r) && r != null) DestroySafe(r.gameObject);
                renderers.Remove(line);
                shownAlpha.Remove(line);
                baseColors.Remove(line);
            }
            foreach (TrainLine line in lines.Lines)
            {
                if (!meshes.TryGetValue(line, out Mesh mesh) || mesh == null)
                {
                    mesh = new Mesh { name = "LineOverlay " + line.Name, hideFlags = HideFlags.DontSave, indexFormat = IndexFormat.UInt32 };
                    meshes[line] = mesh;
                }
                BuildLine(line, mesh);
                baseColors[line] = mesh.colors;
                shownAlpha.Remove(line); // the colours are full strength again
            }
        }

        /// <summary>
        /// A line's sideways offset on a segment, in tiles to the right of the centreline (facing towards s = Length):
        /// (i - (k - 1) / 2) × 0.18 for the i-th of the k lines using it. 0 if it doesn't use it.
        /// </summary>
        public float OffsetOf(TrainLine line, Segment segment)
        {
            UpdateMeshes();
            return Offset(line, segment);
        }

        private float Offset(TrainLine line, Segment segment)
        {
            if (segment == null || !usage.TryGetValue(segment, out List<TrainLine> list)) return 0f;
            int i = list.IndexOf(line);
            if (i < 0) return 0f;
            int sign = orientation.TryGetValue(segment, out int o) ? o : 1;
            return sign * (i - (list.Count - 1) * 0.5f) * RibbonSpacing;
        }

        /// <summary>
        /// Gives every segment an orientation so that "forward" runs on continuously from piece to piece (walking the
        /// track graph from each unvisited segment): lanes measured to the right of that forward keep their side.
        /// </summary>
        private void OrientSegments()
        {
            orientation.Clear();
            var queue = new Queue<Segment>();
            foreach (Segment start in network.Segments)
            {
                if (!start.IsValid || orientation.ContainsKey(start)) continue;
                orientation[start] = 1;
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    Segment seg = queue.Dequeue();
                    int o = orientation[seg];
                    for (int end = 0; end < 2; end++)
                    {
                        network.GetNextAll(seg, end, waysBuffer);
                        // Leaving forwards (through the end forward points at) the next piece is entered forwards.
                        bool forwardExit = (end == 1) == (o > 0);
                        foreach (SegmentEnd e in waysBuffer)
                        {
                            if (orientation.ContainsKey(e.Segment)) continue;
                            int entered = e.End == 0 ? 1 : -1; // the way along it when entered through that end
                            orientation[e.Segment] = forwardExit ? entered : -entered;
                            queue.Enqueue(e.Segment);
                        }
                    }
                }
            }
        }

        /// <summary>The lines whose legs use a segment, in line order.</summary>
        public IReadOnlyList<TrainLine> LinesOn(Segment segment)
        {
            UpdateMeshes();
            return segment != null && usage.TryGetValue(segment, out List<TrainLine> list) ? list : (IReadOnlyList<TrainLine>)System.Array.Empty<TrainLine>();
        }

        private float Voxel => network != null && network.World != null ? network.World.VoxelSize : 1f;

        /// <summary>A point above the track, moved sideways by <paramref name="offset"/> tiles (right of +s).</summary>
        private Vector3 Lift(Segment segment, float s, float offset, out Vector3 along)
        {
            segment.Sample(s, out Vector3 p, out Vector3 f);
            along = f;
            Vector3 up = segment.Instance.transform.up;
            Vector3 right = Vector3.Cross(up, f).normalized;
            return p + up * (RibbonHeight * Voxel) + right * (offset * Voxel);
        }

        private void BuildLine(TrainLine line, Mesh mesh)
        {
            var verts = new List<Vector3>();
            var colors = new List<Color>();
            var tris = new List<int>();
            Color color = line.Color;
            color.a = RibbonAlpha;
            float half = RibbonWidth * 0.5f * Voxel;

            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col)
            {
                int v = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
                for (int k = 0; k < 4; k++) colors.Add(col);
                tris.Add(v); tris.Add(v + 1); tris.Add(v + 2);
                tris.Add(v); tris.Add(v + 2); tris.Add(v + 3);
            }

            IReadOnlyList<LineLeg> legs = lines.GetLegs(line, network);
            foreach (LineLeg leg in legs)
            {
                if (leg.Route == null)
                {
                    // No route: a dashed red line straight between the two stops.
                    LineStop a = line.Stops[leg.From], b = line.Stops[leg.To];
                    if (!RailLines.IsUsable(a) || !RailLines.IsUsable(b)) continue;
                    Vector3 pa = RailLines.PointOf(a).Position + Vector3.up * (RibbonHeight * Voxel);
                    Vector3 pb = RailLines.PointOf(b).Position + Vector3.up * (RibbonHeight * Voxel);
                    Dashes(pa, pb, half, new Color(1f, 0.25f, 0.2f, 1f), Quad);
                    continue;
                }

                TrackPosition start = RailLines.PointOf(line.Stops[leg.From]);
                float travelled = 0f, nextChevron = ChevronSpacing * 0.5f;
                for (int i = 0; i < leg.Route.Steps.Count; i++)
                {
                    TrackStep step = leg.Route.Steps[i];
                    Segment segment = step.Segment;
                    if (segment == null || !segment.IsValid) continue;
                    float from = i == 0 && start.Segment == segment ? start.S : (step.Dir > 0 ? 0f : segment.Length);
                    float to = i == leg.Route.Steps.Count - 1 ? leg.Route.TargetS : (step.Dir > 0 ? segment.Length : 0f);
                    float length = Mathf.Abs(to - from);
                    if (length < 1e-4f) continue;
                    float offset = Offset(line, segment);
                    int n = Mathf.Max(1, Mathf.CeilToInt(length / SampleStep));
                    for (int k = 0; k < n; k++)
                    {
                        float s0 = Mathf.Lerp(from, to, (float)k / n), s1 = Mathf.Lerp(from, to, (float)(k + 1) / n);
                        Vector3 p0 = Lift(segment, s0, offset, out Vector3 f0), p1 = Lift(segment, s1, offset, out Vector3 f1);
                        Vector3 up = segment.Instance.transform.up;
                        Vector3 r0 = Vector3.Cross(up, f0).normalized * half, r1 = Vector3.Cross(up, f1).normalized * half;
                        Quad(p0 - r0, p0 + r0, p1 + r1, p1 - r1, color);
                    }
                    // Chevrons the way the trains run (not on back-and-forth lines).
                    if (line.Kind == LineKind.Loop)
                        while (nextChevron < travelled + length)
                        {
                            float s = from + (nextChevron - travelled) * step.Dir;
                            Vector3 p = Lift(segment, s, offset, out Vector3 f);
                            Vector3 forward = f * step.Dir * Voxel, side = Vector3.Cross(segment.Instance.transform.up, f).normalized * Voxel;
                            Vector3 lift = segment.Instance.transform.up * (0.01f * Voxel);
                            Color dark = Color.Lerp(color, Color.black, 0.55f);
                            Quad(p + lift + forward * 0.16f, p + lift - forward * 0.06f + side * 0.11f, p + lift - forward * 0.06f - side * 0.11f,
                                 p + lift - forward * 0.06f - side * 0.11f, dark);
                            nextChevron += ChevronSpacing;
                        }
                    travelled += length;
                }
            }

            // Stations: one bar across their platforms.
            foreach (LineStop entry in line.Stops)
            {
                if (entry.Station == null) continue;
                TrackStop prev = null;
                foreach (TrackStop platform in entry.Station.Platforms)
                {
                    if (!RailLines.IsUsable(platform)) continue;
                    if (prev != null)
                    {
                        Vector3 a0 = prev.Position.Position + Vector3.up * ((RibbonHeight + 0.03f) * Voxel);
                        Vector3 b0 = platform.Position.Position + Vector3.up * ((RibbonHeight + 0.03f) * Voxel);
                        Vector3 side = Vector3.Cross(Vector3.up, (b0 - a0).normalized) * (0.09f * Voxel);
                        Quad(a0 - side, a0 + side, b0 + side, b0 - side, Color.white);
                    }
                    prev = platform;
                }
            }

            // Stop markers: filled squares on the line's stops.
            foreach (LineStop entry in line.Stops)
            {
                if (!RailLines.IsUsable(entry)) continue;
                TrackPosition at = RailLines.PointOf(entry);
                Vector3 p = Lift(at.Segment, at.S, Offset(line, at.Segment), out Vector3 f);
                Vector3 up = at.Segment.Instance.transform.up;
                Vector3 a = f.normalized * (0.17f * Voxel), b = Vector3.Cross(up, f).normalized * (0.17f * Voxel);
                Vector3 lift = up * (0.02f * Voxel);
                Quad(p + lift - a - b, p + lift - a + b, p + lift + a + b, p + lift + a - b, entry.Pass ? Color.white : color);
            }

            mesh.Clear();
            mesh.SetVertices(verts);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
        }

        private void Dashes(Vector3 a, Vector3 b, float half, Color color, System.Action<Vector3, Vector3, Vector3, Vector3, Color> quad)
        {
            Vector3 along = b - a;
            float length = along.magnitude;
            if (length < 1e-3f) return;
            Vector3 f = along / length, r = Vector3.Cross(Vector3.up, f).normalized * half;
            float dash = 0.35f * Voxel, gap = 0.25f * Voxel;
            for (float d = 0f; d < length; d += dash + gap)
            {
                Vector3 p0 = a + f * d, p1 = a + f * Mathf.Min(length, d + dash);
                quad(p0 - r, p0 + r, p1 + r, p1 - r, color);
            }
        }

        #endregion

        #region Drawing

        private TrainLine ShownLine =>
            screens != null && screens.LineWindow != null && screens.LineWindow.IsOpen ? screens.LineWindow.Line : null;

        private TrainController ShownTrain =>
            screens != null && screens.TrainWindow != null && screens.TrainWindow.IsOpen ? screens.TrainWindow.Train : null;

        private void Update()
        {
            watch.Restart();
            TrainLine focus = ShownLine;
            TrainController train = ShownTrain;
            Camera cam = Camera.main;
            bool any = lines != null && network != null && cam != null && (MapOn || focus != null || train != null);
            if (!any)
            {
                foreach (MeshRenderer r in renderers.Values) if (r != null) r.enabled = false;
                if (liveRenderer != null) liveRenderer.enabled = false;
                signalHash = int.MinValue;
                Measure();
                return;
            }

            EnsureMaterials();
            UpdateMeshes();
            foreach (var kv in meshes)
            {
                bool show = MapOn || kv.Key == focus;
                MeshRenderer r = RendererFor(kv.Key, kv.Value);
                r.enabled = show;
                if (show) SetStrength(kv.Key, kv.Value, focus == null || kv.Key == focus ? 1f : FaintAlpha);
            }

            // The live parts: signal dots (rebuilt only when an aspect changes) and an open train's route and held
            // track (every frame while its window is open, it moves).
            int hash = MapOn ? SignalHash() : 0;
            if (train != null || liveHadTrain || hash != signalHash)
            {
                signalHash = hash;
                liveHadTrain = train != null;
                liveVerts.Clear();
                liveColors.Clear();
                liveTris.Clear();
                if (MapOn) DrawSignals();
                if (train != null) DrawTrain(train);
                if (liveRenderer == null) liveRenderer = NewRenderer("Line Map Live", liveMesh = NewMesh("LineOverlay Live"));
                liveMesh.Clear();
                liveMesh.SetVertices(liveVerts);
                liveMesh.SetColors(liveColors);
                liveMesh.SetTriangles(liveTris, 0);
                liveMesh.RecalculateBounds();
            }
            if (liveRenderer != null) liveRenderer.enabled = liveMesh != null && liveMesh.vertexCount > 0;

            // Where the labels are measured from: the ground at the middle of the screen (once a frame, not per OnGUI call).
            // Only when the camera has moved: the voxel raycast is the dearest thing here.
            Transform ct = cam.transform;
            if ((ct.position - lastCamPosition).sqrMagnitude > 1e-4f || Quaternion.Angle(ct.rotation, lastCamRotation) > 0.05f)
            {
                lastCamPosition = ct.position;
                lastCamRotation = ct.rotation;
                labelCentre = ct.position;
                if (network.World != null && network.World.Raycast(cam.ScreenPointToRay(new Vector3(Screen.width * 0.5f, Screen.height * 0.5f)), out VoxelHit hit, out _))
                    labelCentre = hit.point;
            }
            Measure();
        }

        private float frameCost;

        private void Measure(bool labels = false)
        {
            watch.Stop();
            float ms = (float)watch.Elapsed.TotalMilliseconds;
            frameCost += ms;
            if (labels) labelsCost += ms;
            else updateCost += ms;
        }

        private void LateUpdate()
        {
            CostMs = Mathf.Lerp(CostMs, frameCost, 0.1f);
            UpdateMs = Mathf.Lerp(UpdateMs, updateCost, 0.1f);
            LabelsMs = Mathf.Lerp(LabelsMs, labelsCost, 0.1f);
            frameCost = updateCost = labelsCost = 0f;
        }

        private static int SignalHash()
        {
            unchecked
            {
                int h = TrackSignal.All.Count;
                foreach (TrackSignal sig in TrackSignal.All)
                    if (sig != null) h = h * 31 + (sig.Attached ? 1 : 0) * 2 + (int)sig.Aspect + sig.GetHashCode() * 7;
                return h;
            }
        }

        private void EnsureMaterials()
        {
            if (overlayShader == null) overlayShader = Shader.Find(TrackOverlay.ShaderName);
            if (material == null && overlayShader != null) material = new Material(overlayShader) { hideFlags = HideFlags.DontSave };
        }

        private static Mesh NewMesh(string name) =>
            new Mesh { name = name, hideFlags = HideFlags.DontSave, indexFormat = IndexFormat.UInt32 };

        private MeshRenderer NewRenderer(string name, Mesh mesh)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer)) { hideFlags = HideFlags.DontSave };
            // The meshes are in world space, so the object stays at the scene root (released with the overlay).
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }

        private MeshRenderer RendererFor(TrainLine line, Mesh mesh)
        {
            if (renderers.TryGetValue(line, out MeshRenderer r) && r != null) return r;
            r = NewRenderer("Line Map " + line.Name, mesh);
            renderers[line] = r;
            return r;
        }

        /// <summary>Dims or restores a line's ribbons by rewriting its vertex alpha (only when it changes).</summary>
        private void SetStrength(TrainLine line, Mesh mesh, float alpha)
        {
            if (shownAlpha.TryGetValue(line, out float now) && Mathf.Approximately(now, alpha)) return;
            shownAlpha[line] = alpha;
            if (!baseColors.TryGetValue(line, out Color[] colors) || colors.Length != mesh.vertexCount) return;
            var tinted = new Color[colors.Length];
            for (int i = 0; i < colors.Length; i++)
            {
                tinted[i] = colors[i];
                tinted[i].a *= alpha;
            }
            mesh.colors = tinted;
        }

        private void LiveQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
        {
            int v = liveVerts.Count;
            liveVerts.Add(a); liveVerts.Add(b); liveVerts.Add(c); liveVerts.Add(d);
            for (int k = 0; k < 4; k++) liveColors.Add(color);
            liveTris.Add(v); liveTris.Add(v + 1); liveTris.Add(v + 2);
            liveTris.Add(v); liveTris.Add(v + 2); liveTris.Add(v + 3);
        }

        private void DrawSignals()
        {
            float v = Voxel;
            foreach (TrackSignal signal in TrackSignal.All)
            {
                if (signal == null || !signal.Attached || !signal.Position.IsValid) continue;
                Color c = signal.Aspect == SignalAspect.Clear ? new Color(0.3f, 1f, 0.4f, 1f) : new Color(1f, 0.25f, 0.2f, 1f);
                Vector3 p = signal.Position.Position + Vector3.up * ((RibbonHeight + 0.03f) * v);
                Vector3 a = Vector3.forward * (0.08f * v), b = Vector3.right * (0.08f * v);
                LiveQuad(p - a - b, p - a + b, p + a + b, p + a - b, c);
            }
        }

        /// <summary>A train window's view: the route ahead to its next halting stop, dashed; the track it holds, white.</summary>
        private void DrawTrain(TrainController train)
        {
            float v = Voxel, half = RibbonWidth * 0.5f * v;
            Color color = train.Line != null ? train.Line.Color : Color.white;
            color.a = 1f;
            TrainRoute route = train.Route;
            if (route != null && route.IsValid && train.RouteIndex >= 0)
            {
                float travelled = 0f;
                for (int i = train.RouteIndex; i < route.Steps.Count; i++)
                {
                    TrackStep step = route.Steps[i];
                    float from = i == train.RouteIndex ? train.Front.S : (step.Dir > 0 ? 0f : step.Segment.Length);
                    float to = i == route.Steps.Count - 1 ? route.TargetS : (step.Dir > 0 ? step.Segment.Length : 0f);
                    float length = Mathf.Abs(to - from);
                    for (float d = 0f; d < length; d += 0.5f)
                    {
                        if (((int)((travelled + d) / 0.25f) & 1) == 1) continue; // dashes
                        float s0 = from + d * step.Dir, s1 = from + Mathf.Min(length, d + 0.25f) * step.Dir;
                        Ribbon(step.Segment, s0, s1, 0f, half, color);
                    }
                    travelled += length;
                }
            }
            foreach (ReserveSpan span in network.ReservationOf(train))
            {
                if (span.Segment == null || !span.Segment.IsValid) continue;
                int n = Mathf.Max(1, Mathf.CeilToInt((span.Hi - span.Lo) / SampleStep));
                for (int k = 0; k < n; k++)
                    Ribbon(span.Segment, Mathf.Lerp(span.Lo, span.Hi, (float)k / n), Mathf.Lerp(span.Lo, span.Hi, (float)(k + 1) / n),
                           0f, half * 1.4f, Color.white);
            }
        }

        private void Ribbon(Segment segment, float s0, float s1, float offset, float half, Color color)
        {
            Vector3 p0 = Lift(segment, s0, offset, out Vector3 f0), p1 = Lift(segment, s1, offset, out Vector3 f1);
            Vector3 up = segment.Instance.transform.up, lift = up * (0.02f * Voxel);
            Vector3 r0 = Vector3.Cross(up, f0).normalized * half, r1 = Vector3.Cross(up, f1).normalized * half;
            LiveQuad(p0 + lift - r0, p0 + lift + r0, p1 + lift + r1, p1 + lift - r1, color);
        }

        #endregion

        #region Picking and labels

        /// <summary>
        /// The line whose ribbon a mouse ray points at: the lines on the segment under the mouse, and where several share
        /// it, the one whose ribbon passes nearest the ray.
        /// </summary>
        public bool PickLine(Ray ray, out TrainLine line)
        {
            line = null;
            if (network == null || !network.PickSegment(ray, out Segment segment, out float s)) return false;
            IReadOnlyList<TrainLine> on = LinesOn(segment);
            float best = float.PositiveInfinity;
            foreach (TrainLine l in on)
            {
                Vector3 p = Lift(segment, s, Offset(l, segment), out _);
                float d = Vector3.Cross(ray.direction, p - ray.origin).magnitude;
                if (d < best) { best = d; line = l; }
            }
            return line != null;
        }

        private void OnGUI()
        {
            if (lines == null || network == null || Event.current.type != EventType.Repaint) return;
            TrainLine focus = ShownLine;
            if (!MapOn && focus == null) return;
            Camera cam = Camera.main;
            if (cam == null) return;
            watch.Restart();
            Vector3 centre = labelCentre;
            float range = LabelRange * Voxel;
            foreach (TrainLine line in lines.Lines)
            {
                if (!MapOn && line != focus) continue;
                if (focus != null && line != focus && MapOn) continue; // only the open line's numbers, to keep it readable
                for (int i = 0; i < line.Stops.Count; i++)
                {
                    LineStop entry = line.Stops[i];
                    if (!RailLines.IsUsable(entry)) continue;
                    Vector3 at = RailLines.PointOf(entry).Position;
                    if ((at - centre).sqrMagnitude > range * range) continue;
                    TrainTool.DrawLabel(cam, at + Vector3.up * (0.9f * Voxel), $"{i + 1} {entry.Name}", line.Color);
                }
            }
            Measure(true);
        }

        #endregion
    }
}
