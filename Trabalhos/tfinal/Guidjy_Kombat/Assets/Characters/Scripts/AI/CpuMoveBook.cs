using System.Collections.Generic;
using Characters.Combat;
using Characters.Movement;
using UnityEngine;

namespace Characters.AI
{
    /// <summary>What the CPU knows about one move, measured from its frame data.</summary>
    public class CpuMoveInfo
    {
        public MoveData move;
        public string name;
        /// <summary>Tick of the first active frame (or of the projectile spawn), from the move's start.</summary>
        public int startup;
        public int total;
        /// <summary>How far in front of the pivot the hitboxes reach (world units), including forward travel before they come out.</summary>
        public float reach;
        public GuardType guard;
        public bool knockdown;
    }

    /// <summary>
    /// A character's move list as the CPU sees it: per-move startup and reach (from the hitboxes, converted
    /// like <see cref="CombatSystem"/> does), plus the move names the FSM uses for each role. Names that the
    /// character doesn't have are skipped, so the routes degrade instead of breaking for another character.
    /// </summary>
    public class CpuMoveBook
    {
        // Roles, in numpad notation (MoveData.displayName). Tuned for Aoko, checked against the move list.
        private static readonly string[] PokeNames = { "2A", "5A", "2B", "5B", "5C", "2C", "3C" };
        private static readonly string[] MeatyNames = { "2B", "5B", "2A", "2C" };
        private static readonly string[] PunishNames = { "2A", "5A", "5B", "2B", "5C", "623B" };
        private static readonly string[] ZoneNames = { "236A", "236B", "214A" };
        private static readonly string[] AntiAirNames = { "623B", "623A", "5C", "5B" };

        /// <summary>Combo routes, continued from whichever move of the route just hit.</summary>
        private static readonly string[][] HitRoutes =
        {
            new[] { "2A", "2B", "5C", "236B" },
            new[] { "5A", "5B", "5C", "2C" },
            new[] { "5B", "5C", "236B" },
            new[] { "2B", "5C", "2C" },
            new[] { "2C", "236B" },
            new[] { "j.C", "5B", "5C", "236B" },
            new[] { "j.B", "2B", "5C", "2C" },
        };

        /// <summary>Blockstrings: short chains that keep the opponent guessing between low starters and a throw.</summary>
        private static readonly string[][] PressureRoutes =
        {
            new[] { "2A", "2A", "2B", "5C" },
            new[] { "5A", "2B", "5C" },
            new[] { "2A", "5B", "2C" },
            new[] { "2B", "5C" },
            new[] { "j.C", "2A", "2B" },
            new[] { "j.B", "5B" },
        };

        private readonly Dictionary<string, CpuMoveInfo> byName = new();
        private readonly Dictionary<MoveData, CpuMoveInfo> byMove = new();

        public CharacterData Character { get; }
        public List<CpuMoveInfo> Pokes { get; } = new();
        public List<CpuMoveInfo> Meaties { get; } = new();
        public List<CpuMoveInfo> Punishers { get; } = new();
        public List<CpuMoveInfo> Zoning { get; } = new();
        public List<CpuMoveInfo> AntiAirs { get; } = new();
        public List<string[]> Combos { get; } = new();
        public List<string[]> Pressure { get; } = new();
        public float ThrowRange => Character != null ? Character.throwRange : 1.2f;
        public bool HasThrow { get; }

        public CpuMoveBook(FighterController fighter)
        {
            Character = fighter.Character;
            if (Character == null) return;

            SpriteAnimator animator = fighter.Animator;
            Vector2 canvas = animator.CanvasSize;
            float unitsPerPixel = animator.UnitsPerPixel;

            foreach (MoveData move in Character.moves)
            {
                if (move == null || string.IsNullOrEmpty(move.displayName)) continue;
                if (move.isThrow) HasThrow = true;
                CpuMoveInfo info = Measure(move, canvas, unitsPerPixel);
                byMove[move] = info;
                byName.TryAdd(move.displayName, info);
            }

            Fill(Pokes, PokeNames);
            Fill(Meaties, MeatyNames);
            Fill(Punishers, PunishNames);
            Fill(Zoning, ZoneNames);
            Fill(AntiAirs, AntiAirNames);
            FillRoutes(Combos, HitRoutes);
            FillRoutes(Pressure, PressureRoutes);
        }

        public CpuMoveInfo Get(string name) => name != null && byName.TryGetValue(name, out CpuMoveInfo i) ? i : null;
        public CpuMoveInfo Get(MoveData move) => move != null && byMove.TryGetValue(move, out CpuMoveInfo i) ? i : null;
        public bool Has(string name) => Get(name) != null;

        private void Fill(List<CpuMoveInfo> list, string[] names)
        {
            foreach (string n in names)
            {
                CpuMoveInfo info = Get(n);
                if (info != null) list.Add(info);
            }
        }

        private void FillRoutes(List<string[]> list, string[][] routes)
        {
            foreach (string[] route in routes)
            {
                List<string> kept = new();
                foreach (string n in route)
                {
                    if (Has(n)) kept.Add(n);
                }
                if (kept.Count >= 2) list.Add(kept.ToArray());
            }
        }

        private static CpuMoveInfo Measure(MoveData move, Vector2 canvas, float unitsPerPixel)
        {
            CpuMoveInfo info = new()
            {
                move = move,
                name = move.displayName,
                startup = Mathf.Max(0, move.CancelWindowTick),
                total = move.TotalTicks,
                guard = move.hits.Count > 0 ? move.hits[0].guard : GuardType.Mid,
                knockdown = move.hits.Exists(h => h.knockdown || h.launch != Vector2.zero),
            };

            float travel = 0f;
            float reach = 0f;
            bool reachedActive = false;
            foreach (SequenceFrame f in move.frames)
            {
                int ticks = Mathf.Max(1, f.ticks);
                if (f.HasHit)
                {
                    reachedActive = true;
                    foreach (Box box in f.hitboxes)
                    {
                        float right = (box.x + box.w - canvas.x * 0.5f) * unitsPerPixel;
                        reach = Mathf.Max(reach, right + travel);
                    }
                }
                else if (!reachedActive && f.setVelocityX)
                {
                    travel += f.velocityX * ticks * Time.fixedDeltaTime;
                }
            }
            // Moves that attack with a projectile have no hitbox of their own: give them full-screen reach.
            if (!reachedActive && move.spawns.Count > 0) reach = 20f;
            info.reach = reach;
            return info;
        }
    }
}
