using System;
using System.Collections.Generic;
using System.Linq;
using Characters.Audio;
using Characters.Combat;
using Characters.InputHandling;
using Characters.States;
using UnityEngine;

namespace Characters.Movement
{
    /// <summary>
    /// A fighter: movement (walk, crouch, jumps, run, back dash, air dashes), normals with cancels, guarding,
    /// and hit reactions (hitstop, hitstun, blockstun, juggles, knockdown, wakeup).
    ///
    /// Everything runs in FixedUpdate at 60 ticks per second:
    ///   1. sample this tick's input (<see cref="FighterInput"/>) and push it into <see cref="MotionInput"/>
    ///      (this happens even during hitstop, so inputs made in hitstop are buffered),
    ///   2. advance the <see cref="SpriteAnimator"/> one tick,
    ///   3. step the state machine, which pulls buffered commands (attacks, dashes, jumps) when it can act,
    ///   4. write the resulting velocity to the rigidbody and pick the state's animation.
    /// <see cref="CombatSystem"/> runs after both fighters each tick and calls <see cref="TakeHit"/>,
    /// <see cref="TakeBlock"/> and <see cref="OnAttackContact"/>.
    /// Gravity is applied here (per character, see <see cref="MovementProfile"/>), not by Unity.
    /// All lever reads are relative to facing: 6 is forward, 4 is back.
    /// </summary>
    [RequireComponent(typeof(Rigidbody), typeof(FighterInput), typeof(MotionInput))]
    [RequireComponent(typeof(SpriteAnimator), typeof(FighterHealth), typeof(FighterMeter))]
    public class FighterController : MonoBehaviour
    {
        [SerializeField] private CharacterData character;
        [Tooltip("Used only when no CharacterData is assigned (or it has no movement profile).")]
        [SerializeField] private MovementProfile profile;
        [SerializeField] private LayerMask groundLayer;
        [Tooltip("Enable if the sprite art faces left when not flipped.")]
        [SerializeField] private bool spriteFacesLeft = false;

        [Header("Combat tuning")]
        [Tooltip("Holding back closer than this to an attacking opponent stops walking and guards.")]
        [SerializeField] private float proximityGuardRange = 3f;
        [Tooltip("Ticks for a grounded attack to lose its starting momentum (e.g. out of a run).")]
        [SerializeField] private int attackFrictionTicks = 10;
        [Tooltip("Pushback speed (units/s) lost per tick.")]
        [SerializeField] private float pushbackDecay = 0.4f;
        [Tooltip("Velocity of a defender hit in the air by a move without its own launch (x = away).")]
        [SerializeField] private Vector2 defaultAirLaunch = new(1.5f, 7f);
        [Tooltip("Velocity of a grounded defender knocked down by a move without its own launch (sweeps).")]
        [SerializeField] private Vector2 knockdownPop = new(1.5f, 5.5f);
        [Tooltip("Extra gravity per air hit in a combo, so juggles end.")]
        [SerializeField] private float juggleGravityPerHit = 0.06f;
        [SerializeField] private int counterHitBonusStun = 8;
        [Tooltip("Distance kept between a fighter's centre and the stage walls.")]
        [SerializeField] private float wallMargin = 0.35f;

        [Header("Pushbox (keeps fighters apart; they don't collide physically)")]
        [SerializeField] private float pushboxWidth = 0.55f;
        [SerializeField] private float standingPushboxHeight = 1.7f;
        [SerializeField] private float crouchingPushboxHeight = 1.2f;
        [SerializeField] private float airPushboxHeight = 1.3f;
        [SerializeField] private float downPushboxHeight = 0.5f;

        private static readonly Predicate<CommandMatch> IsDashCommand =
            m => m.Id == CommandId.DashForward || m.Id == CommandId.DashBack;

        // Components
        private Collider characterCollider;
        private Rigidbody rigidBody;
        private SpriteRenderer spriteRenderer;
        private FighterInput fighterInput;
        private MotionInput motion;
        private SpriteAnimator animator;
        private FighterHealth health;
        private FighterMeter meter;

        // Per-tick physics state
        private Vector2 velocity;
        private bool touchingGround;
        private bool airborne = true;
        private bool crouching;
        private float push;              // decaying pushback, added on top of the state's velocity
        private float lastPushApplied;

        // Air state
        private int airJumpsLeft;
        private int airDashesLeft;
        private int ticksSinceTakeoff;
        private bool jumpFromRun;
        private int airDashDirection;  // +1 forward, -1 back
        private int landingTicks;

        // Attack state
        private MoveData currentMove;
        private bool moveContacted;
        private bool moveHit;
        private int hitsLandedMask;
        private bool chargeBroken;
        private readonly List<MoveData> chainUsed = new();
        private FrameSequence lastEventSequence;
        private int lastEventFrame = -1;
        private bool superflashDone;

        // Freezes requested while this fighter is mid-tick (superflash), applied at the end of the tick.
        private bool inTick;
        private int pendingFreeze;

        // Hitstop
        private int hitstop;
        private Vector2? resumeVelocity;

        // Reactions
        private int stunTicks;
        private bool hitWasLow;
        private int airHitCount;

        // Animation
        private bool restartAnimation;

        // Stage
        private float minX = float.NegativeInfinity;
        private float maxX = float.PositiveInfinity;
        private float footOffset;

