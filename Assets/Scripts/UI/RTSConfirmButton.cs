using System;
using UnityEngine;
using UnityEngine.UI;

namespace TerrainEditor
{
    /// <summary>
    /// A button that asks for a second click: the first changes its label to "Sure?", a second one within
    /// <see cref="Window"/> seconds confirms. Made by <see cref="RTSWindow.ConfirmButton"/>.
    /// </summary>
    [AddComponentMenu("")]
    public class RTSConfirmButton : MonoBehaviour
    {
        public const float Window = 3f;

        public event Action Confirmed;

        private Text label;
        private string text;
        private float armedUntil = -1f;

        internal void Init(Button button, string buttonText)
        {
            text = buttonText;
            label = button.GetComponentInChildren<Text>();
            button.onClick.AddListener(Click);
        }

        private void Click()
        {
            if (armedUntil >= 0f && Time.unscaledTime <= armedUntil)
            {
                Disarm();
                GameSound.PlayUI(SoundIds.UIConfirm);
                Confirmed?.Invoke();
                return;
            }
            GameSound.PlayUI(SoundIds.UIArm);
            armedUntil = Time.unscaledTime + Window;
            label.text = "Sure?";
            label.color = RTSUISkin.HighlightColor;
        }

        private void Update()
        {
            if (armedUntil >= 0f && Time.unscaledTime > armedUntil) Disarm();
        }

        private void OnDisable() => Disarm();

        private void Disarm()
        {
            armedUntil = -1f;
            if (label == null) return;
            label.text = text;
            label.color = Color.white;
        }
    }
}
