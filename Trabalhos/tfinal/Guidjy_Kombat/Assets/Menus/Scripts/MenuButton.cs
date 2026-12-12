using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Menus
{
    /// <summary>
    /// A menu item: a label (and optional value on the right) that lights up when selected, with a yellow
    /// accent bar and a fading blue highlight. Works with keyboard/gamepad navigation and the mouse.
    /// </summary>
    [RequireComponent(typeof(Button))]
    public class MenuButton : MonoBehaviour, IPointerEnterHandler
    {
        public event Action Clicked;

        public TextMeshProUGUI Label { get; private set; }
        public TextMeshProUGUI Value { get; private set; }
        public Button Button { get; private set; }

        /// <summary>Keeps the label yellow even when not selected (e.g. the current tab).</summary>
        public bool Marked { get; set; }
        /// <summary>Overrides the value text colour (e.g. yellow while waiting for a key).</summary>
        public Color? ValueColor { get; set; }

        private Image highlight;
        private Image bar;
        private RectTransform labelRect;
        private float glow;

        public bool IsSelected =>
            EventSystem.current != null && EventSystem.current.currentSelectedGameObject == gameObject;

        public void Build(string label, float fontSize, string value)
        {
            var hit = gameObject.AddComponent<Image>();
            hit.color = new Color(0, 0, 0, 0);
            Button = GetComponent<Button>();
            Button.transition = Selectable.Transition.None;
            Button.targetGraphic = hit;
            Button.onClick.AddListener(OnClick);

            highlight = MenuUI.Image("Highlight", transform, MenuStyle.MidBlue, MenuStyle.HorizontalFade);
            MenuUI.Stretch(highlight.rectTransform);

            bar = MenuUI.Image("Bar", transform, MenuStyle.Yellow);
            RectTransform barRect = bar.rectTransform;
            barRect.anchorMin = new Vector2(0, 0.12f);
            barRect.anchorMax = new Vector2(0, 0.88f);
            barRect.pivot = new Vector2(0, 0.5f);
            barRect.sizeDelta = new Vector2(6, 0);
            barRect.anchoredPosition = Vector2.zero;

            Label = MenuUI.Text("Label", transform, label, fontSize, MenuStyle.LightBlue, TextAlignmentOptions.Left, FontStyles.Bold);
            Label.characterSpacing = 4;
            labelRect = MenuUI.Stretch(Label.rectTransform, 26, 0, 20, 0);

            if (value != null)
            {
                Value = MenuUI.Text("Value", transform, value, fontSize * 0.9f, MenuStyle.LampWhite, TextAlignmentOptions.Right);
                MenuUI.Stretch(Value.rectTransform, 26, 0, 22, 0);
            }
            Refresh(true);
        }

        private void OnClick()
        {
            if (MenuPanel.InputBlocked) return;
            Clicked?.Invoke();
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (Button.interactable && EventSystem.current != null) EventSystem.current.SetSelectedGameObject(gameObject);
        }

        private void OnEnable() => Refresh(true);

        private void Update() => Refresh(false);

        private void Refresh(bool instant)
        {
            if (Label == null) return;
            float target = IsSelected ? 1f : 0f;
            glow = instant ? target : Mathf.MoveTowards(glow, target, Time.unscaledDeltaTime * 8f);

            highlight.color = MenuStyle.MidBlue.WithAlpha(0.85f * glow);
            bar.color = MenuStyle.Yellow.WithAlpha(glow);
            labelRect.offsetMin = new Vector2(26 + 14 * glow, labelRect.offsetMin.y);
            Color idle = Marked ? MenuStyle.Yellow : MenuStyle.LightBlue;
            if (!Button.interactable) idle = MenuStyle.DimText;
            Label.color = Color.Lerp(idle, MenuStyle.Yellow, glow);
            if (Value != null) Value.color = ValueColor ?? Color.Lerp(MenuStyle.LampWhite, Color.white, glow);
        }
    }
}