        public FighterState State { get; private set; } = FighterState.Airborne;
        /// <summary>Ticks since the current state was entered.</summary>
        public int StateTicks { get; private set; }
        public bool FacingRight { get; private set; } = true;
        public int Facing => FacingRight ? 1 : -1;
        public bool IsGrounded => !airborne;
        public bool IsCrouching => !airborne && (State == FighterState.Crouch ||
            (State is (FighterState.Guard or FighterState.Blockstun or FighterState.Hitstun) && crouching) ||
            (State == FighterState.Attack && currentMove != null && currentMove.stance == Stance.Crouch));
        public FighterController Opponent { get; private set; }
        public MotionInput Motion => motion;
        public MovementProfile Profile => profile;
        public CharacterData Character => character;
        public SpriteAnimator Animator => animator;
        public Rigidbody Body => rigidBody;
        public Collider BodyCollider => characterCollider;
        /// <summary>Allowed x range of the fighter's centre (the stage walls), or infinite without a stage.</summary>
        public float MinX => minX;
        public float MaxX => maxX;
        public FighterHealth Health => health;
        public FighterMeter Meter => meter;

        public MoveData CurrentMove => State == FighterState.Attack ? currentMove : null;
        /// <summary>A move started (from neutral or as a cancel). Not raised for charged or whiff branches,
        /// which continue the move that started. Used for voice lines.</summary>
        public event Action<MoveData> MoveStarted;
        /// <summary>Ticks since the current move started (0 on its first tick).</summary>
        public int MoveTick => animator.TicksElapsed;
        public bool InHitstop => hitstop > 0;
        /// <summary>The current move has hit or been blocked (its cancel window is open).</summary>
        public bool MoveContacted => State == FighterState.Attack && moveContacted;
        /// <summary>The current move has hit (not just been blocked).</summary>
        public bool MoveHit => State == FighterState.Attack && moveHit;
        public int AirJumpsLeft => airJumpsLeft;

        /// <summary>Hits taken in the current combo (0 when not being comboed).</summary>
        public int ComboHits { get; private set; }
        public int ComboDamage { get; private set; }
        /// <summary>Product of the prorations of the hits taken so far in the combo.</summary>
        public float ComboProration { get; private set; } = 1f;
        public int LastComboHits { get; private set; }
        public int LastComboDamage { get; private set; }

        /// <summary>True when free to act (start attacks, guard).</summary>
        public bool IsActionable => State is FighterState.Idle or FighterState.Walk or FighterState.Crouch
            or FighterState.Run or FighterState.Airborne or FighterState.Guard;

        /// <summary>In an attack that hasn't finished its active frames yet (used for proximity guard).</summary>
        public bool IsAttackThreat => State == FighterState.Attack && currentMove != null && !currentMove.isThrow &&
                                      MoveTick < currentMove.LastActiveTickExclusive;

        /// <summary>Knocked out in a match (see <see cref="FighterHealth.IsDefeated"/>): can't be hit and stays down.</summary>
        public bool IsDefeated => health.IsDefeated;

        /// <summary>While set, the fighter gets neutral input (round intro, after a KO). Input is still read.</summary>
        public bool InputLocked { get; set; }

        public bool IsStrikeInvulnerable => IsDefeated ||
            State is FighterState.Knockdown or FighterState.Wakeup || (animator.CurrentFrame?.strikeInvuln ?? false);

        public bool IsThrowInvulnerable => IsDefeated ||
            State is FighterState.Knockdown or FighterState.Wakeup or FighterState.Hitstun or FighterState.AirHitstun
                or FighterState.Blockstun or FighterState.PreJump ||
            InHitstop || (animator.CurrentFrame?.throwInvuln ?? false);

        public event Action<FighterState> StateChanged;

        private bool CanTurn => State is FighterState.Idle or FighterState.Walk or FighterState.Crouch
            or FighterState.Landing or FighterState.Guard;

        private AnimationSet Anim => character != null ? character.animations : null;

        private void Awake()
        {
            characterCollider = GetComponent<Collider>();
            rigidBody = GetComponent<Rigidbody>();
            spriteRenderer = GetComponent<SpriteRenderer>();
            fighterInput = GetComponent<FighterInput>();
            motion = GetComponent<MotionInput>();
            animator = GetComponent<SpriteAnimator>();
            health = GetComponent<FighterHealth>();
            meter = GetComponent<FighterMeter>();
            if (!TryGetComponent(out FighterAudio _)) gameObject.AddComponent<FighterAudio>();

            if (character != null && character.movement != null) profile = character.movement;
            if (profile == null)
            {
                Debug.LogWarning($"{name}: no {nameof(MovementProfile)} assigned, using defaults.", this);
                profile = ScriptableObject.CreateInstance<MovementProfile>();
            }
            if (character == null)
            {
                Debug.LogWarning($"{name}: no {nameof(CharacterData)} assigned; no animations or attacks.", this);
            }
            else
            {
                health.SetMax(character.maxHealth);
                if (character.meter != null) meter.SetMax(character.meter.maxMeter);
            }

            rigidBody.useGravity = false;
            rigidBody.constraints |= RigidbodyConstraints.FreezeRotation | RigidbodyConstraints.FreezePositionZ;

            landingTicks = profile.landingTicks;
            footOffset = characterCollider.bounds.min.y - transform.position.y;
            ResetAirActions();
        }

        /// <summary>
        /// The fighter's pushbox if its centre were at <paramref name="pivot"/>: a box standing on the feet whose
        /// height depends on stance. <see cref="CombatSystem"/> keeps the two fighters' pushboxes apart.
        /// </summary>
        public Rect PushboxAt(Vector2 pivot)
        {
            float height = State is FighterState.Knockdown ? downPushboxHeight
                         : airborne ? airPushboxHeight
                         : IsCrouching || State == FighterState.Wakeup ? crouchingPushboxHeight
                         : standingPushboxHeight;
            float feet = pivot.y + footOffset;
            return new Rect(pivot.x - pushboxWidth * 0.5f, feet, pushboxWidth, height);
        }

