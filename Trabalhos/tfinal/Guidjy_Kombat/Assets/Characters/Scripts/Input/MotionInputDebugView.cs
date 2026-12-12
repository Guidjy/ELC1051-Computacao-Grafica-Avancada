using System.Text;
using UnityEngine;

namespace Characters.InputHandling
{
    /// <summary>
    /// Training-mode style input display: recent lever directions (relative numpad notation) with how
    /// many ticks each was held, the buttons held, and the last detected commands.
    /// P1 is drawn on the left of the screen, P2 on the right. Debug only; disable for release.
    /// </summary>
    [RequireComponent(typeof(MotionInput))]
    public class MotionInputDebugView : MonoBehaviour
    {
        [SerializeField, Range(4, 30)] private int maxRows = 16;
        [SerializeField, Range(1, 8)] private int commandRows = 4;
        [SerializeField] private int fontSize = 14;

        private MotionInput motion;
        private FighterInput fighterInput;
        private readonly string[] recentCommands = new string[8];
        private int commandCount;
        private readonly StringBuilder text = new();
        private GUIStyle style;

        private void Awake()
        {
            motion = GetComponent<MotionInput>();
            fighterInput = GetComponent<FighterInput>();
        }

        private void OnEnable() => motion.CommandDetected += OnCommand;
        private void OnDisable() => motion.CommandDetected -= OnCommand;

        private void OnCommand(CommandMatch match)
        {
            for (int i = recentCommands.Length - 1; i > 0; i--) recentCommands[i] = recentCommands[i - 1];
            string dir = match.Id == CommandId.Normal ? $"{match.RelDir}" : match.PatternName;
            recentCommands[0] = match.Button == Buttons.None ? dir : $"{dir}{ButtonLetters(match.Button)}";
            if (match.Id != CommandId.Normal) recentCommands[0] += $"  ({match.Id})";
            commandCount = Mathf.Min(commandCount + 1, recentCommands.Length);
        }

        private void OnGUI()
        {
            if (Time.timeScale == 0f) return; // paused: OnGUI would draw over the pause menu and settings
            style ??= new GUIStyle(GUI.skin.label) { fontSize = fontSize, richText = false };

            text.Clear();
            int slot = fighterInput != null ? fighterInput.SlotIndex : -1;
            text.Append(slot >= 0 ? $"P{slot + 1}" : name);
            if (fighterInput != null)
            {
                text.Append(fighterInput.IsCpu ? "  (CPU)"
                    : fighterInput.IsBound ? $"  [{fighterInput.ControlScheme}]"
                    : Menus.GameSession.HasSession ? "  (dummy)" : "  (press a button to join, F4: CPU)");
            }
            text.Append('\n');

            for (int i = 0; i < Mathf.Min(commandRows, commandCount); i++)
            {
                text.Append("> ").Append(recentCommands[i]).Append('\n');
            }
            text.Append("----------\n");

            AppendHistory();

            const float width = 260f;
            float x = slot == 1 ? Screen.width - width - 10f : 10f;
            GUI.Label(new Rect(x, 70f, width, Screen.height - 80f), text.ToString(), style);
        }

        /// <summary>Groups the history into runs of identical (direction, held buttons), newest first.</summary>
        private void AppendHistory()
        {
            InputBuffer history = motion.History;
            if (history == null || history.Count == 0) return;

            int rows = 0;
            int age = 0;
            while (age < history.Count && rows < maxRows)
            {
                InputFrame frame = history[age];
                int length = 1;
                while (age + length < history.Count &&
                       history[age + length].relDir == frame.relDir &&
                       history[age + length].held == frame.held &&
                       history[age + length - 1].pressed == Buttons.None)
                {
                    length++;
                }

                text.Append(frame.relDir).Append(' ').Append(ButtonLetters(frame.held).PadRight(5))
                    .Append(length).Append('\n');
                age += length;
                rows++;
            }
        }

        private static string ButtonLetters(Buttons buttons)
        {
            if (buttons == Buttons.None) return "";
            StringBuilder sb = new(4);
            if ((buttons & Buttons.Light) != 0) sb.Append('L');
            if ((buttons & Buttons.Medium) != 0) sb.Append('M');
            if ((buttons & Buttons.Heavy) != 0) sb.Append('H');
            if ((buttons & Buttons.Dash) != 0) sb.Append('D');
            return sb.ToString();
        }
    }
}
