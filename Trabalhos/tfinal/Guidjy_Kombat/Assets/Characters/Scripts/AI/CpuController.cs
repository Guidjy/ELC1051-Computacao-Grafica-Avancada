using System;
using System.Collections.Generic;
using Characters.Combat;
using Characters.InputHandling;
using Characters.Movement;
using Characters.States;
using UnityEngine;

namespace Characters.AI
{
    /// <summary>
    /// The CPU opponent: a finite state machine (<see cref="CpuState"/>) that plays the fighter's controls.
    ///
    /// Each tick, inside the fighter's FixedUpdate (<see cref="FighterInput.Sample"/> calls <see cref="Sample"/>):
    ///   1. perceive: record a <see cref="CpuSnapshot"/> and read the one from <see cref="CpuProfile.reactionTicks"/> ago;
    ///   2. global transitions (KO, hit, blockstun, threat, jump in, punishable recovery), highest priority first;
    ///   3. the current state's tick, which may take one of its own transitions;
    ///   4. output: the playing <see cref="InputScript"/>, or else the state's lever and buttons, as an absolute
    ///      <see cref="InputFrame"/>.
    /// The output goes through the same path as a pad (motion detection, the input buffer, cancel rules), so
    /// the CPU can only do what a player can. Randomness only chooses between transitions (a probabilistic FSM).
    /// Own state is read without delay; the opponent is read delayed.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(FighterController), typeof(FighterInput), typeof(MotionInput))]
    public class CpuController : MonoBehaviour, IInputSource
    {
        [SerializeField] private CpuDifficulty difficulty = CpuDifficulty.Normal;
        [Tooltip("Load the difficulty's preset values on start. Turn off to tune the values below by hand.")]
        [SerializeField] private bool usePreset = true;
        [SerializeField] private CpuProfile profile = new();
        [Tooltip("Random seed (0 = different every match).")]
        [SerializeField] private int seed;
        [SerializeField] private bool logTransitions;

        // Range bands (world units, measured to the opponent's hurtboxes).
        private const float CloseGap = 0.55f;
        private const float FarGap = 3.2f;
        private const float AntiAirGap = 2.2f;
        private const float ThreatMargin = 0.5f;
        private const float ProjectileAlert = 3.5f;
        private const int ThreatLookahead = 20;
        private const int ActionTimeout = 150;

        private enum Act { None, Waiting, Inputting, Running, Done }

        private FighterController self;
        private FighterInput fighterInput;
        private MotionInput motion;
        private CpuMoveBook book;
        private CpuSenses senses;
        private System.Random rng;
        private readonly InputScript script = new();
        private readonly List<(CpuState state, float weight)> options = new(8);
        private bool initialized;
        private CpuSnapshot S;  // the delayed snapshot used by this tick's decisions
        private float pokeRange;

        // Output when no script is playing (relative lever, held buttons).
        private byte lever = Numpad.Neutral;
        private Buttons buttons;
        private Buttons lastHeld;

        // Per-state memory.
        private int stateTimer;
        private int plan;
        private bool quickThink;
        private CpuMoveInfo chosen;
        private int noThreatTicks;
        private bool stanceLow;
        private int stanceSerial = -1;
        private HitData stanceHit;

        // One roll per opponent action (not every tick).
        private int blockRollSerial = -1;
        private bool blockNoticed;
        private int projectileRollId;
        private int projectileRollAge = int.MaxValue;
        private bool projectileNoticed;
        private int antiAirRollSerial = -1;
        private int punishRollSerial = -1;

        // Single actions (one move or one movement script).
        private Act act;
        private string actNotation;
        private int actTicks;
        private bool actContact;
        private bool actHit;

        // Chains (Pressure, Combo).
        private string[] route;
        private int routeIndex;        // index of the move of the route that is running (-1 = none yet)
        private MoveData chainMove;
        private bool chainIssued;
        private int issueWait;
        private int contactTicks;
        private int chainSteps;
        private bool linkNext;

        public CpuState State { get; private set; } = CpuState.Inactive;
        public int StateTicks { get; private set; }
        public string LastTransition { get; private set; } = "";
        public CpuProfile Profile => profile;

        public CpuDifficulty Difficulty
        {
            get => difficulty;
            set
            {
                difficulty = value;
                usePreset = true;
                profile = CpuProfile.For(value);
            }
        }

        private FighterController Opp => self.Opponent;

        // ---------------------------------------------------------------- lifecycle

        private void Awake()
        {
            self = GetComponent<FighterController>();
            fighterInput = GetComponent<FighterInput>();
            motion = GetComponent<MotionInput>();
            if (usePreset) profile = CpuProfile.For(difficulty);
        }

        private void OnEnable() => fighterInput.Source = this;

        private void OnDisable()
        {
            if (fighterInput != null && ReferenceEquals(fighterInput.Source, this)) fighterInput.Source = null;
        }

