using System;
using System.Collections;
using System.Collections.Generic;
using Characters.InputHandling;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Menus
{
    /// <summary>
    /// Settings tab for remapping the fight controls, one control scheme at a time (Keyboard Left, Keyboard
    /// Right, Gamepad). Remaps are made on the template actions and saved by <see cref="BindingSettings"/>,
    /// which also updates players who are already bound. A key already used by the same scheme swaps places.
    /// </summary>
    public class ControlsTab : MonoBehaviour
    {
        private static readonly string[] Schemes =
        {
            PlayerActions.KeyboardLeftScheme, PlayerActions.KeyboardRightScheme, PlayerActions.GamepadScheme,
        };

        private class Row
        {
            public MenuButton button;
            public InputAction action;
            public int bindingIndex;
        }

        private readonly List<MenuButton> schemeButtons = new();
        private readonly List<Row> rows = new();
        private RectTransform grid;
        private TextMeshProUGUI status;
        private string scheme = PlayerActions.KeyboardLeftScheme;
        private InputActionRebindingExtensions.RebindingOperation operation;
        private Coroutine pendingRebind;

        public GameObject FirstSelected => schemeButtons.Count > 0 ? schemeButtons[0].gameObject : null;
        public bool IsRebinding => operation != null || pendingRebind != null;

        private static InputActionMap Map => PlayerActions.Template.FindActionMap(PlayerActions.PlayerMap, true);

        public static ControlsTab Create(RectTransform parent, Action onBack)
        {
            RectTransform root = MenuUI.Stretch(MenuUI.Rect("ControlsTab", parent));
            var tab = root.gameObject.AddComponent<ControlsTab>();

            RectTransform schemeRow = MenuUI.Rect("Schemes", root);
            schemeRow.anchorMin = new Vector2(0, 1);
            schemeRow.anchorMax = new Vector2(1, 1);
            schemeRow.pivot = new Vector2(0.5f, 1);
            schemeRow.sizeDelta = new Vector2(0, 60);
            schemeRow.anchoredPosition = Vector2.zero;
            var schemeLayout = schemeRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            schemeLayout.spacing = 16;
            schemeLayout.childControlWidth = schemeLayout.childControlHeight = true;
            schemeLayout.childForceExpandWidth = schemeLayout.childForceExpandHeight = true;
            foreach (string s in Schemes)
            {
                string captured = s;
                MenuButton b = MenuUI.Button(s, schemeRow, PlayerActions.SchemeDisplayName(s).ToUpperInvariant(),
                    () => tab.SetScheme(captured), 30);
                tab.schemeButtons.Add(b);
            }

            tab.grid = MenuUI.Rect("Bindings", root);
            tab.grid.anchorMin = new Vector2(0, 1);
            tab.grid.anchorMax = new Vector2(1, 1);
            tab.grid.pivot = new Vector2(0.5f, 1);
            tab.grid.sizeDelta = new Vector2(0, 440);
            tab.grid.anchoredPosition = new Vector2(0, -84);
            var gridLayout = tab.grid.gameObject.AddComponent<GridLayoutGroup>();
            gridLayout.cellSize = new Vector2(670, 54);
            gridLayout.spacing = new Vector2(40, 8);
            gridLayout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            gridLayout.constraintCount = 2;
            gridLayout.childAlignment = TextAnchor.UpperCenter;

            tab.status = MenuUI.Text("Status", root, "", 24, MenuStyle.LightBlue, TextAlignmentOptions.Left);
            tab.status.textWrappingMode = TextWrappingModes.Normal;
            MenuUI.Place(tab.status.rectTransform, new Vector2(0, 0), new Vector2(760, 70), new Vector2(0, 0));

            RectTransform footer = MenuUI.Rect("Footer", root);
            MenuUI.Place(footer, new Vector2(1, 0), new Vector2(620, 62), Vector2.zero);
            var footerLayout = footer.gameObject.AddComponent<HorizontalLayoutGroup>();
            footerLayout.spacing = 20;
            footerLayout.childControlWidth = footerLayout.childControlHeight = true;
            footerLayout.childForceExpandWidth = footerLayout.childForceExpandHeight = true;
            MenuUI.Button("Reset", footer, "RESET SCHEME", tab.ResetScheme, 30);
            MenuUI.Button("Back", footer, "BACK", onBack, 30);

            tab.SetScheme(tab.scheme);
            return tab;
        }

        public void Refresh() => Rebuild();

        private void SetScheme(string value)
        {
            scheme = value;
            for (int i = 0; i < Schemes.Length; i++) schemeButtons[i].Marked = Schemes[i] == scheme;
            Rebuild();
            SetStatus("");
        }

        private void Rebuild()
        {
            foreach (Row row in rows)
            {
                row.button.gameObject.SetActive(false); // leaves the grid layout now; destroyed at the end of the frame
                Destroy(row.button.gameObject);
            }
            rows.Clear();

            foreach (InputAction action in Map.actions)
            {
                int inScheme = 0;
                for (int i = 0; i < action.bindings.Count; i++)
                {
                    InputBinding binding = action.bindings[i];
                    if (binding.isComposite || !PlayerActions.InBindingGroup(binding, scheme)) continue;
                    // The gamepad's stick and d-pad move as a whole; only buttons and keys are remappable.
                    if (action.expectedControlType == "Vector2" && !binding.isPartOfComposite) continue;

                    string label = binding.isPartOfComposite
                        ? $"{action.name} {Capitalize(binding.name)}"
                        : inScheme > 0 ? $"{action.name} (alt)" : action.name;
                    if (!binding.isPartOfComposite) inScheme++;

                    var row = new Row { action = action, bindingIndex = i };
                    row.button = MenuUI.Button(label, grid, label.ToUpperInvariant(), () => BeginRebind(row), 28, "");
                    rows.Add(row);
                }
            }
            UpdateValues();
        }

        private void UpdateValues()
        {
            foreach (Row row in rows)
            {
                row.button.Value.text = row.action.GetBindingDisplayString(row.bindingIndex);
                row.button.ValueColor = null;
            }
        }

        private void BeginRebind(Row row)
        {
            if (IsRebinding) return;
            row.button.Value.text = scheme == PlayerActions.GamepadScheme ? "Press a button..." : "Press a key...";
            row.button.ValueColor = MenuStyle.Yellow;
            SetStatus("Press the new input. Esc cancels.");
            if (EventSystem.current != null) EventSystem.current.sendNavigationEvents = false;
            pendingRebind = StartCoroutine(RebindWhenReleased(row));
        }

        /// <summary>Waits for the key that clicked the row to be released, so it isn't captured as the new binding.</summary>
        private IEnumerator RebindWhenReleased(Row row)
        {
            float start = Time.unscaledTime;
            while (Time.unscaledTime - start < 0.15f || AnyHeld()) yield return null;
            pendingRebind = null;

            InputAction action = row.action;
            string oldPath = action.bindings[row.bindingIndex].effectivePath;
            bool wasEnabled = action.enabled;
            action.Disable();

            operation = action.PerformInteractiveRebinding(row.bindingIndex)
                .WithControlsHavingToMatchPath(scheme == PlayerActions.GamepadScheme ? "<Gamepad>" : "<Keyboard>")
                .WithExpectedControlType("Button")
                .WithControlsExcluding("<Mouse>")
                .WithCancelingThrough("<Keyboard>/escape")
                .WithTimeout(8f)
                .OnMatchWaitForAnother(0.05f)
                .OnComplete(op => FinishRebind(row, oldPath, wasEnabled, true))
                .OnCancel(op => FinishRebind(row, oldPath, wasEnabled, false))
                .Start();
        }

        private static bool AnyHeld()
        {
            if (Keyboard.current != null && Keyboard.current.anyKey.isPressed) return true;
            foreach (Gamepad pad in Gamepad.all)
            {
                foreach (InputControl control in pad.allControls)
                {
                    if (control is UnityEngine.InputSystem.Controls.ButtonControl button && !control.synthetic &&
                        button.isPressed) return true;
                }
            }
            return false;
        }

        private void FinishRebind(Row row, string oldPath, bool wasEnabled, bool completed)
        {
            operation?.Dispose();
            operation = null;
            if (wasEnabled) row.action.Enable();
            if (EventSystem.current != null) EventSystem.current.sendNavigationEvents = true;
            MenuPanel.BlockInput(0.3f);

            if (completed)
            {
                string newPath = row.action.bindings[row.bindingIndex].effectivePath;
                string swapped = SwapDuplicate(row, newPath, oldPath);
                BindingSettings.Save(PlayerActions.Template);
                string other = UsedByOtherKeyboardScheme(newPath);
                string message = swapped != null ? $"Swapped with {swapped}." : "Saved.";
                if (other != null) message += $" Also used by {other}: both players can't share it.";
                SetStatus(message);
            }
            else
            {
                SetStatus("Cancelled.");
            }
            UpdateValues();
        }

        /// <summary>If another binding of this scheme had the new input, gives it the old one. Returns its label.</summary>
        private string SwapDuplicate(Row changed, string newPath, string oldPath)
        {
            foreach (Row row in rows)
            {
                if (row == changed) continue;
                if (row.action.bindings[row.bindingIndex].effectivePath != newPath) continue;
                row.action.ApplyBindingOverride(row.bindingIndex, oldPath);
                return row.button.Label.text;
            }
            return null;
        }

        private string UsedByOtherKeyboardScheme(string path)
        {
            if (scheme == PlayerActions.GamepadScheme) return null;
            string other = scheme == PlayerActions.KeyboardLeftScheme
                ? PlayerActions.KeyboardRightScheme : PlayerActions.KeyboardLeftScheme;
            foreach (InputBinding binding in Map.bindings)
            {
                if (!binding.isComposite && PlayerActions.InBindingGroup(binding, other) && binding.effectivePath == path)
                    return PlayerActions.SchemeDisplayName(other);
            }
            return null;
        }

        private void ResetScheme()
        {
            if (IsRebinding) return;
            foreach (InputAction action in Map.actions)
            {
                for (int i = 0; i < action.bindings.Count; i++)
                {
                    if (PlayerActions.InBindingGroup(action.bindings[i], scheme)) action.RemoveBindingOverride(i);
                }
            }
            BindingSettings.Save(PlayerActions.Template);
            UpdateValues();
            SetStatus($"{PlayerActions.SchemeDisplayName(scheme)} reset to defaults.");
        }

        public void CancelRebind()
        {
            if (pendingRebind != null)
            {
                StopCoroutine(pendingRebind);
                pendingRebind = null;
                if (EventSystem.current != null) EventSystem.current.sendNavigationEvents = true;
                UpdateValues();
            }
            operation?.Cancel();
        }

        private void OnDisable() => CancelRebind();

        private void SetStatus(string text) => status.text = text;

        private static string Capitalize(string s) =>
            string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
    }
}
