using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Menus
{
    /// <summary>
    /// The Settings pop-up: a large fixed, slightly see-through window over whatever is on screen (main menu or
    /// a paused fight). It has a tab bar; for now the only tab is Controls. To add a tab (e.g. Audio), build its
    /// content under <see cref="ContentArea"/> and register it with <see cref="AddTab"/>.
    /// </summary>
    public class SettingsWindow : MonoBehaviour
    {
        private class Tab
        {
            public MenuButton button;
            public GameObject content;
            public GameObject firstSelected;
        }

        private readonly List<Tab> tabs = new();
        private MenuPanel panel;
        private RectTransform tabBar;
        private ControlsTab controls;

        public RectTransform ContentArea { get; private set; }
        public bool IsOpen => panel != null && panel.IsOpen;
        public bool IsRebinding => controls != null && controls.IsRebinding;

        public static SettingsWindow Create(Transform parent)
        {
            RectTransform root = MenuUI.Stretch(MenuUI.Rect("Settings", parent));
            Image scrim = root.gameObject.AddComponent<Image>();
            scrim.color = MenuStyle.Scrim;
            var window = root.gameObject.AddComponent<SettingsWindow>();
            window.panel = root.gameObject.AddComponent<MenuPanel>();
            window.panel.OnCancel = window.Close;

            Image box = MenuUI.Panel("Window", root);
            MenuUI.Place(box.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(1500, 880), Vector2.zero);

            TextMeshProUGUI title = MenuUI.Text("Title", box.transform, "SETTINGS", 56, MenuStyle.LampWhite,
                TextAlignmentOptions.Left, FontStyles.Bold);
            title.characterSpacing = 10;
            MenuUI.Place(title.rectTransform, new Vector2(0, 1), new Vector2(700, 80), new Vector2(60, -28));

            TextMeshProUGUI hint = MenuUI.Text("Hint", box.transform, "Esc / K / B  —  Close", 24, MenuStyle.DimText,
                TextAlignmentOptions.Right);
            MenuUI.Place(hint.rectTransform, new Vector2(1, 1), new Vector2(600, 80), new Vector2(-60, -28));

            window.tabBar = MenuUI.Rect("Tabs", box.transform);
            window.tabBar.anchorMin = new Vector2(0, 1);
            window.tabBar.anchorMax = new Vector2(1, 1);
            window.tabBar.pivot = new Vector2(0.5f, 1);
            window.tabBar.sizeDelta = new Vector2(-120, 60);
            window.tabBar.anchoredPosition = new Vector2(0, -112);
            var tabLayout = window.tabBar.gameObject.AddComponent<HorizontalLayoutGroup>();
            tabLayout.spacing = 12;
            tabLayout.childControlWidth = tabLayout.childControlHeight = true;
            tabLayout.childForceExpandWidth = false;
            tabLayout.childForceExpandHeight = true;

            Image divider = MenuUI.Image("Divider", box.transform, MenuStyle.LightBlue.WithAlpha(0.3f));
            divider.rectTransform.anchorMin = new Vector2(0, 1);
            divider.rectTransform.anchorMax = new Vector2(1, 1);
            divider.rectTransform.pivot = new Vector2(0.5f, 1);
            divider.rectTransform.sizeDelta = new Vector2(-120, 2);
            divider.rectTransform.anchoredPosition = new Vector2(0, -180);

            window.ContentArea = MenuUI.Stretch(MenuUI.Rect("Content", box.transform), 60, 40, 60, 200);

            window.controls = ControlsTab.Create(window.ContentArea, window.Close);
            window.AddTab("CONTROLS", window.controls.gameObject, window.controls.FirstSelected);

            root.gameObject.SetActive(false);
            return window;
        }

        public void AddTab(string label, GameObject content, GameObject firstSelected)
        {
            var tab = new Tab { content = content, firstSelected = firstSelected };
            tab.button = MenuUI.Button(label, tabBar, label, () => ShowTab(tab), 32);
            var element = tab.button.gameObject.AddComponent<LayoutElement>();
            element.preferredWidth = 300;
            tabs.Add(tab);
            ShowTab(tabs[0]);
        }

        private void ShowTab(Tab shown)
        {
            foreach (Tab tab in tabs)
            {
                tab.content.SetActive(tab == shown);
                tab.button.Marked = tab == shown;
            }
            panel.FirstSelected = shown.firstSelected != null ? shown.firstSelected : shown.button.gameObject;
        }

        public void Open()
        {
            transform.SetAsLastSibling();
            controls.Refresh();
            panel.Open();
        }

        public void Close()
        {
            if (IsRebinding) return;
            panel.Close();
        }

        public void CloseImmediate()
        {
            controls.CancelRebind();
            if (panel.IsOpen) panel.Close();
            gameObject.SetActive(false);
        }
    }
}
