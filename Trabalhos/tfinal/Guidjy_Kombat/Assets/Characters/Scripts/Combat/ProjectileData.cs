using System.Collections.Generic;
using UnityEngine;

namespace Characters.Combat
{
    /// <summary>
    /// A projectile or placed object (fireball, pillar, orb, explosion, beam): an animation whose frames with
    /// hitIndex >= 0 are active, plus how it moves, how often it hits and how it ends.
    /// Boxes use the sprite's own canvas (each effect image's size, pivot at its centre) unless
    /// <see cref="canvasFromSprite"/> is off, in which case they use the character's shared canvas.
    /// </summary>
    [CreateAssetMenu(fileName = "Projectile", menuName = "Guidjy Kombat/Projectile")]
    public class ProjectileData : FrameSequence
    {
        public string displayName = "Projectile";

        [Header("Hits")]
        [Tooltip("Hit n uses hits[min(n, Count - 1)].")]
        public List<HitData> hits = new();
        [Tooltip("Total hits before the projectile is spent.")]
        [Min(1)] public int maxHits = 1;
        [Tooltip("Ticks between consecutive hits of a multi-hit projectile.")]
        public int hitInterval = 6;
        [Tooltip("Disappears once it has used all its hits.")]
        public bool destroyWhenSpent = true;
        [Tooltip("Clash priority against the other side's projectiles (both lose one; the weaker one disappears).")]
        public int strength = 1;

        [Header("Movement and lifetime")]
        [Tooltip("Units/s, x forward.")]
        public Vector2 velocity;
        [Tooltip("Ticks before it disappears (0 = when its animation ends).")]
        public int lifetimeTicks;
        [Tooltip("Moves with its owner (beams).")]
        public bool followOwner;
        [Tooltip("Disappears if its owner gets hit.")]
        public bool vanishWhenOwnerHit;
        [Tooltip("Only this many of this projectile per owner; creating another removes the oldest (0 = no limit).")]
        public int maxPerOwner;

        [Header("Detonation (orbs)")]
        [Tooltip("Created at its position when it detonates (an explosion with hitboxes).")]
        public ProjectileData detonateInto;
        [Tooltip("Starts detonating when the opponent comes within this distance (units, 0 = never).")]
        public float detectRadius;
        [Tooltip("Ticks between detection and the detonation.")]
        public int detonateDelay = 8;
        [Tooltip("Ticks after spawning before detection starts.")]
        public int detectAfterTicks;
        [Tooltip("Detonates when its lifetime runs out instead of just disappearing.")]
        public bool detonateOnExpire;

        [Header("Held button (relative to the move's button)")]
        [Tooltip("Harmless while the owner holds the button; detonates when it's released.")]
        public bool heldDormant;
        [Tooltip("Longest the button can keep it dormant (ticks, 0 = its lifetime).")]
        public int maxHoldTicks;
        [Tooltip("Released earlier than this (ticks after spawning), it waits until then to detonate.")]
        public int minDetonateAge;
        [Tooltip("Moves at pushVelocity while the owner holds the button (until first released).")]
        public bool pushWhileHeld;
        public Vector2 pushVelocity;

        [Header("Children (e.g. a magic circle that keeps firing)")]
        public ProjectileData child;
        [Tooltip("Ticks before the first child.")]
        public int childDelay;
        public int childInterval = 10;
        public int childCount;
        [Tooltip("Canvas pixels from this projectile's anchor (x forward, y up).")]
        public Vector2 childOffset;

        [Header("Display")]
        [Tooltip("Boxes and pivot use each sprite's own image size (effect images). Off = the character's 256x256 canvas.")]
        public bool canvasFromSprite = true;
        [Tooltip("World scale (Aoko's prefab is 2, so 1 sprite pixel = 0.02 units).")]
        public float scale = 2f;
        [Tooltip("Drawn in front of (positive) or behind (negative) the owner.")]
        public int sortingOffset = 1;

        public HitData HitAt(int hitNumber) =>
            hits.Count == 0 ? null : hits[Mathf.Clamp(hitNumber, 0, hits.Count - 1)];
    }
}
