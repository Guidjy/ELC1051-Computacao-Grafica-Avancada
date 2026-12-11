using System;
using System.Collections.Generic;
using Characters.InputHandling;
using UnityEngine;

namespace Characters.Combat
{
    public enum Stance
    {
        Stand,
        Crouch,
        Air,
    }

    public enum GuardType
    {
        /// <summary>Blockable standing or crouching.</summary>
        Mid,
        /// <summary>Must be blocked crouching.</summary>
        Low,
        /// <summary>Must be blocked standing (overhead).</summary>
        High,
        Unblockable,
    }

    /// <summary>Properties of one hit of a move.</summary>
    [Serializable]
    public class HitData
    {
        public int damage = 500;
        public GuardType guard = GuardType.Mid;
        [Tooltip("Can be blocked by an airborne defender.")]
        public bool airGuardable;

        [Tooltip("Freeze ticks applied to both fighters on contact.")]
        public int hitstop = 8;
        public int hitstun = 14;
        public int blockstun = 10;

        [Tooltip("Initial speed (units/s) the defender slides away at; it decays to zero.")]
        public float pushback = 5f;
        [Tooltip("Velocity given to the defender on hit (x = away from the attacker). Zero keeps a grounded defender on the ground.")]
        public Vector2 launch;
        [Tooltip("Knocks down even without a launch (e.g. sweeps).")]
        public bool knockdown;

        [Tooltip("Combo correction set by this hit (0.75 = later hits do at most 75%).")]
        [Range(0.1f, 1f)] public float proration = 1f;
    }

    /// <summary>
    /// An attack: a frame sequence plus hit, cancel and input data. Frame ticks are laid out so the first
    /// active frame starts on tick (firstActive - 1), matching the wiki's frame data.
    /// </summary>
    [CreateAssetMenu(fileName = "Move", menuName = "Guidjy Kombat/Move")]
    public class MoveData : FrameSequence
    {
        [Header("Input")]
        public string displayName = "5A";
        public Buttons button = Buttons.Light;
        public Stance stance = Stance.Stand;
        [Tooltip("Relative numpad direction required (6, 3, 4...), or 0 for none.")]
        public int commandDir;
        public bool isThrow;

        [Header("Hits")]
        public List<HitData> hits = new();

        [Header("Cancels")]
        [Tooltip("1 = light, 2 = medium, 3 = heavy. Normal cancels go to a higher level.")]
        public int chainLevel = 1;
        [Tooltip("Can cancel into other normals (wiki 'N').")]
        public bool normalCancel = true;
        [Tooltip("Can cancel into itself and other self-chaining normals of the same level (wiki 'SE').")]
        public bool selfChain;
        [Tooltip("Cancels are allowed from the first active frame even without contact (wiki '-N-').")]
        public bool whiffCancel;
        [Tooltip("Jump cancelable on hit (wiki '(J)').")]
        public bool jumpCancelOnHit;
        [Tooltip("Special cancelable (wiki 'SP'). Stored for when specials exist.")]
        public bool specialCancel;
        public List<MoveData> alsoCancelInto = new();
        public List<MoveData> neverCancelInto = new();

        [Header("Air")]
        [Tooltip("The last frame is held until the fighter lands.")]
        public bool recoveryUntilLanding;
        [Tooltip("Ticks of landing recovery when landing during or after this move (-1 = the movement profile's default).")]
        public int landingRecovery = -1;

        [Header("Charge")]
        [Tooltip("Version played if the button is held until chargeHoldTicks.")]
        public MoveData chargedVersion;
        public int chargeHoldTicks;

        [Header("Wiki reference (informational)")]
        public string wikiFirstActive;
        public string wikiActive;
        public string wikiRecovery;
        public string wikiAdvantage;
        public string wikiCancel;
        public string wikiGuard;
        [TextArea(2, 6)] public string notes;

        /// <summary>Tick (0-based, from the start of the move) of the first frame with a hitbox, or -1.</summary>
        public int FirstActiveTick
        {
            get
            {
                int tick = 0;
                foreach (SequenceFrame f in frames)
                {
                    if (f.HasHit) return tick;
                    tick += Mathf.Max(1, f.ticks);
                }
                return -1;
            }
        }

        /// <summary>Tick right after the last frame with a hitbox, or -1.</summary>
        public int LastActiveTickExclusive
        {
            get
            {
                int tick = 0;
                int end = -1;
                foreach (SequenceFrame f in frames)
                {
                    tick += Mathf.Max(1, f.ticks);
                    if (f.HasHit) end = tick;
                }
                return end;
            }
        }
    }
}
