using System;
using System.Collections.Generic;
using Characters.Combat;
using Characters.InputHandling;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Utilities;
using UnityEngine.UI;

namespace Menus
{
    /// <summary>
    /// Character select. There is only one character, so players pick a colour palette, and P1 decides whether
    /// P2 is the CPU or a second player.
    /// - The first device that presses a fight button joins as P1 (a keyboard joins with the scheme that binds
    ///   the key, so two players can share a keyboard). Medium/Pause with nobody joined goes back.
    /// - Each player uses their own fight controls: Left/Right change the colour, Light confirms, Medium goes back.
    /// - Heavy (P1) switches P2 between CPU and Player. A second device joins as P2 by pressing a button.
    /// - With the CPU, P1 picks the CPU's colour after their own.
    /// When everyone is ready, the session is stored in <see cref="GameSession"/> and the fight starts.
    /// </summary>
    public class CharacterSelectScreen : MonoBehaviour
    {
        private const float JoinGuardSeconds = 0.25f;
        private const float StartDelaySeconds = 0.9f;

        private class Player
        {
            public InputDevice device;
            public string scheme;
            public InputActionAsset actions;
            public InputAction move, light, medium, heavy;
            public int frameJoined;
            public int heldDir;
            public float repeatAt;
        }

        private class Side
        {
            public PalettePreview preview;
            public Image previewImage;
            public TextMeshProUGUI tag;
            public TextMeshProUGUI controller;
            public TextMeshProUGUI palette;
            public TextMeshProUGUI status;
        }

        private MenusRoot root;
        private CharacterData character;
        private CharacterPalettes palettes;
        private MenuPanel panel;
        private TextMeshProUGUI modeText;
        private TextMeshProUGUI banner;
        private readonly Side[] sides = new Side[2];

        private readonly Player[] players = new Player[2];
        private readonly int[] palette = { 0, 1 };
        private readonly bool[] ready = new bool[2];
        private bool p2Human;
        private bool cpuCursor;
        private float startAt = -1f;
        private float openedAt;
        private IDisposable listener;
        private readonly Queue<InputControl> presses = new();