        private bool EnsureInitialized()
        {
            if (initialized) return true;
            if (Opp == null || self.Character == null) return false;

            book = new CpuMoveBook(self);
            CpuMoveBook oppBook = Opp.Character == self.Character ? book : new CpuMoveBook(Opp);
            senses = new CpuSenses(oppBook);
            rng = new System.Random(seed != 0 ? seed : Environment.TickCount ^ GetHashCode());
            pokeRange = 0.8f;
            foreach (CpuMoveInfo p in book.Pokes) pokeRange = Mathf.Max(pokeRange, p.reach);
            initialized = true;
            return true;
        }

        // ---------------------------------------------------------------- IInputSource

        public InputFrame Sample()
        {
            if (!EnsureInitialized()) return InputFrame.Neutral;

            senses.Capture(self, Opp);
            S = senses.Get(profile.reactionTicks);
            StateTicks++;

            if (!GlobalTransitions()) TickState();
            return Emit();
        }

        private InputFrame Emit()
        {
            if (!script.Next(out byte rel, out Buttons held))
            {
                rel = lever;
                held = buttons;
            }

            InputFrame frame = new()
            {
                // ToRelative mirrors when facing left, and mirroring is its own inverse.
                dir = Numpad.ToRelative(rel, self.FacingRight),
                held = held,
                pressed = held & ~lastHeld,
                released = lastHeld & ~held,
            };
            frame.relDir = frame.dir;
            lastHeld = held;
            return frame;
        }

        // ---------------------------------------------------------------- transitions

        private bool Go(CpuState next, string why)
        {
            CpuState previous = State;
            State = next;
            StateTicks = 0;
            LastTransition = $"{previous} > {next}: {why}";
            if (logTransitions) Debug.Log($"[CPU {name}] {LastTransition}", this);
            Enter(next);
            return true;
        }

        /// <summary>Checked every tick before the state's own transitions. Returns true if the state changed.</summary>
        private bool GlobalTransitions()
        {
            if (self.InputLocked || self.IsDefeated || Opp.IsDefeated)
            {
                return State != CpuState.Inactive && Go(CpuState.Inactive, "locked or KO");
            }
            if (State == CpuState.Inactive) return false;

            switch (self.State)
            {
                case FighterState.Hitstun:
                case FighterState.AirHitstun:
                case FighterState.Knockdown:
                    return State != CpuState.Hurt && Go(CpuState.Hurt, "got hit");
                case FighterState.Wakeup:
                    return State is not (CpuState.Hurt or CpuState.WakeupChoice) && Go(CpuState.Hurt, "waking up");
                case FighterState.Blockstun:
                    return State != CpuState.Block && Go(CpuState.Block, "blockstun");
            }

            if (State != CpuState.Block && SelfCanGuard && NoticeThreat(out string threat))
            {
                return Go(CpuState.Block, threat);
            }
            if (State is not (CpuState.AntiAir or CpuState.Combo) && SelfCanAttackGround && NoticeJumpIn())
            {
                return Go(CpuState.AntiAir, "jump in");
            }
            if (State is not (CpuState.Punish or CpuState.Combo) && SelfCanAttackGround && NoticePunish())
            {
                return Go(CpuState.Punish, $"{S.oppMove.displayName} recovering");
            }
            return false;
        }

        private void Enter(CpuState state)
        {
            byte previousLever = lever;
            script.Clear();
            lever = Numpad.Neutral;
            buttons = Buttons.None;
            act = Act.None;
            plan = 0;
            stateTimer = 0;

            switch (state)
            {
                case CpuState.Inactive:
                    senses.Clear();
                    break;

                case CpuState.Neutral:
                    if (quickThink)
                    {
                        stateTimer = 2;
                        if (self.State != FighterState.Run) lever = previousLever;
                    }
                    else
                    {
                        stateTimer = profile.decisionInterval + rng.Next(0, profile.decisionInterval / 2 + 1);
                        lever = NeutralLever();
                    }
                    quickThink = false;
                    break;

                case CpuState.Approach:
                    lever = 6;
                    stateTimer = 90;
                    if (S.gap > FarGap && Roll(0.5f))
                    {
                        plan = 1; // run: Dash, then hold forward
                        script.Hold(6, 1).Hold(6, 2, Buttons.Dash);
                    }
                    break;

                case CpuState.Retreat:
                    if (self.AtWall(-self.Facing) && Roll(0.6f))
                    {
                        plan = 2; // jump out over the opponent
                        script.Hold(9, self.Profile.prejumpTicks + 2);
                        act = Act.Inputting;
                    }
                    else if (Roll(0.4f))
                    {
                        plan = 1; // back dash
                        script.Hold(4, 1).Hold(4, 2, Buttons.Dash);
                        act = Act.Inputting;
                    }
                    else
                    {
                        lever = 4;
                        stateTimer = 20 + rng.Next(0, 25);
                    }
                    break;

                case CpuState.Zone:
                    chosen = book.Zoning.Count > 0 ? book.Zoning[rng.Next(book.Zoning.Count)] : null;
                    if (chosen != null) BeginAct(chosen.name);
                    break;

                case CpuState.JumpIn:
                    script.Hold(9, self.Profile.prejumpTicks + 2);
                    chosen = book.Get("j.C") ?? book.Get("j.B") ?? book.Get("j.A");
                    break;

                case CpuState.Poke:
                    chosen = ChoosePoke(S.gap);
                    if (chosen != null) BeginAct(chosen.name);
                    break;

                case CpuState.Pressure:
                case CpuState.Combo:
                    // The chain was set up by StartChain before the transition. Keep a held down direction, so
                    // 2A > 2B isn't read as 2, 5, 2B (the 22 motion).
                    if (Numpad.In(Numpad.Down, previousLever)) lever = previousLever;
                    break;

                case CpuState.Throw:
                    lever = 6;
                    break;

                case CpuState.AntiAir:
                    chosen = ChooseAntiAir();
                    if (chosen != null) BeginAct(NameWithMeter(chosen.name));
                    break;

                case CpuState.Block:
                    noThreatTicks = 0;
                    stanceSerial = -1;
                    ChooseStance();
                    lever = stanceLow ? (byte)1 : (byte)4;
                    break;

                case CpuState.Punish:
                    if (chosen != null) BeginAct(chosen.name);
                    break;

                case CpuState.Hurt:
                    break;

                case CpuState.WakeupChoice:
                    ChooseWakeup();
                    break;

                case CpuState.Okizeme:
                    ChooseOkizeme();
                    break;
            }
        }

