using UnityEngine;

namespace Characters.Combat
{
    /// <summary>Dims the screen during a superflash (EX moves and Arc Drives). Created with the CombatSystem.</summary>
    public class SuperflashOverlay : MonoBehaviour
    {
        [SerializeField, Range(0f, 1f)] private float maxDim = 0.55f;
        [Tooltip("Ticks at the end of the flash over which the dim fades out.")]
        [SerializeField] private int fadeTicks = 6;

        private void OnGUI()
        {
            CombatSystem combat = CombatSystem.Instance;
            if (combat == null || combat.SuperflashTicks <= 0) return;

            float fade = Mathf.Clamp01(combat.SuperflashTicks / (float)Mathf.Max(1, fadeTicks));
            Color old = GUI.color;
            GUI.color = new Color(0f, 0f, 0.05f, maxDim * fade);
            GUI.depth = 10;
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = old;
        }
    }
}