        private void Start()
        {
            FighterController[] others = FindObjectsByType<FighterController>().Where(f => f != this).ToArray();
            if (others.Length != 1)
            {
                Debug.LogError($"{name}: expected exactly one opponent, found {others.Length}.", this);
            }
            Opponent = others.FirstOrDefault();

            if (Opponent != null) FacingRight = Opponent.transform.position.x >= transform.position.x;
            ApplyFacingVisual();

            FightingStageCamera stage = FindAnyObjectByType<FightingStageCamera>();
            if (stage != null && stage.FightLineRight.x > stage.FightLineLeft.x)
            {
                minX = stage.FightLineLeft.x + wallMargin;
                maxX = stage.FightLineRight.x - wallMargin;
            }

            restartAnimation = true;
            UpdateAnimation();
        }

        private void FixedUpdate()
        {
            bool frozen = hitstop > 0;
            if (!frozen && CanTurn) UpdateFacing();

            // Input is recorded even in hitstop, so attacks pressed during it are buffered for cancels.
            InputFrame input = fighterInput.Sample();
            motion.Tick(InputLocked ? InputFrame.Neutral : input, FacingRight);

            if (frozen)
            {
                hitstop--;
                rigidBody.linearVelocity = Vector3.zero;
                return;
            }

            inTick = true;
            velocity = resumeVelocity ?? (Vector2)rigidBody.linearVelocity;
            resumeVelocity = null;
            velocity.x -= lastPushApplied;

            touchingGround = CheckGround();
            StateTicks++;
            ticksSinceTakeoff++;
            animator.Tick();

            if (State == FighterState.AirHitstun) ApplyGravity(1f + juggleGravityPerHit * Mathf.Max(0, airHitCount - 1));
            else if (State != FighterState.AirDash) ApplyGravity(1f);

            switch (State)
            {
                case FighterState.Idle:
                case FighterState.Walk:
                case FighterState.Crouch:
                case FighterState.Guard:
                    GroundNeutral();
                    break;
                case FighterState.PreJump: PreJump(); break;
                case FighterState.Run: Run(); break;
                case FighterState.RunBrake: RunBrake(); break;
                case FighterState.Backdash: Backdash(); break;
                case FighterState.Airborne: Airborne(); break;
                case FighterState.AirDash: AirDash(); break;
                case FighterState.Landing: Landing(); break;
                case FighterState.Attack: Attack(); break;
                case FighterState.Blockstun: Blockstun(); break;
                case FighterState.Hitstun: Hitstun(); break;
                case FighterState.AirHitstun: AirHitstun(); break;
                case FighterState.Knockdown: Knockdown(); break;
                case FighterState.Wakeup: Wakeup(); break;
            }

            push = airborne ? 0f : Mathf.MoveTowards(push, 0f, pushbackDecay);
            velocity.x += push;
            lastPushApplied = push;

            ClampToStage();
            rigidBody.linearVelocity = velocity;
            UpdateAnimation();

            inTick = false;
            if (pendingFreeze > 0)
            {
                SetHitstop(pendingFreeze, velocity);
                pendingFreeze = 0;
            }
        }

        /// <summary>Freezes this fighter for the given ticks like hitstop (superflash), keeping its momentum.</summary>
        public void Freeze(int ticks)
        {
            if (ticks <= 0) return;
            if (inTick) pendingFreeze = Mathf.Max(pendingFreeze, ticks);
            else SetHitstop(ticks, null);
        }

        // ---------------------------------------------------------------- ground states

        private void GroundNeutral()
        {
            if (!touchingGround)
            {
                Fall();
                return;
            }

            if (TryStartAttack()) return;
            if (TryStartGroundDash()) return;

            byte dir = motion.CurrentRelDir;
            if (Numpad.In(Numpad.Up, dir) || motion.TryConsumeUpEntered(motion.BufferTicks))
            {
                StartPreJump(fromRun: false);
                return;
            }

            bool guarding = Numpad.X(dir) < 0 && OpponentThreatens();
            crouching = Numpad.In(Numpad.Down, dir);
            if (crouching)
            {
                velocity.x = 0f;
                ChangeState(guarding ? FighterState.Guard : FighterState.Crouch);
                return;
            }
            if (guarding)
            {
                velocity.x = 0f;
                ChangeState(FighterState.Guard);
                return;
            }

            int x = Numpad.X(dir);
            if (x > 0 && character != null && character.meter != null) meter.Gain(character.meter.walkForwardPerTick);
            velocity.x = x > 0 ? profile.walkForwardSpeed * Facing
                       : x < 0 ? -profile.walkBackSpeed * Facing
                       : 0f;
            ChangeState(x == 0 ? FighterState.Idle : FighterState.Walk);
        }

        private bool OpponentThreatens() =>
            Opponent != null && Opponent.IsAttackThreat &&
            Mathf.Abs(Opponent.transform.position.x - transform.position.x) <= proximityGuardRange;

        private bool TryStartGroundDash()
        {
            if (!motion.TryConsume(IsDashCommand, out CommandMatch dash)) return false;

            if (dash.Id == CommandId.DashBack)
            {
                Enter(FighterState.Backdash);
                velocity.x = -profile.backdashSpeed * Facing;
            }
            else
            {
                Enter(FighterState.Run);
            }
            return true;
        }

