using System;
using System.Linq;
using Characters.InputHandling;
using Characters.States;
using UnityEngine;

namespace Characters.Movement
{
    /// <summary>
    /// Fighter movement: walk, crouch, jumps (with prejump and air jumps), run, back dash and air dashes.
    ///
    /// Everything runs in FixedUpdate at 60 ticks per second:
    ///   1. sample this tick's input (<see cref="FighterInput"/>) and push it into <see cref="MotionInput"/>,
    ///   2. step the movement state machine, which pulls buffered commands (dashes, jumps) when it can act,
    ///   3. write the resulting velocity to the rigidbody.
    /// Gravity is applied here (per character, see <see cref="MovementProfile"/>), not by Unity.
    /// All lever reads are relative to facing: 6 is forward, 4 is back.
    /// </summary>
    [RequireComponent(typeof(Rigidbody), typeof(FighterInput), typeof(MotionInput))]
    public class FighterController : MonoBehaviour
    {
        [SerializeField] private MovementProfile profile;
        [SerializeField] private LayerMask groundLayer;
        [Tooltip("Enable if the sprite art faces left when not flipped.")]
        [SerializeField] private bool spriteFacesLeft = false;

        private static readonly Predicate<CommandMatch> IsDashCommand =
            m => m.Id == CommandId.DashForward || m.Id == CommandId.DashBack;

        // Components
        private Collider characterCollider;
        private Rigidbody rigidBody;
        private SpriteRenderer spriteRenderer;
        private FighterInput fighterInput;
        private MotionInput motion;

        // Per-tick physics state
        private Vector2 velocity;
        private bool touchingGround;

        // Air state
        private int airJumpsLeft;
        private int airDashesLeft;
        private int ticksSinceTakeoff;
        private bool jumpFromRun;
        private int airDashDirection;  // +1 forward, -1 back

        public MovementState State { get; private set; } = MovementState.Airborne;
        /// <summary>Ticks since the current state was entered.</summary>
        public int StateTicks { get; private set; }
        public bool FacingRight { get; private set; } = true;
        public int Facing => FacingRight ? 1 : -1;
        public bool IsGrounded => touchingGround && State != MovementState.Airborne && State != MovementState.AirDash;
        public FighterController Opponent { get; private set; }
        public MotionInput Motion => motion;
        public MovementProfile Profile => profile;

        /// <summary>True when free to act (start attacks, guard). A future attack system should check this.</summary>
        public bool IsActionable => State is MovementState.Idle or MovementState.Walk or MovementState.Crouch
            or MovementState.Run or MovementState.Airborne;

        public event Action<MovementState> StateChanged;

        private bool CanTurn => State is MovementState.Idle or MovementState.Walk or MovementState.Crouch
            or MovementState.Landing;

        private void Awake()
        {
            characterCollider = GetComponent<Collider>();
            rigidBody = GetComponent<Rigidbody>();
            spriteRenderer = GetComponent<SpriteRenderer>();
            fighterInput = GetComponent<FighterInput>();
            motion = GetComponent<MotionInput>();

            if (profile == null)
            {
                Debug.LogWarning($"{name}: no {nameof(MovementProfile)} assigned, using defaults.", this);
                profile = ScriptableObject.CreateInstance<MovementProfile>();
            }

            rigidBody.useGravity = false;
            rigidBody.constraints |= RigidbodyConstraints.FreezeRotation | RigidbodyConstraints.FreezePositionZ;

            ResetAirActions();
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
        }

        private void FixedUpdate()
        {
            if (CanTurn) UpdateFacing();

            motion.Tick(fighterInput.Sample(), FacingRight);

            velocity = rigidBody.linearVelocity;
            touchingGround = CheckGround();
            StateTicks++;
            ticksSinceTakeoff++;

            if (State != MovementState.AirDash) ApplyGravity();

            switch (State)
            {
                case MovementState.Idle:
                case MovementState.Walk:
                case MovementState.Crouch:
                    GroundNeutral();
                    break;
                case MovementState.PreJump: PreJump(); break;
                case MovementState.Run: Run(); break;
                case MovementState.RunBrake: RunBrake(); break;
                case MovementState.Backdash: Backdash(); break;
                case MovementState.Airborne: Airborne(); break;
                case MovementState.AirDash: AirDash(); break;
                case MovementState.Landing: Landing(); break;
            }

            rigidBody.linearVelocity = velocity;
        }

        // ---------------------------------------------------------------- ground states

