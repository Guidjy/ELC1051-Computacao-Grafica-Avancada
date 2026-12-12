using Characters.Combat;
using Characters.Movement;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Menus
{
    /// <summary>
    /// The versus HUD: the round timer, health bars with a damage trail, round win markers, meter gauges, a centre banner
    /// ("ROUND 1", "FIGHT!", "K.O.") and a screen fade between rounds. Built from code by
    /// <see cref="MatchController"/>. Animations use scaled time, so they stop while paused.
    /// </summary>
    public class MatchHud : MonoBehaviour
    {
        private const float HealthWidth = 760f;
        private const float HealthHeight = 34f;
        private const float MeterWidth = 440f;
        private const float MeterHeight = 18f;

        private static readonly Color TrailColor = MenuStyle.Hex(0xE0533A);
        private static readonly Color LowHealthColor = MenuStyle.Hex(0xF08A3E);

        private class Side
        {
            public FighterController fighter;
            public bool left;
            public RectTransform healthFill;
            public Image healthImage;
            public RectTransform trail;
            public float trailValue = 1f;
            public float trailHoldUntil;
            public RectTransform meterFill;
            public Image meterImage;
            public TextMeshProUGUI meterText;
            public Image[] pips;
        }

        private readonly Side[] sides = new Side[2];
        private TextMeshProUGUI banner;
        private Image bannerBand;
        private Image fade;
        private TextMeshProUGUI timer;
        private int shownSeconds = -1;
        private float bannerStart;
        private float bannerDuration;
        private bool bannerHold;

        public static MatchHud Create(FighterController[] fighters, string[] names, int roundsToWin)
        {
            Canvas canvas = MenuUI.Canvas("MatchHud", 10);
            var hud = canvas.gameObject.AddComponent<MatchHud>();
            Transform root = canvas.transform;

            for (int i = 0; i < 2; i++) hud.sides[i] = hud.BuildSide(root, fighters[i], names[i], i == 0, roundsToWin);

            // Round timer, top centre between the health bars.
            Image timerBox = MenuUI.Panel("TimerBox", root, MenuStyle.PanelNavy, accent: false);
            timerBox.raycastTarget = false;
            MenuUI.Place(timerBox.rectTransform, new Vector2(0.5f, 1), new Vector2(150, 104), new Vector2(0, -24));
            hud.timer = MenuUI.Text("Timer", timerBox.transform, "", 84, MenuStyle.LampWhite,
                TextAlignmentOptions.Center, FontStyles.Bold);
            MenuUI.Stretch(hud.timer.rectTransform);

            hud.bannerBand = MenuUI.Image("BannerBand", root, MenuStyle.DeepNavy.WithAlpha(0f));
            RectTransform band = hud.bannerBand.rectTransform;
            band.anchorMin = new Vector2(0, 0.5f);
            band.anchorMax = new Vector2(1, 0.5f);
            band.sizeDelta = new Vector2(0, 200);
            band.anchoredPosition = new Vector2(0, 60);

            hud.banner = MenuUI.Text("Banner", root, "", 150, MenuStyle.LampWhite, TextAlignmentOptions.Center, FontStyles.Bold);
            hud.banner.characterSpacing = 14;
            hud.banner.outlineWidth = 0.18f;
            hud.banner.outlineColor = MenuStyle.DeepNavy;
            MenuUI.Place(hud.banner.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(1800, 220), new Vector2(0, 60));
            hud.banner.gameObject.SetActive(false);

            hud.fade = MenuUI.Image("Fade", root, MenuStyle.DeepNavy.WithAlpha(0f));
            MenuUI.Stretch(hud.fade.rectTransform);
            return hud;
        }

        private Side BuildSide(Transform root, FighterController fighter, string playerName, bool left, int roundsToWin)
        {
            var side = new Side { fighter = fighter, left = left };
            float outer = left ? 0f : 1f;
            float dir = left ? 1f : -1f; // towards the centre of the screen

            // Name over the bar, on the outer side.
            string character = fighter.Character != null ? fighter.Character.displayName.ToUpperInvariant() : "";
            TextMeshProUGUI name = MenuUI.Text("Name", root,
                $"<color=#{ColorUtility.ToHtmlStringRGB(MenuStyle.Yellow)}>{playerName}</color>  {character}", 32,
                MenuStyle.LampWhite, left ? TextAlignmentOptions.Left : TextAlignmentOptions.Right, FontStyles.Bold);
            name.richText = true;
            MenuUI.Place(name.rectTransform, new Vector2(outer, 1), new Vector2(HealthWidth, 40), new Vector2(dir * 64, -26));

            // Health bar.
            Image back = MenuUI.Image("HealthBack", root, MenuStyle.DeepNavy.WithAlpha(0.85f));
            MenuUI.Place(back.rectTransform, new Vector2(outer, 1), new Vector2(HealthWidth, HealthHeight), new Vector2(dir * 60, -70));
            Image trail = MenuUI.Image("Trail", back.transform, TrailColor);
            side.trail = trail.rectTransform;
            side.healthImage = MenuUI.Image("Fill", back.transform, MenuStyle.Yellow);
            side.healthFill = side.healthImage.rectTransform;
            MenuUI.Frame(back.rectTransform, 2f, MenuStyle.LightBlue.WithAlpha(0.6f));

            // Round markers under the bar, on the centre side.
            side.pips = new Image[roundsToWin];
            for (int i = 0; i < roundsToWin; i++)
            {
                Image pip = MenuUI.Image($"Round{i + 1}", back.transform, MenuStyle.DeepNavy.WithAlpha(0.9f));
                RectTransform rt = pip.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(left ? 1 : 0, 0);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(18, 18);
                rt.anchoredPosition = new Vector2(-dir * (16 + i * 30), -24);
                rt.localRotation = Quaternion.Euler(0, 0, 45);
                MenuUI.Frame(rt, 2f, MenuStyle.LightBlue);
                side.pips[i] = pip;
            }

            // Meter gauge at the bottom, on the outer side.
            Image meterBack = MenuUI.Image("MeterBack", root, MenuStyle.DeepNavy.WithAlpha(0.85f));
            MenuUI.Place(meterBack.rectTransform, new Vector2(outer, 0), new Vector2(MeterWidth, MeterHeight), new Vector2(dir * 60, 48));
            side.meterImage = MenuUI.Image("Fill", meterBack.transform, MenuStyle.LightBlue);
            side.meterFill = side.meterImage.rectTransform;
            FighterMeter meter = fighter.Meter;
            int max = meter != null ? meter.Max : 300;
            for (int mark = 100; mark < max; mark += 100)
            {
                Image tick = MenuUI.Image("Mark", meterBack.transform, MenuStyle.DeepNavy);
                RectTransform rt = tick.rectTransform;
                float x = (float)mark / max;
                rt.anchorMin = new Vector2(left ? x : 1 - x, 0);
                rt.anchorMax = new Vector2(left ? x : 1 - x, 1);
                rt.sizeDelta = new Vector2(3, 0);
                rt.anchoredPosition = Vector2.zero;
            }
            MenuUI.Frame(meterBack.rectTransform, 2f, MenuStyle.LightBlue.WithAlpha(0.6f));

            side.meterText = MenuUI.Text("MeterText", root, "", 34, MenuStyle.LampWhite,
                left ? TextAlignmentOptions.Left : TextAlignmentOptions.Right, FontStyles.Bold);
            MenuUI.Place(side.meterText.rectTransform, new Vector2(outer, 0), new Vector2(300, 44),
                new Vector2(dir * 60, 72));
            return side;
        }

        public void SetTimer(int seconds)
        {
            if (seconds == shownSeconds) return;
            shownSeconds = seconds;
            timer.text = seconds.ToString("00");
            timer.color = seconds <= 10 ? MenuStyle.Yellow : MenuStyle.LampWhite;
        }

        /// <param name="wins">Rounds won per side.</param>
        public void SetWins(int[] wins)
        {
            for (int s = 0; s < 2; s++)
            {
                for (int i = 0; i < sides[s].pips.Length; i++)
                {
                    sides[s].pips[i].color = i < wins[s] ? MenuStyle.Yellow : MenuStyle.DeepNavy.WithAlpha(0.9f);
                }
            }
        }

        /// <summary>Shows a banner. With a duration it fades out by itself; otherwise it stays until <see cref="HideBanner"/>.</summary>
        public void ShowBanner(string text, Color color, float duration = 0f)
        {
            banner.text = text;
            banner.color = color;
            banner.gameObject.SetActive(true);
            bannerStart = Time.time;
            bannerDuration = duration;
            bannerHold = duration <= 0f;
        }

        public void HideBanner()
        {
            banner.gameObject.SetActive(false);
            bannerBand.color = bannerBand.color.WithAlpha(0f);
        }

        /// <summary>Screen fade (0 = clear, 1 = covered).</summary>
        public float Fade
        {
            get => fade.color.a;
            set => fade.color = fade.color.WithAlpha(Mathf.Clamp01(value));
        }

        private void Update()
        {
            foreach (Side side in sides) UpdateSide(side);
            UpdateBanner();
        }

        private void UpdateSide(Side side)
        {
            FighterHealth health = side.fighter.Health;
            float value = health != null ? Mathf.Clamp01((float)health.Current / health.Max) : 1f;

            // The trail waits a moment, then catches up; it snaps up when health is restored.
            if (value >= side.trailValue) side.trailValue = value;
            else if (side.fighter.ComboHits > 0) side.trailHoldUntil = Time.time + 0.5f;
            else if (Time.time > side.trailHoldUntil) side.trailValue = Mathf.MoveTowards(side.trailValue, value, Time.deltaTime * 0.6f);

            // Health drains from the outer edge, so what's left sits by the centre of the screen.
            SetFill(side.healthFill, value, !side.left);
            SetFill(side.trail, side.trailValue, !side.left);
            side.healthImage.color = value <= 0.25f
                ? Color.Lerp(LowHealthColor, MenuStyle.Yellow, 0.5f + 0.5f * Mathf.Sin(Time.time * 10f))
                : MenuStyle.Yellow;

            FighterMeter meter = side.fighter.Meter;
            if (meter == null) return;
            float fill = Mathf.Clamp01(meter.Current / meter.Max);
            SetFill(side.meterFill, fill, side.left);
            bool full = meter.Current >= meter.Max - 0.01f;
            side.meterImage.color = full ? MenuStyle.Yellow : meter.Current >= 100f ? MenuStyle.LampWhite : MenuStyle.LightBlue;
            side.meterText.text = full ? "MAX" : $"{Mathf.FloorToInt(meter.Current)}%";
            side.meterText.color = full ? MenuStyle.Yellow : MenuStyle.LampWhite;
        }

        /// <param name="fromOuterLeft">Fill grows from the left edge (else from the right edge).</param>
        private static void SetFill(RectTransform rt, float t, bool fromOuterLeft)
        {
            rt.anchorMin = fromOuterLeft ? Vector2.zero : new Vector2(1f - t, 0f);
            rt.anchorMax = fromOuterLeft ? new Vector2(t, 1f) : Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        private void UpdateBanner()
        {
            if (!banner.gameObject.activeSelf) return;
            float t = Time.time - bannerStart;
            const float popIn = 0.15f;
            const float fadeOut = 0.25f;

            float alpha = Mathf.Clamp01(t / popIn);
            if (!bannerHold && t > bannerDuration - fadeOut) alpha = Mathf.Clamp01((bannerDuration - t) / fadeOut);
            if (!bannerHold && t >= bannerDuration)
            {
                HideBanner();
                return;
            }

            float scale = Mathf.Lerp(1.35f, 1f, Mathf.SmoothStep(0f, 1f, t / popIn));
            banner.rectTransform.localScale = new Vector3(scale, scale, 1f);
            banner.alpha = alpha;
            bannerBand.color = bannerBand.color.WithAlpha(0.55f * alpha);
        }
    }
}
