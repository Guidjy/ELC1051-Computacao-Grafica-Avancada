using Characters.InputHandling;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Menus
{
    /// <summary>
    /// In-fight pause menu: Resume, Settings, Character Select and Main Menu (the last two ask first).
    /// Opened by <see cref="PauseController"/>. Pausing sets <c>Time.timeScale</c> to 0, which stops
    /// FixedUpdate, so input is switched to dynamic update while paused.
    /// </summary>
    public class PauseMenu : MonoBehaviour
    {
        private MenuPanel panel;
        private TextMeshProUGUI subtitle;
        private GameObject box;

        public bool IsPaused { get; private set; }

        public static PauseMenu Create(Transform parent)
        {
            RectTransform root = MenuUI.Stretch(MenuUI.Rect("PauseMenu", parent));
            Image scrim = root.gameObject.AddComponent<Image>();
            scrim.color = MenuStyle.Scrim;
            var menu = root.gameObject.AddComponent<PauseMenu>();
            menu.panel = root.gameObject.AddComponent<MenuPanel>();

            Image box = MenuUI.Panel("Box", root);
            MenuUI.Place(box.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(640, 540), Vector2.zero);
            menu.box = box.gameObject;

            TextMeshProUGUI title = MenuUI.Text("Title", box.transform, "PAUSE", 64, MenuStyle.LampWhite,
                TextAlignmentOptions.Center, FontStyles.Bold);
            title.characterSpacing = 12;
            MenuUI.Place(title.rectTransform, new Vector2(0.5f, 1), new Vector2(600, 90), new Vector2(0, -40));

            menu.subtitle = MenuUI.Text("Subtitle", box.transform, "", 26, MenuStyle.LightBlue, TextAlignmentOptions.Center);
            MenuUI.Place(menu.subtitle.rectTransform, new Vector2(0.5f, 1), new Vector2(600, 40), new Vector2(0, -125));

            RectTransform list = MenuUI.Rect("Options", box.transform);
            MenuUI.Place(list, new Vector2(0.5f, 1), new Vector2(480, 4 * 74), new Vector2(0, -190));
            var layout = list.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 6;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = layout.childForceExpandHeight = true;

            MenuButton resume = MenuUI.Button("Resume", list, "RESUME", menu.Resume, 40);
            MenuUI.Button("Settings", list, "SETTINGS", () => MenuOverlay.Instance.Settings.Open(), 40);
            MenuUI.Button("CharacterSelect", list, "CHARACTER SELECT", () =>
                MenuOverlay.Instance.Ask("Return to character select?", SceneFlow.ToCharacterSelect), 40);
            MenuUI.Button("MainMenu", list, "MAIN MENU", () =>
                MenuOverlay.Instance.Ask("Quit to the main menu?", SceneFlow.ToMainMenu), 40);

            menu.panel.FirstSelected = resume.gameObject;
            menu.panel.OnCancel = menu.Resume;
            root.gameObject.SetActive(false);
            return menu;
        }

        /// <param name="slot">The player who paused (0 = P1), or -1.</param>
        public void Open(int slot)
        {
            if (IsPaused) return;
            IsPaused = true;
            Time.timeScale = 0f;
            AudioListener.pause = true; // fighter sounds; the stage music ignores it
            InputUpdateMode.SetMenu(true);
            subtitle.text = slot >= 0 ? $"Paused by P{slot + 1}" : "";
            transform.SetAsFirstSibling(); // below Settings and dialogs
            panel.Open();
        }

        public void Resume()
        {
            if (!IsPaused) return;
            IsPaused = false;
            if (panel.IsOpen) panel.Close();
            Time.timeScale = 1f;
            AudioListener.pause = false;
            InputUpdateMode.SetMenu(false);
        }

        /// <summary>Leaves the pause state without touching input mode (the next scene sets its own).</summary>
        public void CloseImmediate()
        {
            IsPaused = false;
            Time.timeScale = 1f;
            AudioListener.pause = false;
            if (panel.IsOpen) panel.Close();
            gameObject.SetActive(false);
        }

        private void Update()
        {
            // The Pause button also resumes, but only from the pause menu itself (not from Settings or a dialog).
            if (!IsPaused) return;
            // Settings is drawn over the pause screen; hide the pause box so it doesn't show through.
            box.SetActive(!MenuOverlay.Instance.Settings.IsOpen);
            if (MenuPanel.Top != panel || panel.JustOpened) return;
            if (PauseController.AnyPausePressed()) Resume();
        }
    }
}
