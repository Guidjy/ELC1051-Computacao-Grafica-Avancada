using Characters.InputHandling;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Menus
{
    /// <summary>
    /// Shown when a match ends: the winner, the round score, and Rematch / Character Select / Main Menu.
    /// The match is already over, so none of the options ask for confirmation.
    /// </summary>
    public class MatchResults : MonoBehaviour
    {
        private MenuPanel panel;
        private TextMeshProUGUI title;
        private TextMeshProUGUI score;

        public bool IsOpen => panel != null && panel.IsOpen;

        public static MatchResults Create(Transform parent)
        {
            RectTransform root = MenuUI.Stretch(MenuUI.Rect("MatchResults", parent));
            Image scrim = root.gameObject.AddComponent<Image>();
            scrim.color = MenuStyle.Scrim.WithAlpha(0.55f);
            var results = root.gameObject.AddComponent<MatchResults>();
            results.panel = root.gameObject.AddComponent<MenuPanel>();

            Image box = MenuUI.Panel("Box", root);
            MenuUI.Place(box.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(700, 560), Vector2.zero);

            results.title = MenuUI.Text("Title", box.transform, "", 72, MenuStyle.Yellow,
                TextAlignmentOptions.Center, FontStyles.Bold);
            results.title.characterSpacing = 10;
            MenuUI.Place(results.title.rectTransform, new Vector2(0.5f, 1), new Vector2(660, 100), new Vector2(0, -36));

            results.score = MenuUI.Text("Score", box.transform, "", 30, MenuStyle.LightBlue, TextAlignmentOptions.Center);
            MenuUI.Place(results.score.rectTransform, new Vector2(0.5f, 1), new Vector2(660, 44), new Vector2(0, -132));

            RectTransform list = MenuUI.Rect("Options", box.transform);
            MenuUI.Place(list, new Vector2(0.5f, 1), new Vector2(500, 3 * 80), new Vector2(0, -220));
            var layout = list.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 8;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = layout.childForceExpandHeight = true;

            MenuButton rematch = MenuUI.Button("Rematch", list, "REMATCH", SceneFlow.Rematch, 40);
            MenuUI.Button("CharacterSelect", list, "CHARACTER SELECT", SceneFlow.ToCharacterSelect, 40);
            MenuUI.Button("MainMenu", list, "MAIN MENU", SceneFlow.ToMainMenu, 40);

            results.panel.FirstSelected = rematch.gameObject;
            root.gameObject.SetActive(false);
            return results;
        }

        public void Open(string winner, string scoreLine)
        {
            title.text = winner;
            score.text = scoreLine;
            InputUpdateMode.SetMenu(true); // menus read input in Update
            transform.SetAsFirstSibling(); // below Settings and dialogs
            panel.Open();
        }

        public void CloseImmediate()
        {
            if (panel.IsOpen) panel.Close();
            gameObject.SetActive(false);
        }
    }
}
