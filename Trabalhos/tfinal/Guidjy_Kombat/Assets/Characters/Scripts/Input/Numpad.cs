using UnityEngine;

namespace Characters.InputHandling
{
    /// <summary>
    /// Helpers for numpad notation directions:
    ///   7 8 9
    ///   4 5 6
    ///   1 2 3
    /// 5 is neutral. In "relative" space, 6 is always forward (towards the opponent).
    /// Direction masks are ushorts where bit n means direction n is accepted.
    /// </summary>
    public static class Numpad
    {
        public const byte Neutral = 5;

        public const ushort Up = (1 << 7) | (1 << 8) | (1 << 9);
        public const ushort Down = (1 << 1) | (1 << 2) | (1 << 3);
        public const ushort Forward = (1 << 3) | (1 << 6) | (1 << 9);
        public const ushort Back = (1 << 1) | (1 << 4) | (1 << 7);
        public const ushort Any = Up | Down | Forward | Back | (1 << 5);
        public const ushort NotUp = Any & ~Up;
        public const ushort NotDown = Any & ~Down;
        public const ushort NotForward = Any & ~Forward;
        public const ushort NotBack = Any & ~Back;
        public const ushort NeutralOnly = 1 << 5;

        /// <summary>Converts an analog/digital vector to a numpad direction, using a dead zone threshold per axis.</summary>
        public static byte FromVector(Vector2 v, float threshold = 0.4f)
        {
            int x = v.x > threshold ? 1 : v.x < -threshold ? -1 : 0;
            int y = v.y > threshold ? 1 : v.y < -threshold ? -1 : 0;
            return (byte)(5 + x + 3 * y);
        }

        /// <summary>Horizontal component: -1 (back/left), 0, 1 (forward/right).</summary>
        public static int X(byte dir) => (dir - 1) % 3 - 1;

        /// <summary>Vertical component: -1 (down), 0, 1 (up).</summary>
        public static int Y(byte dir) => (dir - 1) / 3 - 1;

        /// <summary>Mirrors horizontally: 1&lt;-&gt;3, 4&lt;-&gt;6, 7&lt;-&gt;9.</summary>
        public static byte Mirror(byte dir) => (byte)(dir - 2 * X(dir));

        /// <summary>Converts an absolute (screen space) direction to one relative to facing, where 6 is forward.</summary>
        public static byte ToRelative(byte dir, bool facingRight) => facingRight ? dir : Mirror(dir);

        public static bool In(ushort mask, byte dir) => (mask & (1 << dir)) != 0;

        public static ushort Of(params int[] dirs)
        {
            ushort mask = 0;
            foreach (int d in dirs) mask |= (ushort)(1 << d);
            return mask;
        }

        public static ushort MirrorMask(ushort mask)
        {
            ushort mirrored = 0;
            for (byte d = 1; d <= 9; d++)
            {
                if (In(mask, d)) mirrored |= (ushort)(1 << Mirror(d));
            }
            return mirrored;
        }
    }
}
