using System.Collections.Generic;
using Characters.InputHandling;
using Characters.Movement;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Characters.Combat
{
    /// <summary>
    /// Training overlay. F1 toggles hurtboxes (green), hitboxes (red) and throw range (yellow) in the game view;
    /// F2 toggles the HUD: health and meter bars, combo counter, state, and the current move with its frame
    /// number. F3 fills both fighters' meter.
    /// Key presses are detected by comparing with the previous frame, because input events are processed in
    /// FixedUpdate and wasPressedThisFrame isn't reliable in Update/OnGUI.
    /// </summary>
    public class BoxDebugView : MonoBehaviour
    {
        [SerializeField] private bool showBoxes = true;
        [SerializeField] private bool showHud = true;
        [SerializeField] private int fontSize = 14;

        private static readonly Color HurtColor = new(0.2f, 1f, 0.3f, 1f);
        private static readonly Color HitColor = new(1f, 0.2f, 0.2f, 1f);
        private static readonly Color ThrowColor = new(1f, 0.9f, 0.2f, 1f);

        private readonly List<Rect> rects = new();
        private bool f1WasDown;
        private bool f2WasDown;
        private bool f3WasDown;
        private GUIStyle style;
        private string lastEvent = "";
        private float lastEventTime = -10f;

        public bool ShowBoxes { get => showBoxes; set => showBoxes = value; }
        public bool ShowHud { get => showHud; set => showHud = value; }

        private void OnEnable()
        {
            if (CombatSystem.Instance != null) CombatSystem.Instance.HitResolved += OnHit;
        }

        private void Start()
        {
            if (CombatSystem.Instance != null)
            {
                CombatSystem.Instance.HitResolved -= OnHit;
                CombatSystem.Instance.HitResolved += OnHit;
            }
        }

        private void OnDisable()
        {
            if (CombatSystem.Instance != null) CombatSystem.Instance.HitResolved -= OnHit;
        }

        private void OnHit(HitEvent e)
        {
            string who = SlotName(e.Attacker);
            lastEvent = e.Throw ? $"{who} THROW {e.Damage}"
                      : e.Blocked ? $"{who} blocked"
                      : e.CounterHit ? $"{who} COUNTER HIT {e.Damage}"
                      : $"{who} hit {e.Damage}";
            lastEventTime = Time.unscaledTime;
        }

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null) return;

            bool f1 = keyboard.f1Key.isPressed;
            bool f2 = keyboard.f2Key.isPressed;
            if (f1 && !f1WasDown) showBoxes = !showBoxes;
            if (f2 && !f2WasDown) showHud = !showHud;
            bool f3 = keyboard.f3Key.isPressed;
            if (f3 && !f3WasDown && CombatSystem.Instance != null)
            {
                foreach (FighterController f in CombatSystem.Instance.Fighters) f?.Meter?.Fill();
            }
            f1WasDown = f1;
            f2WasDown = f2;
            f3WasDown = f3;
        }

        private void OnGUI()
        {
            CombatSystem combat = CombatSystem.Instance;
            if (combat == null) return;
            if (Time.timeScale == 0f) return; // paused: OnGUI would draw over the pause menu and settings
            style ??= new GUIStyle(GUI.skin.label) { fontSize = fontSize, richText = false };

            Camera cam = Camera.main;
            foreach (FighterController fighter in combat.Fighters)
            {
                if (fighter == null) continue;
                if (showBoxes && cam != null) DrawBoxes(cam, fighter);
            }
            if (showBoxes && cam != null)
            {
                foreach (Projectile p in combat.Projectiles)
                {
                    if (!p.Alive) continue;
                    CombatSystem.GetHitboxes(p, rects);
                    foreach (Rect r in rects) DrawWorldRect(cam, r, p.transform.position.z, HitColor);
                }
            }
            if (showHud) DrawHud(combat.Fighters);
        }

        // ---------------------------------------------------------------- boxes

        private void DrawBoxes(Camera cam, FighterController fighter)
        {
            float z = fighter.transform.position.z;

            if (!fighter.IsStrikeInvulnerable)
            {
                CombatSystem.GetHurtboxes(fighter, rects);
                foreach (Rect r in rects) DrawWorldRect(cam, r, z, HurtColor);
            }

            CombatSystem.GetHitboxes(fighter, rects);
            foreach (Rect r in rects) DrawWorldRect(cam, r, z, HitColor);

            MoveData move = fighter.CurrentMove;
            if (move != null && move.isThrow && fighter.Character != null && fighter.Animator.CurrentFrame?.hitIndex >= 0)
            {
                float range = fighter.Character.throwRange;
                Vector3 p = fighter.transform.position;
                Rect r = Rect.MinMaxRect(
                    p.x + (fighter.FacingRight ? 0f : -range), p.y - 0.8f,
                    p.x + (fighter.FacingRight ? range : 0f), p.y + 0.8f);
                DrawWorldRect(cam, r, z, ThrowColor);
            }
        }

        private static void DrawWorldRect(Camera cam, Rect world, float z, Color color)
        {
            Vector3 a = cam.WorldToScreenPoint(new Vector3(world.xMin, world.yMin, z));
            Vector3 b = cam.WorldToScreenPoint(new Vector3(world.xMax, world.yMax, z));
            if (a.z < 0f || b.z < 0f) return;

            Rect screen = Rect.MinMaxRect(
                Mathf.Min(a.x, b.x), Screen.height - Mathf.Max(a.y, b.y),
                Mathf.Max(a.x, b.x), Screen.height - Mathf.Min(a.y, b.y));

            Color old = GUI.color;
            GUI.color = new Color(color.r, color.g, color.b, 0.25f);
            GUI.DrawTexture(screen, Texture2D.whiteTexture);
            GUI.color = color;
            const float t = 1.5f;
            GUI.DrawTexture(new Rect(screen.xMin, screen.yMin, screen.width, t), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(screen.xMin, screen.yMax - t, screen.width, t), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(screen.xMin, screen.yMin, t, screen.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(screen.xMax - t, screen.yMin, t, screen.height), Texture2D.whiteTexture);
            GUI.color = old;
        }

        // ---------------------------------------------------------------- HUD

        private void DrawHud(IReadOnlyList<FighterController> fighters)
        {
            const float margin = 10f;
            const float barHeight = 16f;
            float barWidth = Screen.width * 0.38f;

            foreach (FighterController fighter in fighters)
            {
                if (fighter == null) continue;
                bool left = SlotIndex(fighter) != 1 && (SlotIndex(fighter) == 0 || fighter == fighters[0]);
                float x = left ? margin : Screen.width - margin - barWidth;

                FighterHealth health = fighter.Health;
                float fill = health != null ? (float)health.Current / health.Max : 1f;
                Color old = GUI.color;
                GUI.color = new Color(0f, 0f, 0f, 0.6f);
                GUI.DrawTexture(new Rect(x, margin, barWidth, barHeight), Texture2D.whiteTexture);
                GUI.color = new Color(1f, 0.8f, 0.15f);
                float w = barWidth * Mathf.Clamp01(fill);
                GUI.DrawTexture(new Rect(left ? x + barWidth - w : x, margin, w, barHeight), Texture2D.whiteTexture);
                GUI.color = old;

                FighterMeter meter = fighter.Meter;
                if (meter != null) DrawMeter(meter, x, margin + barHeight + 2f, barWidth, left);

                string text = $"{SlotName(fighter)}  {health?.Current ?? 0}/{health?.Max ?? 0}   {fighter.State}";
                MoveData move = fighter.CurrentMove;
                if (move != null) text += $"  {move.displayName} f{fighter.MoveTick + 1}{Phase(move, fighter.MoveTick)}";
                if (fighter.ComboHits > 0) text += $"\n{fighter.ComboHits} HITS  {fighter.ComboDamage} dmg";
                else if (fighter.LastComboHits > 0) text += $"\nlast combo: {fighter.LastComboHits} hits {fighter.LastComboDamage} dmg";

                style.alignment = left ? TextAnchor.UpperLeft : TextAnchor.UpperRight;
                GUI.Label(new Rect(x, margin + barHeight + 12f, barWidth, 44f), text, style);
            }

            if (Time.unscaledTime - lastEventTime < 1.5f)
            {
                style.alignment = TextAnchor.UpperCenter;
                GUI.Label(new Rect(0f, margin + barHeight + 2f, Screen.width, 24f), lastEvent, style);
            }
            style.alignment = TextAnchor.UpperLeft;
        }

        /// <summary>A thin bar with a mark every 100 (one Arc Drive) and the value.</summary>
        private void DrawMeter(FighterMeter meter, float x, float y, float width, bool left)
        {
            const float height = 7f;
            float barWidth = width * 0.6f;
            float bx = left ? x : x + width - barWidth;
            float fill = Mathf.Clamp01(meter.Current / meter.Max);

            Color old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.DrawTexture(new Rect(bx, y, barWidth, height), Texture2D.whiteTexture);
            GUI.color = meter.Current >= 100f ? new Color(0.35f, 0.75f, 1f) : new Color(0.25f, 0.45f, 0.8f);
            float w = barWidth * fill;
            GUI.DrawTexture(new Rect(left ? bx : bx + barWidth - w, y, w, height), Texture2D.whiteTexture);
            GUI.color = new Color(1f, 1f, 1f, 0.7f);
            for (int mark = 100; mark < meter.Max; mark += 100)
            {
                float mx = barWidth * mark / meter.Max;
                GUI.DrawTexture(new Rect(left ? bx + mx : bx + barWidth - mx, y, 1f, height), Texture2D.whiteTexture);
            }
            GUI.color = old;

            int saved = style.fontSize;
            style.fontSize = Mathf.Max(9, fontSize - 4);
            style.alignment = left ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;
            float labelX = left ? bx + barWidth + 6f : bx - 66f;
            GUI.Label(new Rect(labelX, y - 4f, 60f, 14f), $"{meter.Current:0}%", style);
            style.fontSize = saved;
        }

        private static string Phase(MoveData move, int tick)
        {
            int first = move.FirstActiveTick;
            int end = move.LastActiveTickExclusive;
            if (first < 0) return "";
            return tick < first ? " (startup)" : tick < end ? " (active)" : " (recovery)";
        }

        private static int SlotIndex(FighterController fighter)
        {
            FighterInput input = fighter.GetComponent<FighterInput>();
            return input != null ? input.SlotIndex : -1;
        }

        private static string SlotName(FighterController fighter)
        {
            int slot = SlotIndex(fighter);
            return slot >= 0 ? $"P{slot + 1}" : fighter.name;
        }
    }
}
