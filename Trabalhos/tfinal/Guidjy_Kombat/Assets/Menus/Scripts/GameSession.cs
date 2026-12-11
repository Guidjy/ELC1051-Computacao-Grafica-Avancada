using UnityEngine.InputSystem;

namespace Menus
{
    public enum GameMode
    {
        Versus,
        /// <summary>Training rules are still to be defined; for now it plays like Versus (refilling health, no rounds).</summary>
        Training,
    }

    /// <summary>One player slot as chosen on the character select screen.</summary>
    public class PlayerSlot
    {
        /// <summary>A human joined this slot (with <see cref="device"/> and <see cref="scheme"/>).</summary>
        public bool human;
        public InputDevice device;
        public string scheme;
        public int palette;

        public void Clear()
        {
            human = false;
            device = null;
            scheme = null;
            palette = 0;
        }
    }

    /// <summary>
    /// What the menus hand to the fight scene: the mode and, per slot, who plays it and with which palette.
    /// A slot that isn't human is the CPU (for now, a standing dummy). Players can't join during the fight;
    /// joining happens again on the character select screen.
    /// </summary>
    public static class GameSession
    {
        /// <summary>False when the fight scene was opened directly (Editor testing): it then uses press-to-join.</summary>
        public static bool HasSession { get; private set; }
        public static GameMode Mode { get; set; } = GameMode.Versus;
        public static readonly PlayerSlot[] Slots = { new(), new() };

        public static void Begin() => HasSession = true;

        // Static state survives entering Play mode when domain reload is off; start every run clean.
        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnPlay()
        {
            Clear();
            Mode = GameMode.Versus;
        }

        public static void Clear()
        {
            HasSession = false;
            foreach (PlayerSlot slot in Slots) slot.Clear();
        }
    }
}
