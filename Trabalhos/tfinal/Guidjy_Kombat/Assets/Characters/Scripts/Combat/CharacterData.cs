using System;
using System.Collections.Generic;
using Characters.Movement;
using UnityEngine;

namespace Characters.Combat
{
    /// <summary>The sequences used by every non-attack state.</summary>
    [Serializable]
    public class AnimationSet
    {
        public FrameSequence idle;
        public FrameSequence walkForward;
        public FrameSequence walkBack;
        public FrameSequence crouchDown;
        public FrameSequence crouch;
        public FrameSequence standUp;
        public FrameSequence preJump;
        public FrameSequence jumpRise;
        public FrameSequence jumpFall;
        public FrameSequence airJump;
        public FrameSequence landing;
        public FrameSequence run;
        public FrameSequence runBrake;
        public FrameSequence backdash;
        public FrameSequence airDashForward;
        public FrameSequence airDashBack;
        public FrameSequence guardStand;
        public FrameSequence guardCrouch;
        public FrameSequence guardAir;
        public FrameSequence hitHigh;
        public FrameSequence hitLow;
        public FrameSequence hitCrouch;
        public FrameSequence airHit;
        public FrameSequence knockdown;
        public FrameSequence wakeup;
    }

    /// <summary>Everything that defines one playable character.</summary>
    [CreateAssetMenu(fileName = "CharacterData", menuName = "Guidjy Kombat/Character Data")]
    public class CharacterData : ScriptableObject
    {
        public string displayName = "Aoko";
        public MovementProfile movement;
        public MeterProfile meter;
        [Tooltip("Colour palettes, picked on the character select screen.")]
        public CharacterPalettes palettes;
        [Tooltip("Voice lines and sound effects (Tools > Guidjy Kombat > Setup Audio builds Aoko's).")]
        public Characters.Audio.CharacterSounds sounds;
        public int maxHealth = 11400;
        [Tooltip("Max horizontal distance between fighters for a throw to connect.")]
        public float throwRange = 1.3f;
        [Tooltip("Ticks spent lying down after a knockdown, before waking up.")]
        public int knockdownTicks = 30;

        public AnimationSet animations = new();
        public List<MoveData> moves = new();
    }
}
