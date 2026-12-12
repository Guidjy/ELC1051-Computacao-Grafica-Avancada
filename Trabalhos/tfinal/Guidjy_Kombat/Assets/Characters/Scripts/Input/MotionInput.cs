using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Characters.InputHandling
{
    /// <summary>A recognised command, waiting in the buffer until it is consumed or expires.</summary>
    public readonly struct CommandMatch
    {
        public readonly CommandId Id;
        public readonly string PatternName;
        /// <summary>The button that triggered it (None for lever-only commands such as 66).</summary>
        public readonly Buttons Button;
        /// <summary>Relative lever direction on the trigger tick (useful for normals: 2 + B = 2B).</summary>
        public readonly byte RelDir;
        public readonly int Priority;
        /// <summary>Tick on which the command was detected (see <see cref="MotionInput.CurrentTick"/>).</summary>
        public readonly long Tick;

        public CommandMatch(CommandId id, string patternName, Buttons button, byte relDir, int priority, long tick)
        {
            Id = id;
            PatternName = patternName;
            Button = button;
            RelDir = relDir;
            Priority = priority;
            Tick = tick;
        }

        public override string ToString() => Button == Buttons.None ? PatternName : $"{PatternName} + {Button}";
    }

    /// <summary>
    /// Stores the input history and interprets it into commands (motions, dashes, normals).
    ///
    /// Flow: the fighter controller calls <see cref="Tick"/> once per FixedUpdate with the sampled frame
    /// (push), and later asks for commands with <see cref="TryConsume(CommandId, out CommandMatch)"/>
    /// when it is able to act (pull). Commands that are not consumed stay pending for
    /// <see cref="BufferTicks"/> ticks, which is the input buffer. <see cref="CommandDetected"/> fires for
    /// every detection and is meant for debug views and UI, not for gameplay.
    ///
    /// Recognition follows https://critpoints.net/2025/02/05/how-to-code-fighting-game-motion-inputs/ :
    /// when a trigger happens, each pattern's steps are searched backwards through the history, each
    /// within its own tick window. Patterns are checked in priority order and the first match wins.
    /// Directions are stored relative to the facing at the tick they were input, so a motion started
    /// before a cross-up keeps its meaning.
    /// </summary>
    [DisallowMultipleComponent]
    public class MotionInput : MonoBehaviour
    {
        [Tooltip("How many ticks of input history are kept (60 = one second).")]
        [SerializeField, Range(16, 240)] private int historyLength = 64;
        [Tooltip("How many ticks a detected command stays available to be consumed.")]
        [SerializeField, Range(0, 30)] private int bufferTicks = 6;
        [SerializeField] private bool logCommands = false;

        public event Action<CommandMatch> CommandDetected;

        private InputBuffer history;
        private List<MotionPattern> patterns;
        private readonly List<CommandMatch> pending = new(8);
        private long lastConsumedUpEntryTick = -1;

        public InputBuffer History => history;
        public IReadOnlyList<CommandMatch> Pending => pending;
        public long CurrentTick { get; private set; }
        public int BufferTicks => bufferTicks;
        public InputFrame Current => history.Count > 0 ? history[0] : InputFrame.Neutral;
        /// <summary>Current lever direction relative to facing (6 = forward).</summary>
        public byte CurrentRelDir => Current.relDir;

        public bool IsHeld(Buttons button) => (Current.held & button) != 0;

        private void Awake()
        {
            history = new InputBuffer(historyLength);
            SetPatterns(MotionLibrary.CreateDefault());
        }

        /// <summary>Replaces the command list (e.g. with a character-specific one).</summary>
        public void SetPatterns(IEnumerable<MotionPattern> newPatterns)
        {
            // OrderByDescending is stable, so equal priorities keep their declaration order.
            patterns = newPatterns.OrderByDescending(p => p.priority).ToList();
        }

        /// <summary>Pushes this tick's input and runs detection. Call exactly once per FixedUpdate.</summary>
        public void Tick(InputFrame frame, bool facingRight)
        {
            CurrentTick++;
            frame.relDir = Numpad.ToRelative(frame.dir, facingRight);
            history.Push(frame);

            for (int i = pending.Count - 1; i >= 0; i--)
            {
                if (CurrentTick - pending[i].Tick > bufferTicks) pending.RemoveAt(i);
            }

            if ((frame.pressed & Buttons.Dash) != 0)
            {
                Detect(TriggerKind.ButtonPress, Buttons.Dash);
            }

            Buttons attack = Strongest(frame.pressed & Buttons.Attacks);
            if (attack != Buttons.None)
            {
                Detect(TriggerKind.ButtonPress, attack);
            }

            if (history.Count > 1 && history[1].relDir != frame.relDir)
            {
                Detect(TriggerKind.DirectionEntered, Buttons.None);
            }
        }

        /// <summary>Takes the best pending command with this id. Other pending entries with the same id are dropped too.</summary>
        public bool TryConsume(CommandId id, out CommandMatch match) => TryConsume(m => m.Id == id, out match);

        /// <summary>
        /// Takes the highest-priority (then newest) pending command accepted by the filter.
        /// Other pending entries with the same id are dropped, so one input can't be used twice
        /// (e.g. pressing Dash and finishing 66 on the same tick gives one dash).
        /// </summary>
        public bool TryConsume(Predicate<CommandMatch> filter, out CommandMatch match)
        {
            int best = -1;
            for (int i = 0; i < pending.Count; i++)
            {
                if (!filter(pending[i])) continue;
                if (best < 0 ||
                    pending[i].Priority > pending[best].Priority ||
                    (pending[i].Priority == pending[best].Priority && pending[i].Tick > pending[best].Tick))
                {
                    best = i;
                }
            }

            if (best < 0)
            {
                match = default;
                return false;
            }

            match = pending[best];
            CommandId id = match.Id;
            pending.RemoveAll(m => m.Id == id);
            return true;
        }

        public void ClearPending() => pending.Clear();

        /// <summary>
        /// Drops every pending command made by the button press in <paramref name="match"/> (e.g. the plain
        /// normal that was detected alongside a 236 motion), so one press can't start two attacks.
        /// </summary>
        public void ConsumePress(CommandMatch match)
        {
            pending.RemoveAll(m => m.Tick == match.Tick && m.Button == match.Button);
        }

        /// <summary>
        /// True if the lever entered an up direction (7/8/9) within the last <paramref name="withinTicks"/>
        /// ticks and that entry hasn't been consumed yet. Used for buffered jumps and double jumps.
        /// </summary>
        public bool TryConsumeUpEntered(int withinTicks)
        {
            int last = Mathf.Min(withinTicks, history.Count - 1);
            for (int age = 0; age <= last; age++)
            {
                if (CurrentTick - age <= lastConsumedUpEntryTick) break;

                bool upNow = Numpad.In(Numpad.Up, history[age].relDir);
                bool upBefore = age + 1 < history.Count && Numpad.In(Numpad.Up, history[age + 1].relDir);
                if (upNow && !upBefore)
                {
                    lastConsumedUpEntryTick = CurrentTick;
                    return true;
                }
            }
            return false;
        }

        /// <summary>Marks every up entry so far as used (call when a jump starts from a held up).</summary>
        public void ConsumeUpEntries() => lastConsumedUpEntryTick = CurrentTick;

        private void Detect(TriggerKind trigger, Buttons button)
        {
            foreach (MotionPattern pattern in patterns)
            {
                if (pattern.trigger != trigger) continue;
                if (trigger == TriggerKind.ButtonPress && (pattern.buttons & button) == 0) continue;
                if (!Matches(pattern)) continue;

                CommandMatch match = new(pattern.id, pattern.name, button, CurrentRelDir, pattern.priority, CurrentTick);
                pending.Add(match);
                if (logCommands) Debug.Log($"[{name}] {match} @ {CurrentTick}", this);
                CommandDetected?.Invoke(match);
                return;  // highest priority match only
            }
        }

        /// <summary>
        /// Backward scan: the newest step is searched first, starting at the trigger tick (age 0), then
        /// each older step is searched from the tick after the previous match, within the step's window.
        /// </summary>
        private bool Matches(MotionPattern pattern)
        {
            int age = 0;
            ushort newerMask = 0;
            for (int i = pattern.steps.Count - 1; i >= 0; i--)
            {
                MotionStep step = pattern.steps[i];
                int limit = Mathf.Min(age + step.window, history.Count - 1);
                bool found = false;
                for (int a = age; a <= limit; a++)
                {
                    byte dir = history[a].relDir;
                    if (Numpad.In(step.mask, dir))
                    {
                        age = a + 1;  // the next (older) step can't reuse this tick
                        found = true;
                        break;
                    }
                    // Contiguous steps fail on any direction that belongs to neither this step nor the newer one.
                    if (step.contiguous && !Numpad.In(newerMask, dir)) return false;
                }
                if (!found) return false;
                newerMask = step.mask;
            }
            return true;
        }

        private static Buttons Strongest(Buttons pressed)
        {
            if ((pressed & Buttons.Heavy) != 0) return Buttons.Heavy;
            if ((pressed & Buttons.Medium) != 0) return Buttons.Medium;
            if ((pressed & Buttons.Light) != 0) return Buttons.Light;
            return Buttons.None;
        }
    }
}