        public static CharacterSelectScreen Create(Transform parent, Sprite background, CharacterData character, MenusRoot root)
        {
            RectTransform rt = MenuUI.Stretch(MenuUI.Rect("CharacterSelect", parent));
            var screen = rt.gameObject.AddComponent<CharacterSelectScreen>();
            screen.root = root;
            screen.character = character;
            screen.palettes = character != null ? character.palettes : null;
            screen.panel = rt.gameObject.AddComponent<MenuPanel>();

            Image bg = MenuUI.Background(rt, background);
            bg.color = background != null ? Color.white : MenuStyle.DeepNavy;

            Image shade = MenuUI.Image("BottomShade", rt, MenuStyle.DeepNavy.WithAlpha(0.75f), MenuStyle.VerticalFade);
            shade.rectTransform.anchorMin = Vector2.zero;
            shade.rectTransform.anchorMax = new Vector2(1, 0);
            shade.rectTransform.pivot = new Vector2(0.5f, 0);
            shade.rectTransform.sizeDelta = new Vector2(0, 420);
            shade.rectTransform.anchoredPosition = Vector2.zero;

            for (int i = 0; i < 2; i++) screen.sides[i] = screen.BuildSide(rt, i);

            // Top bar
            Image top = MenuUI.Image("TopBar", rt, MenuStyle.PanelNavy);
            top.rectTransform.anchorMin = new Vector2(0, 1);
            top.rectTransform.anchorMax = new Vector2(1, 1);
            top.rectTransform.pivot = new Vector2(0.5f, 1);
            top.rectTransform.sizeDelta = new Vector2(0, 110);
            top.rectTransform.anchoredPosition = Vector2.zero;
            Image topLine = MenuUI.Image("Line", top.transform, MenuStyle.Yellow);
            topLine.rectTransform.anchorMin = Vector2.zero;
            topLine.rectTransform.anchorMax = new Vector2(1, 0);
            topLine.rectTransform.pivot = new Vector2(0.5f, 0);
            topLine.rectTransform.sizeDelta = new Vector2(0, 3);
            topLine.rectTransform.anchoredPosition = Vector2.zero;

            TextMeshProUGUI title = MenuUI.Text("Title", top.transform, "CHARACTER SELECT", 56, MenuStyle.LampWhite,
                TextAlignmentOptions.Left, FontStyles.Bold);
            title.characterSpacing = 10;
            MenuUI.Stretch(title.rectTransform, 60, 0, 60, 0);
            screen.modeText = MenuUI.Text("Mode", top.transform, "", 40, MenuStyle.Yellow, TextAlignmentOptions.Right,
                FontStyles.Bold);
            screen.modeText.characterSpacing = 10;
            MenuUI.Stretch(screen.modeText.rectTransform, 60, 0, 60, 0);

            // Bottom bar with the controls
            Image bottom = MenuUI.Image("BottomBar", rt, MenuStyle.PanelNavy);
            bottom.rectTransform.anchorMin = Vector2.zero;
            bottom.rectTransform.anchorMax = new Vector2(1, 0);
            bottom.rectTransform.pivot = new Vector2(0.5f, 0);
            bottom.rectTransform.sizeDelta = new Vector2(0, 70);
            bottom.rectTransform.anchoredPosition = Vector2.zero;
            TextMeshProUGUI hint = MenuUI.Text("Hint", bottom.transform,
                "<color=#F2C14E>Left / Right</color>  Color      <color=#F2C14E>Light</color>  Confirm      " +
                "<color=#F2C14E>Medium</color>  Back      <color=#F2C14E>Heavy (P1)</color>  P2: CPU / Player",
                26, MenuStyle.LampWhite, TextAlignmentOptions.Center);
            MenuUI.Stretch(hint.rectTransform);

            screen.banner = MenuUI.Text("Banner", rt, "READY!", 120, MenuStyle.Yellow, TextAlignmentOptions.Center,
                FontStyles.Bold | FontStyles.Italic);
            screen.banner.characterSpacing = 12;
            screen.banner.outlineWidth = 0.15f;
            screen.banner.outlineColor = MenuStyle.DeepNavy;
            MenuUI.Place(screen.banner.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(1000, 180), new Vector2(0, 60));

            rt.gameObject.SetActive(false);
            return screen;
        }