        private void Run()
        {
            if (!touchingGround)
            {
                Fall();
                return;
            }

            if (TryStartAttack()) return;

            float accel = profile.runSpeed / Mathf.Max(1, profile.runAccelTicks);
            velocity.x = Mathf.MoveTowards(velocity.x, profile.runSpeed * Facing, accel);

            byte dir = motion.CurrentRelDir;
            if (Numpad.In(Numpad.Up, dir) || motion.TryConsumeUpEntered(motion.BufferTicks))
            {
                StartPreJump(fromRun: true);
                return;
            }

            // The run continues while forward (or Dash) is held. Down or letting go brakes.
            bool holdingRun = (Numpad.X(dir) > 0 || motion.IsHeld(Buttons.Dash)) && !Numpad.In(Numpad.Down, dir);
            if (StateTicks >= profile.runMinTicks && !holdingRun)
            {
                Enter(FighterState.RunBrake);
            }
        }

        private void RunBrake()
        {
            if (!touchingGround)
            {
                Fall();
                return;
            }

            if (TryStartAttack()) return;

            float decel = profile.runSpeed / Mathf.Max(1, profile.runBrakeTicks);
            velocity.x = Mathf.MoveTowards(velocity.x, 0f, decel);

            if (Numpad.In(Numpad.Up, motion.CurrentRelDir) || motion.TryConsumeUpEntered(motion.BufferTicks))
            {
                StartPreJump(fromRun: true);
                return;
            }

            if (StateTicks >= profile.runBrakeTicks)
            {
                velocity.x = 0f;
                Enter(FighterState.Idle);
            }
        }

        private void Backdash()
        {
            velocity.x = StateTicks < profile.backdashTicks ? -profile.backdashSpeed * Facing : 0f;

            if (StateTicks >= profile.backdashTicks + profile.backdashRecoveryTicks)
            {
                Enter(FighterState.Idle);
            }
        }

        // ---------------------------------------------------------------- jumping

        private void StartPreJump(bool fromRun)
        {
            jumpFromRun = fromRun;
            if (!fromRun) velocity.x = 0f;
            Enter(FighterState.PreJump);
        }

        private void PreJump()
        {
            if (!jumpFromRun) velocity.x = 0f;
            if (StateTicks >= profile.prejumpTicks) TakeOff();
        }

        private void TakeOff()
        {
            // The direction at the end of prejump picks the arc (7 / 8 / 9). It is locked for the whole jump.
            int x = Numpad.X(motion.CurrentRelDir);
            float speed = x > 0 ? profile.jumpForwardSpeed
                        : x < 0 ? -profile.jumpBackSpeed
                        : 0f;
            if (jumpFromRun && x >= 0) speed = profile.runJumpForwardSpeed;

            velocity = new Vector2(speed * Facing, profile.jumpVelocity);
            motion.ConsumeUpEntries();
            ResetAirActions();
            ticksSinceTakeoff = 0;
            airborne = true;
            Enter(FighterState.Airborne);
        }

        private void Fall()
        {
            ticksSinceTakeoff = 0;
            airborne = true;
            Enter(FighterState.Airborne);
        }

        private void Airborne()
        {
            if (velocity.y <= 0f && touchingGround)
            {
                Land(profile.landingTicks);
                return;
            }

            if (TryStartAttack()) return;

            if (airDashesLeft > 0 &&
                ticksSinceTakeoff >= profile.airDashMinTicksAfterTakeoff &&
                motion.TryConsume(IsDashCommand, out CommandMatch dash))
            {
                StartAirDash(dash.Id == CommandId.DashForward ? 1 : -1);
                return;
            }

            if (airJumpsLeft > 0 && motion.TryConsumeUpEntered(motion.BufferTicks))
            {
                AirJump();
            }
        }

        private void AirJump()
        {
            int x = Numpad.X(motion.CurrentRelDir);
            velocity = new Vector2(x * profile.airJumpHorizontalSpeed * Facing, profile.airJumpVelocity);
            airJumpsLeft--;
            Enter(FighterState.Airborne);
            if (Anim?.airJump != null)
            {
                animator.Play(Anim.airJump, restart: true);
                restartAnimation = false;
            }
        }

        private void StartAirDash(int direction)
        {
            airDashesLeft--;
            airDashDirection = direction;
            Enter(FighterState.AirDash);
            SetAirDashVelocity();
        }

        private void AirDash()
        {
            if (touchingGround)
            {
                Land(profile.landingTicks);
                return;
            }

            if (TryStartAttack()) return;

            SetAirDashVelocity();

            int duration = airDashDirection > 0 ? profile.airDashTicks : profile.backAirDashTicks;
            if (StateTicks >= duration)
            {
                velocity.x *= profile.airDashMomentumKept;
                Enter(FighterState.Airborne);
            }
        }

        private void SetAirDashVelocity()
        {
            float speed = airDashDirection > 0 ? profile.airDashSpeed : profile.backAirDashSpeed;
            velocity = new Vector2(airDashDirection * speed * Facing, 0f);
        }

        private void Land(int recoveryTicks)
        {
            velocity = new Vector2(0f, Mathf.Min(velocity.y, 0f));
            airborne = false;
            currentMove = null;
            landingTicks = recoveryTicks;
            ResetAirActions();
            Enter(FighterState.Landing);
        }

        private void Landing()
        {
            velocity.x = 0f;
            if (StateTicks < landingTicks) return;

            // Act on the same tick the landing ends, so buffered inputs come out immediately.
            Enter(FighterState.Idle);
            GroundNeutral();
        }

        private void ResetAirActions()
        {
            airJumpsLeft = profile.maxAirJumps;
            airDashesLeft = profile.maxAirDashes;
        }

        // ---------------------------------------------------------------- attacks

