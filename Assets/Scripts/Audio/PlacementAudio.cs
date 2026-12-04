using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Place and remove sounds by naming convention (docs/SoundSystem.md section 3.4): placing "Wagon_Hopper" plays
    /// Place.Wagon_Hopper if the bank has it, else Place.&lt;Category&gt;, else Place.Default. Added by the
    /// <see cref="SoundManager"/> to itself; finds the placers, the track and signal tools and the brushes every
    /// two seconds, so tools made later are picked up too.
    /// </summary>
    public class PlacementAudio : MonoBehaviour
    {
        private readonly HashSet<Object> hooked = new HashSet<Object>();
        private readonly List<System.Action> unhook = new List<System.Action>();
        private float nextSearch;

        private void Update()
        {
            if (Time.unscaledTime < nextSearch) return;
            nextSearch = Time.unscaledTime + 2f;
            Hook();
        }

        private void Hook()
        {
            foreach (VoxelObjectPlacer p in FindObjectsByType<VoxelObjectPlacer>())
            {
                if (!hooked.Add(p)) continue;
                VoxelObjectPlacer placer = p;
                System.Action<GameObject, VoxelTerrain, Vector2Int, VoxelSlot> placed = (go, t, c, s) => PlayPlace(go);
                System.Action<VoxelTerrain, Vector2Int, VoxelSlot> removed = (t, c, s) =>
                    GameSound.PlayFirst(t.GetSlotPosition(c.x, c.y, s), 1f, null,
                        SoundIds.RemovePrefix + placer.Category, SoundIds.RemoveDefault);
                placer.Placed += placed;
                placer.Removed += removed;
                unhook.Add(() => { if (placer != null) { placer.Placed -= placed; placer.Removed -= removed; } });
            }
            foreach (TrackTool t in FindObjectsByType<TrackTool>())
            {
                if (!hooked.Add(t)) continue;
                TrackTool tool = t;
                System.Action<GameObject, VoxelTerrain, Vector2Int> placed = (go, b, c) => PlayPlace(go);
                System.Action<VoxelTerrain, Vector2Int> removed = (b, c) =>
                    GameSound.PlayFirst(b.GetSlotPosition(c.x, c.y, VoxelSlot.Center), 1f, null, "Remove.Track", SoundIds.RemoveDefault);
                tool.Placed += placed;
                tool.Removed += removed;
                unhook.Add(() => { if (tool != null) { tool.Placed -= placed; tool.Removed -= removed; } });
            }
            foreach (SignalTool s in FindObjectsByType<SignalTool>())
            {
                if (!hooked.Add(s)) continue;
                SignalTool tool = s;
                System.Action<GameObject> placed = PlayPlace;
                System.Action<Vector3> removed = at => GameSound.PlayFirst(at, 1f, null, "Remove.Signal", SoundIds.RemoveDefault);
                tool.Placed += placed;
                tool.Removed += removed;
                unhook.Add(() => { if (tool != null) { tool.Placed -= placed; tool.Removed -= removed; } });
            }
            foreach (VoxelTerrainBrush b in FindObjectsByType<VoxelTerrainBrush>())
            {
                if (!hooked.Add(b)) continue;
                b.gameObject.AddComponent<BrushAudio>().brush = b;
            }
        }

        private void OnDestroy()
        {
            foreach (System.Action a in unhook) a();
            unhook.Clear();
        }

        /// <summary>Plays the place sound of an instance by the naming convention.</summary>
        public static void PlayPlace(GameObject go)
        {
            if (go == null || SoundManager.Instance == null) return;
            string id = ResolvePlace(go, SoundManager.Instance.Bank);
            if (id != null) GameSound.Play(id, go.transform.position, 1f, go);
        }

        /// <summary>The id the convention picks for an instance or prefab: Place.&lt;Name&gt;, Place.&lt;Category&gt;, Place.Default.</summary>
        internal static string ResolvePlace(GameObject go, SoundBank bank)
        {
            if (go == null || bank == null) return null;
            string name = go.name.Replace("(Clone)", "").Trim();
            var placeable = go.GetComponent<VoxelPlaceable>();
            string category = placeable != null ? SoundIds.PlacePrefix + placeable.Category : null;
            if (bank.Has(SoundIds.PlacePrefix + name)) return SoundIds.PlacePrefix + name;
            if (category != null && bank.Has(category)) return category;
            return bank.Has(SoundIds.PlaceDefault) ? SoundIds.PlaceDefault : null;
        }
    }
}
