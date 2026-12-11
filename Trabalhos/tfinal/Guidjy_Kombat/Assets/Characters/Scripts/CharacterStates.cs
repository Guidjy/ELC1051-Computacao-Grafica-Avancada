namespace Characters.States
{
    public enum FighterState
    {
        // Movement
        Idle,
        Walk,
        Crouch,
        PreJump,
        Airborne,
        Run,
        RunBrake,
        Backdash,
        AirDash,
        Landing,

        // Combat
        /// <summary>Performing a normal or a throw (ground or air).</summary>
        Attack,
        /// <summary>Holding back near an attacking opponent (proximity guard), before anything is blocked.</summary>
        Guard,
        Blockstun,
        /// <summary>Grounded hitstun.</summary>
        Hitstun,
        /// <summary>Launched or hit in the air; ends in a knockdown on landing (no air tech).</summary>
        AirHitstun,
        Knockdown,
        /// <summary>Getting up after a knockdown. Invulnerable.</summary>
        Wakeup,
    }
}
