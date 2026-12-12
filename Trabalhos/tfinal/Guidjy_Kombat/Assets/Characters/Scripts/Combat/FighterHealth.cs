using System;
using UnityEngine;

namespace Characters.Combat
{
    /// <summary>A fighter's health. In training mode it refills when a combo ends.</summary>
    [DisallowMultipleComponent]
    public class FighterHealth : MonoBehaviour
    {
        [SerializeField] private int max = 11400;
        [Tooltip("Refill to full health whenever a combo on this fighter ends.")]
        [SerializeField] private bool trainingRefill = true;

        public int Max => max;
        public int Current { get; private set; }
        public bool IsKO => Current <= 0;
        /// <summary>Knocked out for real: at 0 with training refill off (matches). The fighter stays down.</summary>
        public bool IsDefeated => IsKO && !trainingRefill;
        public bool TrainingRefill { get => trainingRefill; set => trainingRefill = value; }

        public event Action<FighterHealth> Changed;
        public event Action<FighterHealth> KnockedOut;

        private void Awake() => Current = max;

        public void SetMax(int value, bool refill = true)
        {
            max = Mathf.Max(1, value);
            if (refill) Current = max;
            Changed?.Invoke(this);
        }

        public void Damage(int amount)
        {
            if (amount <= 0 || IsKO) return;
            Current = Mathf.Max(0, Current - amount);
            Changed?.Invoke(this);
            if (IsKO) KnockedOut?.Invoke(this);
        }

        public void Refill()
        {
            Current = max;
            Changed?.Invoke(this);
        }

        /// <summary>Called by the fighter when a combo on it ends.</summary>
        public void OnComboEnded()
        {
            if (trainingRefill) Refill();
        }
    }
}
