using UnityEngine;

namespace Characters.Combat
{
    /// <summary>
    /// Draws the fighter with one of its character's palettes. Swaps the SpriteRenderer to the palette
    /// material and sets <c>_PaletteTex</c> per renderer, so two fighters sharing a material can wear
    /// different colours. The index texture comes with each sprite (its <c>_IndexTex</c> secondary texture).
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(SpriteRenderer))]
    public class FighterPalette : MonoBehaviour
    {
        private static readonly int PaletteTexId = Shader.PropertyToID("_PaletteTex");

        [SerializeField] private CharacterPalettes palettes;
        [SerializeField] private int paletteIndex;

        private SpriteRenderer spriteRenderer;
        private MaterialPropertyBlock block;

        /// <summary>The renderer's material before the palette material replaced it (used by projectiles).</summary>
        public Material BaseMaterial { get; private set; }
        public int PaletteIndex => paletteIndex;
        public CharacterPalettes Palettes => palettes;

        private void Awake()
        {
            spriteRenderer = GetComponent<SpriteRenderer>();
            BaseMaterial = spriteRenderer.sharedMaterial;
            if (palettes == null) return;
            if (palettes.spriteMaterial != null) spriteRenderer.sharedMaterial = palettes.spriteMaterial;
            Apply();
        }

        public void SetPalettes(CharacterPalettes value)
        {
            palettes = value;
            if (spriteRenderer == null) return;
            if (palettes != null && palettes.spriteMaterial != null) spriteRenderer.sharedMaterial = palettes.spriteMaterial;
            Apply();
        }

        public void SetPalette(int index)
        {
            paletteIndex = palettes != null ? palettes.Wrap(index) : index;
            Apply();
        }

        private void Apply()
        {
            if (spriteRenderer == null || palettes == null) return;
            Texture2D texture = palettes.Get(paletteIndex);
            if (texture == null) return;
            block ??= new MaterialPropertyBlock();
            spriteRenderer.GetPropertyBlock(block);
            block.SetTexture(PaletteTexId, texture);
            spriteRenderer.SetPropertyBlock(block);
        }
    }
}
