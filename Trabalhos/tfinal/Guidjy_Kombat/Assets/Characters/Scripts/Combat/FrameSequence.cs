using System;
using System.Collections.Generic;
using UnityEngine;

namespace Characters.Combat
{
    /// <summary>One sprite frame of a sequence, with its duration and boxes.</summary>
    [Serializable]
    public class SequenceFrame
    {
        public Sprite sprite;
        [Min(1)] public int ticks = 1;

        [Tooltip("Where this frame can be hit. No hurtboxes means the fighter can't be hit on this frame.")]
        public Box[] hurtboxes = Array.Empty<Box>();
        [Tooltip("Where this frame hits. Only used when hitIndex >= 0.")]
        public Box[] hitboxes = Array.Empty<Box>();
        [Tooltip("Index into the move's hits list for this frame's hitboxes, or -1 for none.")]
        public int hitIndex = -1;

        [Tooltip("If set, horizontal velocity (units/s, positive = forward) while this frame is shown.")]
        public bool setVelocityX;
        public float velocityX;
        [Tooltip("If set, vertical velocity (units/s) given once when this frame starts (hops, rising kicks).")]
        public bool setVelocityY;
        public float velocityY;

        [Tooltip("Index into the move's spawns list, created when this frame starts, or -1.")]
        public int spawn = -1;

        public bool strikeInvuln;
        public bool throwInvuln;

        public bool HasHit => hitIndex >= 0 && hitboxes != null && hitboxes.Length > 0;
    }

    /// <summary>
    /// A tick-based sprite animation with per-frame hurtboxes and hitboxes. Used directly for movement and
    /// reaction animations; <see cref="MoveData"/> extends it with attack properties.
    /// </summary>
    [CreateAssetMenu(fileName = "Sequence", menuName = "Guidjy Kombat/Frame Sequence")]
    public class FrameSequence : ScriptableObject
    {
        public List<SequenceFrame> frames = new();
        public bool loop;
        [Tooltip("Frame index the loop restarts from.")]
        public int loopFrom;

        [Tooltip("Set by the box editor. The data importer doesn't overwrite assets marked as hand edited.")]
        public bool handEdited;

        public int FrameCount => frames.Count;

        public int TotalTicks
        {
            get
            {
                int total = 0;
                foreach (SequenceFrame f in frames) total += Mathf.Max(1, f.ticks);
                return total;
            }
        }

        /// <summary>Index of the frame shown <paramref name="tick"/> ticks after the start (0 = first tick).</summary>
        public int FrameAtTick(int tick)
        {
            int elapsed = 0;
            for (int i = 0; i < frames.Count; i++)
            {
                elapsed += Mathf.Max(1, frames[i].ticks);
                if (tick < elapsed) return i;
            }
            return frames.Count - 1;
        }
    }
}