        private void TickState()
        {
            switch (State)
            {
                case CpuState.Inactive: TickInactive(); break;
                case CpuState.Neutral: TickNeutral(); break;
                case CpuState.Approach: TickApproach(); break;
                case CpuState.Retreat: TickRetreat(); break;
                case CpuState.Zone: TickSingleMove(handOff: false); break;
                case CpuState.JumpIn: TickJumpIn(); break;
                case CpuState.Poke: TickSingleMove(handOff: true); break;
                case CpuState.Pressure: TickChain(comboMode: false); break;
                case CpuState.Combo: TickChain(comboMode: true); break;
                case CpuState.Throw: TickThrow(); break;
                case CpuState.AntiAir: TickSingleMove(handOff: true); break;
                case CpuState.Block: TickBlock(); break;
                case CpuState.Punish: TickSingleMove(handOff: true); break;
                case CpuState.Hurt: TickHurt(); break;
                case CpuState.WakeupChoice: TickWakeup(); break;
                case CpuState.Okizeme: TickOkizeme(); break;
            }
        }

        // ---------------------------------------------------------------- states

        private void TickInactive()
        {
            if (!self.InputLocked && !self.IsDefeated && !Opp.IsDefeated) Go(CpuState.Neutral, "fight");
        }

        private void TickNeutral()
        {
            if (StateTicks < stateTimer || !SelfCanAttackGround) return;

            if (S.oppDown || S.oppState == FighterState.AirHitstun)
            {
                Go(CpuState.Okizeme, "opponent down");
                return;
            }

            float aggr = profile.aggression;
            bool cornered = self.AtWall(-self.Facing);
            bool lowHealth = self.Health.Current < self.Health.Max * 0.3f;
            string band;
            options.Clear();

            if (S.gap <= CloseGap || S.dist <= book.ThrowRange)
            {
                band = "close";
                Add(CpuState.Pressure, book.Pressure.Count > 0 ? 3f * aggr : 0f);
                Add(CpuState.Throw, book.HasThrow && !S.oppAirborne ? 1.5f * aggr : 0f);
                Add(CpuState.Poke, 0.5f);
                Add(CpuState.Retreat, 1.2f * (1f - aggr));
                Add(CpuState.Neutral, 1f);
            }
            else if (S.gap <= pokeRange)
            {
                band = "mid";
                Add(CpuState.Poke, 2.5f);
                Add(CpuState.Approach, 1.5f * aggr);
                Add(CpuState.JumpIn, 0.8f * aggr);
                Add(CpuState.Zone, 0.4f);
                Add(CpuState.Retreat, 0.5f * (1f - aggr));
                Add(CpuState.Neutral, 1f);
            }
            else
            {
                band = "far";
                Add(CpuState.Approach, 2.5f * aggr + 0.5f);
                Add(CpuState.Zone, book.Zoning.Count > 0 ? 1.5f : 0f);
                Add(CpuState.JumpIn, S.gap < FarGap + 1f ? 0.6f * aggr : 0f);
                Add(CpuState.Neutral, 0.8f);
            }
            if (lowHealth && cornered) Add(CpuState.Retreat, 2f);

            CpuState next = Pick();
            if (next == CpuState.Pressure) StartChain(book.Pressure[rng.Next(book.Pressure.Count)], -1, false);
            Go(next, band);
        }

        private void TickApproach()
        {
            lever = 6;
            if (S.gap <= pokeRange * 0.9f)
            {
                quickThink = true;
                Go(CpuState.Neutral, "in range");
                return;
            }
            if (plan == 0 && StateTicks == 20 && S.gap > 1.5f && Roll(0.2f * profile.aggression))
            {
                Go(CpuState.JumpIn, "jump in from approach");
                return;
            }
            if (StateTicks > stateTimer) Go(CpuState.Neutral, "approach timeout");
        }

