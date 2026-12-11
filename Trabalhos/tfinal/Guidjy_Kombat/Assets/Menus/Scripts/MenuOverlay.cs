using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;

namespace Menus
{
    /// <summary>
    /// Lives across scenes (DontDestroyOnLoad) and owns everything that pops up over any screen: the
    /// EventSystem, the Settings window, the pause menu, the match results and confirmation dialogs. Created on first use.
    ///
    /// Menu navigation has its own fixed bindings (separate from the remappable fight controls):
    /// arrows/WASD/stick/d-pad to move; Enter, Space, J, Numpad 1, comma, gamepad South/West to confirm;
    /// Esc, Backspace, K, Numpad 2, period, gamepad East/North to go back. The mouse works too.
    /// </summary>
    public class MenuOverlay : MonoBehaviour
    {
        private static MenuOverlay instance;

        public static MenuOverlay Instance
        {
            get
            {
                if (instance == null)
                {
                    var go = new GameObject(nameof(MenuOverlay));
                    DontDestroyOnLoad(go);
                    instance = go.AddComponent<MenuOverlay>();
                    instance.Build();
                }
                return instance;
            }
        }

        public SettingsWindow Settings { get; private set; }
        public PauseMenu Pause { get; private set; }
        public MatchResults Results { get; private set; }
        public ConfirmDialog Confirm { get; private set; }

        private InputActionAsset uiActions;
        private InputAction cancelAction;

        private void Build()
        {
            BuildEventSystem();

            Canvas canvas = MenuUI.Canvas("OverlayCanvas", 100, transform);
            Results = MatchResults.Create(canvas.transform);
            Pause = PauseMenu.Create(canvas.transform);
            Settings = SettingsWindow.Create(canvas.transform);
            Confirm = ConfirmDialog.Create(canvas.transform);
        }

        private void BuildEventSystem()
        {
            foreach (EventSystem existing in FindObjectsByType<EventSystem>()) Destroy(existing.gameObject);

            var go = new GameObject("EventSystem");
            go.transform.SetParent(transform, false);
            go.AddComponent<EventSystem>();
            var module = go.AddComponent<InputSystemUIInputModule>();

            uiActions = ScriptableObject.CreateInstance<InputActionAsset>();
            uiActions.name = "MenuNavigation";
            InputActionMap map = uiActions.AddActionMap("UI");

            InputAction navigate = map.AddAction("Navigate", InputActionType.PassThrough);
            navigate.expectedControlType = "Vector2";
            navigate.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            navigate.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow")
                .With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");
            navigate.AddBinding("<Gamepad>/leftStick");
            navigate.AddBinding("<Gamepad>/dpad");

            InputAction submit = map.AddAction("Submit", InputActionType.Button);
            foreach (string path in new[]
                     {
                         "<Keyboard>/enter", "<Keyboard>/numpadEnter", "<Keyboard>/space", "<Keyboard>/j",
                         "<Keyboard>/numpad1", "<Keyboard>/comma", "<Gamepad>/buttonSouth", "<Gamepad>/buttonWest",
                     })
                submit.AddBinding(path);

            cancelAction = map.AddAction("Cancel", InputActionType.Button);
            foreach (string path in new[]
                     {
                         "<Keyboard>/escape", "<Keyboard>/backspace", "<Keyboard>/k", "<Keyboard>/numpad2",
                         "<Keyboard>/period", "<Gamepad>/buttonEast", "<Gamepad>/buttonNorth",
                     })
                cancelAction.AddBinding(path);

            InputAction point = map.AddAction("Point", InputActionType.PassThrough, "<Mouse>/position");
            point.expectedControlType = "Vector2";
            InputAction click = map.AddAction("Click", InputActionType.PassThrough, "<Mouse>/leftButton");
            click.expectedControlType = "Button";
            InputAction scroll = map.AddAction("ScrollWheel", InputActionType.PassThrough, "<Mouse>/scroll");
            scroll.expectedControlType = "Vector2";

            module.actionsAsset = uiActions;
            module.move = InputActionReference.Create(navigate);
            module.submit = InputActionReference.Create(submit);
            module.cancel = InputActionReference.Create(cancelAction);
            module.point = InputActionReference.Create(point);
            module.leftClick = InputActionReference.Create(click);
            module.scrollWheel = InputActionReference.Create(scroll);
            module.moveRepeatDelay = 0.35f;
            module.moveRepeatRate = 0.09f;
            uiActions.Enable();
        }

        private void Update()
        {
            MenuPanel.UpdateFocus();

            MenuPanel top = MenuPanel.Top;
            if (top != null && top.OnCancel != null && cancelAction.WasPressedThisFrame() &&
                !top.JustOpened && !MenuPanel.InputBlocked && !Settings.IsRebinding)
            {
                top.OnCancel();
            }
        }

        /// <summary>Closes every pop-up (used when changing scenes).</summary>
        public void CloseAll()
        {
            Settings.CloseImmediate();
            Confirm.CloseImmediate();
            Pause.CloseImmediate();
            Results.CloseImmediate();
            MenuPanel.CloseAll();
        }

        /// <summary>Asks a yes/no question; <paramref name="onYes"/> runs only if confirmed.</summary>
        public void Ask(string question, Action onYes) => Confirm.Show(question, onYes);

        private void OnDestroy()
        {
            if (uiActions != null) Destroy(uiActions);
            if (instance == this) instance = null;
        }
    }
}