        /// <summary>Starts a buffered attack if one is pending and allowed now (from neutral or as a cancel).</summary>
        private bool TryStartAttack()
        {
            if (character == null) return false;

            bool Allowed(CommandMatch m) =>
                (m.Button & Buttons.Attacks) != 0 && SelectMove(m) is MoveData mv && CanCancelInto(mv);

            if (!motion.TryConsume(Allowed, out CommandMatch command)) return false;
            motion.ConsumePress(command);

            StartAttack(SelectMove(command));
            return true;
        }

        private MoveData SelectMove(CommandMatch command)
        {
            bool grounded = !airborne;

            // Motions (236, 623, 41236...) pick a special, or nothing (then a lower-priority reading of the same
            // input, e.g. the plain normal, is used instead).
            if (command.Id != CommandId.Normal)
            {
                return MoveSelector.SelectSpecial(character, command.Id, command.Button, grounded, meter.Current);
            }

            // Throws: C with forward or back, close to a throwable opponent. Not available as a cancel.
            int x = Numpad.X(command.RelDir);
            if (command.Button == Buttons.Heavy && x != 0 && Numpad.Y(command.RelDir) == 0 && State != FighterState.Attack)
            {
                MoveData throwMove = MoveSelector.SelectThrow(character, grounded);
                if (throwMove != null && ThrowReaches(throwMove)) return throwMove;
            }

            return MoveSelector.Select(character, command.Button, command.RelDir, grounded);
        }

        /// <summary>True if the opponent is close enough and in a state where this throw can grab them.</summary>
        public bool ThrowReaches(MoveData throwMove)
        {
            if (Opponent == null || character == null) return false;
            bool air = throwMove.stance == Stance.Air;
            Vector2 d = Opponent.transform.position - transform.position;
            return Mathf.Abs(d.x) <= character.throwRange && (!air || Mathf.Abs(d.y) <= character.throwRange) &&
                   Opponent.IsThrowable(air);
        }

        public bool IsThrowable(bool byAirThrow) =>
            !IsThrowInvulnerable && (byAirThrow ? airborne : !airborne);

        private bool CanCancelInto(MoveData next)
        {
            if (State != FighterState.Attack) return true;

            MoveData cur = currentMove;
            if (cur == null || cur.isThrow || next.isThrow) return false;

            int whiffFrom = cur.CancelWindowTick;
            bool window = moveContacted || (cur.whiffCancel && whiffFrom >= 0 && MoveTick >= whiffFrom);
            if (!window) return false;
            if ((next.stance == Stance.Air) != airborne) return false;
            if (cur.neverCancelInto.Contains(next)) return false;
            if (cur.alsoCancelInto.Contains(next)) return true;

            // Specials: normals with SP cancel into specials; normals and specials with EX cancel into EX moves and
            // Arc Drives. Nothing cancels out of an EX move or Arc Drive except by its own explicit rules.
            if (next.IsSpecial)
            {
                if (chainUsed.Contains(next)) return false;
                bool super = next.kind is MoveKind.EX or MoveKind.ArcDrive;
                return cur.kind switch
                {
                    MoveKind.Normal => super ? cur.exCancel : cur.specialCancel,
                    MoveKind.Special => super && cur.exCancel,
                    _ => false,
                };
            }

            if (!cur.normalCancel) return false;
            if (cur.IsSpecial) return true;   // e.g. the EX Floor Sweep's kick into air normals

            if (cur.selfChain && next.selfChain) return true;
            return next.chainLevel >= cur.chainLevel && !chainUsed.Contains(next);
        }

        private void StartAttack(MoveData move, int startTick = 0)
        {
            if (State != FighterState.Attack) chainUsed.Clear();
            chainUsed.Add(move);

            currentMove = move;
            moveContacted = false;
            moveHit = false;
            hitsLandedMask = 0;
            chargeBroken = move.chargedVersion == null;
            superflashDone = false;
            lastEventSequence = null;
            lastEventFrame = -1;
            if (move.meterCost > 0) meter.Spend(move.meterCost);

            Enter(FighterState.Attack);
            animator.Play(move, restart: true, startTick);
            restartAnimation = false;
            MoveStarted?.Invoke(move);   // before the first frame's events, so the voice precedes the projectile sound
            ProcessFrameEvents();
            ApplyFrameVelocity();
        }

        /// <summary>
        /// Things that happen when a move reaches a frame: a vertical impulse, projectiles, and the superflash.
        /// Each frame's events happen once, on the tick the frame starts.
        /// </summary>
        private void ProcessFrameEvents()
        {
            MoveData move = currentMove;
            SequenceFrame frame = animator.CurrentFrame;
            if (move == null || frame == null) return;

            if (animator.Sequence != lastEventSequence || animator.FrameIndex != lastEventFrame)
            {
                lastEventSequence = animator.Sequence;
                lastEventFrame = animator.FrameIndex;

                if (frame.setVelocityY)
                {
                    velocity.y = frame.velocityY;
                    if (frame.velocityY > 0f && !airborne)
                    {
                        airborne = true;
                        ticksSinceTakeoff = 0;
                    }
                }
                if (frame.spawn >= 0 && frame.spawn < move.spawns.Count)
                {
                    CombatSystem.Instance?.Spawn(this, move.spawns[frame.spawn], move);
                }
            }

            if (!superflashDone && move.superflashAtTick >= 0 && MoveTick >= move.superflashAtTick)
            {
                superflashDone = true;
                CombatSystem.Instance?.Superflash(this, move.superflashTicks);
            }
        }

