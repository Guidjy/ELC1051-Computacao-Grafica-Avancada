using System.Collections.Generic;
using Characters.Combat;
using Characters.Movement;
using Characters.States;
using UnityEngine;

namespace Characters.AI
{
    /// <summary>What the CPU perceives about the opponent on one tick.</summary>
    public struct CpuSnapshot
    {
        /// <summary>Opponent x minus own x (world units).</summary>
        public float dx;
        public float dist;
        /// <summary>Horizontal distance from own pivot to the nearest edge of the opponent's hurtboxes (>= 0).</summary>
        public float gap;
        /// <summary>Opponent y minus own y.</summary>
        public float dy;
        /// <summary>Opponent velocity towards us (positive = coming in).</summary>
        public float approachSpeed;

        public FighterState oppState;
        public bool oppAirborne;
        /// <summary>Counts the opponent's jumps (changes when the opponent leaves the ground).</summary>
        public int oppJumpSerial;

        public MoveData oppMove;
        /// <summary>Counts the opponent's moves (changes when a new move or a cancel starts).</summary>
        public int oppMoveSerial;
        public float oppMoveReach;
        public HitData oppNextHit;
        /// <summary>Ticks until the opponent's next hitbox comes out (0 = active now), or -1.</summary>
        public int oppTicksToActive;
        /// <summary>The opponent's move has no hits left and is recovering.</summary>
        public bool oppRecovering;
        public int oppRecoveryLeft;
        public bool oppDown;

        /// <summary>Distance to the nearest of the opponent's projectiles that is coming at us, or +inf.</summary>
        public float projectileGap;
        public HitData projectileHit;
        /// <summary>Instance id and age of that projectile (projectiles are pooled: a lower age is a new one).</summary>
        public int projectileId;
        public int projectileAge;
    }

    /// <summary>
    /// Records a <see cref="CpuSnapshot"/> every tick in a ring buffer, so the FSM can read the world as it was
    /// <see cref="CpuProfile.reactionTicks"/> ago: the CPU's reaction time.
    /// </summary>
    public class CpuSenses
    {
        private const int Capacity = 64;

        private readonly CpuSnapshot[] ring = new CpuSnapshot[Capacity];
        private readonly List<Rect> rects = new();
        private readonly CpuMoveBook opponentBook;
        private int head = -1;
        private int count;

        private MoveData lastMove;
        private int lastMoveTick;
        private int moveSerial;
        private bool lastAirborne;
        private int jumpSerial;

        public CpuSenses(CpuMoveBook opponentBook) => this.opponentBook = opponentBook;

        public void Clear()
        {
            head = -1;
            count = 0;
            lastMove = null;
        }

        /// <summary>The snapshot from <paramref name="delay"/> ticks ago (or the oldest one recorded).</summary>
        public CpuSnapshot Get(int delay)
        {
            if (count == 0) return default;
            delay = Mathf.Clamp(delay, 0, count - 1);
            return ring[(head - delay + Capacity) % Capacity];
        }

        public void Capture(FighterController self, FighterController opp)
        {
            head = (head + 1) % Capacity;
            count = Mathf.Min(count + 1, Capacity);

            Vector2 me = self.transform.position;
            Vector2 them = opp.transform.position;
            float dx = them.x - me.x;
            int toward = dx >= 0f ? -1 : 1; // direction the opponent moves in to come at us

            CpuSnapshot s = new()
            {
                dx = dx,
                dist = Mathf.Abs(dx),
                dy = them.y - me.y,
                approachSpeed = opp.Body.linearVelocity.x * toward,
                oppState = opp.State,
                oppAirborne = !opp.IsGrounded,
                oppDown = opp.State is FighterState.Knockdown or FighterState.Wakeup,
                oppTicksToActive = -1,
                projectileGap = float.PositiveInfinity,
            };
            s.gap = GapToHurtboxes(opp, me.x, dx, s.dist);

            if (s.oppAirborne && !lastAirborne) jumpSerial++;
            lastAirborne = s.oppAirborne;
            s.oppJumpSerial = jumpSerial;

            MoveData move = opp.CurrentMove;
            if (move != null && (move != lastMove || opp.MoveTick < lastMoveTick)) moveSerial++;
            lastMove = move;
            lastMoveTick = move != null ? opp.MoveTick : 0;
            s.oppMoveSerial = moveSerial;

            if (move != null)
            {
                s.oppMove = move;
                CpuMoveInfo info = opponentBook?.Get(move);
                s.oppMoveReach = info != null ? info.reach : 1.5f;
                if (!move.isThrow) s.oppNextHit = move.NextHitFrom(opp.MoveTick, out s.oppTicksToActive);

                int fired = move.CancelWindowTick;
                bool hitsLeft = s.oppNextHit != null;
                bool fireLeft = move.spawns.Count > 0 && opp.MoveTick < fired;
                s.oppRecovering = !hitsLeft && !fireLeft && opp.MoveTick >= Mathf.Max(0, fired);
                s.oppRecoveryLeft = Mathf.Max(0, move.TotalTicks - opp.MoveTick);
            }

            FindIncomingProjectile(opp, me.x, ref s);
            ring[head] = s;
        }

        private float GapToHurtboxes(FighterController opp, float myX, float dx, float dist)
        {
            CombatSystem.GetHurtboxes(opp, rects);
            if (rects.Count == 0) return Mathf.Max(0f, dist - 0.3f);

            float gap = float.PositiveInfinity;
            foreach (Rect r in rects)
            {
                float edge = dx >= 0f ? r.xMin - myX : myX - r.xMax;
                gap = Mathf.Min(gap, edge);
            }
            return Mathf.Max(0f, gap);
        }

        private static void FindIncomingProjectile(FighterController opp, float myX, ref CpuSnapshot s)
        {
            CombatSystem combat = CombatSystem.Instance;
            if (combat == null) return;

            foreach (Projectile p in combat.Projectiles)
            {
                if (p == null || !p.Alive || p.Owner != opp || p.Dormant) continue;
                float toMe = myX - p.Position.x;
                // Coming at us: it faces us, or it is already on top of us.
                bool incoming = Mathf.Sign(toMe) == p.Facing || Mathf.Abs(toMe) < 0.8f;
                if (!incoming) continue;

                float d = Mathf.Abs(toMe);
                if (d < s.projectileGap)
                {
                    s.projectileGap = d;
                    s.projectileHit = p.NextHit;
                    s.projectileId = p.GetHashCode();
                    s.projectileAge = p.Age;
                }
            }
        }
    }
}
