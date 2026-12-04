using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// Tool toggle sounds for the RTS toolbar. Added by the <see cref="SoundManager"/> to itself. Every bevelled
    /// button already plays UI.Click (RTSUISkin); for a toggle on the toolbar that click is replaced by the tool
    /// on/off sound.
    /// </summary>
    public class UIAudio : MonoBehaviour
    {
        private RTSToolbar toolbar;
        private float nextSearch;

        private void Update()
        {
            if (toolbar != null || Time.unscaledTime < nextSearch) return;
            nextSearch = Time.unscaledTime + 2f;
            toolbar = FindAnyObjectByType<RTSToolbar>();
            if (toolbar != null) toolbar.IconClicked += OnIconClicked;
        }

        private void OnDestroy()
        {
            if (toolbar != null) toolbar.IconClicked -= OnIconClicked;
        }

        private void OnIconClicked(int index, RTSToolbarIcon icon)
        {
            if (icon == null || !icon.toggle) return;
            SoundManager m = SoundManager.Instance;
            if (m != null) m.SuppressThisFrame(SoundIds.UIClick);
            // The toolbar flips isOn before it fires IconClicked, so this is already the new state.
            GameSound.PlayUI(toolbar.IsToggled(icon.id) ? SoundIds.UIToolOn : SoundIds.UIToolOff);
        }
    }
}
