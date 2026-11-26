using UnityEngine;
using UnityEngine.EventSystems;

namespace TerrainEditor
{
    /// <summary>Shows the toolbar tooltip while the mouse is over a button. Added by <see cref="RTSToolbar"/>.</summary>
    [AddComponentMenu("")]
    public class RTSToolbarButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private RTSToolbar toolbar;
        private int index;
        private bool sub;

        internal void Init(RTSToolbar owner, int buttonIndex, bool onSubBar = false)
        {
            toolbar = owner;
            index = buttonIndex;
            sub = onSubBar;
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (sub) toolbar?.ShowSubTooltip(index);
            else toolbar?.ShowTooltip(index);
        }

        public void OnPointerExit(PointerEventData eventData) => toolbar?.HideTooltip();
        private void OnDisable() => toolbar?.HideTooltip();
    }
}
