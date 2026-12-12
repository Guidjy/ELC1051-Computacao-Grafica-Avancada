using UnityEngine;

namespace Characters.Combat
{
    /// <summary>
    /// Meter rules for a character. Meter is in the same units as MBAACC's "Circuit" percentages (a full
    /// bar is 300), so the wiki's per-hit gains can be used as they are.
    /// </summary>
    [CreateAssetMenu(fileName = "Meter", menuName = "Guidjy Kombat/Meter Profile")]
    public class MeterProfile : ScriptableObject
    {
        public int maxMeter = 300;
        public int exCost = 50;
        public int arcDriveCost = 100;

        [Header("Gain")]
        [Tooltip("Attacker gain per hit for hits that don't define their own (HitData.meterGain < 0).")]
        public float defaultHitGain = 4f;
        [Tooltip("Fraction of the hit's gain the attacker gets when the hit is blocked.")]
        public float attackerBlockedFactor = 0.5f;
        [Tooltip("Fraction of the hit's gain the defender gets when hit.")]
        public float defenderHitFactor = 0.4f;
        [Tooltip("Fraction of the hit's gain the defender gets when blocking.")]
        public float defenderBlockFactor = 0.25f;
        [Tooltip("Meter per tick while walking forward (0.1 = 6 per second).")]
        public float walkForwardPerTick = 0.1f;
    }
}
