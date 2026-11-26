using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TerrainEditor
{
    /// <summary>
    /// Object slots. Every top face (flat or sloped) has 5 slots: one in the centre and one near each edge
    /// (see <see cref="VoxelSlot"/>). An object placed in a slot is a child of the terrain block and is saved
    /// with the scene. Its pose is recomputed whenever the block is rebuilt, so objects follow terrain edits.
    /// </summary>
    public partial class VoxelTerrain
    {
        public const int SlotsPerFace = 5;

        [System.Serializable]
        private class PlacedObject
        {
            public int x, z;
            public VoxelSlot slot;
            public int rotation;          // quarter turns, 0-3
            public VoxelPlaceable prefab; // what was placed (for saving/loading or rebuilding)
            public GameObject instance;
        }

        [SerializeField, HideInInspector] private List<PlacedObject> placedObjects = new List<PlacedObject>();

        /// <summary>Number of objects placed on this terrain.</summary>
        public int PlacedObjectCount => placedObjects.Count;

        #region Slot geometry

        /// <summary>Slot position inside the face, as a 0..1 fraction of the cell in X and Z.</summary>
        public Vector2 SlotCellPosition(VoxelSlot slot)
        {
            float inset = EdgeSlotInset;
            switch (slot)
            {
                case VoxelSlot.EdgeNegZ: return new Vector2(0.5f, inset);
                case VoxelSlot.EdgePosX: return new Vector2(1f - inset, 0.5f);
                case VoxelSlot.EdgePosZ: return new Vector2(0.5f, 1f - inset);
                case VoxelSlot.EdgeNegX: return new Vector2(inset, 0.5f);
                default: return new Vector2(0.5f, 0.5f);
            }
        }

        /// <summary>Edge index (0-3) of an edge slot, or -1 for the centre.</summary>
        public static int SlotEdge(VoxelSlot slot) => slot == VoxelSlot.Center ? -1 : (int)slot - 1;

        /// <summary>The edge slot of edge e (0 = -Z, 1 = +X, 2 = +Z, 3 = -X).</summary>
        public static VoxelSlot EdgeSlot(int edge) => (VoxelSlot)(edge + 1);

        /// <summary>
        /// Height (in voxels) and normal of the top surface at (fx, fz) inside the cell, using the same triangle
        /// split as the mesh, so the point lies exactly on the visible face.
        /// </summary>
        public void SampleTop(int x, int z, float fx, float fz, out float y, out Vector3 normal)
        {
            float h0 = GetCorner(x, z, 0), h1 = GetCorner(x, z, 1), h2 = GetCorner(x, z, 2), h3 = GetCorner(x, z, 3);
            var p0 = new Vector3(0, h0, 0);
            var p1 = new Vector3(1, h1, 0);
            var p2 = new Vector3(1, h2, 1);
            var p3 = new Vector3(0, h3, 1);

            // Same rule as AddTop: split along the diagonal whose ends are level.
            bool altDiagonal = h0 != h2 && h1 == h3;
            Vector3 a, b, c;
            if (!altDiagonal)
            {
                // Diagonal 0-2: triangles (0,3,2) above it and (0,2,1) below it.
                if (fz >= fx) { a = p0; b = p3; c = p2; }
                else { a = p0; b = p2; c = p1; }
            }
            else
            {
                // Diagonal 3-1: triangles (0,3,1) and (3,2,1).
                if (fx + fz <= 1f) { a = p0; b = p3; c = p1; }
                else { a = p3; b = p2; c = p1; }
            }

            normal = Vector3.Cross(b - a, c - a).normalized;
            if (normal.y < 0f) normal = -normal;
            // Plane through a with that normal, solved for y.
            y = a.y - ((fx - a.x) * normal.x + (fz - a.z) * normal.z) / Mathf.Max(normal.y, 1e-4f);
        }

        /// <summary>
        /// World-space pose of a slot. Land: on the face, tilted with the slope when <paramref name="alignToSurface"/>.
        /// On water (when <paramref name="onWater"/> and the column has water): on the water surface, upright.
        /// Forward points along +Z for the centre slot and outward across the edge for edge slots, turned by
        /// <paramref name="rotation"/> quarter turns. <paramref name="heightOffset"/> (voxels) lifts along the up axis.
        /// </summary>
        public Pose GetSlotPose(int x, int z, VoxelSlot slot, int rotation = 0, bool alignToSurface = true,
                                bool onWater = false, float heightOffset = 0f)
        {
            Vector2 f = SlotCellPosition(slot);
            SampleTop(x, z, f.x, f.y, out float y, out Vector3 normal);
            if (onWater && HasWater(x, z))
            {
                y = WaterSurfaceY(x, z); // on the drawn water, even where a half-submerged slope pokes out
                normal = Vector3.up;
            }
            if (!alignToSurface) normal = Vector3.up;

            int edge = SlotEdge(slot);
            // Yaw so +Z points out across the edge: -Z = 180, +X = 90, +Z = 0, -X = 270.
            float yaw = (edge < 0 ? 0f : edge == 0 ? 180f : edge == 1 ? 90f : edge == 2 ? 0f : 270f) + rotation * 90f;
            Quaternion local = Quaternion.FromToRotation(Vector3.up, normal) * Quaternion.Euler(0f, yaw, 0f);

            Vector3 localPos = (new Vector3(x + f.x, y, z + f.y) + normal * heightOffset) * voxelSize;
            return new Pose(transform.TransformPoint(localPos), transform.rotation * local);
        }

        /// <summary>Pose for a placeable, using its own surface/water/offset settings.</summary>
        public Pose GetSlotPose(int x, int z, VoxelSlot slot, int rotation, VoxelPlaceable placeable) =>
            placeable == null
                ? GetSlotPose(x, z, slot, rotation)
                : GetSlotPose(x, z, slot, rotation, placeable.AlignToSurface,
                              placeable.Water != VoxelWaterRule.LandOnly, placeable.HeightOffset);

        /// <summary>World-space position of a slot on the face (or on the water surface over it).</summary>
        public Vector3 GetSlotPosition(int x, int z, VoxelSlot slot, bool onWater = false) =>
            GetSlotPose(x, z, slot, 0, true, onWater).position;

        /// <summary>
        /// The slot under a hit: the nearest of the face's 5 slots to the hit point. With a placeable, only slots it
        /// fits are considered. Returns false when the hit is not a top face (walls and empty ground have no slots).
        /// </summary>
        public bool FindSlot(VoxelHit hit, VoxelPlaceable filter, out VoxelSlot slot)
        {
            slot = VoxelSlot.Center;
            if (!hit.isTop || hit.isGround || !InBounds(hit.column.x, hit.column.y)) return false;

            Vector3 local = transform.InverseTransformPoint(hit.point) / voxelSize;
            var p = new Vector2(local.x - hit.column.x, local.z - hit.column.y);
            float best = float.PositiveInfinity;
            bool found = false;
            for (int i = 0; i < SlotsPerFace; i++)
            {
                var s = (VoxelSlot)i;
                if (filter != null && !filter.Fits(s)) continue;
                float dist = (SlotCellPosition(s) - p).sqrMagnitude;
                if (dist < best) { best = dist; slot = s; found = true; }
            }
            return found;
        }

        /// <summary>The nearest occupied slot of the face under a hit (for removing objects).</summary>
        public bool FindOccupiedSlot(VoxelHit hit, out VoxelSlot slot)
        {
            slot = VoxelSlot.Center;
            if (!hit.isTop || hit.isGround) return false;
            int x = hit.column.x, z = hit.column.y;

            Vector3 local = transform.InverseTransformPoint(hit.point) / voxelSize;
            var p = new Vector2(local.x - x, local.z - z);
            float best = float.PositiveInfinity;
            bool found = false;
            for (int i = 0; i < SlotsPerFace; i++)
            {
                var s = (VoxelSlot)i;
                if (GetObject(x, z, s) == null) continue;
                float dist = (SlotCellPosition(s) - p).sqrMagnitude;
                if (dist < best) { best = dist; slot = s; found = true; }
            }
            return found;
        }

        #endregion

        #region Placing and removing

        /// <summary>The object in a slot, or null.</summary>
        public GameObject GetObject(int x, int z, VoxelSlot slot)
        {
            PlacedObject p = Find(x, z, slot);
            return p != null ? p.instance : null;
        }

        /// <summary>Rotation (quarter turns) of the object in a slot, or 0.</summary>
        public int GetObjectRotation(int x, int z, VoxelSlot slot)
        {
            PlacedObject p = Find(x, z, slot);
            return p != null ? p.rotation : 0;
        }

        /// <summary>
        /// Whether <paramref name="prefab"/> can go into a slot: the column must have a top face, the slot must be
        /// free and of a kind the prefab fits, slopes and water must be allowed by the prefab.
        /// <paramref name="reason"/> says why not (for UI).
        /// </summary>
        public bool CanPlace(VoxelPlaceable prefab, int x, int z, VoxelSlot slot, out string reason)
        {
            reason = null;
            if (prefab == null) { reason = "Nothing selected"; return false; }
            if (!InBounds(x, z) || GetHeight(x, z) <= 0) { reason = "No face here"; return false; }
            if (!prefab.Fits(slot))
            {
                reason = slot == VoxelSlot.Center ? "Fits edge slots only" : "Fits the centre slot only";
                return false;
            }
            bool wet = HasWater(x, z);
            if (wet && prefab.Water == VoxelWaterRule.LandOnly) { reason = "Can't go on water"; return false; }
            if (!wet && prefab.Water == VoxelWaterRule.WaterOnly) { reason = "Needs water"; return false; }
            if (!wet && !IsFlat(x, z) && !prefab.AllowSlopes) { reason = "Can't go on a slope"; return false; }
            if (GetObject(x, z, slot) != null) { reason = "Slot taken"; return false; }
            return true;
        }

        public bool CanPlace(VoxelPlaceable prefab, int x, int z, VoxelSlot slot) => CanPlace(prefab, x, z, slot, out _);

        /// <summary>
        /// Places a copy of <paramref name="prefab"/> in a slot (as a child of this terrain) and returns it,
        /// or null if <see cref="CanPlace(VoxelPlaceable,int,int,VoxelSlot,out string)"/> fails.
        /// In the editor (outside Play mode) the copy keeps its prefab link.
        /// </summary>
        public GameObject PlaceObject(VoxelPlaceable prefab, int x, int z, VoxelSlot slot, int rotation = 0)
        {
            if (!CanPlace(prefab, x, z, slot)) return null;
            rotation = ((rotation % 4) + 4) % 4;

            GameObject go = null;
#if UNITY_EDITOR
            if (!Application.isPlaying && !IsTransient && UnityEditor.PrefabUtility.IsPartOfPrefabAsset(prefab))
                go = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(prefab.gameObject, transform);
#endif
            if (go == null) go = Instantiate(prefab.gameObject, transform);
            go.name = $"{prefab.DisplayName}_{x}_{z}_{slot}";
            if (IsTransient) VoxelWorld.SetSaved(go, false); // an unsaved block's objects aren't saved either

            Pose pose = GetSlotPose(x, z, slot, rotation, prefab);
            go.transform.SetPositionAndRotation(pose.position, pose.rotation);

            placedObjects.Add(new PlacedObject { x = x, z = z, slot = slot, rotation = rotation, prefab = prefab, instance = go });
            dataChanged = true;
            RecordDataChange();
            MarkDecorationsDirty();
            return go;
        }

        /// <summary>
        /// Removes the object in a slot from this terrain and destroys it. With <paramref name="destroy"/> false,
        /// the object is only detached from the slot and returned (e.g. so the editor can destroy it with Undo).
        /// </summary>
        public GameObject RemoveObject(int x, int z, VoxelSlot slot, bool destroy = true)
        {
            PlacedObject p = Find(x, z, slot);
            if (p == null) return null;
            placedObjects.Remove(p);
            dataChanged = true;
            RecordDataChange();
            MarkDecorationsDirty();

            if (p.instance != null) SetRenderingOff(p.instance, false); // a detached object draws itself again
            if (!destroy || p.instance == null) return p.instance;
            DestroySafe(p.instance);
            return null;
        }

        /// <summary>Turns the object in a slot by quarter turns.</summary>
        public bool RotateObject(int x, int z, VoxelSlot slot, int quarterTurns)
        {
            PlacedObject p = Find(x, z, slot);
            if (p == null) return false;
            p.rotation = (((p.rotation + quarterTurns) % 4) + 4) % 4;
            dataChanged = true;
            UpdatePlacedObject(p);
            RecordDataChange();
            MarkDecorationsDirty();
            return true;
        }

        /// <summary>Removes and destroys every placed object.</summary>
        public void ClearObjects()
        {
            foreach (PlacedObject p in placedObjects)
                if (p.instance != null) DestroySafe(p.instance);
            placedObjects.Clear();
            dataChanged = true;
            MarkDecorationsDirty();
        }

        private PlacedObject Find(int x, int z, VoxelSlot slot)
        {
            foreach (PlacedObject p in placedObjects)
                if (p.x == x && p.z == z && p.slot == slot && p.instance != null) return p;
            return null;
        }

        #endregion

        #region Upkeep

        /// <summary>
        /// Drops entries whose object was deleted by hand (e.g. in the Hierarchy), and removes objects whose column
        /// no longer exists after a resize. Runs from Rebuild, not OnValidate, because objects can't be destroyed there.
        /// </summary>
        private void PrunePlacedObjects()
        {
            if (placedObjects == null) { placedObjects = new List<PlacedObject>(); return; }
            for (int i = placedObjects.Count - 1; i >= 0; i--)
            {
                PlacedObject p = placedObjects[i];
                if (p != null && p.instance != null && InBounds(p.x, p.z)) continue;
                if (p != null && p.instance != null) DestroySafe(p.instance);
                placedObjects.RemoveAt(i);
                dataChanged = true;
                MarkDecorationsDirty();
            }
        }

        /// <summary>Moves every placed object onto its slot's current pose (runs after each rebuild).</summary>
        private void UpdatePlacedObjects()
        {
            if (placedObjects == null) return;
            foreach (PlacedObject p in placedObjects) UpdatePlacedObject(p);
        }

        private void UpdatePlacedObject(PlacedObject p)
        {
            if (p == null || p.instance == null) return;
            Pose pose = GetSlotPose(p.x, p.z, p.slot, p.rotation, p.prefab);
            Transform t = p.instance.transform;
            // Only touch the transform when it moved, so rebuilding doesn't dirty the scene for nothing.
            if ((t.position - pose.position).sqrMagnitude > 1e-8f || Quaternion.Angle(t.rotation, pose.rotation) > 0.01f)
                t.SetPositionAndRotation(pose.position, pose.rotation);
        }

        #endregion

        #region Merged decorations

        private const string DecorationsName = "Decorations (merged)";

        // Thousands of small decoration renderers cost a draw call each. So objects of the Decoration category don't
        // draw themselves: one hidden child per block draws them all as one mesh, with a submesh per material.
        // The objects stay (slots, Undo and removal need them); only their renderers are switched off with
        // forceRenderingOff, which is not saved, so it is set again on every rebuild of the merged mesh.
        [System.NonSerialized] private GameObject decorationsObject;
        [System.NonSerialized] private Mesh decorationsMesh;
        [System.NonSerialized] private bool decorationsDirty = true;
        [System.NonSerialized] private bool buildingDecorations;

        private static readonly List<MeshFilter> filterBuffer = new List<MeshFilter>();
        private static readonly List<Renderer> rendererBuffer = new List<Renderer>();
        private static readonly List<Material> decorationMaterials = new List<Material>();
        private static readonly List<long> decorationVertexCounts = new List<long>();
        private static readonly Dictionary<Material, List<CombineInstance>> decorationParts =
            new Dictionary<Material, List<CombineInstance>>();

        /// <summary>The merged mesh that draws this block's decorations (null until built).</summary>
        public Mesh DecorationsMesh => decorationsMesh;

        /// <summary>Asks for the merged decoration mesh to be rebuilt on the next Update (many changes, one rebuild).</summary>
        private void MarkDecorationsDirty()
        {
            decorationsDirty = true;
#if UNITY_EDITOR
            // Outside Play mode Update only runs when the scene changes, and unsaved blocks don't mark it changed.
            // So the editor also does it on its next tick.
            if (!Application.isPlaying && !decorationsQueued)
            {
                decorationsQueued = true;
                UnityEditor.EditorApplication.delayCall += RebuildDecorationsIfDirty;
            }
#endif
        }

#if UNITY_EDITOR
        [System.NonSerialized] private bool decorationsQueued;

        private void RebuildDecorationsIfDirty()
        {
            if (this == null) return; // destroyed meanwhile
            decorationsQueued = false;
            if (decorationsDirty) UpdateDecorations();
        }
#endif

        // A child added or deleted by hand (e.g. a decoration deleted in the Hierarchy).
        private void OnTransformChildrenChanged()
        {
            if (!buildingDecorations) MarkDecorationsDirty();
        }

        private void UpdateDecorations()
        {
            // VoxelWorld.SetSaved changes the flags of every child, this one included.
            if (decorationsObject != null && decorationsObject.hideFlags != HideFlags.HideAndDontSave)
                decorationsObject.hideFlags = HideFlags.HideAndDontSave;
            if (decorationsDirty) RebuildDecorations();
        }

        /// <summary>Rebuilds the merged decoration mesh now. Edits rebuild it on the next Update anyway.</summary>
        public void RebuildDecorations()
        {
            decorationsDirty = false;
            if (!isActiveAndEnabled || placedObjects == null) return;

            Matrix4x4 toLocal = transform.worldToLocalMatrix;
            decorationParts.Clear();
            decorationMaterials.Clear();
            decorationVertexCounts.Clear();

            foreach (PlacedObject p in placedObjects)
            {
                if (p == null || p.instance == null) continue;
                if (p.prefab == null || p.prefab.Category != VoxelPlaceableCategory.Decoration)
                {
                    SetRenderingOff(p.instance, false); // draws itself
                    continue;
                }

                p.instance.GetComponentsInChildren(false, filterBuffer);
                foreach (MeshFilter mf in filterBuffer)
                {
                    Mesh m = mf.sharedMesh;
                    if (m == null || !m.isReadable) continue;
                    if (!mf.TryGetComponent(out MeshRenderer r) || !r.enabled) continue;
                    Material[] mats = r.sharedMaterials;
                    if (mats.Length == 0) continue;

                    Matrix4x4 matrix = toLocal * mf.transform.localToWorldMatrix;
                    for (int i = 0; i < m.subMeshCount; i++)
                    {
                        Material mat = mats[Mathf.Min(i, mats.Length - 1)];
                        if (mat == null) continue;
                        if (!decorationParts.TryGetValue(mat, out List<CombineInstance> list))
                        {
                            list = new List<CombineInstance>();
                            decorationParts.Add(mat, list);
                            decorationMaterials.Add(mat);
                            decorationVertexCounts.Add(0);
                        }
                        list.Add(new CombineInstance { mesh = m, subMeshIndex = i, transform = matrix });
                        decorationVertexCounts[decorationMaterials.IndexOf(mat)] += m.vertexCount;
                    }
                    r.forceRenderingOff = true;
                }
            }
            filterBuffer.Clear();

            EnsureDecorationsObject();
            decorationsMesh.Clear();

            // One mesh per material first; those become the submeshes of the merged mesh.
            var parts = new CombineInstance[decorationMaterials.Count];
            long total = 0;
            for (int k = 0; k < parts.Length; k++)
            {
                var part = new Mesh
                {
                    indexFormat = decorationVertexCounts[k] > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16,
                    hideFlags = HideFlags.HideAndDontSave
                };
                part.CombineMeshes(decorationParts[decorationMaterials[k]].ToArray(), true, true);
                parts[k] = new CombineInstance { mesh = part, transform = Matrix4x4.identity };
                total += part.vertexCount;
            }
            if (parts.Length > 0)
            {
                decorationsMesh.indexFormat = total > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                decorationsMesh.CombineMeshes(parts, false, false);
            }
            foreach (CombineInstance part in parts) DestroyImmediate(part.mesh);

            var renderer = decorationsObject.GetComponent<MeshRenderer>();
            renderer.sharedMaterials = decorationMaterials.ToArray();
            renderer.enabled = parts.Length > 0;
            decorationsObject.GetComponent<MeshFilter>().sharedMesh = decorationsMesh;

            decorationParts.Clear();
            decorationMaterials.Clear();
            decorationVertexCounts.Clear();
        }

        private void EnsureDecorationsObject()
        {
            if (decorationsObject == null)
            {
                // After a domain reload the reference is gone, but the hidden child is still there.
                for (int i = 0; i < transform.childCount; i++)
                {
                    GameObject c = transform.GetChild(i).gameObject;
                    if (c.name != DecorationsName || (c.hideFlags & HideFlags.DontSave) != HideFlags.DontSave) continue;
                    decorationsObject = c;
                    break;
                }
            }
            if (decorationsObject == null)
            {
                buildingDecorations = true;
                try
                {
                    decorationsObject = new GameObject(DecorationsName) { hideFlags = HideFlags.HideAndDontSave };
                    decorationsObject.transform.SetParent(transform, false);
                }
                finally { buildingDecorations = false; }
                decorationsObject.AddComponent<MeshFilter>();
                var r = decorationsObject.AddComponent<MeshRenderer>();
                r.shadowCastingMode = ShadowCastingMode.On;
                r.receiveShadows = true;
            }
            decorationsObject.hideFlags = HideFlags.HideAndDontSave;
            decorationsObject.layer = gameObject.layer;
            Transform t = decorationsObject.transform;
            t.localPosition = Vector3.zero;
            t.localRotation = Quaternion.identity;
            t.localScale = Vector3.one;

            if (decorationsMesh == null)
                decorationsMesh = new Mesh { name = "VoxelDecorations", hideFlags = HideFlags.HideAndDontSave };
        }

        /// <summary>Drops the merged mesh (OnDisable, OnDestroy). It is built again on enable.</summary>
        private void ReleaseDecorations()
        {
            if (decorationsObject != null)
            {
                var mf = decorationsObject.GetComponent<MeshFilter>();
                if (mf != null) mf.sharedMesh = null;
            }
            DestroySafe(decorationsMesh);
            decorationsMesh = null;
            decorationsDirty = true;
        }

        /// <summary>
        /// OnDestroy: also removes the hidden child (it would outlive a removed VoxelTerrain component). Unity doesn't
        /// allow destroying it right away while the block is being destroyed or deactivated, so it waits a moment.
        /// </summary>
        private void DestroyDecorationsObject()
        {
            GameObject go = decorationsObject;
            decorationsObject = null;
            if (go == null) return;
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                UnityEditor.EditorApplication.delayCall += () => { if (go != null) DestroyImmediate(go); };
                return;
            }
#endif
            Destroy(go);
        }

        /// <summary>Turns forceRenderingOff on or off for every renderer of a placed object.</summary>
        private static void SetRenderingOff(GameObject go, bool off)
        {
            go.GetComponentsInChildren(true, rendererBuffer);
            foreach (Renderer r in rendererBuffer)
                if (r.forceRenderingOff != off) r.forceRenderingOff = off;
            rendererBuffer.Clear();
        }

        #endregion
    }
}