        private void TickRetreat()
        {
            if (plan == 0)
            {
                lever = 4;
                if (StateTicks >= stateTimer || self.AtWall(-self.Facing))
                {
                    quickThink = true;
                    Go(CpuState.Neutral, "retreated");
                }
                return;
            }

            if (act == Act.Inputting && !script.Playing) act = Act.Running;
            if (act == Act.Running && StateTicks > 6 && SelfFree) Go(CpuState.Neutral, "retreated");
            if (StateTicks > ActionTimeout) Go(CpuState.Neutral, "retreat timeout");
        }

        /// <summary>Zone, Poke, AntiAir, Punish: one move, then hand over to a chain on contact, or back to Neutral.</summary>
        private void TickSingleMove(bool handOff)
        {
            if (act == Act.None)
            {
                // Nothing to do (no such move, or nothing in range).
                if (State == CpuState.Poke) Go(CpuState.Approach, "nothing in range");
                else Go(CpuState.Neutral, "no move");
                return;
            }

            TickAct();
            if (handOff && act == Act.Running && TryHandOff()) return;
            if (act == Act.Done) FinishAction();
        }

        private void TickJumpIn()
        {
            int prejump = self.Profile.prejumpTicks;
            bool airborne = !self.IsGrounded;

            if (plan == 0)
            {
                // Rising, then the air normal on the way down once the opponent is in reach.
                if (airborne && chosen != null && self.Body.linearVelocity.y < 1f && S.gap <= chosen.reach + 0.2f)
                {
                    BeginAct(chosen.name);
                    plan = 1;
                }
                else if (!airborne && StateTicks > prejump + 6)
                {
                    plan = 1; // landed without attacking
                }
            }
            if (act != Act.None) TickAct();

            if (!airborne && StateTicks > prejump + 6)
            {
                string jumpMove = chosen != null ? chosen.name : null;
                if (actHit && HandOffFinished(book.Combos, jumpMove, CpuState.Combo, "jump in hit")) return;
                if (actContact && HandOffFinished(book.Pressure, jumpMove, CpuState.Pressure, "jump in blocked")) return;
                if (SelfFree)
                {
                    quickThink = true;
                    Go(CpuState.Neutral, "landed");
                    return;
                }
            }
            if (StateTicks > ActionTimeout) Go(CpuState.Neutral, "jump timeout");
        }

        private void TickThrow()
        {
            if (plan == 0)
            {
                lever = 6;
                if (S.dist <= book.ThrowRange - 0.15f && !S.oppAirborne && SelfCanAttackGround)
                {
                    BeginActScript(s => s.Hold(6, 1).Hold(6, 2, Buttons.Heavy));
                    plan = 1;
                }
                else if (StateTicks > 45)
                {
                    Go(CpuState.Neutral, "couldn't reach for a throw");
                }
                return;
            }

            TickAct();
            if (act == Act.Done) FinishAction();
        }

        private void TickBlock()
        {
            if (S.oppNextHit != null && (S.oppMoveSerial != stanceSerial || S.oppNextHit != stanceHit)) ChooseStance();
            lever = !self.IsGrounded || !stanceLow ? (byte)4 : (byte)1;

            bool threat = ThreatPresent() || self.State == FighterState.Blockstun || S.projectileGap <= ProjectileAlert;
            noThreatTicks = threat ? 0 : noThreatTicks + 1;
            if (noThreatTicks >= 3)
            {
                quickThink = true;
                Go(CpuState.Neutral, "threat over");
            }
        }

        private void TickHurt()
        {
            if (self.State == FighterState.Wakeup)
            {
                Go(CpuState.WakeupChoice, "wakeup");
                return;
            }
            if (SelfFree || self.State == FighterState.Airborne)
            {
                quickThink = true;
                Go(CpuState.Neutral, "recovered");
            }
        }

        private void TickWakeup()
        {
            int wakeTicks = self.Character.animations.wakeup != null ? self.Character.animations.wakeup.TotalTicks : 20;
            int left = self.State == FighterState.Wakeup ? wakeTicks - self.StateTicks : 0;

            switch (plan)
            {
                case 0: // block
                    lever = 1;
                    if (SelfFree)
                    {
                        quickThink = true;
                        Go(ThreatPresent() ? CpuState.Block : CpuState.Neutral, "woke up guarding");
                    }
                    return;

                case 1: // reversal: input the motion so its button lands in the last ticks of the wakeup
                case 2: // back dash
                    if (act == Act.Waiting && left <= (plan == 1 ? 7 : 3))
                    {
                        if (plan == 1) StartScript(actNotation);
                        else BeginActScript(s => s.Hold(4, 1).Hold(4, 2, Buttons.Dash));
                    }
                    if (act is Act.Inputting or Act.Running or Act.Done) TickAct();
                    if (act == Act.Done) FinishAction();
                    if (StateTicks > ActionTimeout) Go(CpuState.Neutral, "wakeup timeout");
                    return;

                default:
                    if (SelfFree)
                    {
                        quickThink = true;
                        Go(CpuState.Neutral, "woke up");
                    }
                    return;
            }
        }

