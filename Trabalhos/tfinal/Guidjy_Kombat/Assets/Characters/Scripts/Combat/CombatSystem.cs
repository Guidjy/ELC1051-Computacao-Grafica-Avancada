using System;
using System.Collections.Generic;
using System.Linq;
using Characters.Movement;
using Characters.States;
using UnityEngine;

namespace Characters.Combat
{
    /// <summary>A resolved hit, for effects and the HUD.</summary>
    public readonly struct HitEvent
    {
        public readonly FighterController Attacker;
        public readonly FighterController Defender;
        public readonly Vector2 Point;
        public readonly bool Blocked;
        public readonly bool CounterHit;
        public readonly bool Throw;
        public readonly int Damage;

        public HitEvent(FighterController attacker, FighterController defender, Vector2 point, bool blocked,
            bool counterHit, bool isThrow, int damage)
        {
            Attacker = attacker;
            Defender = defender;
            Point = point;
            Blocked = blocked;
            CounterHit = counterHit;
            Throw = isThrow;
            Damage = damage;
        }
    }

    /// <summary>
    /// Hit detection and resolution. Runs once per fixed tick after both fighters have stepped
    /// (execution order 100), so it sees this tick's frames:
    ///   1. each fighter's active hitboxes are tested against the other's hurtboxes (plain AABB tests,
    ///      no Unity triggers, so the result doesn't depend on physics timing),
    ///   2. both results are applied, so simultaneous hits trade,
    ///   3. a hit is blocked if the defender can guard it, otherwise it deals scaled damage.
    /// Throws connect on their active frame if the opponent is in range and throwable.
    /// Creates itself after the first scene load when the scene has fighters.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class CombatSystem : MonoBehaviour
    {
        [Header("Damage scaling")]
        [Tooltip("Damage lost per hit already in the combo (0.08 = 8%).")]
        [SerializeField] private float scalingPerHit = 0.08f;
        [SerializeField] private float minScaling = 0.3f;
        [SerializeField] private float counterHitDamage = 1.1f;
        [SerializeField] private int counterHitExtraHitstop = 3;

        private FighterController[] fighters = Array.Empty<FighterController>();
        private readonly List<Rect> hitRects = new();
        private readonly List<Rect> hurtRects = new();

        public static CombatSystem Instance { get; private set; }
        public IReadOnlyList<FighterController> Fighters => fighters;
        public event Action<HitEvent> HitResolved;

        private struct PendingHit
        {
            public FighterController attacker;
            public FighterController defender;
            public MoveData move;
            public int hitIndex;
            public Vector2 point;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnsureExists()
        {
            if (FindAnyObjectByType<CombatSystem>() != null) return;
            if (FindObjectsByType<FighterController>().Length == 0) return;
            GameObject go = new(nameof(CombatSystem));
            go.AddComponent<CombatSystem>();
            go.AddComponent<BoxDebugView>();
        }

        private void Awake() => Instance = this;

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Start()
        {
            fighters = FindObjectsByType<FighterController>().OrderBy(f => f.transform.position.x).ToArray();
            if (fighters.Length != 2)
            {
                Debug.LogWarning($"{nameof(CombatSystem)}: expected two fighters, found {fighters.Length}.", this);
            }
        }

        private void FixedUpdate()
        {
            if (fighters.Length != 2) return;

            PendingHit? first = Check(fighters[0], fighters[1]);
            PendingHit? second = Check(fighters[1], fighters[0]);

            if (first.HasValue) Resolve(first.Value);
            if (second.HasValue) Resolve(second.Value);
        }

        // ---------------------------------------------------------------- detection

        private PendingHit? Check(FighterController attacker, FighterController defender)
        {
            if (attacker.InHitstop || !attacker.isActiveAndEnabled) return null;

            MoveData move = attacker.CurrentMove;
            SequenceFrame frame = attacker.Animator.CurrentFrame;
            if (move == null || frame == null) return null;
            if (frame.hitIndex < 0 || frame.hitIndex >= move.hits.Count) return null;
            if (attacker.HasHitIndexLanded(frame.hitIndex)) return null;

            if (move.isThrow)
            {
                if (!attacker.ThrowReaches(move)) return null;
                Vector2 mid = (attacker.transform.position + defender.transform.position) * 0.5f;
                return new PendingHit { attacker = attacker, defender = defender, move = move, hitIndex = frame.hitIndex, point = mid };
            }

            if (defender.IsStrikeInvulnerable) return null;

            GetHitboxes(attacker, hitRects);
            GetHurtboxes(defender, hurtRects);
            foreach (Rect hit in hitRects)
            {
                foreach (Rect hurt in hurtRects)
                {
                    if (!hit.Overlaps(hurt)) continue;

                    Rect overlap = Rect.MinMaxRect(
                        Mathf.Max(hit.xMin, hurt.xMin), Mathf.Max(hit.yMin, hurt.yMin),
                        Mathf.Min(hit.xMax, hurt.xMax), Mathf.Min(hit.yMax, hurt.yMax));
                    return new PendingHit
                    {
                        attacker = attacker, defender = defender, move = move,
                        hitIndex = frame.hitIndex, point = overlap.center,
                    };
                }
            }
            return null;
        }

        // ---------------------------------------------------------------- resolution

        private void Resolve(PendingHit p)
        {
            HitData hit = p.move.hits[p.hitIndex];
            FighterController attacker = p.attacker;
            FighterController defender = p.defender;
            int away = defender.transform.position.x >= attacker.transform.position.x ? 1 : -1;
            bool defenderCornered = defender.IsGrounded && defender.AtWall(away);

            if (!p.move.isThrow && defender.CanBlock(hit))
            {
                defender.TakeBlock(hit, attacker, hit.hitstop);
                attacker.OnAttackContact(p.hitIndex, false, hit.hitstop);
                if (defenderCornered) attacker.AddPush(-away * hit.pushback);
                HitResolved?.Invoke(new HitEvent(attacker, defender, p.point, true, false, p.move.isThrow, 0));
                return;
            }

            bool counter = !p.move.isThrow && defender.State == FighterState.Attack;
            float scale = defender.ComboProration * Mathf.Max(minScaling, 1f - scalingPerHit * defender.ComboHits);
            int damage = Mathf.Max(1, Mathf.RoundToInt(hit.damage * scale * (counter ? counterHitDamage : 1f)));
            int stop = hit.hitstop + (counter ? counterHitExtraHitstop : 0);

            defender.TakeHit(hit, damage, attacker, counter, stop);
            attacker.OnAttackContact(p.hitIndex, true, stop);
            if (defenderCornered && hit.launch == Vector2.zero) attacker.AddPush(-away * hit.pushback);

            HitResolved?.Invoke(new HitEvent(attacker, defender, p.point, false, counter, p.move.isThrow, damage));
        }

        // ---------------------------------------------------------------- boxes in world space

        /// <summary>World-space hurtboxes of the fighter's current frame (empty while invulnerable).</summary>
        public static void GetHurtboxes(FighterController fighter, List<Rect> result)
        {
            result.Clear();
            SequenceFrame frame = fighter.Animator.CurrentFrame;
            if (frame?.hurtboxes == null) return;
            foreach (Box box in frame.hurtboxes) result.Add(ToWorld(fighter, box));
        }

        /// <summary>World-space hitboxes of the fighter's current frame, if it is an active attack frame.</summary>
        public static void GetHitboxes(FighterController fighter, List<Rect> result)
        {
            result.Clear();
            SequenceFrame frame = fighter.Animator.CurrentFrame;
            if (fighter.CurrentMove == null || frame == null || !frame.HasHit) return;
            foreach (Box box in frame.hitboxes) result.Add(ToWorld(fighter, box));
        }

        private static Rect ToWorld(FighterController fighter, Box box)
        {
            SpriteAnimator anim = fighter.Animator;
            return BoxSpace.ToWorld(box, fighter.transform.position, anim.CanvasSize, anim.UnitsPerPixel, fighter.FacingRight);
        }
    }
}
