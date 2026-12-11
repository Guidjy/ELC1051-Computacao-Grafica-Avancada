using System;
using System.Collections.Generic;

namespace Characters.InputHandling
{
    public enum CommandId
    {
        None,
        DashForward,
        DashBack,
        QuarterCircleForward,   // 236
        QuarterCircleBack,      // 214
        DragonPunch,            // 623
        ReverseDragonPunch,     // 421
        HalfCircleForward,      // 41236
        HalfCircleBack,         // 63214
        DownDown,               // 22
        Normal,                 // plain button press; the direction is in CommandMatch.RelDir
    }

    public enum TriggerKind
    {
        /// <summary>Checked on the tick one of <see cref="MotionPattern.Buttons"/> is pressed.</summary>
        ButtonPress,
        /// <summary>Checked on the tick the lever enters a new direction (e.g. the second 6 of 66).</summary>
        DirectionEntered,
    }

    /// <summary>
    /// One checkpoint of a motion. Any direction in <see cref="mask"/> satisfies it.
    /// <see cref="window"/> is how many ticks this step may come before the next (newer) step,
    /// or before the trigger for the last step. Directions between checkpoints are ignored.
    /// </summary>
    [Serializable]
    public struct MotionStep
    {
        public ushort mask;
        public int window;
        /// <summary>
        /// If true, every tick between this step and the next (newer) one must be in this step's mask or
        /// the newer step's mask; any other direction breaks the motion. Used for double-taps, so that
        /// 6 2 3 6 is not read as 66.
        /// </summary>
        public bool contiguous;

        public MotionStep(ushort mask, int window, bool contiguous = false)
        {
            this.mask = mask;
            this.window = window;
            this.contiguous = contiguous;
        }
    }

    /// <summary>
    /// A motion command definition. Steps are stored oldest to newest (e.g. 2, 3, 6 for 236) in
    /// directions relative to facing, and matched backwards from the trigger by <see cref="MotionInput"/>.
    /// </summary>
    [Serializable]
    public class MotionPattern
    {
        public string name;
        public CommandId id;
        public TriggerKind trigger;
        public Buttons buttons;
        /// <summary>Higher priority wins when several patterns match the same trigger (e.g. 623 over 236).</summary>
        public int priority;
        public List<MotionStep> steps = new();

        public static MotionPattern OnButton(string name, CommandId id, int priority, Buttons buttons) =>
            new() { name = name, id = id, priority = priority, trigger = TriggerKind.ButtonPress, buttons = buttons };

        public static MotionPattern OnDirectionEntered(string name, CommandId id, int priority) =>
            new() { name = name, id = id, priority = priority, trigger = TriggerKind.DirectionEntered };

        /// <summary>Appends the next (newer) step. Chain calls from the oldest direction to the newest.</summary>
        public MotionPattern Then(ushort mask, int window, bool contiguous = false)
        {
            steps.Add(new MotionStep(mask, window, contiguous));
            return this;
        }

        public MotionPattern Then(int dir, int window, bool contiguous = false) =>
            Then((ushort)(1 << dir), window, contiguous);

        /// <summary>Returns a horizontally mirrored copy (236 -> 214, 623 -> 421, 66 -> 44).</summary>
        public MotionPattern Mirrored(string mirroredName, CommandId mirroredId)
        {
            MotionPattern copy = new()
            {
                name = mirroredName,
                id = mirroredId,
                trigger = trigger,
                buttons = buttons,
                priority = priority,
            };
            foreach (MotionStep step in steps)
            {
                copy.steps.Add(new MotionStep(Numpad.MirrorMask(step.mask), step.window, step.contiguous));
            }
            return copy;
        }
    }
}