        private void TickOkizeme()
        {
            int wake = TicksToWake();
            bool oppDown = wake >= 0 || Opp.State == FighterState.AirHitstun;

            if (StateTicks > 240)
            {
                Go(CpuState.Neutral, "okizeme timeout");
                return;
            }

            switch (plan)
            {
                case 0: // meaty
                    if (act == Act.None)
                    {
                        if (chosen == null || !oppDown)
                        {
                            Go(CpuState.Neutral, "missed the wakeup");
                            return;
                        }
                        float target = Mathf.Max(0.1f, chosen.reach - 0.2f);
                        lever = S.gap > target ? (byte)6 : (byte)5;
                        // The press is one tick after the script starts, so the first active frame lands on the
                        // tick the opponent becomes hittable.
                        if (wake >= 0 && wake <= chosen.startup + 1 && SelfCanAttackGround) BeginAct(chosen.name);
                        return;
                    }
                    TickAct();
                    if (act == Act.Running && TryHandOff()) return;
                    if (act == Act.Done) FinishAction();
                    return;

                case 1: // throw as the opponent gets up
                    if (act == Act.None)
                    {
                        lever = S.dist > book.ThrowRange - 0.25f ? (byte)6 : (byte)5;
                        if (!oppDown && Opp.IsGrounded && S.dist <= book.ThrowRange - 0.15f && SelfCanAttackGround)
                        {
                            BeginActScript(s => s.Hold(6, 1).Hold(6, 2, Buttons.Heavy));
                        }
                        else if (!oppDown && StateTicks > stateTimer + 20)
                        {
                            Go(CpuState.Neutral, "throw missed the wakeup");
                        }
                        return;
                    }
                    TickAct();
                    if (act == Act.Done) FinishAction();
                    return;

                default: // wait and guard (bait a reversal)
                    lever = 1;
                    if (!oppDown) stateTimer++;
                    if (stateTimer > 12)
                    {
                        quickThink = true;
                        Go(CpuState.Neutral, "waited out the wakeup");
                    }
                    return;
            }
        }

        // ---------------------------------------------------------------- chains (Pressure / Combo)

        /// <param name="index">Index in <paramref name="r"/> of the move that is running, or -1 to start from the first.</param>
        /// <param name="link">The move at <paramref name="index"/> already ended (e.g. a jump in that landed): link the next one.</param>
        private void StartChain(string[] r, int index, bool link)
        {
            route = r;
            routeIndex = index;
            chainMove = index >= 0 ? self.CurrentMove : null;
            chainIssued = false;
            issueWait = 0;
            contactTicks = 0;
            chainSteps = 0;
            linkNext = link;
        }

        private void TickChain(bool comboMode)
        {
            if (route == null)
            {
                Go(CpuState.Neutral, "no route");
                return;
            }
            if (script.Playing) return;

            MoveData current = self.CurrentMove;

            if (chainIssued)
            {
                // Waiting for the issued move to start (a cancel, or a link once actionable).
                if (current != null && current != chainMove)
                {
                    chainMove = current;
                    chainIssued = false;
                    contactTicks = 0;
                    routeIndex++;
                    chainSteps++;
                }
                else if (++issueWait > 14)
                {
                    FinishChain("the next move didn't come out");
                }
                return;
            }

            if (current == null)
            {
                bool first = routeIndex < 0;
                if ((first || linkNext) && routeIndex + 1 < route.Length && SelfCanAttack)
                {
                    linkNext = false;
                    Issue(route[routeIndex + 1], comboMode);
                    return;
                }
                if (SelfFree && !first) FinishChain("route over");
                else if (StateTicks > 60) FinishChain("couldn't start");
                return;
            }

            if (current != chainMove)
            {
                chainMove = current; // charged or branch version of the same move
                contactTicks = 0;
            }
            if (self.MoveContacted) contactTicks++;
            if (contactTicks < Mathf.Max(1, profile.confirmTicks)) return;
            // A press during a long hitstop would expire from the input buffer before the cancel can happen.
            if (self.InHitstop) return;

            if (!comboMode && self.MoveHit)
            {
                // Hit confirmed in a blockstring: continue as a combo.
                string[] combo = FindRoute(book.Combos, current.displayName, out int index);
                if (combo != null)
                {
                    StartChain(combo, index, false);
                    contactTicks = profile.confirmTicks;
                    Go(CpuState.Combo, "hit confirmed");
                    return;
                }
            }

            bool continueChain = comboMode ? self.MoveHit : self.MoveContacted;
            if (continueChain && routeIndex + 1 < route.Length && chainSteps < profile.maxChainSteps)
            {
                Issue(route[routeIndex + 1], comboMode);
            }
        }

        private void Issue(string notation, bool comboMode)
        {
            StartScript(comboMode ? NameWithMeter(notation) : notation);
            chainIssued = true;
            issueWait = 0;
        }