        private Side BuildSide(RectTransform parent, int index)
        {
            bool left = index == 0;
            var side = new Side();
            float anchorX = left ? 0.36f : 0.64f;

            // Soft lamp light behind the fighter and a pool of light at their feet.
            Image aura = MenuUI.Image($"Aura{index + 1}", parent, MenuStyle.LightBlue.WithAlpha(0.18f), MenuStyle.RadialGlow);
            MenuUI.Place(aura.rectTransform, new Vector2(anchorX, 0), new Vector2(760, 900), new Vector2(0, 160),
                new Vector2(0.5f, 0));
            Image floor = MenuUI.Image($"Floor{index + 1}", parent, MenuStyle.LampWhite.WithAlpha(0.35f), MenuStyle.RadialGlow);
            MenuUI.Place(floor.rectTransform, new Vector2(anchorX, 0), new Vector2(560, 120), new Vector2(0, 100),
                new Vector2(0.5f, 0));

            side.previewImage = MenuUI.Image($"Preview{index + 1}", parent, Color.white);
            MenuUI.Place(side.previewImage.rectTransform, new Vector2(anchorX, 0), new Vector2(1000, 1000),
                new Vector2(0, -10), new Vector2(0.5f, 0));
            if (!left) side.previewImage.rectTransform.localScale = new Vector3(-1, 1, 1);
            side.preview = side.previewImage.gameObject.AddComponent<PalettePreview>();
            side.preview.Init(character != null ? character.animations.idle : null, palettes);

            Image card = MenuUI.Panel($"Card{index + 1}", parent);
            card.raycastTarget = false;
            MenuUI.Place(card.rectTransform, new Vector2(left ? 0 : 1, 1), new Vector2(560, 270),
                new Vector2(left ? 60 : -60, -150), new Vector2(left ? 0 : 1, 1));

            side.tag = MenuUI.Text("Tag", card.transform, left ? "P1" : "CPU", 60, MenuStyle.Yellow,
                TextAlignmentOptions.Left, FontStyles.Bold);
            MenuUI.Place(side.tag.rectTransform, new Vector2(0, 1), new Vector2(200, 70), new Vector2(28, -16));

            side.controller = MenuUI.Text("Controller", card.transform, "", 22, MenuStyle.LightBlue, TextAlignmentOptions.Right);
            MenuUI.Place(side.controller.rectTransform, new Vector2(1, 1), new Vector2(330, 70), new Vector2(-28, -16));

            TextMeshProUGUI name = MenuUI.Text("Name", card.transform,
                character != null ? character.displayName.ToUpperInvariant() : "?", 58, Color.white,
                TextAlignmentOptions.Left, FontStyles.Bold);
            name.characterSpacing = 8;
            name.enableVertexGradient = true;
            name.colorGradient = new VertexGradient(Color.white, Color.white, MenuStyle.LightBlue, MenuStyle.LightBlue);
            MenuUI.Place(name.rectTransform, new Vector2(0, 1), new Vector2(500, 70), new Vector2(28, -88));

            side.palette = MenuUI.Text("Palette", card.transform, "", 34, MenuStyle.LampWhite, TextAlignmentOptions.Left);
            MenuUI.Place(side.palette.rectTransform, new Vector2(0, 1), new Vector2(500, 50), new Vector2(28, -160));

            side.status = MenuUI.Text("Status", card.transform, "", 26, MenuStyle.LightBlue, TextAlignmentOptions.Left,
                FontStyles.Bold);
            side.status.characterSpacing = 4;
            MenuUI.Place(side.status.rectTransform, new Vector2(0, 1), new Vector2(500, 40), new Vector2(28, -214));
            return side;
        }

        // ------------------------------------------------------------------ lifecycle

        public void Show(GameMode mode)
        {
            ReleaseAll();
            palette[0] = 0;
            palette[1] = palettes != null ? palettes.Wrap(1) : 0;
            ready[0] = ready[1] = false;
            p2Human = false;
            cpuCursor = false;
            startAt = -1f;
            presses.Clear();
            modeText.text = mode == GameMode.Training ? "TRAINING" : "VERSUS";

            panel.FirstSelected = null;
            panel.OnCancel = null;
            panel.Open();
            openedAt = Time.unscaledTime;
            listener ??= InputSystem.onAnyButtonPress.Call(control => presses.Enqueue(control));
            Refresh();
        }

        public void Hide()
        {
            listener?.Dispose();
            listener = null;
            ReleaseAll();
            if (panel.IsOpen) panel.Close();
            gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            listener?.Dispose();
            ReleaseAll();
        }

        // ------------------------------------------------------------------ joining

        private void HandleJoins()
        {
            while (presses.Count > 0)
            {
                InputControl control = presses.Dequeue();
                if (Time.unscaledTime - openedAt < JoinGuardSeconds || startAt >= 0f) continue;
                if (MenuPanel.Top != panel) continue; // a pop-up is open

                string scheme = PlayerActions.SchemeFor(PlayerActions.Template, control);
                if (scheme == null || IsTaken(control.device, scheme)) continue;

                string action = ActionFor(control, scheme);
                bool backButton = action == "Medium" || action == "Pause";
                if (players[0] == null)
                {
                    if (backButton) BackToMainMenu();
                    else Join(0, control.device, scheme);
                    return;
                }
                if (players[1] == null && !backButton)
                {
                    Join(1, control.device, scheme);
                    p2Human = true;
                    ready[1] = false;
                    cpuCursor = false;
                }
            }
        }

        private bool IsTaken(InputDevice device, string scheme)
        {
            foreach (Player p in players)
            {
                if (p != null && p.device == device && (scheme == PlayerActions.GamepadScheme || p.scheme == scheme)) return true;
            }
            return false;
        }

