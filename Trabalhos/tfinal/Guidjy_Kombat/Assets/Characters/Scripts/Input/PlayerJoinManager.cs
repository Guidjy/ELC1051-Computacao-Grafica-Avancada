using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Utilities;

namespace Characters.InputHandling
{
    /// <summary>
    /// Local "press a button to join" for two players.
    /// Gamepads join with the Gamepad scheme; keyboard keys join with whichever keyboard scheme
    /// (KeyboardLeft / KeyboardRight) binds the pressed key, so two players can share one keyboard.
    /// Every player gets a private copy of the actions asset restricted to their device and scheme.
    ///
    /// The manager creates itself after the first scene loads if the scene has fighters and no manager,
    /// so it doesn't have to be placed by hand (placing one manually to set its options also works).
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class PlayerJoinManager : MonoBehaviour
    {
        public const string GamepadScheme = "Gamepad";
        public const string KeyboardLeftScheme = "KeyboardLeft";
        public const string KeyboardRightScheme = "KeyboardRight";

        [Tooltip("Fighter slots in player order. If empty, fighters in the scene are used, sorted left to right.")]
        [SerializeField] private FighterInput[] fighters = Array.Empty<FighterInput>();
        [Tooltip("Actions template. If empty, uses the fighters' asset (or the project-wide actions).")]
        [SerializeField] private InputActionAsset actions;
        [Tooltip("Development shortcut: P1 joins with KeyboardLeft immediately.")]
        [SerializeField] private bool autoJoinKeyboardLeftAsP1 = false;
        [SerializeField] private bool logJoins = true;

        private struct JoinedPlayer
        {
            public InputDevice device;
            public string scheme;
            public InputActionAsset actions;
        }

        private readonly List<JoinedPlayer> joined = new();
        private IDisposable anyButtonListener;

        public int JoinedCount => joined.Count;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void ConfigureInputSystem()
        {
            // Fighting game logic runs per fixed tick. Processing input events right before each
            // FixedUpdate makes WasPressedThisFrame exact per tick and keeps both fighters in sync.
            InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsInFixedUpdate;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnsureManagerExists()
        {
            if (FindAnyObjectByType<PlayerJoinManager>() != null) return;
            if (FindObjectsByType<FighterInput>().Length == 0) return;
            new GameObject(nameof(PlayerJoinManager)).AddComponent<PlayerJoinManager>();
        }

        private void Awake()
        {
            if (fighters == null || fighters.Length == 0)
            {
                fighters = FindObjectsByType<FighterInput>()
                    .OrderBy(f => f.transform.position.x)
                    .ToArray();
            }

            for (int i = 0; i < fighters.Length; i++) fighters[i].SlotIndex = i;

            if (actions == null && fighters.Length > 0) actions = fighters[0].ActionsAsset;
            if (actions == null)
            {
                Debug.LogError($"{nameof(PlayerJoinManager)}: no input actions asset found; players can't join.", this);
                enabled = false;
            }
        }

        private void OnEnable()
        {
            anyButtonListener = InputSystem.onAnyButtonPress.Call(OnAnyButtonPress);
        }

        private void OnDisable()
        {
            anyButtonListener?.Dispose();
            anyButtonListener = null;
        }

        private void Start()
        {
            if (autoJoinKeyboardLeftAsP1 && Keyboard.current != null)
            {
                Join(Keyboard.current, KeyboardLeftScheme);
            }
        }

        private void OnDestroy()
        {
            for (int i = 0; i < joined.Count; i++)
            {
                if (i < fighters.Length && fighters[i] != null) fighters[i].Unbind();
                if (joined[i].actions != null) Destroy(joined[i].actions);
            }
            joined.Clear();
        }

        private void OnAnyButtonPress(InputControl control)
        {
            if (joined.Count >= fighters.Length) return;

            InputDevice device = control.device;
            string scheme = device switch
            {
                Gamepad => GamepadScheme,
                Keyboard => KeyboardSchemeFor(control),
                _ => null,
            };
            if (scheme == null) return;

            Join(device, scheme);
        }

        /// <summary>Returns the keyboard scheme that has a Player binding for this key, or null.</summary>
        private string KeyboardSchemeFor(InputControl key)
        {
            InputActionMap map = actions.FindActionMap("Player", throwIfNotFound: true);
            foreach (InputBinding binding in map.bindings)
            {
                if (binding.isComposite || string.IsNullOrEmpty(binding.effectivePath)) continue;
                if (!InputControlPath.Matches(binding.effectivePath, key)) continue;

                if (InBindingGroup(binding, KeyboardLeftScheme)) return KeyboardLeftScheme;
                if (InBindingGroup(binding, KeyboardRightScheme)) return KeyboardRightScheme;
            }
            return null;
        }

        private static bool InBindingGroup(InputBinding binding, string group) =>
            !string.IsNullOrEmpty(binding.groups) &&
            binding.groups.Split(InputBinding.Separator).Contains(group);

        public bool Join(InputDevice device, string scheme)
        {
            if (joined.Count >= fighters.Length) return false;
            foreach (JoinedPlayer player in joined)
            {
                // A gamepad belongs to one player; a keyboard can host one player per keyboard scheme.
                if (player.device == device && (scheme == GamepadScheme || player.scheme == scheme)) return false;
            }

            InputActionAsset copy = Instantiate(actions);
            copy.name = $"{actions.name} (P{joined.Count + 1})";
            copy.devices = new ReadOnlyArray<InputDevice>(new[] { device });
            copy.bindingMask = InputBinding.MaskByGroup(scheme);

            int slot = joined.Count;
            fighters[slot].Bind(copy, scheme);
            joined.Add(new JoinedPlayer { device = device, scheme = scheme, actions = copy });

            if (logJoins) Debug.Log($"P{slot + 1} joined: {device.displayName} ({scheme}) -> {fighters[slot].name}", fighters[slot]);
            return true;
        }
    }
}
