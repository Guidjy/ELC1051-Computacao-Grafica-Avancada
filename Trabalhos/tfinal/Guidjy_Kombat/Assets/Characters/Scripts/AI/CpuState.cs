namespace Characters.AI
{
    /// <summary>The states of the CPU's finite state machine (see <see cref="CpuController"/>).</summary>
    public enum CpuState
    {
        /// <summary>Round intro, KO, or input locked: neutral input.</summary>
        Inactive,
        /// <summary>The hub: waits a moment, then chooses the next plan by range.</summary>
        Neutral,
        /// <summary>Walks or runs in.</summary>
        Approach,
        /// <summary>Walks back, back dashes, or jumps out of the corner.</summary>
        Retreat,
        /// <summary>Fireball or orb from range.</summary>
        Zone,
        /// <summary>Jumps forward with an air normal on the way down.</summary>
        JumpIn,
        /// <summary>One normal at its maximum range.</summary>
        Poke,
        /// <summary>A blockstring: keeps chaining while the moves make contact.</summary>
        Pressure,
        /// <summary>A hit-confirmed combo route.</summary>
        Combo,
        /// <summary>Walks in and throws.</summary>
        Throw,
        /// <summary>623 or a normal against a jump in.</summary>
        AntiAir,
        /// <summary>Holds back (and down for lows) until the attack is over.</summary>
        Block,
        /// <summary>Hits a recovering opponent with the fastest move that reaches, then combos.</summary>
        Punish,
        /// <summary>In hitstun or knocked down.</summary>
        Hurt,
        /// <summary>Getting up: block, reversal or back dash.</summary>
        WakeupChoice,
        /// <summary>Opponent knocked down: meaty attack, throw, or wait.</summary>
        Okizeme,
    }
}
