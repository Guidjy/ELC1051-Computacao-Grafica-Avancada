using System;

namespace Characters.InputHandling
{
    /// <summary>
    /// Fixed-capacity ring buffer of input frames, one per fixed tick.
    /// Indexed by age: this[0] is the newest frame, this[Count - 1] the oldest.
    /// </summary>
    public sealed class InputBuffer
    {
        private readonly InputFrame[] frames;
        private int head = -1;

        public int Capacity => frames.Length;
        public int Count { get; private set; }

        public InputBuffer(int capacity)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
            frames = new InputFrame[capacity];
        }

        public void Push(in InputFrame frame)
        {
            head = (head + 1) % frames.Length;
            frames[head] = frame;
            if (Count < frames.Length) Count++;
        }

        public InputFrame this[int age]
        {
            get
            {
                if (age < 0 || age >= Count) throw new ArgumentOutOfRangeException(nameof(age));
                return frames[(head - age + frames.Length) % frames.Length];
            }
        }

        public void Clear()
        {
            head = -1;
            Count = 0;
        }
    }
}
