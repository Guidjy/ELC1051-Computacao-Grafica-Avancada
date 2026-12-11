using System;
using UnityEngine;

namespace Characters.Combat
{
    /// <summary>
    /// A fighter's super meter (0 to <see cref="Max"/>). EX specials and Arc Drives spend it; hits, blocks,
    /// getting hit and walking forward fill it (see <see cref="MeterProfile"/>).
    /// </summary>
    [DisallowMultipleComponent]
    public class FighterMeter : MonoBehaviour
    {
        [SerializeField] private int max = 300;
        [SerializeField] private float current;
        [Tooltip("Training: keep the meter full.")]
        [SerializeField] private bool infinite;

        public int Max => max;
        public float Current => infinite ? max : current;
        public bool Infinite { get => infinite; set { infinite = value; Changed?.Invoke(this); } }

        public event Action<FighterMeter> Changed;

        public void SetMax(int value)
        {
            max = Mathf.Max(1, value);
            current = Mathf.Min(current, max);
            Changed?.Invoke(this);
        }

        public bool CanSpend(float amount) => Current >= amount - 1e-4f;

        /// <summary>Spends the amount if available. Returns false (and spends nothing) otherwise.</summary>
        public bool Spend(float amount)
        {
            if (amount <= 0f) return true;
            if (!CanSpend(amount)) return false;
            if (!infinite) current = Mathf.Max(0f, current - amount);
            Changed?.Invoke(this);
            return true;
        }

        public void Gain(float amount)
        {
            if (amount <= 0f || current >= max) return;
            current = Mathf.Min(max, current + amount);
            Changed?.Invoke(this);
        }

        public void Fill()
        {
            current = max;
            Changed?.Invoke(this);
        }
    }
}
