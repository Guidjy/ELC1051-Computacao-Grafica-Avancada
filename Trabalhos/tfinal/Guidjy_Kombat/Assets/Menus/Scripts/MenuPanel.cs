using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Menus
{
    /// <summary>
    /// A screen or pop-up that takes menu focus. Open panels form a stack: the top one owns the selection
    /// (it is restored if the mouse clears it) and receives Cancel. <see cref="MenuOverlay"/> drives this.
    /// </summary>
    public class MenuPanel : MonoBehaviour
    {
        private static readonly List<MenuPanel> open = new();
        private static float blockedUntil;

        /// <summary>Selected when the panel opens. Null for panels with their own input (character select).</summary>
        public GameObject FirstSelected { get; set; }
        /// <summary>Called on Cancel (Esc, Backspace, K, B/East...) while this is the top panel.</summary>
        public Action OnCancel { get; set; }
        public float OpenedAt { get; private set; }
        public bool IsOpen => open.Contains(this);

        private GameObject lastSelected;

        public static MenuPanel Top => open.Count > 0 ? open[^1] : null;

        /// <summary>True for a moment after something that shouldn't let the same key press also click (a rebind).</summary>
        public static bool InputBlocked => Time.unscaledTime < blockedUntil;

        public static void BlockInput(float seconds) => blockedUntil = Mathf.Max(blockedUntil, Time.unscaledTime + seconds);

        /// <summary>
        /// Ignores input right after the panel opened or got focus back, so the press that opened it (or closed
        /// the pop-up above it) doesn't act on it too.
        /// </summary>
        public bool JustOpened => Time.unscaledTime - OpenedAt < 0.2f;

        public void Open()
        {
            gameObject.SetActive(true);
            open.Remove(this);
            open.Add(this);
            OpenedAt = Time.unscaledTime;
            lastSelected = null;
            UpdateInteractable();
            Select(FirstSelected);
        }

        public void Close()
        {
            bool wasTop = Top == this;
            open.Remove(this);
            gameObject.SetActive(false);
            UpdateInteractable();
            if (wasTop && Top != null) Top.Refocus();
            else if (wasTop) Select(null);
        }

        public static void CloseAll()
        {
            for (int i = open.Count - 1; i >= 0; i--)
            {
                if (open[i] != null) open[i].gameObject.SetActive(false);
            }
            open.Clear();
        }

        private void OnDisable() => open.Remove(this);
        private void OnDestroy() => open.Remove(this);

        public void Restore() => Select(lastSelected != null && lastSelected.activeInHierarchy ? lastSelected : FirstSelected);

        /// <summary>The panel is the top one again (a pop-up over it closed).</summary>
        private void Refocus()
        {
            OpenedAt = Time.unscaledTime; // the press that closed the pop-up mustn't also act here
            Restore();
        }

        /// <summary>Keeps the selection inside the top panel. Called every frame by the overlay.</summary>
        public static void UpdateFocus()
        {
            open.RemoveAll(p => p == null);
            MenuPanel top = Top;
            EventSystem system = EventSystem.current;
            if (top == null || system == null) return;

            GameObject selected = system.currentSelectedGameObject;
            bool inside = selected != null && selected.activeInHierarchy && selected.transform.IsChildOf(top.transform);
            if (inside) top.lastSelected = selected;
            else if (top.FirstSelected != null || top.lastSelected != null) top.Restore();
        }

        /// <summary>
        /// Only the top panel's buttons are interactable, so keyboard/gamepad navigation (which picks the nearest
        /// button in a direction) can't leave a pop-up for a button of the panel underneath.
        /// </summary>
        private static void UpdateInteractable()
        {
            open.RemoveAll(p => p == null);
            for (int i = 0; i < open.Count; i++) open[i].Group.interactable = i == open.Count - 1;
        }

        private CanvasGroup group;
        private CanvasGroup Group
        {
            get
            {
                if (group == null && !TryGetComponent(out group)) group = gameObject.AddComponent<CanvasGroup>();
                return group;
            }
        }

        private static void Select(GameObject target)
        {
            if (EventSystem.current == null) return;
            EventSystem.current.SetSelectedGameObject(target != null && target.activeInHierarchy ? target : null);
        }
    }
}
