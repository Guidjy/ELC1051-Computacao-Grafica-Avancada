using Characters.Combat;
using Characters.InputHandling;
using Characters.Movement;
using Characters.States;
using UnityEngine;

namespace Characters.Audio
{
    /// <summary>
    /// Plays a fighter's voice lines and sound effects from its <see cref="CharacterData.sounds"/>:
    ///   - a voice line when a move starts (a new line cuts off the previous one, as only one voice can speak),
    ///   - the move's projectile sound when it creates a projectile,
    ///   - hit, guard and throw sounds when this fighter's attacks connect (light/medium/heavy from the move's
    ///     button; EX moves and Arc Drives are heavy, counter hits one step heavier),
    ///   - the throw voice lines (connect / whiff).
    /// Sounds are 2D, panned a little by the fighter's position on screen. Added by
    /// <see cref="FighterController"/> at startup. Pausing (AudioListener.pause) pauses them.
    /// </summary>
    [DisallowMultipleComponent]
    public class FighterAudio : MonoBehaviour
    {
        [Tooltip("Stereo pan at the screen edge (0 = no panning).")]
        [SerializeField, Range(0f, 1f)] private float maxPan = 0.5f;
        [Tooltip("Distance from the camera's x at which the pan is maxPan.")]
        [SerializeField] private float panDistance = 8f;

        private FighterController fighter;
        private AudioSource voiceSource;
        private AudioSource effectsSource;
        private AudioSource beamSource;   // projectiles that vanish when the owner is hit (their sound stops too)
        private CombatSystem combat;
        private MoveData pendingThrow;

        private CharacterSounds Sounds => fighter.Character != null ? fighter.Character.sounds : null;

        private void Awake()
        {
            fighter = GetComponent<FighterController>();
            voiceSource = CreateSource();
            effectsSource = CreateSource();
            beamSource = CreateSource();
        }

        private AudioSource CreateSource()
        {
            AudioSource source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.spatialBlend = 0f;
            return source;
        }

        private void OnEnable()
        {
            if (fighter != null) fighter.MoveStarted += OnMoveStarted;
        }

        private void OnDisable()
        {
            if (fighter != null) fighter.MoveStarted -= OnMoveStarted;
            Unsubscribe();
        }

        private void Start() => Subscribe();

        private void Subscribe()
        {
            if (combat == CombatSystem.Instance) return;
            Unsubscribe();
            combat = CombatSystem.Instance;
            if (combat == null) return;
            combat.HitResolved += OnHitResolved;
            combat.SpawnStarted += OnSpawnStarted;
        }

        private void Unsubscribe()
        {
            if (combat == null) return;
            combat.HitResolved -= OnHitResolved;
            combat.SpawnStarted -= OnSpawnStarted;
            combat = null;
        }

        private void FixedUpdate()
        {
            Subscribe();   // in case the combat system was created after this fighter started

            // A throw that ends without connecting whiffed (unless it was interrupted by a hit).
            if (pendingThrow != null && fighter.CurrentMove != pendingThrow)
            {
                bool interrupted = fighter.State is FighterState.Hitstun or FighterState.AirHitstun
                    or FighterState.Blockstun or FighterState.Knockdown;
                if (!interrupted && Sounds != null) PlayVoice(Sounds.throwWhiffVoice);
                pendingThrow = null;
            }
        }

        // ---------------------------------------------------------------- events

        private void OnMoveStarted(MoveData move)
        {
            CharacterSounds sounds = Sounds;
            if (sounds == null || move == null) return;

            if (move.isThrow)
            {
                pendingThrow = move;   // the voice depends on whether it connects
                return;
            }
            pendingThrow = null;
            PlayVoice(sounds.For(move)?.voice);
        }

        private void OnSpawnStarted(FighterController owner, MoveData move, SpawnData spawn)
        {
            if (owner != fighter) return;
            CharacterSounds sounds = Sounds;
            AudioClip clip = sounds?.For(move)?.projectile;
            if (clip == null) return;

            if (spawn.projectile != null && spawn.projectile.vanishWhenOwnerHit) Play(beamSource, clip, sounds.effectsVolume);
            else Play(effectsSource, clip, sounds.effectsVolume);
        }

        private void OnHitResolved(HitEvent e)
        {
            // Beams vanish when their owner is hit, and so does their sound.
            if (e.Defender == fighter && !e.Blocked) beamSource.Stop();

            if (e.Attacker != fighter) return;
            CharacterSounds sounds = Sounds;
            if (sounds == null) return;

            if (e.Throw)
            {
                pendingThrow = null;
                Play(effectsSource, sounds.throwHit, sounds.effectsVolume);
                PlayVoice(sounds.throwSuccessVoice);
                return;
            }

            AudioClip clip = e.Blocked ? sounds.guardHit : sounds.HitClip(HitLevel(e.Move, e.CounterHit));
            Play(effectsSource, clip, sounds.effectsVolume);
        }

        private static int HitLevel(MoveData move, bool counterHit)
        {
            if (move == null) return 2;
            int level = move.kind is MoveKind.EX or MoveKind.ArcDrive ? 3
                      : move.button == Buttons.Light ? 1
                      : move.button == Buttons.Medium ? 2
                      : 3;
            return Mathf.Min(3, counterHit ? level + 1 : level);
        }

        // ---------------------------------------------------------------- playback

        private void PlayVoice(AudioClip clip)
        {
            if (clip == null) return;
            voiceSource.Stop();
            voiceSource.clip = clip;
            voiceSource.volume = Sounds != null ? Sounds.voiceVolume : 1f;
            voiceSource.panStereo = Pan();
            voiceSource.Play();
        }

        private void Play(AudioSource source, AudioClip clip, float volume)
        {
            if (clip == null) return;
            source.panStereo = Pan();
            source.PlayOneShot(clip, volume);
        }

        private float Pan()
        {
            Camera cam = Camera.main;
            if (cam == null || panDistance <= 0f) return 0f;
            float dx = transform.position.x - cam.transform.position.x;
            return Mathf.Clamp(dx / panDistance, -1f, 1f) * maxPan;
        }
    }
}
