using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Menus
{
    /// <summary>A yes/no pop-up. "No" is selected by default, and Cancel means no.</summary>
    public class ConfirmDialog : MonoBehaviour
    {
        private MenuPanel panel;
        private TextMeshProUGUI message;
        private Action onYes;

        public static ConfirmDialog Create(Transform parent)
        {
            RectTransform root = MenuUI.Stretch(MenuUI.Rect("ConfirmDialog", parent));
            Image scrim = root.gameObject.AddComponent<Image>();
            scrim.color = MenuStyle.Scrim;
            var dialog = root.gameObject.AddComponent<ConfirmDialog>();
            dialog.panel = root.gameObject.AddComponent<MenuPanel>();

            Image box = MenuUI.Panel("Box", root, MenuStyle.PanelNavy.WithAlpha(0.96f));
            MenuUI.Place(box.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(820, 300), Vector2.zero);

            dialog.message = MenuUI.Text("Message", box.transform, "", 40, MenuStyle.LampWhite, TextAlignmentOptions.Center);
            dialog.message.textWrappingMode = TextWrappingModes.Normal;
            MenuUI.Stretch(dialog.message.rectTransform, 40, 120, 40, 40);

            RectTransform row = MenuUI.Rect("Buttons", box.transform);
            MenuUI.Place(row, new Vector2(0.5f, 0), new Vector2(560, 70), new Vector2(0, 36), new Vector2(0.5f, 0));
            var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 40;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = layout.childForceExpandHeight = true;

            MenuButton yes = MenuUI.Button("Yes", row, "YES", dialog.Yes, 40);
            MenuButton no = MenuUI.Button("No", row, "NO", dialog.No, 40);
            dialog.panel.FirstSelected = no.gameObject;
            dialog.panel.OnCancel = dialog.No;

            root.gameObject.SetActive(false);
            return dialog;
        }

        public void Show(string question, Action yes)
        {
            message.text = question;
            onYes = yes;
            transform.SetAsLastSibling();
            panel.Open();
        }

        private void Yes()
        {
            Action action = onYes;
            onYes = null;
            panel.Close();
            action?.Invoke();
        }

        private void No()
        {
            onYes = null;
            panel.Close();
        }

        public void CloseImmediate()
        {
            onYes = null;
            if (panel.IsOpen) panel.Close();
            gameObject.SetActive(false);
        }
    }
}
