using System.Collections;
using System.Linq;
using Characters.Combat;
using Characters.InputHandling;
using Characters.Movement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Menus
{
    /// <summary>
    /// Runs a Versus match: best of three rounds (first to <see cref="RoundsToWin"/>). Each round starts with
    /// "ROUND n" / "FIGHT!" while the fighters are locked, and ends on a KO: the loser stays down, the round
    /// goes to the other side (a double KO gives it to nobody and the round is replayed), or when the 99-second timer runs out (more
    /// health left wins the round; equal health is a draw and the round is replayed), and the next round
    /// starts with both fighters back at their starting spots with full health. Meter carries over.
    /// When a side wins the match, <see cref="MatchResults"/> offers Rematch / Character Select / Main Menu.
    ///
    /// Created automatically in fight scenes started from the menus in Versus mode. Training (and the fight
    /// scene opened directly) has no rounds: health refills after combos.
    /// </summary>
    public class MatchController : MonoBehaviour
    {
        public const int RoundsToWin = 2;
        public const int RoundSeconds = 99;
        private const int TicksPerSecond = 60; // the fixed timestep

        private const float IntroSettle = 0.5f;     // let the fighters land before round 1
        private const float RoundBannerTime = 1.3f;
        private const float FightBannerTime = 0.8f;
        private const float MaxFallWait = 4f;       // KO: wait for the loser to hit the floor, at most this long
        private const float AfterKoTime = 1.4f;
        private const float WinBannerTime = 2.2f;
        private const float TimeOverTime = 2f;
        private const float FadeTime = 0.3f;

        private FighterController[] fighters;
        private string[] names;
        private readonly int[] wins = new int[2];
        private Vector3[] startPositions;
        private bool[] startFacing;
        private MatchHud hud;
        private int ticksLeft;

        public static MatchController Instance { get; private set; }
        public int Round { get; private set; }
        public bool IsOver { get; private set; }
        public int Wins(int side) => wins[side];
        /// <summary>Whole seconds left on the round timer, rounded up (99 at the start of a round).</summary>
        public int SecondsLeft => (ticksLeft + TicksPerSecond - 1) / TicksPerSecond;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void HookSceneLoads()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!GameSession.HasSession || GameSession.Mode != GameMode.Versus) return;
            if (FindAnyObjectByType<MatchController>() != null) return;
            if (FindObjectsByType<FighterController>().Length != 2) return;
            new GameObject(nameof(MatchController)).AddComponent<MatchController>();
        }

        private void Awake()
        {
            Instance = this;
            fighters = FindObjectsByType<FighterController>().OrderBy(f => f.transform.position.x).ToArray();
            foreach (FighterController f in fighters)
            {
                f.Health.TrainingRefill = false;
                f.InputLocked = true;
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Start()
        {
            // Matches are played without the training overlays (F1 / F2 still toggle the boxes and debug HUD).
            BoxDebugView debug = FindAnyObjectByType<BoxDebugView>();
            if (debug != null)
            {
                debug.ShowBoxes = false;
                debug.ShowHud = false;
            }
            foreach (MotionInputDebugView view in FindObjectsByType<MotionInputDebugView>()) view.enabled = false;

            names = new string[2];
            for (int i = 0; i < 2; i++)
            {
                FighterInput input = fighters[i].GetComponent<FighterInput>();
                int slot = input != null && input.SlotIndex >= 0 ? input.SlotIndex : i;
                names[i] = GameSession.Slots[slot].human ? $"P{slot + 1}" : "CPU";
            }

            hud = MatchHud.Create(fighters, names, RoundsToWin);
            hud.SetWins(wins);
            StartCoroutine(Run());
        }

        private IEnumerator Run()
        {
            yield return new WaitForSeconds(IntroSettle);
            startPositions = fighters.Select(f => f.transform.position).ToArray();
            startFacing = fighters.Select(f => f.FacingRight).ToArray();

            while (true)
            {
                Round++;
                ticksLeft = RoundSeconds * TicksPerSecond;
                hud.SetTimer(SecondsLeft);
                if (Round > 1) yield return ResetRound();

                bool finalRound = wins[0] == RoundsToWin - 1 && wins[1] == RoundsToWin - 1;
                hud.ShowBanner(finalRound ? "FINAL ROUND" : $"ROUND {Round}", MenuStyle.LampWhite, RoundBannerTime);
                yield return new WaitForSeconds(RoundBannerTime);

                hud.ShowBanner("FIGHT!", MenuStyle.Yellow, FightBannerTime);
                SetLocked(false);

                // Both fighters' hits are resolved in the same tick, so a trade KO shows up as a double KO here.
                // The timer counts fixed ticks (it stops while paused) and holds during a superflash.
                while (!fighters[0].IsDefeated && !fighters[1].IsDefeated && ticksLeft > 0)
                {
                    yield return new WaitForFixedUpdate();
                    if (CombatSystem.Instance == null || CombatSystem.Instance.SuperflashTicks <= 0) ticksLeft--;
                    hud.SetTimer(SecondsLeft);
                }

                SetLocked(true);
                int roundWinner;
                bool down0 = fighters[0].IsDefeated;
                bool down1 = fighters[1].IsDefeated;
                if (down0 || down1)
                {
                    hud.ShowBanner(down0 && down1 ? "DOUBLE K.O." : "K.O.", MenuStyle.Yellow);
                    float waited = 0f;
                    while (waited < MaxFallWait && !LosersDown()) { waited += Time.deltaTime; yield return null; }
                    yield return new WaitForSeconds(AfterKoTime);
                    roundWinner = down0 && down1 ? -1 : down0 ? 1 : 0;
                }
                else
                {
                    // Time over: more health left (as a fraction of max) wins the round; equal is a draw.
                    float h0 = HealthFraction(fighters[0]);
                    float h1 = HealthFraction(fighters[1]);
                    roundWinner = Mathf.Approximately(h0, h1) ? -1 : h0 > h1 ? 0 : 1;
                    hud.ShowBanner("TIME OVER", MenuStyle.Yellow);
                    yield return new WaitForSeconds(TimeOverTime);
                    if (roundWinner < 0)
                    {
                        hud.ShowBanner("DRAW", MenuStyle.LampWhite);
                        yield return new WaitForSeconds(1f);
                    }
                }
                hud.HideBanner();

                if (roundWinner >= 0) wins[roundWinner]++;
                hud.SetWins(wins);

                int winner = wins[0] >= RoundsToWin ? 0 : wins[1] >= RoundsToWin ? 1 : -1;
                if (winner >= 0)
                {
                    yield return EndMatch(winner);
                    yield break;
                }
            }
        }

        private static float HealthFraction(FighterController f) => (float)f.Health.Current / f.Health.Max;

        private bool LosersDown()
        {
            foreach (FighterController f in fighters)
            {
                if (f.IsDefeated && f.State != Characters.States.FighterState.Knockdown) return false;
            }
            return true;
        }

        private IEnumerator ResetRound()
        {
            yield return FadeTo(1f);
            CombatSystem.Instance?.ResetForRound();
            for (int i = 0; i < fighters.Length; i++) fighters[i].ResetForRound(startPositions[i], startFacing[i]);
            yield return new WaitForSeconds(0.15f);
            yield return FadeTo(0f);
        }

        private IEnumerator FadeTo(float target)
        {
            float start = hud.Fade;
            for (float t = 0f; t < FadeTime; t += Time.deltaTime)
            {
                hud.Fade = Mathf.Lerp(start, target, t / FadeTime);
                yield return null;
            }
            hud.Fade = target;
        }

        private IEnumerator EndMatch(int winner)
        {
            IsOver = true;
            hud.ShowBanner($"{names[winner]} WINS", MenuStyle.Yellow, WinBannerTime);
            yield return new WaitForSeconds(WinBannerTime);

            // (Pausing during the banner stops this coroutine, so the pause menu is never open here.)
            string scoreLine = $"{names[0]}   {wins[0]} - {wins[1]}   {names[1]}";
            MenuOverlay.Instance.Results.Open($"{names[winner]} WINS", scoreLine);
        }

        private void SetLocked(bool locked)
        {
            foreach (FighterController f in fighters) f.InputLocked = locked;
        }
    }
}