        private static string ActionFor(InputControl control, string scheme)
        {
            InputActionMap map = PlayerActions.Template.FindActionMap(PlayerActions.PlayerMap, true);
            foreach (InputBinding binding in map.bindings)
            {
                if (binding.isComposite || !PlayerActions.InBindingGroup(binding, scheme)) continue;
                if (!string.IsNullOrEmpty(binding.effectivePath) && InputControlPath.Matches(binding.effectivePath, control))
                    return binding.action;
            }
            return null;
        }

        private void Join(int slot, InputDevice device, string scheme)
        {
            InputActionAsset actions = PlayerActions.CreateFor(PlayerActions.Template, device, scheme, $"Select P{slot + 1}");
            InputActionMap map = actions.FindActionMap(PlayerActions.PlayerMap, true);
            map.Enable();
            players[slot] = new Player
            {
                device = device,
                scheme = scheme,
                actions = actions,
                move = map.FindAction("Move", true),
                light = map.FindAction("Light", true),
                medium = map.FindAction("Medium", true),
                heavy = map.FindAction("Heavy", true),
                frameJoined = Time.frameCount,
                heldDir = 0,
            };
        }

        private void Release(int slot)
        {
            if (players[slot] == null) return;
            PlayerActions.Release(players[slot].actions);
            players[slot] = null;
        }

        private void ReleaseAll()
        {
            Release(0);
            Release(1);
        }

        // ------------------------------------------------------------------ per-player input

        private void Update()
        {
            if (!panel.IsOpen) return;
            HandleJoins();
            if (!panel.IsOpen) return; // went back to the main menu
            if (MenuPanel.Top == panel)
            {
                if (players[0] != null) HandleP1(players[0]);
                if (!panel.IsOpen) return;
                if (players[1] != null) HandleP2(players[1]);
            }
            UpdateStart();
            Refresh();
        }

        private void HandleP1(Player p)
        {
            int h = Horizontal(p);
            bool confirm = Pressed(p, p.light);
            bool back = Pressed(p, p.medium);
            bool toggle = Pressed(p, p.heavy);

            if (toggle && startAt < 0f)
            {
                ToggleP2();
                return;
            }

            if (!ready[0])
            {
                if (h != 0) palette[0] = Wrap(palette[0] + h);
                if (confirm)
                {
                    ready[0] = true;
                    if (!p2Human && !ready[1]) cpuCursor = true;
                }
                else if (back)
                {
                    BackToMainMenu();
                }
            }
            else if (cpuCursor)
            {
                if (h != 0) palette[1] = Wrap(palette[1] + h);
                if (confirm)
                {
                    ready[1] = true;
                    cpuCursor = false;
                }
                else if (back)
                {
                    cpuCursor = false;
                    ready[0] = false;
                }
            }
            else if (back)
            {
                if (!p2Human && ready[1])
                {
                    ready[1] = false;
                    cpuCursor = true;
                }
                else
                {
                    ready[0] = false;
                }
            }
        }

        private void HandleP2(Player p)
        {
            int h = Horizontal(p);
            bool confirm = Pressed(p, p.light);
            bool back = Pressed(p, p.medium);

            if (!ready[1])
            {
                if (h != 0) palette[1] = Wrap(palette[1] + h);
                if (confirm) ready[1] = true;
                else if (back) Release(1); // leaves the slot; P2 stays "Player", waiting for someone to join
            }
            else if (back)
            {
                ready[1] = false;
            }
        }

        private void ToggleP2()
        {
            if (p2Human)
            {
                Release(1);
                p2Human = false;
                ready[1] = false;
                cpuCursor = ready[0];
            }
            else
            {
                p2Human = true;
                ready[1] = false;
                cpuCursor = false;
            }
        }

        private static bool Pressed(Player p, InputAction action) =>
            Time.frameCount > p.frameJoined && action.WasPressedThisFrame();

