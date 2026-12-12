using Characters.Combat;
using UnityEngine;
using UnityEngine.UI;

namespace Menus
{
    /// <summary>
    /// Plays a character animation (at the game's 60 ticks per second) in a UI Image, in a chosen palette.
    /// The UI doesn't bind sprite secondary textures, so each frame's index texture is set on this preview's
    /// own copy of the Palette UI material.
    /// </summary>
    [RequireComponent(typeof(Image))]
    public class PalettePreview : MonoBehaviour
    {
        private static readonly int IndexTexId = Shader.PropertyToID("_IndexTex");
        private static readonly int PaletteTexId = Shader.PropertyToID("_PaletteTex");
        private const float TickSeconds = 1f / 60f;

        private Image image;
        private Material material;
        private FrameSequence sequence;
        private CharacterPalettes palettes;
        private readonly SecondarySpriteTexture[] secondary = new SecondarySpriteTexture[4];
        private int frame;
        private int ticksInFrame;
        private float clock;

        public void Init(FrameSequence animation, CharacterPalettes characterPalettes)
        {
            image = GetComponent<Image>();
            image.preserveAspect = true;
            image.raycastTarget = false;
            sequence = animation;
            palettes = characterPalettes;
            if (palettes != null && palettes.uiMaterial != null)
            {
                material = new Material(palettes.uiMaterial) { name = "Palette Preview (instance)" };
                image.material = material;
            }
            frame = 0;
            ticksInFrame = 0;
            ShowFrame();
        }

        public void SetPalette(int index)
        {
            if (material == null || palettes == null) return;
            material.SetTexture(PaletteTexId, palettes.Get(index));
            image.SetMaterialDirty();
        }

        private void Update()
        {
            if (sequence == null || sequence.frames.Count == 0) return;
            clock += Time.unscaledDeltaTime;
            bool changed = false;
            while (clock >= TickSeconds)
            {
                clock -= TickSeconds;
                if (++ticksInFrame < Mathf.Max(1, sequence.frames[frame].ticks)) continue;
                ticksInFrame = 0;
                frame = frame + 1 < sequence.frames.Count
                    ? frame + 1
                    : sequence.loop ? Mathf.Clamp(sequence.loopFrom, 0, sequence.frames.Count - 1) : 0;
                changed = true;
            }
            if (changed) ShowFrame();
        }

        private void ShowFrame()
        {
            if (sequence == null || sequence.frames.Count == 0) return;
            Sprite sprite = sequence.frames[frame].sprite;
            if (sprite == null) return;
            image.sprite = sprite;
            if (material == null) return;

            int count = Mathf.Min(sprite.GetSecondaryTextureCount(), secondary.Length);
            sprite.GetSecondaryTextures(secondary);
            for (int i = 0; i < count; i++)
            {
                if (secondary[i].name != "_IndexTex") continue;
                material.SetTexture(IndexTexId, secondary[i].texture);
                image.SetMaterialDirty();
                break;
            }
        }

        private void OnDestroy()
        {
            if (material != null) Destroy(material);
        }
    }
}
