using UnityEngine;
using UnityEngine.InputSystem;

namespace Characters.InputHandling
{
    /// <summary>
    /// Reads one player's controls and turns them into an <see cref="InputFrame"/> once per fixed tick.
    /// The actions are bound at runtime by <see cref="PlayerJoinManager"/>, which gives every player
    /// its own copy of the actions asset, restricted to that player's device and control scheme.
    /// While unbound, the fighter receives neutral input (acts as a dummy), unless an <see cref="IInputSource"/>
    /// (the CPU) drives it.
    /// </summary>
    [DisallowMultipleComponent]
    public class FighterInput : MonoBehaviour
    {
        [Tooltip("Actions asset used as a template for this fighter's per-player copy. Falls back to the project-wide actions.")]
        [SerializeField] private InputActionAsset actionsAsset;
        [Tooltip("Stick dead zone used when converting the lever to one of the 8 directions.")]
        [SerializeField, Range(0.1f, 0.9f)] private float stickThreshold = 0.4f;

        private InputAction moveAction;
        private InputAction lightAction;
        private InputAction mediumAction;
        private InputAction heavyAction;
        private InputAction dashAction;
        private InputAction pauseAction;

        public InputActionAsset ActionsAsset => actionsAsset != null ? actionsAsset : InputSystem.actions;

        /// <summary>Player slot (0 = P1, 1 = P2) assigned by the join manager, or -1.</summary>
        public int SlotIndex { get; set; } = -1;
        public bool IsBound => moveAction != null;
        public string ControlScheme { get; private set; }
        public InputActionAsset BoundActions { get; private set; }

        /// <summary>
        /// When set, this source drives the fighter instead of the bound device (the CPU, see
        /// <see cref="Characters.AI.CpuController"/>). It goes through the same path as a pad: motion detection,
        /// the input buffer and cancel rules all apply.
        /// </summary>
        public IInputSource Source { get; set; }
        public bool IsCpu => Source != null;

        /// <summary>The Pause button went down this tick (read from FixedUpdate during play, or Update while paused).</summary>
        public bool PausePressed => pauseAction != null && pauseAction.WasPressedThisFrame();

        public void Bind(InputActionAsset playerActions, string controlScheme)
        {
            InputActionMap map = playerActions.FindActionMap("Player", throwIfNotFound: true);
            moveAction = map.FindAction("Move", throwIfNotFound: true);
            lightAction = map.FindAction("Light", throwIfNotFound: true);
            mediumAction = map.FindAction("Medium", throwIfNotFound: true);
            heavyAction = map.FindAction("Heavy", throwIfNotFound: true);
            dashAction = map.FindAction("Dash", throwIfNotFound: true);
            pauseAction = map.FindAction("Pause");
            map.Enable();

            BoundActions = playerActions;
            ControlScheme = controlScheme;
        }

        public void Unbind()
        {
            BoundActions?.FindActionMap("Player")?.Disable();
            BoundActions = null;
            ControlScheme = null;
            moveAction = lightAction = mediumAction = heavyAction = dashAction = pauseAction = null;
        }

        /// <summary>
        /// Samples the current state. Call once per FixedUpdate: the Input System is configured to
        /// process events in fixed update, so WasPressed/WasReleasedThisFrame are exact per tick.
        /// </summary>
        public InputFrame Sample()
        {
            if (Source != null) return Source.Sample();
            if (!IsBound) return InputFrame.Neutral;

            InputFrame frame = default;
            frame.dir = Numpad.FromVector(moveAction.ReadValue<Vector2>(), stickThreshold);
            frame.relDir = frame.dir;
            Read(lightAction, Buttons.Light, ref frame);
            Read(mediumAction, Buttons.Medium, ref frame);
            Read(heavyAction, Buttons.Heavy, ref frame);
            Read(dashAction, Buttons.Dash, ref frame);
            return frame;
        }

        private static void Read(InputAction action, Buttons button, ref InputFrame frame)
        {
            if (action.IsPressed()) frame.held |= button;
            if (action.WasPressedThisFrame()) frame.pressed |= button;
            if (action.WasReleasedThisFrame()) frame.released |= button;
        }
    }
}