        private void GroundNeutral()
        {
            if (!touchingGround)
            {
                Fall();
                return;
            }

            if (TryStartGroundDash()) return;

            byte dir = motion.CurrentRelDir;
            if (Numpad.In(Numpad.Up, dir) || motion.TryConsumeUpEntered(motion.BufferTicks))
            {
                StartPreJump(fromRun: false);
                return;
            }

            if (Numpad.In(Numpad.Down, dir))
            {
                velocity.x = 0f;
                ChangeState(MovementState.Crouch);
                return;
            }

            int x = Numpad.X(dir);
            velocity.x = x > 0 ? profile.walkForwardSpeed * Facing
                       : x < 0 ? -profile.walkBackSpeed * Facing
                       : 0f;
            ChangeState(x == 0 ? MovementState.Idle : MovementState.Walk);
        }

        private bool TryStartGroundDash()
        {
            if (!motion.TryConsume(IsDashCommand, out CommandMatch dash)) return false;

            if (dash.Id == CommandId.DashBack)
            {
                Enter(MovementState.Backdash);
                velocity.x = -profile.backdashSpeed * Facing;
            }
            else
            {
                Enter(MovementState.Run);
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
                Enter(MovementState.RunBrake);
            }
        }

        private void RunBrake()
        {
            if (!touchingGround)
            {
                Fall();
                return;
            }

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
                Enter(MovementState.Idle);
            }
        }

        private void Backdash()
        {
            velocity.x = StateTicks < profile.backdashTicks ? -profile.backdashSpeed * Facing : 0f;

            if (StateTicks >= profile.backdashTicks + profile.backdashRecoveryTicks)
            {
                Enter(MovementState.Idle);
            }
        }

        // ---------------------------------------------------------------- jumping

        private void StartPreJump(bool fromRun)
        {
            jumpFromRun = fromRun;
            if (!fromRun) velocity.x = 0f;
            Enter(MovementState.PreJump);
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
            Enter(MovementState.Airborne);
        }

        private void Fall()
        {
            ticksSinceTakeoff = 0;
            Enter(MovementState.Airborne);
        }

        private void Airborne()
        {
            if (velocity.y <= 0f && touchingGround)
            {
                Land();
                return;
            }

            if (airDashesLeft > 0 &&
                ticksSinceTakeoff >= profile.airDashMinTicksAfterTakeoff &&
                motion.TryConsume(IsDashCommand, out CommandMatch dash))
            {
                StartAirDash(dash.Id == CommandId.DashForward ? 1 : -1);
                return;
            }

            if (airJumpsLeft > 0 && motion.TryConsumeUpEntered(motion.BufferTicks))
            {
                int x = Numpad.X(motion.CurrentRelDir);
                velocity = new Vector2(x * profile.airJumpHorizontalSpeed * Facing, profile.airJumpVelocity);
                airJumpsLeft--;
                Enter(MovementState.Airborne);
            }
        }

        private void StartAirDash(int direction)
        {
            airDashesLeft--;
            airDashDirection = direction;
            Enter(MovementState.AirDash);
            SetAirDashVelocity();
        }

        private void AirDash()
        {
            if (touchingGround)
            {
                Land();
                return;
            }

            SetAirDashVelocity();

            int duration = airDashDirection > 0 ? profile.airDashTicks : profile.backAirDashTicks;
            if (StateTicks >= duration)
            {
                velocity.x *= profile.airDashMomentumKept;
                Enter(MovementState.Airborne);
            }
        }

        private void SetAirDashVelocity()
        {
            float speed = airDashDirection > 0 ? profile.airDashSpeed : profile.backAirDashSpeed;
            velocity = new Vector2(airDashDirection * speed * Facing, 0f);
        }

        private void Land()
        {
            velocity = new Vector2(0f, Mathf.Min(velocity.y, 0f));
            ResetAirActions();
            Enter(MovementState.Landing);
        }

        private void Landing()
        {
            velocity.x = 0f;
            if (StateTicks < profile.landingTicks) return;

            // Act on the same tick the landing ends, so buffered jumps and dashes come out immediately.
            Enter(MovementState.Idle);
            GroundNeutral();
        }

        private void ResetAirActions()
        {
            airJumpsLeft = profile.maxAirJumps;
            airDashesLeft = profile.maxAirDashes;
        }

        // ---------------------------------------------------------------- helpers

        private void ApplyGravity()
        {
            velocity.y = Mathf.Max(velocity.y - profile.gravity * Time.fixedDeltaTime, -profile.maxFallSpeed);
        }

        private void Enter(MovementState state)
        {
            State = state;
            StateTicks = 0;
            StateChanged?.Invoke(state);
        }

        private void ChangeState(MovementState state)
        {
            if (State != state) Enter(state);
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

        private bool CheckGround()
        {
            // Distance checked for colliders below the character
            const float groundCheckDistance = 0.05f;

            Bounds bounds = characterCollider.bounds;
            // Starts just above the character's feet so the ray doesn't begin inside the floor
            Vector3 origin = new Vector3(bounds.center.x, bounds.min.y + 0.01f, bounds.center.z);
            return Physics.Raycast(origin, Vector3.down, groundCheckDistance + 0.01f, groundLayer);
        }
    }
}
