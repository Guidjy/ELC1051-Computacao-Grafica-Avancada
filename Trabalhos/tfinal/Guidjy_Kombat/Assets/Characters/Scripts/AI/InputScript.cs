using System.Collections.Generic;
using Characters.InputHandling;

namespace Characters.AI
{
    /// <summary>
    /// The CPU's output stage: a short list of lever/button steps played one tick at a time, in directions
    /// relative to facing (6 = forward). <see cref="CpuController"/> turns each tick into an absolute
    /// <see cref="InputFrame"/>, so scripts go through motion detection and the input buffer like a pad's input.
    /// </summary>
    public sealed class InputScript
    {
        private struct Step
        {
            public byte dir;
            public Buttons buttons;
            public int ticks;
        }

        private readonly List<Step> steps = new(12);
        private int index;
        private int tickInStep;

        public bool Playing => index < steps.Count;

        public int TotalTicks
        {
            get
            {
                int total = 0;
                foreach (Step s in steps) total += s.ticks;
                return total;
            }
        }

        public void Clear()
        {
            steps.Clear();
            index = 0;
            tickInStep = 0;
        }

        /// <summary>Appends a step: hold <paramref name="relDir"/> (and <paramref name="buttons"/>) for some ticks.</summary>
        public InputScript Hold(byte relDir, int ticks, Buttons buttons = Buttons.None)
        {
            if (ticks > 0) steps.Add(new Step { dir = relDir, buttons = buttons, ticks = ticks });
            return this;
        }

        /// <summary>This tick's step, then advances. Returns false when the script is over.</summary>
        public bool Next(out byte relDir, out Buttons held)
        {
            if (!Playing)
            {
                relDir = Numpad.Neutral;
                held = Buttons.None;
                return false;
            }

            Step s = steps[index];
            relDir = s.dir;
            held = s.buttons;
            if (++tickInStep >= s.ticks)
            {
                index++;
                tickInStep = 0;
            }
            return true;
        }

        /// <summary>
        /// Appends a move written in numpad notation: "5C", "2A", "j.B", "236B", "623C", "41236C", "22A".
        /// One digit is a normal (direction + button); several digits are a motion, each direction held 2 ticks
        /// with the button pressed on the last one. A repeated direction (22) gets a neutral tick in between.
        /// Every press is preceded by a tick without buttons, so the same button pressed twice in a row is
        /// two separate presses.
        /// </summary>
        public InputScript Notation(string notation)
        {
            if (!TryParse(notation, out string digits, out Buttons button)) return this;

            if (digits.Length == 1)
            {
                byte dir = (byte)(digits[0] - '0');
                return Hold(dir, 1).Hold(dir, 2, button);
            }

            for (int i = 0; i < digits.Length; i++)
            {
                byte dir = (byte)(digits[i] - '0');
                if (i > 0 && digits[i] == digits[i - 1]) Hold(Numpad.Neutral, 2);
                bool last = i == digits.Length - 1;
                Hold(dir, 2, last ? button : Buttons.None);
            }
            return this;
        }

        /// <summary>Splits "j.236B" into the lever digits ("236") and the button. "j." and the stance are ignored.</summary>
        public static bool TryParse(string notation, out string digits, out Buttons button)
        {
            digits = "";
            button = Buttons.None;
            if (string.IsNullOrEmpty(notation)) return false;

            string s = notation.StartsWith("j.") ? notation.Substring(2) : notation;
            int i = 0;
            while (i < s.Length && char.IsDigit(s[i])) i++;
            digits = i == 0 ? "5" : s.Substring(0, i);
            if (i >= s.Length) return false;

            button = s[i] switch
            {
                'A' => Buttons.Light,
                'B' => Buttons.Medium,
                'C' => Buttons.Heavy,
                'D' => Buttons.Dash,
                _ => Buttons.None,
            };
            foreach (char c in digits)
            {
                if (c < '1' || c > '9') return false;
            }
            return button != Buttons.None;
        }
    }
}
