using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace TerrainEditor
{
    /// <summary>A tool the player switches on (brush, placers, trains, track). Only one is on at a time.</summary>
    public interface IRTSTool
    {
        bool ToolActive { get; set; }
    }

    /// <summary>
    /// The tools in the scene, so they switch each other off without knowing each other. A tool registers while it
    /// is enabled and calls <see cref="Activate"/> when it switches on.
    /// </summary>
    public static class RTSTools
    {
        private static readonly List<IRTSTool> tools = new List<IRTSTool>();

        public static void Register(IRTSTool tool)
        {
            if (!tools.Contains(tool)) tools.Add(tool);
        }

        public static void Unregister(IRTSTool tool) => tools.Remove(tool);

        /// <summary>Switches every other tool off. Called by a tool that is switching on.</summary>
        public static void Activate(IRTSTool tool)
        {
            foreach (IRTSTool other in tools.ToArray())
                if (other != tool && other.ToolActive)
                {
                    other.ToolActive = false;
                    RTSCursors.Clear(other);
                }
        }

        public static void DeactivateAll() => Activate(null);

        #region Escape

        // Esc peels one layer per press: first a placing mode / tool (or a mode like joining stops), then the
        // topmost open window, then other closers (the line map). Anything that uses Esc itself calls
        // UseEscape() in its Update, so the press isn't also spent here (the router runs in LateUpdate).

        private static readonly List<Func<bool>> escapeClosers = new List<Func<bool>>();
        private static int escapeUsedFrame = -1;

        /// <summary>Registers something Esc can close (returns true if it closed something). Tried after tools and windows.</summary>
        public static void AddEscapeCloser(Func<bool> closer)
        {
            if (!escapeClosers.Contains(closer)) escapeClosers.Add(closer);
        }

        public static void RemoveEscapeCloser(Func<bool> closer) => escapeClosers.Remove(closer);

        /// <summary>Marks this frame's Esc press as spent by something else.</summary>
        public static void UseEscape() => escapeUsedFrame = Time.frameCount;

        public static bool EscapePressed
        {
            get
            {
#if ENABLE_INPUT_SYSTEM
                Keyboard kb = Keyboard.current;
                return kb != null && kb.escapeKey.wasPressedThisFrame;
#else
                return Input.GetKeyDown(KeyCode.Escape);
#endif
            }
        }

        /// <summary>Handles an Esc press: tool off, else close the topmost window, else other closers.</summary>
        internal static void RouteEscape()
        {
            if (!EscapePressed || escapeUsedFrame == Time.frameCount || TypingInUI) return;
            escapeUsedFrame = Time.frameCount;
            if (AnyActive) { DeactivateAll(); return; }
            if (RTSWindow.CloseTopmost()) return;
            foreach (Func<bool> closer in escapeClosers.ToArray())
                if (closer()) return;
        }

        private sealed class EscapeRouter : MonoBehaviour
        {
            private void LateUpdate() => RouteEscape();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallEscapeRouter()
        {
            var go = new GameObject("RTS Escape Router") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            go.AddComponent<EscapeRouter>();
        }

        private static void DontDestroyOnLoad(GameObject go) => UnityEngine.Object.DontDestroyOnLoad(go);

        #endregion

        /// <summary>
        /// True while the player types into a UI input field: tools ignore their keys then (docs/RailNetwork.md
        /// section 8.2). Every tool's key reads check it.
        /// </summary>
        public static bool TypingInUI
        {
            get
            {
                EventSystem events = EventSystem.current;
                if (events == null || events.currentSelectedGameObject == null) return false;
                return events.currentSelectedGameObject.TryGetComponent(out InputField field) && field.isFocused;
            }
        }

        public static bool AnyActive
        {
            get
            {
                foreach (IRTSTool tool in tools)
                    if (tool.ToolActive) return true;
                return false;
            }
        }
    }
}
