using Characters.InputHandling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Menus
{
    /// <summary>
    /// Watches the players' Pause buttons during a fight and opens the pause menu. Created automatically
    /// in every scene that has fighters. It reads input in FixedUpdate, where gameplay input is processed.
    /// </summary>
    public class PauseController : MonoBehaviour
    {
        private static FighterInput[] fighters = new FighterInput[0];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void HookSceneLoads()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (FindAnyObjectByType<PauseController>() != null) return;
            if (FindObjectsByType<FighterInput>().Length == 0) return;
            new GameObject(nameof(PauseController)).AddComponent<PauseController>();
        }

        private void Awake()
        {
            fighters = FindObjectsByType<FighterInput>();
            MenuOverlay overlay = MenuOverlay.Instance; // make sure the EventSystem and pop-ups exist
            overlay.CloseAll();
        }

        private void OnDestroy() => fighters = new FighterInput[0];

        private void FixedUpdate()
        {
            MenuOverlay overlay = MenuOverlay.Instance;
            PauseMenu pause = overlay.Pause;
            if (pause.IsPaused || overlay.Results.IsOpen) return; // no pausing once the match is over
            int slot = PausingSlot();
            if (slot != int.MinValue) pause.Open(slot);
        }

        /// <summary>True if anyone pressed Pause (for resuming from the pause menu).</summary>
        public static bool AnyPausePressed() => PausingSlot() != int.MinValue;

        /// <summary>
        /// The slot of a bound player who pressed Pause, -1 for an unbound press (Esc or Start while nobody
        /// has joined, when testing the fight scene directly), or int.MinValue for none.
        /// </summary>
        private static int PausingSlot()
        {
            bool anyBound = false;
            foreach (FighterInput fighter in fighters)
            {
                if (fighter == null || !fighter.IsBound) continue;
                anyBound = true;
                if (fighter.PausePressed) return fighter.SlotIndex;
            }
            if (anyBound) return int.MinValue;

            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) return -1;
            foreach (Gamepad pad in Gamepad.all)
            {
                if (pad.startButton.wasPressedThisFrame) return -1;
            }
            return int.MinValue;
        }
    }
}