        private void FinishChain(string why)
        {
            if (OpponentDownOrFalling) Go(CpuState.Okizeme, why);
            else if (State == CpuState.Pressure && book.HasThrow && S.dist <= book.ThrowRange + 0.6f &&
                     Roll(profile.aggression * 0.4f))
            {
                Go(CpuState.Throw, "throw after the blockstring");
            }
            else
            {
                quickThink = true;
                Go(CpuState.Neutral, why);
            }
        }

        /// <summary>The running move made contact: continue it as a combo (on hit) or a blockstring (on block).</summary>
        private bool TryHandOff()
        {
            MoveData current = self.CurrentMove;
            if (current == null || !self.MoveContacted) return false;

            if (self.MoveHit)
            {
                string[] combo = FindRoute(book.Combos, current.displayName, out int i);
                if (combo == null) return false;
                StartChain(combo, i, false);
                return Go(CpuState.Combo, $"{current.displayName} hit");
            }

            if (!Roll(profile.aggression)) return false;
            string[] pressure = FindRoute(book.Pressure, current.displayName, out int j);
            if (pressure == null) return false;
            StartChain(pressure, j, false);
            return Go(CpuState.Pressure, $"{current.displayName} blocked");
        }

        /// <summary>Like <see cref="TryHandOff"/> for a move that already ended (an air normal that landed).</summary>
        private bool HandOffFinished(List<string[]> routes, string moveName, CpuState next, string why)
        {
            string[] r = FindRoute(routes, moveName, out int i);
            if (r == null || i + 1 >= r.Length) return false;
            StartChain(r, i, true);
            return Go(next, why);
        }

        private string[] FindRoute(List<string[]> routes, string moveName, out int index)
        {
            index = -1;
            if (moveName == null) return null;

            // Pick at random among the routes that contain the move (and continue after it).
            string[] found = null;
            int matches = 0;
            foreach (string[] r in routes)
            {
                int i = Array.IndexOf(r, moveName);
                if (i < 0 || i + 1 >= r.Length) continue;
                matches++;
                if (rng.Next(matches) == 0)
                {
                    found = r;
                    index = i;
                }
            }
            return found;
        }

        /// <summary>Swaps a combo ender for its meter version when the profile allows it and there's meter.</summary>
        private string NameWithMeter(string notation)
        {
            if (!profile.useMeter) return notation;

            string[] upgrades = notation switch
            {
                "236B" => new[] { "41236C", "236C" },
                "623B" => new[] { "623C" },
                _ => null,
            };
            if (upgrades == null) return notation;

            foreach (string u in upgrades)
            {
                CpuMoveInfo info = book.Get(u);
                if (info != null && self.Meter.CanSpend(info.move.meterCost) && Roll(0.6f)) return u;
            }
            return notation;
        }

        // ---------------------------------------------------------------- single actions

        private void BeginAct(string notation)
        {
            actNotation = notation;
            actTicks = 0;
            actContact = false;
            actHit = false;
            act = Act.Waiting;
            if (State is CpuState.WakeupChoice) return; // started on cue in TickWakeup
            TryStartWaitingAct();
        }

        private void BeginActScript(Action<InputScript> build)
        {
            script.Clear();
            build(script);
            actNotation = null;
            actTicks = 0;
            actContact = false;
            actHit = false;
            act = Act.Inputting;
        }

        private void TryStartWaitingAct()
        {
            if (act != Act.Waiting) return;
            bool air = actNotation.StartsWith("j.");
            if (air ? self.State is FighterState.Airborne or FighterState.AirDash : SelfCanAttackGround)
            {
                StartScript(actNotation);
            }
        }

        /// <summary>Queues a move's input, with neutral ticks first when needed so it isn't read as another motion.</summary>
        private void StartScript(string notation)
        {
            script.Clear();
            if (InputScript.TryParse(notation, out string digits, out _))
            {
                // Higher-priority motions hide inside these if the lever was somewhere else just before:
                // 6/3 + 236 reads as 623 (or 323), 4 + 236 as 41236; 4/1 + 214 as 421 (or 121), 6 + 214 as 63214.
                if (digits == "236") PrefixClear(Numpad.Of(6, 3, 4), 14);
                else if (digits == "214") PrefixClear(Numpad.Of(4, 1, 6), 14);
                else if (digits.Length == 1) PrefixHoldDown((byte)(digits[0] - '0'));
            }
            script.Notation(notation);
            if (act == Act.Waiting) act = Act.Inputting;

            // After a crouching normal, keep holding down until the next input: letting go and pressing down again
            // with a button is the 22 motion.
            if (digits.Length == 1 && Numpad.In(Numpad.Down, (byte)(digits[0] - '0'))) lever = (byte)(digits[0] - '0');
        }

        private void PrefixClear(ushort mask, int window)
        {
            InputBuffer history = motion.History;
            int limit = Mathf.Min(window, history.Count);
            for (int age = 0; age < limit; age++)
            {
                if (!Numpad.In(mask, history[age].relDir)) continue;
                script.Hold(Numpad.Neutral, window - age);
                return;
            }
        }

