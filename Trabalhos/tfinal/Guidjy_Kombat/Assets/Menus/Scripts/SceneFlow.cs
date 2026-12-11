using UnityEngine;
using UnityEngine.SceneManagement;

namespace Menus
{
    /// <summary>Moves between the menus scene and the fight scene.</summary>
    public static class SceneFlow
    {
        public const string MenusScene = "Menus";
        public const string FightScene = "TohnoMansion";

        public enum MenuScreen
        {
            Main,
            CharacterSelect,
        }

        /// <summary>The screen the menus scene opens on.</summary>
        public static MenuScreen StartScreen { get; private set; } = MenuScreen.Main;

        public static void ToMainMenu()
        {
            GameSession.Clear();
            StartScreen = MenuScreen.Main;
            Load(MenusScene);
        }

        /// <summary>Back to character select, keeping the mode (Versus / Training). Players join again there.</summary>
        public static void ToCharacterSelect()
        {
            GameSession.Clear();
            StartScreen = MenuScreen.CharacterSelect;
            Load(MenusScene);
        }

        /// <summary>Starts the fight with the slots and palettes stored in <see cref="GameSession"/>.</summary>
        public static void StartMatch()
        {
            GameSession.Begin();
            Load(FightScene);
        }

        /// <summary>Plays the same match again: same mode, players, devices and palettes.</summary>
        public static void Rematch() => Load(FightScene);

        public static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private static void Load(string scene)
        {
            MenuOverlay.Instance.CloseAll();
            Time.timeScale = 1f;
            SceneManager.LoadScene(scene);
        }
    }
}
