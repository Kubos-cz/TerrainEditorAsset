using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Shared mouse cursor for the tools. The last tool to call <see cref="Set"/> wins; a tool clears only its own
    /// cursor. Cursor.SetCursor is only called when the texture changes.
    /// </summary>
    public static class RTSCursors
    {
        private static object owner;
        private static Texture2D current;

        public static void Set(object who, Texture2D texture, Vector2 hotspot)
        {
            if (texture == null) { Clear(who); return; }
            owner = who;
            if (current == texture) return;
            current = texture;
            Cursor.SetCursor(texture, hotspot, CursorMode.Auto);
        }

        /// <summary>Resets the cursor, but only if <paramref name="who"/> set the current one.</summary>
        public static void Clear(object who)
        {
            if (owner == null || !ReferenceEquals(owner, who)) return;
            owner = null;
            current = null;
            Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
        }
    }
}