        /// <summary>
        /// A crouching normal pressed soon after the lever went down and back up reads as 22 + button. Holding down
        /// first until that "up" is older than the 22 motion's 14-tick window prevents it.
        /// </summary>
        private void PrefixHoldDown(byte dir)
        {
            if (!Numpad.In(Numpad.Down, dir)) return;
            InputBuffer history = motion.History;
            const int window = 14;
            for (int age = 0; age <= window && age < history.Count; age++)
            {
                if (Numpad.In(Numpad.Down, history[age].relDir)) continue;
                for (int older = age + 1; older <= age + window + 1 && older < history.Count; older++)
                {
                    if (!Numpad.In(Numpad.Down, history[older].relDir)) continue;
                    script.Hold(dir, window + 1 - age);
                    return;
                }
                return;
            }
        }

        private void TickAct()
        {
            if (act == Act.Waiting)
            {
                TryStartWaitingAct();
                if (act == Act.Waiting && ++actTicks > 60) act = Act.Done;
                return;
            }
            if (act == Act.Inputting)
            {
                if (script.Playing) return;
                act = Act.Running;
                actTicks = 0;
            }
            if (act != Act.Running) return;

            actTicks++;
            if (self.MoveContacted) actContact = true;
            if (self.MoveHit) actHit = true;
            if ((actTicks > 2 && SelfFree) || actTicks > ActionTimeout) act = Act.Done;
        }

        private void FinishAction()
        {
            if (OpponentDownOrFalling)
            {
                Go(CpuState.Okizeme, "knocked them down");
                return;
            }
            quickThink = true;
            Go(CpuState.Neutral, actHit ? "hit" : actContact ? "blocked" : "done");
        }

        // ---------------------------------------------------------------- choices

        private byte NeutralLever()
        {
            float aggr = profile.aggression;
            if (S.gap <= CloseGap * 2f) return Roll(profile.blockAccuracy * 0.8f) ? (byte)1 : Numpad.Neutral;
            if (S.gap <= pokeRange)
            {
                float r = (float)rng.NextDouble() * (2f + 2f * aggr + (1f - aggr));
                return r < 2f ? Numpad.Neutral : r < 2f + 2f * aggr ? (byte)6 : (byte)4;
            }
            return Roll(aggr) ? (byte)6 : Numpad.Neutral;
        }

        private CpuMoveInfo ChoosePoke(float gap)
        {
            // Prefer moves whose reach is just enough: maximum-range pokes are the safest.
            CpuMoveInfo pick = null;
            float total = 0f;
            foreach (CpuMoveInfo p in book.Pokes)
            {
                if (p.reach < gap + 0.05f) continue;
                float w = 1f / (1f + 2f * (p.reach - gap));
                total += w;
                if ((float)rng.NextDouble() * total < w) pick = p;
            }
            return pick;
        }

        private CpuMoveInfo ChooseAntiAir()
        {
            CpuMoveInfo dp = null;
            CpuMoveInfo normal = null;
            foreach (CpuMoveInfo a in book.AntiAirs)
            {
                if (a.move.IsSpecial) dp ??= a;
                else normal ??= a;
            }
            if (dp != null && (normal == null || S.gap < 1.4f || Roll(0.5f))) return dp;
            return normal ?? dp;
        }

        private void ChooseStance()
        {
            stanceSerial = S.oppMoveSerial;
            stanceHit = S.oppNextHit;

            HitData hit = S.oppNextHit ?? (S.projectileGap <= ProjectileAlert ? S.projectileHit : null);
            GuardType guard = hit != null ? hit.guard : GuardType.Mid;
            // Crouching blocks lows and mids; overheads and air attacks need standing.
            bool correctLow = guard is GuardType.Low or GuardType.Mid;
            if (S.oppAirborne && guard == GuardType.Mid) correctLow = false;
            stanceLow = Roll(profile.blockAccuracy) ? correctLow : !correctLow;
        }

        private void ChooseWakeup()
        {
            bool near = S.dist < 2.5f;
            CpuMoveInfo reversal = book.Get("623B") ?? book.Get("623A");
            options.Clear();
            Add(CpuState.Block, near ? 3f : 0.5f);                                                  // plan 0
            Add(CpuState.Punish, near && reversal != null ? profile.reversalChance * 10f : 0f);     // plan 1
            Add(CpuState.Retreat, near && !self.AtWall(-self.Facing) ? 1f : 0f);                    // plan 2
            Add(CpuState.Neutral, near ? 0.5f : 2f);                                                // plan 3
            plan = Pick() switch
            {
                CpuState.Block => 0,
                CpuState.Punish => 1,
                CpuState.Retreat => 2,
                _ => 3,
            };
            if (plan == 1)
            {
                BeginAct(NameWithMeter(reversal.name));
            }
            else if (plan == 2)
            {
                act = Act.Waiting;
            }
        }