        private void Attack()
        {
            if (currentMove == null)
            {
                ReturnToNeutral();
                return;
            }

            if (airborne && touchingGround && velocity.y <= 0f && ticksSinceTakeoff > 1)
            {
                if (currentMove.continueOnLanding)
                {
                    airborne = false;
                    velocity.y = 0f;
                    ResetAirActions();
                }
                else
                {
                    Land(currentMove.landingRecovery >= 0 ? currentMove.landingRecovery : profile.landingTicks);
                    return;
                }
            }
            if (!airborne && !touchingGround)
            {
                airborne = true;
                ticksSinceTakeoff = 0;
            }

            // Holding the button long enough turns the move into its charged version, keeping the timing.
            if (!chargeBroken)
            {
                if (!motion.IsHeld(currentMove.button))
                {
                    chargeBroken = true;
                }
                else if (MoveTick >= currentMove.chargeHoldTicks)
                {
                    MoveData charged = currentMove.chargedVersion;
                    chargeBroken = true;
                    chainUsed.Add(charged);
                    currentMove = charged;
                    animator.Play(charged, restart: true, MoveTick);
                }
            }

            // A move that whiffs (no hit or block yet) can turn into a shorter version (a whiffed Arc Drive only fires one beam).
            if (currentMove.branchIfNoHit != null && !moveContacted && MoveTick == currentMove.branchAtTick)
            {
                MoveData branch = currentMove.branchIfNoHit;
                currentMove = branch;
                animator.Play(branch, restart: true, MoveTick);
            }

            if (TryJumpCancel()) return;
            if (TryStartAttack()) return;

            ProcessFrameEvents();
            ApplyFrameVelocity();

            if (!animator.IsFinished) return;
            if (airborne)
            {
                if (currentMove.recoveryUntilLanding) return;   // hold the last frame until landing
                currentMove = null;
                Enter(FighterState.Airborne);
            }
            else
            {
                ReturnToNeutral();
            }
        }

        private void ApplyFrameVelocity()
        {
            SequenceFrame frame = animator.CurrentFrame;
            if (frame != null && frame.setVelocityX)
            {
                velocity.x = frame.velocityX * Facing;
            }
            else if (!airborne)
            {
                float friction = profile.runSpeed / Mathf.Max(1, attackFrictionTicks);
                velocity.x = Mathf.MoveTowards(velocity.x, 0f, friction);
            }
        }

        private bool TryJumpCancel()
        {
            if (!moveHit || !currentMove.jumpCancelOnHit) return false;

            bool up = Numpad.In(Numpad.Up, motion.CurrentRelDir);
            if (!airborne)
            {
                if (!up && !motion.TryConsumeUpEntered(motion.BufferTicks)) return false;
                currentMove = null;
                StartPreJump(fromRun: false);
                return true;
            }

            if (airJumpsLeft <= 0 || !motion.TryConsumeUpEntered(motion.BufferTicks)) return false;
            currentMove = null;
            AirJump();
            return true;
        }

        private void ReturnToNeutral()
        {
            currentMove = null;
            Enter(FighterState.Idle);
            GroundNeutral();
        }

        // ---------------------------------------------------------------- combat interface (CombatSystem)

        public bool HasHitIndexLanded(int hitIndex) => hitIndex < 32 && (hitsLandedMask & (1 << hitIndex)) != 0;

        /// <summary>Called on the attacker when one of its hits connects (hit or block).</summary>
        public void OnAttackContact(int hitIndex, bool hit, int hitstopTicks)
        {
            if (hitIndex < 32) hitsLandedMask |= 1 << hitIndex;
            moveContacted = true;
            moveHit |= hit;
            SetHitstop(hitstopTicks, null);
        }

        /// <summary>
        /// Called on the owner when one of its projectiles connects. If the move that fired it is still going,
        /// it counts as that move's contact (so 236A can be EX-cancelled when the fireball hits).
        /// </summary>
        public void OnProjectileContact(MoveData source, bool hit)
        {
            if (State != FighterState.Attack || source == null || currentMove != source) return;
            moveContacted = true;
            moveHit |= hit;
        }

        /// <summary>Whether this fighter blocks the hit right now (lever back, right stance, guardable state).</summary>
        public bool CanBlock(HitData hit)
        {
            if (hit.guard == GuardType.Unblockable) return false;
            if (Numpad.X(motion.CurrentRelDir) >= 0) return false;

            if (airborne)
            {
                return hit.airGuardable && State is FighterState.Airborne or FighterState.Blockstun;
            }

            if (State is not (FighterState.Idle or FighterState.Walk or FighterState.Crouch or FighterState.Guard
                or FighterState.Blockstun or FighterState.Landing))
            {
                return false;
            }

            bool crouch = Numpad.In(Numpad.Down, motion.CurrentRelDir);
            return hit.guard switch
            {
                GuardType.Low => crouch,
                GuardType.High => !crouch,
                _ => true,
            };
        }

        /// <param name="fromX">World x the hit comes from (the attacker, or a projectile); pushback is away from it.</param>
        public void TakeBlock(HitData hit, FighterController attacker, int hitstopTicks, float? fromX = null)
        {
            int away = AwayFrom(fromX ?? attacker.transform.position.x);
            currentMove = null;
            crouching = !airborne && Numpad.In(Numpad.Down, motion.CurrentRelDir);
            stunTicks = Mathf.Max(1, hit.blockstun);
            Enter(FighterState.Blockstun);

            Vector2 resume = (Vector2)rigidBody.linearVelocity;
            if (airborne)
            {
                push = 0f;
                resume = new Vector2(away * 1.5f, Mathf.Min(resume.y, 3f));
            }
            else
            {
                push = hit.pushback * away;
                resume = Vector2.zero;
            }
            lastPushApplied = 0f;
            SetHitstop(hitstopTicks, resume);

            AnimationSet a = Anim;
            if (a != null) PlayNow(airborne ? a.guardAir : crouching ? a.guardCrouch : a.guardStand);
        }

