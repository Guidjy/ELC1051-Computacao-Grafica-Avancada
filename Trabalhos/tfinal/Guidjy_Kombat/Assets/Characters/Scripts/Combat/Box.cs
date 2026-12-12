using System;
using UnityEngine;

namespace Characters.Combat
{
    /// <summary>
    /// An axis-aligned box in sprite canvas pixels, as seen in the image file: x to the right, y downward,
    /// (x, y) is the top-left corner. Every frame of a character shares one canvas (256x256 for Aoko) whose
    /// centre is the sprite pivot, so boxes convert to world space with <see cref="BoxSpace"/>.
    /// Boxes are authored for a fighter facing right and mirrored around the canvas centre when facing left.
    /// </summary>
    [Serializable]
    public struct Box
    {
        public int x;
        public int y;
        public int w;
        public int h;

        public Box(int x, int y, int w, int h)
        {
            this.x = x;
            this.y = y;
            this.w = w;
            this.h = h;
        }

        public override string ToString() => $"({x},{y} {w}x{h})";
    }

    /// <summary>Converts canvas-pixel boxes into world-space rects on the fight plane (x, y).</summary>
    public static class BoxSpace
    {
        /// <param name="pivot">World position of the canvas centre (the sprite pivot / transform position).</param>
        /// <param name="canvasSize">Canvas size in pixels (sprite rect).</param>
        /// <param name="unitsPerPixel">World units per canvas pixel (lossyScale / pixelsPerUnit).</param>
        public static Rect ToWorld(Box box, Vector2 pivot, Vector2 canvasSize, float unitsPerPixel, bool facingRight)
        {
            float cx = canvasSize.x * 0.5f;
            float cy = canvasSize.y * 0.5f;

            float left = box.x - cx;
            float right = box.x + box.w - cx;
            if (!facingRight)
            {
                (left, right) = (-right, -left);
            }

            float top = cy - box.y;
            float bottom = cy - (box.y + box.h);

            return Rect.MinMaxRect(
                pivot.x + left * unitsPerPixel,
                pivot.y + bottom * unitsPerPixel,
                pivot.x + right * unitsPerPixel,
                pivot.y + top * unitsPerPixel);
        }
    }
}
