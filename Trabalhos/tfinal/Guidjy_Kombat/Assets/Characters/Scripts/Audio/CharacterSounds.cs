using System;
using System.Collections.Generic;
using Characters.Combat;
using UnityEngine;

namespace Characters.Audio
{
    /// <summary>Sounds tied to one or more moves, matched by <see cref="MoveData.displayName"/>.</summary>
    [Serializable]
    public class MoveSound
    {
        [Tooltip("Display names of the moves this applies to (5A, j.214B, 41236C...).")]
        public List<string> moves = new();
        [Tooltip("Voice line played when the move starts.")]
        public AudioClip voice;
        [Tooltip("Played each time the move creates a projectile.")]
        public AudioClip projectile;
    }

    /// <summary>
    /// A character's voice lines and sound effects, played by <see cref="FighterAudio"/>. Hit sounds belong to
    /// the attacker: its light/medium/heavy hit, guard and throw sounds are used when its attacks connect.
    /// </summary>
    [CreateAssetMenu(fileName = "CharacterSounds", menuName = "Guidjy Kombat/Character Sounds")]
    public class CharacterSounds : ScriptableObject
    {
        public List<MoveSound> moves = new();

        [Header("Hits (played by the attacker)")]
        public AudioClip lightHit;
        public AudioClip mediumHit;
        public AudioClip heavyHit;
        public AudioClip guardHit;
        public AudioClip throwHit;

        [Header("Throws")]
        [Tooltip("Voice line when a throw connects.")]
        public AudioClip throwSuccessVoice;
        [Tooltip("Voice line when a throw whiffs.")]
        public AudioClip throwWhiffVoice;

        [Header("Volume")]
        [Range(0f, 1f)] public float voiceVolume = 1f;
        [Range(0f, 1f)] public float effectsVolume = 0.8f;

        [NonSerialized] private Dictionary<string, MoveSound> lookup;

        private void OnValidate() => lookup = null;

        /// <summary>The sounds of a move, or null.</summary>
        public MoveSound For(MoveData move)
        {
            if (move == null) return null;
            if (lookup == null)
            {
                lookup = new Dictionary<string, MoveSound>();
                foreach (MoveSound entry in moves)
                {
                    if (entry == null) continue;
                    foreach (string name in entry.moves)
                    {
                        if (!string.IsNullOrEmpty(name)) lookup[name] = entry;
                    }
                }
            }
            return lookup.TryGetValue(move.displayName, out MoveSound sound) ? sound : null;
        }

        /// <summary>Hit sound by strength: 1 light, 2 medium, 3 heavy.</summary>
        public AudioClip HitClip(int level) => level switch
        {
            <= 1 => lightHit != null ? lightHit : mediumHit,
            2 => mediumHit != null ? mediumHit : lightHit,
            _ => heavyHit != null ? heavyHit : mediumHit,
        };
    }
}
