using Characters.Combat;
using Characters.InputHandling;
using UnityEngine;

namespace Characters.AI
{
    /// <summary>
    /// Shows the CPU's FSM state, ticks in it and the last transition with its reason, at the bottom of the
    /// screen on the CPU's side. Shown with the debug HUD (F2, see <see cref="BoxDebugView"/>).
    /// </summary>
    [RequireComponent(typeof(CpuController))]
    public class CpuDebugView : MonoBehaviour
    {
        [SerializeField] private int fontSize = 14;

        private CpuController cpu;
        private FighterInput fighterInput;
        private BoxDebugView hud;
        private GUIStyle style;

        private void Awake()
        {
            cpu = GetComponent<CpuController>();
            fighterInput = GetComponent<FighterInput>();
        }

        private void OnGUI()
        {
            if (Time.timeScale == 0f) return;
            if (hud == null && CombatSystem.Instance != null) hud = CombatSystem.Instance.GetComponent<BoxDebugView>();
            if (hud == null || !hud.ShowHud) return;

            style ??= new GUIStyle(GUI.skin.label) { fontSize = fontSize, richText = false };
            string text = $"CPU ({cpu.Difficulty}): {cpu.State}  [{cpu.StateTicks}]\n{cpu.LastTransition}";

            const float width = 420f;
            bool right = fighterInput != null && fighterInput.SlotIndex == 1;
            float x = right ? Screen.width - width - 10f : 10f;
            GUI.Label(new Rect(x, Screen.height - 60f, width, 50f), text, style);
        }
    }
}