        /// <summary>-1/0/1 on the lever's horizontal axis, with key repeat while held.</summary>
        private static int Horizontal(Player p)
        {
            if (Time.frameCount <= p.frameJoined) return 0;
            float x = p.move.ReadValue<Vector2>().x;
            int dir = x > 0.5f ? 1 : x < -0.5f ? -1 : 0;
            float now = Time.unscaledTime;
            if (dir != p.heldDir)
            {
                p.heldDir = dir;
                p.repeatAt = now + 0.35f;
                return dir;
            }
            if (dir != 0 && now >= p.repeatAt)
            {
                p.repeatAt = now + 0.09f;
                return dir;
            }
            return 0;
        }

        private int Wrap(int index) => palettes != null ? palettes.Wrap(index) : 0;

        // ------------------------------------------------------------------ starting

        private bool AllReady =>
            players[0] != null && ready[0] && ready[1] && (!p2Human || players[1] != null);

        private void UpdateStart()
        {
            if (!AllReady)
            {
                startAt = -1f;
                return;
            }
            if (startAt < 0f) startAt = Time.unscaledTime + StartDelaySeconds;
            else if (Time.unscaledTime >= startAt) StartMatch();
        }

        private void StartMatch()
        {
            GameSession.Clear();
            for (int i = 0; i < 2; i++)
            {
                PlayerSlot slot = GameSession.Slots[i];
                slot.palette = palette[i];
                if (players[i] != null)
                {
                    slot.human = true;
                    slot.device = players[i].device;
                    slot.scheme = players[i].scheme;
                }
            }
            Hide(); // the fight makes its own copies of the actions
            SceneFlow.StartMatch();
        }

        private void BackToMainMenu()
        {
            Hide();
            root.ShowMainMenu();
        }

        // ------------------------------------------------------------------ display

        private void Refresh()
        {
            for (int i = 0; i < 2; i++)
            {
                Side side = sides[i];
                side.preview.SetPalette(palette[i]);
                bool editing = i == 0
                    ? players[0] != null && !ready[0]
                    : cpuCursor || (p2Human && players[1] != null && !ready[1]);
                string arrows = editing ? "<color=#F2C14E>" : "<color=#3A4C9A>";
                string name = palettes != null ? palettes.NameOf(palette[i]).ToUpperInvariant() : "--";
                side.palette.text = $"{arrows}<noparse><</noparse></color>  COLOR {name}  {arrows}></color>";
            }

            Side p1 = sides[0];
            p1.controller.text = players[0] != null ? PlayerActions.SchemeDisplayName(players[0].scheme).ToUpperInvariant() : "";
            SetStatus(p1, players[0] == null ? "PRESS A BUTTON TO JOIN" : ready[0] ? "READY" : "CHOOSE A COLOR", ready[0]);
            p1.previewImage.color = players[0] != null ? Color.white : new Color(0.35f, 0.4f, 0.6f, 1f);

            Side p2 = sides[1];
            p2.tag.text = p2Human ? "P2" : "CPU";
            if (p2Human)
            {
                bool joined = players[1] != null;
                p2.controller.text = joined ? PlayerActions.SchemeDisplayName(players[1].scheme).ToUpperInvariant() : "";
                SetStatus(p2, !joined ? "PRESS A BUTTON TO JOIN" : ready[1] ? "READY" : "CHOOSE A COLOR", ready[1]);
                p2.previewImage.color = joined ? Color.white : new Color(0.35f, 0.4f, 0.6f, 1f);
            }
            else
            {
                p2.controller.text = "CHOSEN BY P1";
                SetStatus(p2, ready[1] ? "READY" : cpuCursor ? "P1: CHOOSE A COLOR" : "WAITING FOR P1", ready[1]);
                p2.previewImage.color = Color.white;
            }

            banner.gameObject.SetActive(startAt >= 0f);
        }

        private static void SetStatus(Side side, string text, bool isReady)
        {
            side.status.text = text;
            side.status.color = isReady ? MenuStyle.Yellow : MenuStyle.LightBlue;
        }
    }
}
