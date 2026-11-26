using UnityEngine;

namespace TerrainEditor
{
    /// <summary>Keeps the toolbar frame as wide as its button row plus padding. Added by <see cref="RTSToolbar"/>.</summary>
    [AddComponentMenu("")]
    public class RTSToolbarFit : MonoBehaviour
    {
        private RectTransform row;
        private float padding;
        private RectTransform rect;

        internal void Init(RectTransform buttonRow, float framePadding)
        {
            row = buttonRow;
            padding = framePadding;
            rect = (RectTransform)transform;
        }

        private void LateUpdate()
        {
            if (row == null || rect == null) return;
            float width = row.rect.width + padding * 2f;
            if (!Mathf.Approximately(rect.sizeDelta.x, width))
                rect.sizeDelta = new Vector2(width, rect.sizeDelta.y);
        }
    }
}
