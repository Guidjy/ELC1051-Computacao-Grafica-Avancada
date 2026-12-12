using Characters.InputHandling;
using Characters.Movement;
using UnityEngine;

namespace Characters.Combat
{
    /// <summary>
    /// A live projectile. Created, ticked and hit-tested by <see cref="CombatSystem"/> (it has no Update of its
    /// own), so it advances on the same fixed ticks as the fighters and freezes during superflash and its own
    /// hitstop. Tick convention matches moves: the tick it's created on is its tick 0 and shows frame 0.
    /// </summary>
    public class Projectile : MonoBehaviour
    {
        private SpriteRenderer spriteRenderer;
        private int hitsUsed;
        private int cooldown;
        private int detonateIn = -1;
        private bool released;
        private Buttons holdButtons;
        private int childrenLeft;
        private int childTimer;
        private Vector2 followOffset;

        public ProjectileData Data { get; private set; }
        public FighterController Owner { get; private set; }
        /// <summary>The move that created it (cancels and meter rules refer to it).</summary>
        public MoveData SourceMove { get; private set; }
        public SpriteAnimator Animator { get; private set; }
        public bool FacingRight { get; private set; }
        public int Facing => FacingRight ? 1 : -1;
        public int Age { get; private set; }
        public int Hitstop { get; set; }
        public bool Alive { get; private set; }
        /// <summary>Created during this tick; it starts ticking on the next one.</summary>
        public bool JustSpawned { get; set; }
        public Vector2 Position => transform.position;

        /// <summary>Held and not released yet, so it can't hit (Artillery Starmine).</summary>
        public bool Dormant => Data.heldDormant && !released;

        public bool CanHit =>
            Alive && Hitstop <= 0 && cooldown <= 0 && hitsUsed < Data.maxHits && !Dormant &&
            (Animator.CurrentFrame?.HasHit ?? false);

        public HitData NextHit => Data.HitAt(hitsUsed);

        private void Awake()
        {
            spriteRenderer = gameObject.AddComponent<SpriteRenderer>();
            Animator = gameObject.AddComponent<SpriteAnimator>();
            Animator.SetRenderer(spriteRenderer);
        }

        public void Init(ProjectileData data, FighterController owner, MoveData source, Vector2 position,
            bool facingRight, Buttons holdButton)
        {
            Data = data;
            Owner = owner;
            SourceMove = source;
            FacingRight = facingRight;
            holdButtons = holdButton;
            released = holdButton == Buttons.None;
            hitsUsed = 0;
            cooldown = 0;
            detonateIn = -1;
            Age = 0;
            Hitstop = 0;
            childrenLeft = data.child != null ? data.childCount : 0;
            childTimer = data.childDelay;
            Alive = true;
            JustSpawned = true;
            name = $"{data.displayName} ({owner.name})";

            float z = owner.transform.position.z;
            transform.position = new Vector3(position.x, position.y, z);
            transform.localScale = new Vector3(data.scale, data.scale, 1f);
            followOffset = position - (Vector2)owner.transform.position;

            SpriteRenderer ownerRenderer = owner.GetComponent<SpriteRenderer>();
            if (ownerRenderer != null)
            {
                // Effects aren't indexed sprites, so they use the owner's material from before the palette swap.
                spriteRenderer.sharedMaterial = owner.TryGetComponent(out FighterPalette palette) && palette.BaseMaterial != null
                    ? palette.BaseMaterial : ownerRenderer.sharedMaterial;
                spriteRenderer.sortingLayerID = ownerRenderer.sortingLayerID;
                spriteRenderer.sortingOrder = ownerRenderer.sortingOrder + data.sortingOffset;
            }
            spriteRenderer.flipX = !facingRight;
            spriteRenderer.enabled = true;

            Animator.CanvasFromSprite = data.canvasFromSprite;
            Animator.Play(data, restart: true);
            gameObject.SetActive(true);
        }

        /// <summary>Advances one tick. Returns false when it should be removed.</summary>
        public bool Tick(CombatSystem combat)
        {
            if (!Alive) return false;
            if (JustSpawned)
            {
                JustSpawned = false;
                return true;
            }
            if (Hitstop > 0)
            {
                Hitstop--;
                return true;
            }

            Age++;
            Animator.Tick();
            if (cooldown > 0) cooldown--;

            // Held button: released once, it stays released.
            if (!released)
            {
                bool held = Owner != null && Owner.Motion.IsHeld(holdButtons);
                int maxHold = Data.maxHoldTicks > 0 ? Data.maxHoldTicks : int.MaxValue;
                if (!held || Age >= maxHold) released = true;
                if (released && Data.heldDormant)
                {
                    if (Age >= Data.minDetonateAge)
                    {
                        Detonate(combat);
                        return false;
                    }
                    detonateIn = Data.minDetonateAge - Age;   // tapped: goes off at its normal time
                }
            }

            // Movement
            if (Data.followOwner && Owner != null)
            {
                transform.position = (Vector3)((Vector2)Owner.transform.position + followOffset) +
                                     Vector3.forward * transform.position.z;
            }
            else
            {
                Vector2 v = Data.pushWhileHeld && !released ? Data.pushVelocity : Data.velocity;
                if (v != Vector2.zero)
                {
                    transform.position += new Vector3(v.x * Facing, v.y, 0f) * Time.fixedDeltaTime;
                }
            }

            // Proximity detonation (orbs)
            if (Data.detectRadius > 0f && detonateIn < 0 && !Dormant && Age >= Data.detectAfterTicks)
            {
                FighterController target = Owner != null ? Owner.Opponent : null;
                if (target != null && Vector2.Distance(Position, TargetCentre(target)) <= Data.detectRadius)
                {
                    detonateIn = Data.detonateDelay;
                }
            }
            if (detonateIn >= 0)
            {
                if (detonateIn == 0)
                {
                    Detonate(combat);
                    return false;
                }
                detonateIn--;
            }

            // Children
            if (childrenLeft > 0)
            {
                if (childTimer <= 0)
                {
                    Vector2 offset = new(Data.childOffset.x * Facing, Data.childOffset.y);
                    combat.Create(Data.child, Owner, SourceMove,
                        Position + offset * UnitsPerPixelOf(Data), FacingRight, Buttons.None);
                    childrenLeft--;
                    childTimer = Data.childInterval;
                }
                else
                {
                    childTimer--;
                }
            }

            // Lifetime
            bool expired = Data.lifetimeTicks > 0 ? Age >= Data.lifetimeTicks : Animator.IsFinished;
            if (expired)
            {
                if (Data.detonateOnExpire) Detonate(combat);
                return false;
            }
            return true;
        }

        /// <summary>Called by the combat system when one of its hits connects (hit or block).</summary>
        public void OnContact(int hitstopTicks)
        {
            hitsUsed++;
            cooldown = Data.hitInterval;
            Hitstop = hitstopTicks;
        }

        public bool Spent => hitsUsed >= Data.maxHits && Data.destroyWhenSpent;

        public void Kill()
        {
            Alive = false;
            gameObject.SetActive(false);
        }

        private void Detonate(CombatSystem combat)
        {
            if (Data.detonateInto != null)
            {
                combat.Create(Data.detonateInto, Owner, SourceMove, Position, FacingRight, Buttons.None);
            }
        }

        private static Vector2 TargetCentre(FighterController target)
        {
            Rect box = target.PushboxAt(target.transform.position);
            return box.center;
        }

        /// <summary>World units per sprite pixel for a projectile drawn at its data's scale (100 PPU sprites).</summary>
        public static float UnitsPerPixelOf(ProjectileData data) => data.scale / 100f;
    }
}
