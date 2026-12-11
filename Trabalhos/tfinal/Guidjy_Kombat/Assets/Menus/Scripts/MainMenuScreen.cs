using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Menus
{
    /// <summary>Title screen: Play, Training, Settings, Exit.</summary>
    public class MainMenuScreen : MonoBehaviour
    {
        private MenuPanel panel;

        public static MainMenuScreen Create(Transform parent, Sprite background, MenusRoot root)
        {
            RectTransform rt = MenuUI.Stretch(MenuUI.Rect("MainMenu", parent));
            var screen = rt.gameObject.AddComponent<MainMenuScreen>();
            screen.panel = rt.gameObject.AddComponent<MenuPanel>();

            Image bg = MenuUI.Background(rt, background);
            bg.color = background != null ? Color.white : MenuStyle.DeepNavy;

            // A navy fade from the left edge, so the title and the options read well over the picture.
            Image fade = MenuUI.Image("LeftFade", rt, MenuStyle.DeepNavy.WithAlpha(0.92f), MenuStyle.HorizontalFade);
            fade.rectTransform.anchorMin = Vector2.zero;
            fade.rectTransform.anchorMax = new Vector2(0, 1);
            fade.rectTransform.pivot = new Vector2(0, 0.5f);
            fade.rectTransform.sizeDelta = new Vector2(980, 0);
            fade.rectTransform.anchoredPosition = Vector2.zero;

            Image bottomFade = MenuUI.Image("BottomFade", rt, MenuStyle.DeepNavy.WithAlpha(0.7f), MenuStyle.VerticalFade);
            bottomFade.rectTransform.anchorMin = Vector2.zero;
            bottomFade.rectTransform.anchorMax = new Vector2(1, 0);
            bottomFade.rectTransform.pivot = new Vector2(0.5f, 0);
            bottomFade.rectTransform.sizeDelta = new Vector2(0, 200);
            bottomFade.rectTransform.anchoredPosition = Vector2.zero;

            TextMeshProUGUI title = MenuUI.Text("Title", rt, "GUIDJY KOMBAT", 104, Color.white, TextAlignmentOptions.Left,
                FontStyles.Bold);
            title.characterSpacing = 6;
            title.enableVertexGradient = true;
            title.colorGradient = new VertexGradient(Color.white, Color.white, MenuStyle.LightBlue, MenuStyle.LightBlue);
            MenuUI.Place(title.rectTransform, new Vector2(0, 1), new Vector2(1100, 130), new Vector2(110, -150));

            Image rule = MenuUI.Image("Rule", rt, MenuStyle.Yellow);
            MenuUI.Place(rule.rectTransform, new Vector2(0, 1), new Vector2(460, 5), new Vector2(114, -292));

            TextMeshProUGUI subtitle = MenuUI.Text("Subtitle", rt, "A  2.5D  FIGHTING  GAME", 28, MenuStyle.LightBlue);
            subtitle.characterSpacing = 8;
            MenuUI.Place(subtitle.rectTransform, new Vector2(0, 1), new Vector2(800, 40), new Vector2(114, -312));

            RectTransform list = MenuUI.Rect("Options", rt);
            MenuUI.Place(list, new Vector2(0, 1), new Vector2(520, 4 * 84), new Vector2(90, -470));
            var layout = list.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 12;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = layout.childForceExpandHeight = true;

            MenuButton play = MenuUI.Button("Play", list, "PLAY", () => root.ShowCharacterSelect(GameMode.Versus), 50);
            MenuUI.Button("Training", list, "TRAINING", () => root.ShowCharacterSelect(GameMode.Training), 50);
            MenuUI.Button("Settings", list, "SETTINGS", () => MenuOverlay.Instance.Settings.Open(), 50);
            MenuUI.Button("Exit", list, "EXIT", () => MenuOverlay.Instance.Ask("Exit the game?", SceneFlow.Quit), 50);

            TextMeshProUGUI hint = MenuUI.Text("Hint", rt,
                "<color=#F2C14E>Move</color>  Arrows / WASD / Stick     <color=#F2C14E>Confirm</color>  Enter / J / A     <color=#F2C14E>Back</color>  Esc / K / B",
                24, MenuStyle.LampWhite);
            MenuUI.Place(hint.rectTransform, new Vector2(0, 0), new Vector2(1400, 40), new Vector2(114, 50));

            screen.panel.FirstSelected = play.gameObject;
            screen.panel.OnCancel = () => MenuOverlay.Instance.Ask("Exit the game?", SceneFlow.Quit);
            rt.gameObject.SetActive(false);
            return screen;
        }

        public void Show() => panel.Open();

        public void Hide()
        {
            if (panel.IsOpen) panel.Close();
            gameObject.SetActive(false);
        }
    }
}
