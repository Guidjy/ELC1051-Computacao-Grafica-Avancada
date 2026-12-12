using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Utilities;

namespace Characters.InputHandling
{
    /// <summary>
    /// Shared helpers for giving one player their own copy of the actions asset, used by the character
    /// select screen and by <see cref="PlayerJoinManager"/>.
    /// </summary>
    public static class PlayerActions
    {
        public const string GamepadScheme = "Gamepad";
        public const string KeyboardLeftScheme = "KeyboardLeft";
        public const string KeyboardRightScheme = "KeyboardRight";
        public const string PlayerMap = "Player";

        /// <summary>The template all per-player copies are made from (the project-wide actions).</summary>
        public static InputActionAsset Template => InputSystem.actions;

        /// <summary>
        /// A private copy of <paramref name="template"/> restricted to one device and control scheme,
        /// with the saved remaps applied. Destroy it with <see cref="Release"/>.
        /// </summary>
        public static InputActionAsset CreateFor(InputActionAsset template, InputDevice device, string scheme, string label)
        {
            InputActionAsset copy = Object.Instantiate(template);
            copy.name = $"{template.name} ({label})";
            copy.devices = new ReadOnlyArray<InputDevice>(new[] { device });
            copy.bindingMask = InputBinding.MaskByGroup(scheme);
            BindingSettings.ApplyTo(copy);
            return copy;
        }

        public static void Release(InputActionAsset copy)
        {
            if (copy == null) return;
            BindingSettings.Forget(copy);
            copy.Disable();
            Object.Destroy(copy);
        }

        /// <summary>
        /// The control scheme a button press belongs to: Gamepad for any gamepad button; for a keyboard key,
        /// whichever keyboard scheme has a Player binding for it (null if none does, e.g. Enter).
        /// </summary>
        public static string SchemeFor(InputActionAsset actions, InputControl control) => control.device switch
        {
            Gamepad => GamepadScheme,
            Keyboard => KeyboardSchemeFor(actions, control),
            _ => null,
        };

        public static string KeyboardSchemeFor(InputActionAsset actions, InputControl key)
        {
            InputActionMap map = actions.FindActionMap(PlayerMap, throwIfNotFound: true);
            foreach (InputBinding binding in map.bindings)
            {
                if (binding.isComposite || string.IsNullOrEmpty(binding.effectivePath)) continue;
                if (!InputControlPath.Matches(binding.effectivePath, key)) continue;

                if (InBindingGroup(binding, KeyboardLeftScheme)) return KeyboardLeftScheme;
                if (InBindingGroup(binding, KeyboardRightScheme)) return KeyboardRightScheme;
            }
            return null;
        }

        public static bool InBindingGroup(InputBinding binding, string group) =>
            !string.IsNullOrEmpty(binding.groups) &&
            binding.groups.Split(InputBinding.Separator).Contains(group);

        public static string SchemeDisplayName(string scheme) => scheme switch
        {
            KeyboardLeftScheme => "Keyboard (Left)",
            KeyboardRightScheme => "Keyboard (Right)",
            GamepadScheme => "Gamepad",
            _ => scheme,
        };
    }

    /// <summary>
    /// Switches when the Input System processes events. Gameplay uses fixed update (exact per-tick input);
    /// menus and the pause screen use dynamic update, since FixedUpdate stops while <c>Time.timeScale</c> is 0.
    /// </summary>
    public static class InputUpdateMode
    {
        public static void SetMenu(bool menu)
        {
            InputSettings.UpdateMode mode = menu
                ? InputSettings.UpdateMode.ProcessEventsInDynamicUpdate
                : InputSettings.UpdateMode.ProcessEventsInFixedUpdate;
            if (InputSystem.settings.updateMode != mode) InputSystem.settings.updateMode = mode;
        }
    }
}