        public void TakeHit(HitData hit, int damage, FighterController attacker, bool counterHit, int hitstopTicks,
            float? fromX = null)
        {
            int away = AwayFrom(fromX ?? attacker.transform.position.x);
            currentMove = null;
            CombatSystem.Instance?.OnFighterHit(this);
            FacingRight = away < 0;
            ApplyFacingVisual();

            ComboHits++;
            ComboDamage += damage;
            ComboProration *= hit.proration;
            health.Damage(damage);

            bool wasCrouching = IsCrouching || (!airborne && Numpad.In(Numpad.Down, motion.CurrentRelDir));
            int stun = hit.hitstun + (counterHit ? counterHitBonusStun : 0);
            stun = Mathf.Max(hit.hitstun / 2, stun - (ComboHits - 1) / 2);

            Vector2 resume;
            // A knockout always knocks down, so the loser ends up lying on the floor.
            bool launched = airborne || hit.launch != Vector2.zero || hit.knockdown || IsDefeated;
            if (launched)
            {
                Vector2 launch = hit.launch != Vector2.zero ? hit.launch : airborne ? defaultAirLaunch : knockdownPop;
                resume = new Vector2(launch.x * away, launch.y);
                airborne = true;
                airHitCount++;
                push = 0f;
                stunTicks = stun;
                Enter(FighterState.AirHitstun);
                if (Anim != null) PlayNow(Anim.airHit);
            }
            else
            {
                resume = Vector2.zero;
                push = hit.pushback * away;
                crouching = wasCrouching;
                hitWasLow = hit.guard == GuardType.Low;
                stunTicks = stun;
                Enter(FighterState.Hitstun);
                AnimationSet a = Anim;
                if (a != null) PlayNow(crouching ? a.hitCrouch : hitWasLow ? a.hitLow : a.hitHigh);
            }

            lastPushApplied = 0f;
            SetHitstop(hitstopTicks, resume);
        }

        /// <summary>Adds pushback (units/s, world x). Used to push the attacker back when the defender is cornered.</summary>
        public void AddPush(float speed)
        {
            if (!airborne) push += speed;
        }

        /// <summary>True when touching the stage wall on the given side (-1 left, +1 right).</summary>
        public bool AtWall(int side)
        {
            float x = rigidBody.position.x;
            return side > 0 ? x >= maxX - 0.05f : x <= minX + 0.05f;
        }

        private int AwayFrom(float sourceX) => sourceX <= transform.position.x ? 1 : -1;

        private void SetHitstop(int ticks, Vector2? resume)
        {
            if (ticks <= 0 && resume == null) return;
            resumeVelocity = resume ?? (Vector2)rigidBody.linearVelocity;
            hitstop = Mathf.Max(hitstop, ticks);
            if (hitstop > 0) rigidBody.linearVelocity = Vector3.zero;
            else rigidBody.linearVelocity = resumeVelocity.Value + Vector2.right * lastPushApplied;
        }

        /// <summary>
        /// Puts the fighter back at <paramref name="position"/>, standing and idle, with full health, for a new
        /// round. Meter is kept. Pending commands and the combo are cleared.
        /// </summary>
        public void ResetForRound(Vector3 position, bool facingRight)
        {
            hitstop = 0;
            pendingFreeze = 0;
            resumeVelocity = null;
            push = 0f;
            lastPushApplied = 0f;
            velocity = Vector2.zero;
            currentMove = null;
            stunTicks = 0;
            chainUsed.Clear();
            ComboHits = 0;
            ComboDamage = 0;
            ComboProration = 1f;
            airHitCount = 0;
            LastComboHits = 0;
            LastComboDamage = 0;

            rigidBody.position = position;
            transform.position = position;
            rigidBody.linearVelocity = Vector3.zero;
            airborne = false;
            crouching = false;
            ResetAirActions();
            motion.ClearPending();
            health.Refill();

            FacingRight = facingRight;
            ApplyFacingVisual();
            Enter(FighterState.Idle);
            UpdateAnimation();
        }

        // ---------------------------------------------------------------- reaction states

        private void Blockstun()
        {
            if (airborne)
            {
                if (touchingGround && velocity.y <= 0f && StateTicks > 1)
                {
                    airborne = false;
                    velocity = new Vector2(0f, Mathf.Min(velocity.y, 0f));
                    ResetAirActions();
                }
            }
            else
            {
                velocity.x = 0f;
                crouching = Numpad.In(Numpad.Down, motion.CurrentRelDir);
            }

            if (StateTicks < stunTicks) return;
            if (airborne)
            {
                Enter(FighterState.Airborne);
            }
            else
            {
                Enter(FighterState.Idle);
                GroundNeutral();
            }
        }

        private void Hitstun()
        {
            velocity.x = 0f;
            if (StateTicks < stunTicks) return;
            Enter(FighterState.Idle);
            GroundNeutral();
        }

        private void AirHitstun()
        {
            if (touchingGround && velocity.y <= 0f && StateTicks > 1)
            {
                airborne = false;
                velocity = Vector2.zero;
                Enter(FighterState.Knockdown);
            }
        }

        private void Knockdown()
        {
            velocity.x = 0f;
            if (IsDefeated) return; // knocked out: stays down
            int lie = character != null ? character.knockdownTicks : 30;
            if (StateTicks >= lie) Enter(FighterState.Wakeup);
        }

        private void Wakeup()
        {
            velocity.x = 0f;
            FrameSequence wake = Anim?.wakeup;
            int duration = wake != null ? wake.TotalTicks : 20;
            if (StateTicks < duration) return;
            ResetAirActions();
            Enter(FighterState.Idle);
            GroundNeutral();
        }

        // ---------------------------------------------------------------- animation

