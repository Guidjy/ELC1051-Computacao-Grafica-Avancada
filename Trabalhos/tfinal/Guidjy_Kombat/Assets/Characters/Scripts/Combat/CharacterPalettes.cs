using System;
using System.Collections.Generic;
using UnityEngine;

namespace Characters.Combat
{
    /// <summary>
    /// A character's colour palettes: 256x1 textures, indexed by the sprites' index textures
    /// (see Tools/make_index_textures.py and the Palette Sprite / Palette UI shaders).
    /// </summary>
    [CreateAssetMenu(fileName = "Palettes", menuName = "Guidjy Kombat/Character Palettes")]
    public class CharacterPalettes : ScriptableObject
    {
        [Serializable]
        public class Entry
        {
            public string name;
            public Texture2D texture;
        }

        [Tooltip("Material for the fighter's SpriteRenderer (Guidjy Kombat/Palette Sprite).")]
        public Material spriteMaterial;
        [Tooltip("Material for UI previews (Guidjy Kombat/Palette UI). Instanced per preview.")]
        public Material uiMaterial;
        public List<Entry> palettes = new();

        public int Count => palettes.Count;

        public Texture2D Get(int index) =>
            palettes.Count == 0 ? null : palettes[Mathf.Clamp(index, 0, palettes.Count - 1)].texture;

        public string NameOf(int index) =>
            palettes.Count == 0 ? "" : palettes[Mathf.Clamp(index, 0, palettes.Count - 1)].name;

        public int Wrap(int index) => palettes.Count == 0 ? 0 : ((index % palettes.Count) + palettes.Count) % palettes.Count;
    }
}
