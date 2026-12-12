using System;

namespace Characters.InputHandling
{
    [Flags]
    public enum Buttons : byte
    {
        None = 0,
        Light = 1 << 0,
        Medium = 1 << 1,
        Heavy = 1 << 2,
        Dash = 1 << 3,

        Attacks = Light | Medium | Heavy,
    }

    /// <summary>The state of one fighter's controls during one fixed tick.</summary>
    public struct InputFrame
    {
        /// <summary>Absolute (screen space) numpad direction.</summary>
        public byte dir;
        /// <summary>Direction relative to the fighter's facing (6 = forward). Filled in by <see cref="MotionInput"/>.</summary>
        public byte relDir;
        public Buttons held;
        public Buttons pressed;
        public Buttons released;

        public static InputFrame Neutral => new InputFrame { dir = Numpad.Neutral, relDir = Numpad.Neutral };
    }
}
