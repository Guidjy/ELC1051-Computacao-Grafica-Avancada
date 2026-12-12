using Characters.Combat;
using Characters.InputHandling;
using UnityEngine;

namespace Menus
{
    /// <summary>
    /// Bootstrap of the Menus scene (the first scene of the build): builds the main menu and character select
    /// screens and loops the menu music. The music keeps playing between the two screens and stops when the
    /// fight scene loads, since this scene is unloaded.
    /// </summary>
    public class MenusRoot : MonoBehaviour
    {
        [SerializeField] private Sprite mainBackground;
        [SerializeField] private Sprite characterSelectBackground;
        [SerializeField] private AudioClip music;
        [SerializeField, Range(0f, 1f)] private float musicVolume = 0.7f;
        [Tooltip("The selectable character (only Aoko for now).")]
        [SerializeField] private CharacterData character;

        private MainMenuScreen mainMenu;
        private CharacterSelectScreen characterSelect;

        private void Awake()
        {
            Time.timeScale = 1f;
            AudioListener.pause = false;
            InputUpdateMode.SetMenu(true);
            MenuOverlay.Instance.CloseAll();

            Canvas canvas = MenuUI.Canvas("MenusCanvas", 0, transform);
            mainMenu = MainMenuScreen.Create(canvas.transform, mainBackground, this);
            characterSelect = CharacterSelectScreen.Create(canvas.transform, characterSelectBackground, character, this);

            if (music != null)
            {
                var source = gameObject.AddComponent<AudioSource>();
                source.clip = music;
                source.loop = true;
                source.volume = musicVolume;
                source.spatialBlend = 0f;
                source.playOnAwake = false;
                source.Play();
            }
        }

        private void Start()
        {
            if (SceneFlow.StartScreen == SceneFlow.MenuScreen.CharacterSelect) ShowCharacterSelect(GameSession.Mode);
            else ShowMainMenu();
        }

        public void ShowMainMenu()
        {
            characterSelect.Hide();
            mainMenu.Show();
        }

        public void ShowCharacterSelect(GameMode mode)
        {
            GameSession.Mode = mode;
            mainMenu.Hide();
            characterSelect.Show(mode);
        }
    }
}
