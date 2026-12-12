using UnityEngine;

namespace Characters.Combat
{
    /// <summary>
    /// Plays <see cref="FrameSequence"/>s one tick at a time. It has no Update of its own: the fighter
    /// calls <see cref="Tick"/> from FixedUpdate, so the visible frame and the active boxes always belong
    /// to the same gameplay tick.
    /// Tick convention: the tick a sequence is started on is its tick 0 (the wiki's "frame 1").
    /// </summary>
    [DisallowMultipleComponent]
    public class SpriteAnimator : MonoBehaviour
    {
        [SerializeField] private SpriteRenderer spriteRenderer;

        public FrameSequence Sequence { get; private set; }
        public int FrameIndex { get; private set; }
        /// <summary>Ticks since the current sequence started (0 on the tick it started).</summary>
        public int TicksElapsed { get; private set; }
        /// <summary>True once a non-looping sequence has shown its last frame for its full duration.</summary>
        public bool IsFinished { get; private set; }

        private int ticksInFrame;

        public SequenceFrame CurrentFrame =>
            Sequence != null && Sequence.frames.Count > 0 ? Sequence.frames[FrameIndex] : null;

        /// <summary>
        /// Size of the shared sprite canvas in pixels; boxes are relative to its centre (the sprite pivot). It's
        /// fixed rather than read from the sprite, because a few frames are larger images (e.g. aok2416 is
        /// 256x512) whose pivot still sits at the canvas centre.
        /// </summary>
        public Vector2 CanvasSize
        {
            get
            {
                if (!CanvasFromSprite) return canvasSize;
                Sprite s = CurrentFrame?.sprite != null ? CurrentFrame.sprite : spriteRenderer.sprite;
                return s != null ? s.rect.size : canvasSize;
            }
        }

        /// <summary>Use each sprite's own image size as its canvas (effect images, which have centre pivots).</summary>
        public bool CanvasFromSprite { get; set; }

        [SerializeField, Tooltip("Shared sprite canvas in pixels; the pivot is its centre.")]
        private Vector2 canvasSize = new Vector2(256, 256);

        public SpriteRenderer Renderer => spriteRenderer;

        /// <summary>World units per canvas pixel.</summary>
        public float UnitsPerPixel
        {
            get
            {
                Sprite s = CurrentFrame?.sprite != null ? CurrentFrame.sprite : spriteRenderer.sprite;
                float ppu = s != null ? s.pixelsPerUnit : 100f;
                return Mathf.Abs(transform.lossyScale.x) / ppu;
            }
        }

        private void Awake()
        {
            if (spriteRenderer == null) spriteRenderer = GetComponent<SpriteRenderer>();
        }

        /// <summary>For components added at runtime (projectiles), where Awake may run before the renderer exists.</summary>
        public void SetRenderer(SpriteRenderer renderer) => spriteRenderer = renderer;

        /// <summary>
        /// Starts a sequence. Does nothing if it is already playing, unless <paramref name="restart"/> is set.
        /// <paramref name="startTick"/> skips into the sequence (used when a move turns into its charged version).
        /// </summary>
        public void Play(FrameSequence sequence, bool restart = false, int startTick = 0)
        {
            if (sequence == null || sequence.frames.Count == 0) return;
            if (!restart && sequence == Sequence) return;

            Sequence = sequence;
            IsFinished = false;
            TicksElapsed = startTick;
            FrameIndex = sequence.FrameAtTick(startTick);

            int before = 0;
            for (int i = 0; i < FrameIndex; i++) before += Mathf.Max(1, sequence.frames[i].ticks);
            ticksInFrame = startTick - before;

            if (!sequence.loop && startTick >= sequence.TotalTicks)
            {
                FrameIndex = sequence.frames.Count - 1;
                IsFinished = true;
            }
            Apply();
        }

        /// <summary>Advances one tick.</summary>
        public void Tick()
        {
            if (Sequence == null || Sequence.frames.Count == 0) return;

            TicksElapsed++;
            if (IsFinished) return;

            ticksInFrame++;
            if (ticksInFrame < Mathf.Max(1, Sequence.frames[FrameIndex].ticks)) return;

            ticksInFrame = 0;
            if (FrameIndex + 1 < Sequence.frames.Count)
            {
                FrameIndex++;
            }
            else if (Sequence.loop)
            {
                FrameIndex = Mathf.Clamp(Sequence.loopFrom, 0, Sequence.frames.Count - 1);
            }
            else
            {
                IsFinished = true;
                return;
            }
            Apply();
        }

        private void Apply()
        {
            SequenceFrame frame = CurrentFrame;
            if (frame?.sprite != null) spriteRenderer.sprite = frame.sprite;
        }
    }
}
