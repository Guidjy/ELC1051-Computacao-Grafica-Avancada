using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Menus
{
    /// <summary>Menu colours, taken from the backgrounds: navy night blues, lamp-light blues and a warm yellow.</summary>
    public static class MenuStyle
    {
        public static readonly Color DeepNavy = Hex(0x0B1033);
        public static readonly Color PanelNavy = Hex(0x141C4A, 0.88f);
        public static readonly Color MidBlue = Hex(0x26357A);
        public static readonly Color SteelBlue = Hex(0x3A4C9A);
        public static readonly Color LightBlue = Hex(0x8FB4FF);
        public static readonly Color LampWhite = Hex(0xD4E2FF);
        public static readonly Color Yellow = Hex(0xF2C14E);
        public static readonly Color DimText = Hex(0x6F7FB8);
        public static readonly Color Scrim = new(0.02f, 0.03f, 0.09f, 0.72f);

        public const float ReferenceWidth = 1920f;
        public const float ReferenceHeight = 1080f;

        public static Color Hex(int rgb, float alpha = 1f) =>
            new(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, alpha);

        public static Color WithAlpha(this Color c, float a) => new(c.r, c.g, c.b, a);

        private static Sprite radialGlow;

        /// <summary>White soft round spot, opaque in the middle and fading out at the edges.</summary>
        public static Sprite RadialGlow
        {
            get
            {
                if (radialGlow != null) return radialGlow;
                const int n = 128;
                var tex = new Texture2D(n, n, TextureFormat.RGBA32, false)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.HideAndDontSave,
                };
                for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    tex.SetPixel(x, y, new Color(1, 1, 1, a * a));
                }
                tex.Apply();
                return radialGlow = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
            }
        }

        private static Sprite horizontalFade;
        private static Sprite verticalFade;

        /// <summary>White, opaque on the left and fading to transparent on the right (tint it with Image.color).</summary>
        public static Sprite HorizontalFade => horizontalFade ??= MakeFade(true);
        /// <summary>White, opaque at the bottom and fading to transparent at the top.</summary>
        public static Sprite VerticalFade => verticalFade ??= MakeFade(false);

        private static Sprite MakeFade(bool horizontal)
        {
            const int n = 64;
            var tex = new Texture2D(horizontal ? n : 1, horizontal ? 1 : n, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
            for (int i = 0; i < n; i++)
            {
                float t = i / (n - 1f);
                var c = new Color(1, 1, 1, Mathf.SmoothStep(1f, 0f, t));
                if (horizontal) tex.SetPixel(i, 0, c);
                else tex.SetPixel(0, i, c);
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        }
    }

    /// <summary>Builds uGUI elements from code, so the menus need no hand-made prefabs.</summary>
    public static class MenuUI
    {
        public static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5; // UI
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        public static Canvas Canvas(string name, int sortingOrder, Transform parent = null)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5;
            if (parent != null) go.transform.SetParent(parent, false);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(MenuStyle.ReferenceWidth, MenuStyle.ReferenceHeight);
            scaler.matchWidthOrHeight = 0.5f;
            go.AddComponent<GraphicRaycaster>();
            return canvas;
        }

        /// <summary>Stretches to the parent, inset by the given margins.</summary>
        public static RectTransform Stretch(RectTransform rt, float left = 0, float bottom = 0, float right = 0, float top = 0)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
            return rt;
        }

        /// <summary>Anchors and pivots at one point of the parent (0..1), then sizes and offsets.</summary>
        public static RectTransform Place(RectTransform rt, Vector2 anchor, Vector2 size, Vector2 position, Vector2? pivot = null)
        {
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = pivot ?? anchor;
            rt.sizeDelta = size;
            rt.anchoredPosition = position;
            return rt;
        }

        public static Image Image(string name, Transform parent, Color color, Sprite sprite = null, bool raycast = false)
        {
            RectTransform rt = Rect(name, parent);
            var image = rt.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }

        /// <summary>Full-screen background that keeps its aspect and covers the screen.</summary>
        public static Image Background(Transform parent, Sprite sprite)
        {
            Image image = Image("Background", parent, Color.white, sprite);
            Stretch(image.rectTransform);
            if (sprite != null)
            {
                var fitter = image.gameObject.AddComponent<AspectRatioFitter>();
                fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
                fitter.aspectRatio = sprite.rect.width / sprite.rect.height;
            }
            return image;
        }

        public static TextMeshProUGUI Text(string name, Transform parent, string text, float size, Color color,
            TextAlignmentOptions alignment = TextAlignmentOptions.Left, FontStyles style = FontStyles.Normal)
        {
            RectTransform rt = Rect(name, parent);
            var tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = size;
            tmp.color = color;
            tmp.alignment = alignment;
            tmp.fontStyle = style;
            tmp.raycastTarget = false;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Overflow;
            return tmp;
        }

        /// <summary>A navy panel with a thin light-blue frame and a yellow accent strip along its top edge.</summary>
        public static Image Panel(string name, Transform parent, Color? fill = null, bool accent = true)
        {
            Image panel = Image(name, parent, fill ?? MenuStyle.PanelNavy, raycast: true);
            Frame(panel.rectTransform, 2f, MenuStyle.LightBlue.WithAlpha(0.35f));
            if (accent)
            {
                Image strip = Image("Accent", panel.transform, MenuStyle.Yellow);
                RectTransform rt = strip.rectTransform;
                rt.anchorMin = new Vector2(0, 1);
                rt.anchorMax = new Vector2(1, 1);
                rt.pivot = new Vector2(0.5f, 1);
                rt.sizeDelta = new Vector2(0, 4);
                rt.anchoredPosition = Vector2.zero;
            }
            return panel;
        }

        /// <summary>Draws a rectangular outline just inside <paramref name="target"/>.</summary>
        public static void Frame(RectTransform target, float thickness, Color color)
        {
            void Edge(string name, Vector2 min, Vector2 max, Vector2 size)
            {
                Image e = Image(name, target, color);
                RectTransform rt = e.rectTransform;
                rt.anchorMin = min;
                rt.anchorMax = max;
                rt.pivot = new Vector2(min.x, min.y);
                rt.sizeDelta = size;
                rt.anchoredPosition = Vector2.zero;
            }
            Edge("FrameBottom", new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, thickness));
            Edge("FrameTop", new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, thickness));
            Edge("FrameLeft", new Vector2(0, 0), new Vector2(0, 1), new Vector2(thickness, 0));
            Edge("FrameRight", new Vector2(1, 0), new Vector2(1, 1), new Vector2(thickness, 0));
        }

        public static MenuButton Button(string name, Transform parent, string label, System.Action onClick,
            float fontSize = 40f, string value = null)
        {
            RectTransform rt = Rect(name, parent);
            var button = rt.gameObject.AddComponent<MenuButton>();
            button.Build(label, fontSize, value);
            if (onClick != null) button.Clicked += onClick;
            return button;
        }
    }
}
