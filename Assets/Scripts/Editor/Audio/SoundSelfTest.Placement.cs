using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor
{
    public static partial class SoundSelfTest
    {
        private static void RunPlacementChecks()
        {
            Check("Every placeable and vehicle prefab resolves a place sound", TestResolvePlace);
            Check("Suppressing the click under a tool toggle", () => WithManager(TestSuppress));
        }

        private static string TestResolvePlace()
        {
            SoundBank bank = LoadBank();
            if (bank == null) return "no bank";
            var bad = new List<string>();
            int n = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if (go == null || (go.GetComponent<VoxelPlaceable>() == null && go.GetComponent<RollingStock>() == null)) continue;
                n++;
                string id = PlacementAudio.ResolvePlace(go, bank);
                if (id == null || !bank.Has(id)) bad.Add(go.name);
            }
            if (n == 0) return "no prefabs found";
            return bad.Count == 0 ? null : "no sound for " + string.Join(", ", bad);
        }

        private static string TestSuppress(SoundManager m)
        {
            m.Advance(0.02f);
            m.ClearLog();
            GameSound.PlayUI(SoundIds.UIClick);
            m.SuppressThisFrame(SoundIds.UIClick);
            GameSound.PlayUI(SoundIds.UIToolOn);
            GameSound.PlayUI(SoundIds.UIClick);
            if (m.LiveVoiceCountOf(SoundIds.UIClick) != 0) return "a click voice is still live";
            if (Count(m, SoundIds.UIClick, "played") != 0) return "click logged as played";
            if (Count(m, SoundIds.UIToolOn, "played") != 1) return "tool sound not played";
            m.Advance(0.1f);
            return GameSound.PlayUI(SoundIds.UIClick) ? null : "click still suppressed next frame";
        }
    }
}