        private void UpdateAnimation()
        {
            AnimationSet a = Anim;
            if (a == null) return;

            bool restart = restartAnimation;
            restartAnimation = false;
            FrameSequence current = animator.Sequence;

            switch (State)
            {
                case FighterState.Idle:
                    if (a.standUp != null && IsCrouchSequence(current)) PlayNow(a.standUp);
                    else if (current == a.standUp && !animator.IsFinished) { }
                    else Play(a.idle, false);
                    break;
                case FighterState.Walk:
                    Play(velocity.x * Facing >= 0f ? a.walkForward : a.walkBack, false);
                    break;
                case FighterState.Crouch:
                    if (IsCrouchSequence(current) && current != a.crouchDown) Play(a.crouch, false);
                    else if (current == a.crouchDown && !animator.IsFinished) { }
                    else if (current == a.crouchDown || a.crouchDown == null) Play(a.crouch, false);
                    else PlayNow(a.crouchDown);
                    break;
                case FighterState.Guard:
                    Play(crouching ? a.guardCrouch : a.guardStand, false);
                    break;
                case FighterState.PreJump: Play(a.preJump, restart); break;
                case FighterState.Airborne:
                    if (current == a.airJump && !animator.IsFinished && !restart) break;
                    Play(velocity.y > 0f ? a.jumpRise : a.jumpFall, false);
                    break;
                case FighterState.Run: Play(a.run, restart); break;
                case FighterState.RunBrake: Play(a.runBrake, restart); break;
                case FighterState.Backdash: Play(a.backdash, restart); break;
                case FighterState.AirDash: Play(airDashDirection > 0 ? a.airDashForward : a.airDashBack, restart); break;
                case FighterState.Landing: Play(a.landing, restart); break;
                case FighterState.Blockstun:
                    Play(airborne ? a.guardAir : crouching ? a.guardCrouch : a.guardStand, false);
                    break;
                case FighterState.Knockdown: Play(a.knockdown, restart); break;
                case FighterState.Wakeup: Play(a.wakeup, restart); break;
                // Attack, Hitstun and AirHitstun start their sequences when the state begins.
            }
        }

        private void Play(FrameSequence sequence, bool restart)
        {
            if (sequence != null) animator.Play(sequence, restart);
        }

        /// <summary>Starts a sequence now (restarting it) and suppresses the restart UpdateAnimation would do.</summary>
        private void PlayNow(FrameSequence sequence)
        {
            if (sequence != null) animator.Play(sequence, restart: true);
            restartAnimation = false;
        }

        private bool IsCrouchSequence(FrameSequence s)
        {
            AnimationSet a = Anim;
            if (s == null || a == null) return false;
            return s == a.crouch || s == a.crouchDown || s == a.guardCrouch || s == a.hitCrouch ||
                   (s is MoveData m && m.stance == Stance.Crouch);
        }

        // ---------------------------------------------------------------- helpers

        private void ApplyGravity(float scale)
        {
            velocity.y = Mathf.Max(velocity.y - profile.gravity * scale * Time.fixedDeltaTime, -profile.maxFallSpeed);
        }

        private void Enter(FighterState state)
        {
            // A combo ends as soon as the defender is in anything other than hitstun.
            if (ComboHits > 0 && state is not (FighterState.Hitstun or FighterState.AirHitstun))
            {
                EndCombo();
            }

            State = state;
            StateTicks = 0;
            restartAnimation = true;
            StateChanged?.Invoke(state);
        }

        private void ChangeState(FighterState state)
        {
            if (State != state) Enter(state);
        }

        private void EndCombo()
        {
            LastComboHits = ComboHits;
            LastComboDamage = ComboDamage;
            ComboHits = 0;
            ComboDamage = 0;
            ComboProration = 1f;
            airHitCount = 0;
            health.OnComboEnded();
        }

        private void UpdateFacing()
        {
            if (Opponent == null) return;

            float dx = Opponent.transform.position.x - transform.position.x;
            if (Mathf.Abs(dx) < 0.01f) return;

            bool right = dx > 0f;
            if (right == FacingRight) return;

            FacingRight = right;
            ApplyFacingVisual();
        }

        private void ApplyFacingVisual()
        {
            if (spriteRenderer != null) spriteRenderer.flipX = FacingRight == spriteFacesLeft;
        }

        private void ClampToStage()
        {
            if (minX >= maxX) return;

            Vector3 position = rigidBody.position;
            if (position.x < minX)
            {
                position.x = minX;
                rigidBody.position = position;
                if (velocity.x < 0f) velocity.x = 0f;
            }
            else if (position.x > maxX)
            {
                position.x = maxX;
                rigidBody.position = position;
                if (velocity.x > 0f) velocity.x = 0f;
            }
        }

        private bool CheckGround()
        {
            // Distance checked for colliders below the character
            const float groundCheckDistance = 0.05f;

            Bounds bounds = characterCollider.bounds;
            // Starts just above the character's feet so the ray doesn't begin inside the floor
            Vector3 origin = new Vector3(bounds.center.x, bounds.min.y + 0.01f, bounds.center.z);
            int count = Physics.RaycastNonAlloc(origin, Vector3.down, groundHits, groundCheckDistance + 0.01f,
                groundLayer, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                // Fighters aren't ground: landing on the other fighter's head would otherwise count as landing.
                Rigidbody body = groundHits[i].rigidbody;
                if (body != null && body != rigidBody && body.GetComponent<FighterController>() != null) continue;
                if (groundHits[i].collider == characterCollider) continue;
                return true;
            }
            return false;
        }

        private readonly RaycastHit[] groundHits = new RaycastHit[8];
    }
}