        private void ChooseOkizeme()
        {
            float aggr = profile.aggression;
            chosen = book.Meaties.Count > 0 ? book.Meaties[rng.Next(book.Meaties.Count)] : null;
            options.Clear();
            Add(CpuState.Poke, chosen != null ? 3f * aggr + 1f : 0f);   // plan 0: meaty
            Add(CpuState.Throw, book.HasThrow ? 1.5f * aggr : 0f);      // plan 1: throw
            Add(CpuState.Block, 1f - aggr);                             // plan 2: wait
            plan = Pick() switch
            {
                CpuState.Poke => 0,
                CpuState.Throw => 1,
                _ => 2,
            };
            stateTimer = plan == 1 ? rng.Next(0, 4) : 0;
        }

        // ---------------------------------------------------------------- perception checks

        private bool ThreatPresent()
        {
            return S.oppMove != null && S.oppNextHit != null && S.oppNextHit.guard != GuardType.Unblockable &&
                   S.oppTicksToActive >= 0 && S.oppTicksToActive <= ThreatLookahead &&
                   S.gap <= S.oppMoveReach + ThreatMargin;
        }

        /// <summary>An attack or projectile is coming and the CPU notices it (one roll per attack).</summary>
        private bool NoticeThreat(out string why)
        {
            why = null;
            if (ThreatPresent())
            {
                if (S.oppMoveSerial != blockRollSerial)
                {
                    blockRollSerial = S.oppMoveSerial;
                    blockNoticed = Roll(profile.blockAccuracy);
                }
                if (blockNoticed)
                {
                    why = $"blocking {S.oppMove.displayName}";
                    return true;
                }
            }

            if (S.projectileGap <= ProjectileAlert)
            {
                if (S.projectileId != projectileRollId || S.projectileAge < projectileRollAge)
                {
                    projectileNoticed = Roll(profile.blockAccuracy);
                }
                projectileRollId = S.projectileId;
                projectileRollAge = S.projectileAge;
                if (projectileNoticed)
                {
                    why = "blocking a projectile";
                    return true;
                }
            }
            return false;
        }

        private bool NoticeJumpIn()
        {
            if (!S.oppAirborne || S.oppState == FighterState.AirHitstun || book.AntiAirs.Count == 0) return false;
            if (S.dy < 0.5f || S.gap > AntiAirGap) return false;
            if (S.approachSpeed < 0.5f && S.dist > 1f) return false;
            if (S.oppJumpSerial == antiAirRollSerial) return false;
            antiAirRollSerial = S.oppJumpSerial;
            return Roll(profile.antiAirChance);
        }

        private bool NoticePunish()
        {
            if (!S.oppRecovering || S.oppAirborne || S.oppMove == null) return false;
            if (S.oppMoveSerial == punishRollSerial) return false;

            // What's left of the recovery now, not when the snapshot was taken, minus the press tick.
            int left = S.oppRecoveryLeft - profile.reactionTicks - 2;
            CpuMoveInfo best = null;
            foreach (CpuMoveInfo p in book.Punishers)
            {
                if (p.startup >= left || p.reach < S.gap + 0.05f) continue;
                if (best == null || p.startup > best.startup) best = p; // the slowest that fits hits hardest
            }
            if (best == null) return false;

            punishRollSerial = S.oppMoveSerial;
            if (!Roll(profile.punishChance)) return false;
            chosen = best;
            return true;
        }

        private int TicksToWake()
        {
            FighterController opp = Opp;
            FrameSequence wake = opp.Character != null ? opp.Character.animations.wakeup : null;
            int wakeTicks = wake != null ? wake.TotalTicks : 20;
            return opp.State switch
            {
                FighterState.Knockdown => (opp.Character != null ? opp.Character.knockdownTicks : 30) - opp.StateTicks + wakeTicks,
                FighterState.Wakeup => wakeTicks - opp.StateTicks,
                _ => -1,
            };
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>Grounded and free (idle, walking, crouching, guarding).</summary>
        private bool SelfFree => self.State is FighterState.Idle or FighterState.Walk or FighterState.Crouch
            or FighterState.Guard;

        private bool SelfCanAttackGround => SelfFree || self.State is FighterState.Run or FighterState.RunBrake;

        private bool SelfCanAttack => SelfCanAttackGround || self.State is FighterState.Airborne or FighterState.AirDash;

        /// <summary>In a state where holding back blocks.</summary>
        private bool SelfCanGuard => SelfFree || self.State is FighterState.Landing ||
                                     (self.State == FighterState.Airborne && !self.IsGrounded);

        private bool OpponentDownOrFalling =>
            Opp.State is FighterState.Knockdown or FighterState.Wakeup or FighterState.AirHitstun;

        private bool Roll(float chance) => rng.NextDouble() < chance;

        private void Add(CpuState state, float weight)
        {
            if (weight > 0f) options.Add((state, weight));
        }

        private CpuState Pick()
        {
            float total = 0f;
            foreach ((CpuState _, float w) in options) total += w;
            if (total <= 0f) return CpuState.Neutral;

            float r = (float)rng.NextDouble() * total;
            foreach ((CpuState s, float w) in options)
            {
                r -= w;
                if (r <= 0f) return s;
            }
            return options[^1].state;
        }
    }
}
