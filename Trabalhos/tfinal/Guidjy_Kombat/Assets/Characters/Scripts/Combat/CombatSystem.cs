using System;
using System.Collections.Generic;
using System.Linq;
using Characters.InputHandling;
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
        /// <summary>The attacker's move, or the move that fired the projectile (null if unknown).</summary>
        public readonly MoveData Move;
        public readonly bool FromProjectile;

        public HitEvent(FighterController attacker, FighterController defender, Vector2 point, bool blocked,
            bool counterHit, bool isThrow, int damage, MoveData move = null, bool fromProjectile = false)
        {
            Move = move;
            FromProjectile = fromProjectile;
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
    ///   1. pushboxes are separated, delayed spawns are created and projectiles advance one tick,
    ///   2. each fighter's active hitboxes and each projectile's are tested against the opponent's hurtboxes
    ///      (plain AABB tests, no Unity triggers, so the result doesn't depend on physics timing), and opposing
    ///      projectiles that touch clash,
    ///   3. all results are applied together, so simultaneous hits trade; a hit is blocked if the defender can
    ///      guard it, otherwise it deals scaled damage. Both sides gain meter.
    /// Throws connect on their active frame if the opponent is in range and throwable.
    /// A superflash freezes both fighters and every projectile.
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
        private readonly List<Rect> otherRects = new();
        private readonly List<PendingHit> pendingHits = new();

        private readonly List<Projectile> projectiles = new();
        private readonly Stack<Projectile> pool = new();
        private readonly List<DelayedSpawn> delayedSpawns = new();
        private Transform projectileRoot;

        public static CombatSystem Instance { get; private set; }
        public IReadOnlyList<FighterController> Fighters => fighters;
        public IReadOnlyList<Projectile> Projectiles => projectiles;
        /// <summary>Ticks left in the current superflash (0 when none).</summary>
        public int SuperflashTicks { get; private set; }
        public int SuperflashLength { get; private set; }
        public FighterController SuperflashOwner { get; private set; }
        public event Action<HitEvent> HitResolved;
        /// <summary>A move created a projectile spawn (once per spawn, not per projectile of a wave). For sounds.</summary>
        public event Action<FighterController, MoveData, SpawnData> SpawnStarted;

        private struct PendingHit
        {
            public FighterController attacker;
            public FighterController defender;
            public HitData hit;
            public MoveData move;          // the attacker's move, or the projectile's source move
            public int hitIndex;           // melee only
            public Projectile projectile;  // null for melee and throws
            public Vector2 point;
        }

        private struct DelayedSpawn
        {
            public FighterController owner;
            public MoveData move;
            public SpawnData spawn;
            public Vector2 origin;
            public bool facingRight;
            public int index;
            public int ticksLeft;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void HookSceneLoads()
        {
            // Every scene load, not just the first: the game now boots into the menus.
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene,
            UnityEngine.SceneManagement.LoadSceneMode mode) => EnsureExists();

        private static void EnsureExists()
        {
            if (FindAnyObjectByType<CombatSystem>() != null) return;
            if (FindObjectsByType<FighterController>().Length == 0) return;
            GameObject go = new(nameof(CombatSystem));
            go.AddComponent<CombatSystem>();
            go.AddComponent<BoxDebugView>();
            go.AddComponent<SuperflashOverlay>();
        }

        private void Awake()
        {
            Instance = this;
            projectileRoot = new GameObject("Projectiles").transform;
            projectileRoot.SetParent(transform, false);
        }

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
                return;
            }

            // Fighters never collide physically (capsules snag and shove each other into the air);
            // ResolvePushboxes keeps them apart horizontally instead, like a fighting game's pushboxes.
            if (fighters[0].BodyCollider != null && fighters[1].BodyCollider != null)
            {
                Physics.IgnoreCollision(fighters[0].BodyCollider, fighters[1].BodyCollider, true);
            }
        }

        private void FixedUpdate()
        {
            if (fighters.Length != 2) return;

            ResolvePushboxes(fighters[0], fighters[1]);

            if (SuperflashTicks > 0)
            {
                SuperflashTicks--;
                if (SuperflashTicks == 0) SuperflashOwner = null;
            }
            else
            {
                TickDelayedSpawns();
                TickProjectiles();
            }

            pendingHits.Clear();
            Check(fighters[0], fighters[1]);
            Check(fighters[1], fighters[0]);
            CheckProjectiles();
            ClashProjectiles();

            foreach (PendingHit p in pendingHits) Resolve(p);
            RemoveDeadProjectiles();
        }

        // ---------------------------------------------------------------- pushboxes

        /// <summary>
        /// Separates the fighters' pushboxes where they will be after this tick's physics step, by moving them
        /// apart horizontally (half each; a fighter against a wall passes its share to the other).
        /// Positions are corrected directly, so the separation never leaks into the fighters' momentum.
        /// </summary>
        private static void ResolvePushboxes(FighterController a, FighterController b)
        {
            float dt = Time.fixedDeltaTime;
            Vector2 posA = a.Body.position;
            Vector2 posB = b.Body.position;
            Vector2 nextA = posA + (Vector2)a.Body.linearVelocity * dt;
            Vector2 nextB = posB + (Vector2)b.Body.linearVelocity * dt;

            Rect boxA = a.PushboxAt(nextA);
            Rect boxB = b.PushboxAt(nextB);
            if (!boxA.Overlaps(boxB)) return;

            // Sides come from the current positions, so a fighter jumping over the other keeps its side until
            // it has actually crossed.
            float side = Mathf.Abs(posB.x - posA.x) > 0.001f ? Mathf.Sign(posB.x - posA.x)
                       : (a.FacingRight ? 1f : -1f);
            float minGap = (boxA.width + boxB.width) * 0.5f;
            float centre = (nextA.x + nextB.x) * 0.5f;

            float newA = Mathf.Clamp(centre - side * minGap * 0.5f, a.MinX, a.MaxX);
            float newB = Mathf.Clamp(newA + side * minGap, b.MinX, b.MaxX);
            newA = Mathf.Clamp(newB - side * minGap, a.MinX, a.MaxX);

            Shift(a, newA - nextA.x);
            Shift(b, newB - nextB.x);
        }

        private static void Shift(FighterController fighter, float dx)
        {
            if (Mathf.Abs(dx) < 1e-5f) return;
            Vector3 p = fighter.Body.position;
            p.x += dx;
            fighter.Body.position = p;
            fighter.transform.position = p;
        }

        // ---------------------------------------------------------------- superflash

        /// <summary>Freezes both fighters and all projectiles for <paramref name="ticks"/> (super / EX flash).</summary>
        public void Superflash(FighterController owner, int ticks)
        {
            if (ticks <= 0) return;
            SuperflashTicks = Mathf.Max(SuperflashTicks, ticks);
            SuperflashLength = SuperflashTicks;
            SuperflashOwner = owner;
            foreach (FighterController f in fighters) f.Freeze(ticks);
        }

        // ---------------------------------------------------------------- projectiles

        /// <summary>Creates a move's spawn (all of it now, or the first now and the rest after their delays).</summary>
        public void Spawn(FighterController owner, SpawnData spawn, MoveData move)
        {
            if (spawn?.projectile == null) return;
            SpawnStarted?.Invoke(owner, move, spawn);
            Vector2 origin = owner.transform.position;
            for (int i = 0; i < Mathf.Max(1, spawn.count); i++)
            {
                int delay = i * Mathf.Max(0, spawn.interval);
                if (delay == 0)
                {
                    CreateFromSpawn(owner, move, spawn, origin, owner.FacingRight, i);
                }
                else
                {
                    delayedSpawns.Add(new DelayedSpawn
                    {
                        owner = owner, move = move, spawn = spawn, origin = origin,
                        facingRight = owner.FacingRight, index = i, ticksLeft = delay,
                    });
                }
            }
        }

        private void CreateFromSpawn(FighterController owner, MoveData move, SpawnData spawn, Vector2 origin,
            bool facingRight, int index)
        {
            float upp = owner.Animator.UnitsPerPixel;
            int facing = facingRight ? 1 : -1;
            Vector2 px = spawn.offset + spawn.step * index;
            Vector2 position = origin + new Vector2(px.x * facing, px.y) * upp;
            // Followers (beams) take the fighter's current position as their origin, so they stay attached.
            if (spawn.projectile.followOwner && index == 0) position = (Vector2)owner.transform.position + new Vector2(px.x * facing, px.y) * upp;
            Buttons hold = spawn.projectile.heldDormant ? Buttons.Attacks
                         : spawn.projectile.pushWhileHeld && move != null ? move.button
                         : Buttons.None;
            Create(spawn.projectile, owner, move, position, facingRight, hold);
        }

        /// <summary>Creates one projectile now.</summary>
        public Projectile Create(ProjectileData data, FighterController owner, MoveData source, Vector2 position,
            bool facingRight, Buttons holdButton)
        {
            if (data == null || owner == null) return null;

            if (data.maxPerOwner > 0)
            {
                List<Projectile> same = projectiles.Where(p => p.Alive && p.Owner == owner && p.Data == data).ToList();
                for (int i = 0; i <= same.Count - data.maxPerOwner; i++) same[i].Kill();
            }

            Projectile projectile = pool.Count > 0 ? pool.Pop() : CreateProjectileObject();
            projectile.Init(data, owner, source, position, facingRight, holdButton);
            projectiles.Add(projectile);
            return projectile;
        }

        private Projectile CreateProjectileObject()
        {
            GameObject go = new("Projectile");
            go.transform.SetParent(projectileRoot, false);
            return go.AddComponent<Projectile>();
        }

        /// <summary>Removes the owner's projectiles that vanish when it gets hit (beams).</summary>
        public void OnFighterHit(FighterController fighter)
        {
            foreach (Projectile p in projectiles)
            {
                if (p.Alive && p.Owner == fighter && p.Data.vanishWhenOwnerHit) p.Kill();
            }
            delayedSpawns.RemoveAll(d => d.owner == fighter && d.spawn.projectile.vanishWhenOwnerHit);
        }

        private void TickDelayedSpawns()
        {
            for (int i = delayedSpawns.Count - 1; i >= 0; i--)
            {
                DelayedSpawn d = delayedSpawns[i];
                d.ticksLeft--;
                if (d.ticksLeft > 0)
                {
                    delayedSpawns[i] = d;
                    continue;
                }
                delayedSpawns.RemoveAt(i);
                if (d.owner != null) CreateFromSpawn(d.owner, d.move, d.spawn, d.origin, d.facingRight, d.index);
            }
        }

        private void TickProjectiles()
        {
            // Iterate over a snapshot: ticking can create projectiles (detonations, children).
            int count = projectiles.Count;
            for (int i = 0; i < count; i++)
            {
                Projectile p = projectiles[i];
                if (p.Alive && !p.Tick(this)) p.Kill();
            }
            // Created while ticking (detonations, children): this tick is already their tick 0.
            for (int i = count; i < projectiles.Count; i++) projectiles[i].JustSpawned = false;
        }

        private void RemoveDeadProjectiles()
        {
            for (int i = projectiles.Count - 1; i >= 0; i--)
            {
                Projectile p = projectiles[i];
                if (p.Alive) continue;
                projectiles.RemoveAt(i);
                p.gameObject.SetActive(false);
                pool.Push(p);
            }
        }

        /// <summary>Clears projectiles and any superflash in progress (a new round).</summary>
        public void ResetForRound()
        {
            ClearProjectiles();
            SuperflashTicks = 0;
            SuperflashOwner = null;
        }

        public void ClearProjectiles()
        {
            foreach (Projectile p in projectiles) p.Kill();
            delayedSpawns.Clear();
            RemoveDeadProjectiles();
        }

        // ---------------------------------------------------------------- detection

        private void Check(FighterController attacker, FighterController defender)
        {
            if (attacker.InHitstop || !attacker.isActiveAndEnabled) return;

            MoveData move = attacker.CurrentMove;
            SequenceFrame frame = attacker.Animator.CurrentFrame;
            if (move == null || frame == null) return;
            if (frame.hitIndex < 0 || frame.hitIndex >= move.hits.Count) return;
            if (attacker.HasHitIndexLanded(frame.hitIndex)) return;

            if (move.isThrow)
            {
                if (!attacker.ThrowReaches(move)) return;
                Vector2 mid = (attacker.transform.position + defender.transform.position) * 0.5f;
                pendingHits.Add(new PendingHit
                {
                    attacker = attacker, defender = defender, hit = move.hits[frame.hitIndex], move = move,
                    hitIndex = frame.hitIndex, point = mid,
                });
                return;
            }

            if (defender.IsStrikeInvulnerable) return;

            GetHitboxes(attacker, hitRects);
            GetHurtboxes(defender, hurtRects);
            if (Overlap(hitRects, hurtRects, out Vector2 point))
            {
                pendingHits.Add(new PendingHit
                {
                    attacker = attacker, defender = defender, hit = move.hits[frame.hitIndex], move = move,
                    hitIndex = frame.hitIndex, point = point,
                });
            }
        }

        private void CheckProjectiles()
        {
            foreach (Projectile p in projectiles)
            {
                if (!p.CanHit) continue;
                FighterController defender = p.Owner != null ? p.Owner.Opponent : null;
                if (defender == null || defender.IsStrikeInvulnerable) continue;

                HitData hit = p.NextHit;
                if (hit == null) continue;
                GetHitboxes(p, hitRects);
                GetHurtboxes(defender, hurtRects);
                if (!Overlap(hitRects, hurtRects, out Vector2 point)) continue;

                // One projectile hit per defender per tick, so overlapping explosions don't stack in one tick.
                if (pendingHits.Any(h => h.projectile != null && h.defender == defender)) continue;
                pendingHits.Add(new PendingHit
                {
                    attacker = p.Owner, defender = defender, hit = hit, move = p.SourceMove, hitIndex = -1,
                    projectile = p, point = point,
                });
            }
        }

        /// <summary>Opposing projectiles that touch: the weaker one disappears (both on a tie).</summary>
        private void ClashProjectiles()
        {
            for (int i = 0; i < projectiles.Count; i++)
            {
                Projectile a = projectiles[i];
                if (!a.CanHit) continue;
                GetHitboxes(a, hitRects);
                for (int j = i + 1; j < projectiles.Count; j++)
                {
                    Projectile b = projectiles[j];
                    if (!b.CanHit || b.Owner == a.Owner) continue;
                    GetHitboxes(b, otherRects);
                    if (!Overlap(hitRects, otherRects, out _)) continue;

                    if (a.Data.strength <= b.Data.strength) a.Kill();
                    if (b.Data.strength <= a.Data.strength) b.Kill();
                    if (!a.Alive) break;
                }
            }
        }

        private static bool Overlap(List<Rect> hits, List<Rect> hurts, out Vector2 point)
        {
            foreach (Rect hit in hits)
            {
                foreach (Rect hurt in hurts)
                {
                    if (!hit.Overlaps(hurt)) continue;
                    Rect overlap = Rect.MinMaxRect(
                        Mathf.Max(hit.xMin, hurt.xMin), Mathf.Max(hit.yMin, hurt.yMin),
                        Mathf.Min(hit.xMax, hurt.xMax), Mathf.Min(hit.yMax, hurt.yMax));
                    point = overlap.center;
                    return true;
                }
            }
            point = default;
            return false;
        }

        // ---------------------------------------------------------------- resolution

        private void Resolve(PendingHit p)
        {
            HitData hit = p.hit;
            FighterController attacker = p.attacker;
            FighterController defender = p.defender;
            Projectile projectile = p.projectile;
            if (projectile != null && !projectile.Alive) return;   // clashed this tick
            bool isThrow = projectile == null && p.move != null && p.move.isThrow;

            // Projectiles push the way they face (a long beam's centre can be past the defender), so the
            // pushback source is taken just behind the defender along the projectile's facing.
            float fromX = projectile != null
                ? defender.transform.position.x - (projectile.FacingRight ? 1f : -1f)
                : attacker.transform.position.x;
            int away = defender.transform.position.x >= fromX ? 1 : -1;
            bool defenderCornered = defender.IsGrounded && defender.AtWall(away);
            float gain = MeterGain(attacker, p.move, hit);

            if (!isThrow && defender.CanBlock(hit))
            {
                defender.TakeBlock(hit, attacker, hit.hitstop, fromX);
                Contact(p, false, hit.hitstop);
                if (defenderCornered && projectile == null) attacker.AddPush(-away * hit.pushback);
                GainMeter(attacker, defender, gain, blocked: true);
                HitResolved?.Invoke(new HitEvent(attacker, defender, p.point, true, false, false, 0, p.move, projectile != null));
                return;
            }

            bool counter = !isThrow && defender.State == FighterState.Attack;
            float scale = defender.ComboProration * Mathf.Max(minScaling, 1f - scalingPerHit * defender.ComboHits);
            int damage = Mathf.Max(1, Mathf.RoundToInt(hit.damage * scale * (counter ? counterHitDamage : 1f)));
            int stop = hit.hitstop + (counter ? counterHitExtraHitstop : 0);

            defender.TakeHit(hit, damage, attacker, counter, stop, fromX);
            Contact(p, true, stop);
            if (defenderCornered && projectile == null && hit.launch == Vector2.zero) attacker.AddPush(-away * hit.pushback);
            GainMeter(attacker, defender, gain, blocked: false);

            HitResolved?.Invoke(new HitEvent(attacker, defender, p.point, false, counter, isThrow, damage, p.move, projectile != null));
        }

        private static void Contact(PendingHit p, bool hit, int hitstopTicks)
        {
            if (p.projectile != null)
            {
                p.projectile.OnContact(hitstopTicks);
                if (p.projectile.Spent) p.projectile.Kill();
                p.attacker.OnProjectileContact(p.projectile.SourceMove, hit);
            }
            else
            {
                p.attacker.OnAttackContact(p.hitIndex, hit, hitstopTicks);
            }
        }

        /// <summary>Attacker's gain for a hit: none from moves that cost meter (the wiki lists their cost there).</summary>
        private static float MeterGain(FighterController attacker, MoveData move, HitData hit)
        {
            MeterProfile profile = attacker.Character != null ? attacker.Character.meter : null;
            if (profile == null) return 0f;
            if (move != null && move.meterCost > 0) return 0f;
            return hit.meterGain >= 0f ? hit.meterGain : profile.defaultHitGain;
        }

        private static void GainMeter(FighterController attacker, FighterController defender, float gain, bool blocked)
        {
            MeterProfile attackerProfile = attacker.Character != null ? attacker.Character.meter : null;
            MeterProfile defenderProfile = defender.Character != null ? defender.Character.meter : null;
            float baseGain = gain;
            if (baseGain <= 0f && attackerProfile != null) baseGain = attackerProfile.defaultHitGain;

            if (attackerProfile != null) attacker.Meter.Gain(blocked ? gain * attackerProfile.attackerBlockedFactor : gain);
            if (defenderProfile != null)
            {
                defender.Meter.Gain(baseGain * (blocked ? defenderProfile.defenderBlockFactor : defenderProfile.defenderHitFactor));
            }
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

        /// <summary>World-space hitboxes of a projectile's current frame (empty while it can't hit).</summary>
        public static void GetHitboxes(Projectile projectile, List<Rect> result)
        {
            result.Clear();
            SequenceFrame frame = projectile.Animator.CurrentFrame;
            if (frame == null || !frame.HasHit || projectile.Dormant) return;
            SpriteAnimator anim = projectile.Animator;
            foreach (Box box in frame.hitboxes)
            {
                result.Add(BoxSpace.ToWorld(box, projectile.Position, anim.CanvasSize, anim.UnitsPerPixel, projectile.FacingRight));
            }
        }

        private static Rect ToWorld(FighterController fighter, Box box)
        {
            SpriteAnimator anim = fighter.Animator;
            return BoxSpace.ToWorld(box, fighter.transform.position, anim.CanvasSize, anim.UnitsPerPixel, fighter.FacingRight);
        }
    }
}
