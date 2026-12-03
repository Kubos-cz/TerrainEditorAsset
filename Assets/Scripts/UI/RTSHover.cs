using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace TerrainEditor
{
    /// <summary>Calls back while the mouse is over a widget, also over a disabled button (for tooltips).</summary>
    [AddComponentMenu("")]
    public class RTSHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public Action Entered;
        public Action Exited;

        public void OnPointerEnter(PointerEventData eventData) => Entered?.Invoke();
        public void OnPointerExit(PointerEventData eventData) => Exited?.Invoke();
        private void OnDisable() => Exited?.Invoke();
    }
}
