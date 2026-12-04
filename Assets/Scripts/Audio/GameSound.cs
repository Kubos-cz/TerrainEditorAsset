using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TerrainEditor
{
    /// <summary>
    /// The one way gameplay code makes a sound. Every call does nothing (and returns false or null) when there is
    /// no <see cref="SoundManager"/>, so scenes and self-tests without audio keep working. No exception escapes.
    /// </summary>
    public static class GameSound
    {
        private static bool loggedError;

        /// <summary>True when a manager with a bank exists.</summary>
        public static bool Available => SoundManager.Instance != null && SoundManager.Instance.Bank != null;

        /// <summary>A 3D (or 2D, if the def says so) one-shot at a world position.</summary>
        public static bool Play(string id, Vector3 position, float intensity = 1f, Object owner = null)
        {
            SoundManager m = SoundManager.Instance;
            if (m == null) return false;
            try { return m.PlayOneShot(id, position, intensity, owner, out _); }
            catch (Exception e) { LogOnce(e); return false; }
        }

        /// <summary>A 2D UI one-shot at intensity 1.</summary>
        public static bool PlayUI(string id)
        {
            SoundManager m = SoundManager.Instance;
            if (m == null) return false;
            try { return m.PlayOneShot(id, null, 1f, null, out _); }
            catch (Exception e) { LogOnce(e); return false; }
        }

        /// <summary>Plays the first of the ids that the bank has (the naming convention lookup).</summary>
        public static bool PlayFirst(Vector3 position, float intensity, Object owner, params string[] ids)
        {
            string id = Lookup(ids);
            return id != null && Play(id, position, intensity, owner);
        }

        /// <summary>The first id the bank has, or null.</summary>
        public static string Lookup(params string[] ids)
        {
            SoundManager m = SoundManager.Instance;
            if (m == null || m.Bank == null || ids == null) return null;
            foreach (string id in ids)
                if (!string.IsNullOrEmpty(id) && m.Bank.Has(id)) return id;
            return null;
        }

        /// <summary>A loop the caller keeps and updates; null when there is no manager or no such sound.</summary>
        public static LoopHandle StartLoop(string id, Object owner)
        {
            SoundManager m = SoundManager.Instance;
            if (m == null) return null;
            try { return m.StartLoop(id, owner); }
            catch (Exception e) { LogOnce(e); return null; }
        }

        private static void LogOnce(Exception e)
        {
            if (loggedError) return;
            loggedError = true;
            Debug.LogException(e);
        }
    }
}
