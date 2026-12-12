using System;
using UnityEngine;

namespace Characters.AI
{
    public enum CpuDifficulty
    {
        Easy,
        Normal,
        Hard,
    }

    /// <summary>
    /// Difficulty tuning for <see cref="CpuController"/>. The values only change the FSM's transition
    /// conditions (how late it sees things, how often a roll succeeds), never its states.
    /// </summary>
    [Serializable]
    public class CpuProfile
    {
        [Tooltip("The CPU sees the opponent as it was this many ticks ago (reaction time).")]
        [Range(0, 40)] public int reactionTicks = 14;
        [Tooltip("Ticks spent in Neutral before choosing the next plan.")]
        [Range(1, 60)] public int decisionInterval = 18;
        [Tooltip("Chance to notice an attack and block it, and to pick the right stance (low / high) per hit.")]
        [Range(0f, 1f)] public float blockAccuracy = 0.65f;
        [Tooltip("Chance to punish an attack that is recovering in range.")]
        [Range(0f, 1f)] public float punishChance = 0.55f;
        [Tooltip("Chance to anti-air a jump in.")]
        [Range(0f, 1f)] public float antiAirChance = 0.5f;
        [Tooltip("Chance to do a reversal (623) on wakeup.")]
        [Range(0f, 1f)] public float reversalChance = 0.2f;
        [Tooltip("0 = keeps away and waits, 1 = always attacking.")]
        [Range(0f, 1f)] public float aggression = 0.6f;
        [Tooltip("Ticks after contact before pressing the next move of a combo (hit-confirm).")]
        [Range(0, 20)] public int confirmTicks = 6;
        [Tooltip("Moves after the starter in a combo or blockstring.")]
        [Range(1, 6)] public int maxChainSteps = 3;
        [Tooltip("Spends meter on EX moves and the Arc Drive.")]
        public bool useMeter = true;

        public static CpuProfile For(CpuDifficulty difficulty) => difficulty switch
        {
            CpuDifficulty.Easy => new CpuProfile
            {
                reactionTicks = 24, decisionInterval = 30, blockAccuracy = 0.35f, punishChance = 0.2f,
                antiAirChance = 0.2f, reversalChance = 0.05f, aggression = 0.4f, confirmTicks = 10,
                maxChainSteps = 1, useMeter = false,
            },
            CpuDifficulty.Hard => new CpuProfile
            {
                reactionTicks = 8, decisionInterval = 8, blockAccuracy = 0.9f, punishChance = 0.9f,
                antiAirChance = 0.85f, reversalChance = 0.35f, aggression = 0.75f, confirmTicks = 3,
                maxChainSteps = 5, useMeter = true,
            },
            _ => new CpuProfile(),
        };
    }
}
