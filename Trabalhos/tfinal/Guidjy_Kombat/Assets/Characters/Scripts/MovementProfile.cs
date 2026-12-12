using UnityEngine;

namespace Characters.Movement
{
    /// <summary>
    /// Per-character movement tuning. Speeds are in units per second, durations in fixed ticks (60 per second).
    /// </summary>
    [CreateAssetMenu(fileName = "MovementProfile", menuName = "Guidjy Kombat/Movement Profile")]
    public class MovementProfile : ScriptableObject
    {
        [Header("Walk")]
        public float walkForwardSpeed = 3f;
        public float walkBackSpeed = 2.4f;

        [Header("Jump")]
        [Tooltip("Ticks on the ground before leaving it. The lever direction at the end picks the jump arc.")]
        public int prejumpTicks = 4;
        public float jumpVelocity = 7f;
        public float jumpForwardSpeed = 3f;
        public float jumpBackSpeed = 3f;
        [Tooltip("Horizontal speed of a forward or neutral jump out of a run.")]
        public float runJumpForwardSpeed = 5.5f;
        public float airJumpVelocity = 6f;
        public float airJumpHorizontalSpeed = 3f;
        public int maxAirJumps = 1;

        [Header("Run (ground forward dash)")]
        public float runSpeed = 6.5f;
        [Tooltip("Ticks to reach run speed from a standstill.")]
        public int runAccelTicks = 6;
        [Tooltip("The run lasts at least this long, even if the lever is released.")]
        public int runMinTicks = 8;
        [Tooltip("Ticks to stop after the run ends.")]
        public int runBrakeTicks = 8;

        [Header("Back dash")]
        public float backdashSpeed = 7f;
        public int backdashTicks = 12;
        public int backdashRecoveryTicks = 6;

        [Header("Air dash")]
        public float airDashSpeed = 8f;
        public int airDashTicks = 12;
        public float backAirDashSpeed = 6f;
        public int backAirDashTicks = 10;
        [Tooltip("Fraction of the air dash speed kept after it ends.")]
        [Range(0f, 1f)] public float airDashMomentumKept = 0.4f;
        public int maxAirDashes = 1;
        [Tooltip("Air dashes are not allowed this soon after leaving the ground (minimum height).")]
        public int airDashMinTicksAfterTakeoff = 8;

        [Header("Gravity and landing")]
        public float gravity = 14f;
        public float maxFallSpeed = 12f;
        public int landingTicks = 3;
    }
}
