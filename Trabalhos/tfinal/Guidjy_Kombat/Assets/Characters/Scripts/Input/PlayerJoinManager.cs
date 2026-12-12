using System;
using System.Collections.Generic;
using System.Linq;
using Characters.AI;
using Characters.Combat;
using Menus;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Utilities;
using UnityEngine.SceneManagement;

namespace Characters.InputHandling
{
    /// <summary>
    /// Binds players to the fighters.
    /// When the fight was started from the menus (<see cref="GameSession.HasSession"/>), the slots chosen on
    /// the character select screen are bound in Start along with their palettes, and nobody can join mid-fight.
    /// When the scene is opened directly (Editor testing), it falls back to local press-to-join: gamepads join
    /// with the Gamepad scheme; keyboard keys join with whichever keyboard scheme (KeyboardLeft / KeyboardRight)
    /// binds the pressed key, so two players can share one keyboard.
    /// Every player gets a private copy of the actions asset restricted to their device and scheme.
    ///
    /// The manager creates itself whenever a scene with fighters loads and has no manager, so it doesn't have
    /// to be placed by hand (placing one manually to set its options also works).
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class PlayerJoinManager : MonoBehaviour
    {
        public const string GamepadScheme = PlayerActions.GamepadScheme;
        public const string KeyboardLeftScheme = PlayerActions.KeyboardLeftScheme;
        public const string KeyboardRightScheme = PlayerActions.KeyboardRightScheme;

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
            public int slot;
        }

        private readonly List<JoinedPlayer> joined = new();
        private IDisposable anyButtonListener;
        private bool f4WasDown;

        public int JoinedCount => joined.Count;
        public IReadOnlyList<FighterInput> Fighters => fighters;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void ConfigureInputSystem()
        {
            // Fighting game logic runs per fixed tick. Processing input events right before each
            // FixedUpdate makes WasPressedThisFrame exact per tick and keeps both fighters in sync.
            // (Menus switch to dynamic update; see InputUpdateMode.)
            InputUpdateMode.SetMenu(false);
            BindingSettings.ApplyTo(PlayerActions.Template);

            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => EnsureManagerExists();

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
                return;
            }
            BindingSettings.ApplyTo(actions);
            InputUpdateMode.SetMenu(false);
        }

        private void OnEnable()
        {
            // Mid-fight joining only exists when there's no session from the menus.
            if (!GameSession.HasSession) anyButtonListener = InputSystem.onAnyButtonPress.Call(OnAnyButtonPress);
        }

        private void OnDisable()
        {
            anyButtonListener?.Dispose();
            anyButtonListener = null;
        }

        private void Start()
        {
            if (GameSession.HasSession)
            {
                BindSession();
                return;
            }
            // Opened directly (no menus): give each slot a different palette so the fighters can be told apart.
            for (int i = 0; i < fighters.Length; i++)
            {
                if (fighters[i].TryGetComponent(out FighterPalette palette)) palette.SetPalette(i);
            }
            if (autoJoinKeyboardLeftAsP1 && Keyboard.current != null)
            {
                Join(Keyboard.current, KeyboardLeftScheme);
            }
        }

        private void BindSession()
        {
            for (int i = 0; i < fighters.Length && i < GameSession.Slots.Length; i++)
            {
                PlayerSlot slot = GameSession.Slots[i];
                if (fighters[i].TryGetComponent(out FighterPalette palette)) palette.SetPalette(slot.palette);
                if (slot.human && slot.device != null && slot.device.added) BindSlot(i, slot.device, slot.scheme);
                // The CPU plays in Versus; in Training an unbound slot stays a standing dummy.
                else if (!slot.human && GameSession.Mode == GameMode.Versus) AttachCpu(i, GameSession.CpuDifficulty);
            }
        }

        private void Update()
        {
            // Opened directly (testing): F4 toggles the CPU on the last slot nobody has joined.
            if (GameSession.HasSession) return;
            Keyboard keyboard = Keyboard.current;
            bool f4 = keyboard != null && keyboard.f4Key.isPressed;
            if (f4 && !f4WasDown)
            {
                for (int slot = fighters.Length - 1; slot >= 0; slot--)
                {
                    if (joined.Any(p => p.slot == slot)) continue;
                    if (fighters[slot].TryGetComponent(out CpuController _)) DetachCpu(slot);
                    else AttachCpu(slot, GameSession.CpuDifficulty);
                    break;
                }
            }
            f4WasDown = f4;
        }

        private void AttachCpu(int slot, CpuDifficulty difficulty)
        {
            GameObject fighter = fighters[slot].gameObject;
            if (!fighter.TryGetComponent(out CpuController cpu)) cpu = fighter.AddComponent<CpuController>();
            cpu.Difficulty = difficulty;
            if (fighter.GetComponent<CpuDebugView>() == null) fighter.AddComponent<CpuDebugView>();
            if (logJoins) Debug.Log($"P{slot + 1} is the CPU ({difficulty}) -> {fighter.name}", fighter);
        }

        private void DetachCpu(int slot)
        {
            GameObject fighter = fighters[slot].gameObject;
            if (fighter.TryGetComponent(out CpuDebugView view)) Destroy(view);
            if (fighter.TryGetComponent(out CpuController cpu))
            {
                cpu.enabled = false; // releases the input source now; Destroy happens at the end of the frame
                Destroy(cpu);
            }
            if (logJoins) Debug.Log($"P{slot + 1} is no longer the CPU", fighter);
        }

        private void OnDestroy()
        {
            foreach (JoinedPlayer player in joined)
            {
                if (player.slot < fighters.Length && fighters[player.slot] != null) fighters[player.slot].Unbind();
                PlayerActions.Release(player.actions);
            }
            joined.Clear();
        }

        private void OnAnyButtonPress(InputControl control)
        {
            if (joined.Count >= fighters.Length) return;
            string scheme = PlayerActions.SchemeFor(actions, control);
            if (scheme == null) return;
            Join(control.device, scheme);
        }

        /// <summary>Press-to-join: binds the next free slot.</summary>
        public bool Join(InputDevice device, string scheme)
        {
            if (joined.Count >= fighters.Length) return false;
            int slot = Enumerable.Range(0, fighters.Length).First(i => joined.All(p => p.slot != i));
            return BindSlot(slot, device, scheme);
        }

        private bool BindSlot(int slot, InputDevice device, string scheme)
        {
            foreach (JoinedPlayer player in joined)
            {
                // A gamepad belongs to one player; a keyboard can host one player per keyboard scheme.
                if (player.device == device && (scheme == GamepadScheme || player.scheme == scheme)) return false;
            }

            if (fighters[slot].TryGetComponent(out CpuController _)) DetachCpu(slot);  // a player takes over from the CPU
            InputActionAsset copy = PlayerActions.CreateFor(actions, device, scheme, $"P{slot + 1}");
            fighters[slot].Bind(copy, scheme);
            joined.Add(new JoinedPlayer { device = device, scheme = scheme, actions = copy, slot = slot });

            if (logJoins) Debug.Log($"P{slot + 1} joined: {device.displayName} ({scheme}) -> {fighters[slot].name}", fighters[slot]);
            return true;
        }
    }
}
