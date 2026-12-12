# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

Guidjy Kombat: a 2.5D fighting game (2D sprite fighters in a 3D stage) built in **Unity 6000.6.7f1** with **URP 17** and the **new Input System**. Final project for UFSM course ELC1051 (Advanced Computer Graphics). The git root is the course repo two levels up (`C:/UFSM/ELC1051-Computacao-Grafica-Avancada`), so git paths are prefixed with `Trabalhos/tfinal/Guidjy_Kombat/`.

There is no build script, lint setup, or test assembly; building and play-testing happen in the Unity Editor (the `unity-cli` skill can drive a running Editor). The build boots into `Assets/Menus/Menus.unity` (main menu and character select), then loads the fight scene `Assets/Stages/TohnoMansion/TohnoMansion.unity`. The fight scene can still be played directly for testing (press-to-join, no menus).

## Architecture

### Fighters (`Assets/Characters/`)
Melty Blood style controls: 8-way lever, Light/Medium/Heavy, and Dash (ground run, back dash, air dash). Everything runs at a **60 Hz fixed timestep** (`ProjectSettings/TimeManager.asset`), and all windows and durations are counted in ticks. `PlayerJoinManager` switches the Input System to `ProcessEventsInFixedUpdate` at startup, so `WasPressedThisFrame` is exact per tick. Don't read fighter input in `Update`. Menus and the pause screen switch to `ProcessEventsInDynamicUpdate` (`InputUpdateMode.SetMenu`), because pausing sets `Time.timeScale` to 0 and FixedUpdate stops.

Per-tick flow (inside `FighterController.FixedUpdate`): `FighterInput.Sample()` → `MotionInput.Tick(frame, facingRight)` (runs even during hitstop, so inputs buffer for cancels) → `SpriteAnimator.Tick()` → state machine pulls commands with `TryConsume` → write `rigidBody.linearVelocity` → pick the state's animation. `CombatSystem` (execution order 100) then runs hit detection for the tick. Input is pushed in and commands are pulled out; a command that isn't consumed stays pending for `bufferTicks` (the input buffer).

- `Scripts/FighterController.cs` (namespace `Characters.Movement`; renamed from `CharacterController`, keeping its GUID): drives a **3D `Rigidbody` + `Collider` with a `SpriteRenderer`**.
  - States are in `CharacterStates.cs` (`FighterState`): Idle, Walk, Crouch, PreJump, Airborne, Run, RunBrake, Backdash, AirDash, Landing, plus Attack, Guard (proximity guard), Blockstun, Hitstun, AirHitstun (no air tech; lands into Knockdown), Knockdown and Wakeup (invulnerable).
  - Takes a `CharacterData` (its `MovementProfile` replaces the controller's own `profile`, which is only a fallback). Requires `SpriteAnimator` and `FighterHealth`.
  - Hitstop freezes the fighter and stores the velocity to resume with. Pushback is a separate decaying velocity added on top; a cornered defender passes it to the attacker. X is clamped to `FightingStageCamera.FightLineLeft/Right`.
  - Gravity is applied by the script (Rigidbody `useGravity` is off), so the global `-14` in `DynamicsManager.asset` doesn't affect fighters.
  - Facing only updates while grounded and actionable (Idle/Walk/Crouch/Landing/Guard).
  - The opponent is found in `Start`, so exactly **two** fighters must be in the scene.
  - All lever reads are relative to facing (6 = forward).
- `Scripts/MovementProfile.cs`: a per-character ScriptableObject holding speeds, tick durations, gravity, and the air jump/air dash counts (e.g. `Aoko/AokoMovement.asset`).
- `Scripts/Input/` (namespace `Characters.InputHandling`; not `Characters.Input`, which would shadow `UnityEngine.Input`):
  - `Numpad`: direction helpers and bitmasks (bit n = direction n).
  - `InputFrame`, `InputBuffer`: per-tick input in a ring buffer, where age 0 is the newest frame.
  - `FighterInput`: one player's actions. While unbound it returns neutral frames, so the fighter acts as a dummy.
  - `PlayerJoinManager`: when the fight comes from the menus (`Menus.GameSession.HasSession`), binds the slots chosen on character select and applies their palettes; nobody can join mid-fight. Opened directly, it falls back to press-to-join: a gamepad joins with the `Gamepad` scheme; a key joins with whichever of `KeyboardLeft`/`KeyboardRight` binds it. The manager is created on every scene load (`SceneManager.sceneLoaded`, like `CombatSystem` and `PauseController`) if the scene has fighters.
  - `PlayerActions`: per-player copies of the template (`InputSystem.actions`) restricted with `devices` and `bindingMask`, scheme detection for a pressed key, and `InputUpdateMode`.
  - `BindingSettings`: remaps saved to PlayerPrefs as binding-override JSON. `Instantiate` doesn't copy runtime overrides, so every copy gets them through `ApplyTo`, and live copies are updated after a remap.
  - `MotionPattern`, `MotionLibrary`, `MotionInput`: motion recognition by backward scan from the trigger, as in the critpoints.net article.
    - Each pattern is a list of checkpoint steps (direction mask plus a tick window), with a trigger (button press or direction entered) and a priority. The highest priority wins: DP > QCF.
    - Steps marked `contiguous` (used by 66/44) fail on foreign directions, so 6236 isn't read as 66.
  - `PcPs3Stick`: a custom layout that makes PS3/PC-mode (DirectInput) arcade sticks (VID 0x10C4 PID 0x82C0, "Rick STK PC PS3") a `Gamepad`. Without it they're generic `Joystick`s, which no `<Gamepad>` binding matches. Other DirectInput pads need their own matcher and report layout.
  - `MotionInputDebugView`: an OnGUI input history with recent commands (P1 on the left, P2 on the right).
- Input actions (`Assets/InputSystem_Actions.inputactions`, `Player` map): `Move`, `Light`, `Medium`, `Heavy`, `Dash`, `Pause` (Esc for KeyboardLeft, Backspace for KeyboardRight, Start on gamepads).
  - `KeyboardLeft`: WASD, J/K/L, Space.
  - `KeyboardRight`: arrows, Numpad 1/2/3/0 or , . / RightShift.
  - `Gamepad`: stick or d-pad; West/North/East = L/M/H, South or RB = Dash.
  - The asset is also the project-wide actions; that copy isn't used for gameplay.
- Each character gets its own folder (e.g. `Aoko/` with `Prefabs/` and `Assets/Sprites/`). Shared physics materials live in `Characters/Assets/`.
- Both fighters in `TohnoMansion.unity` are enabled; an unjoined fighter (or the CPU slot in Training) is a standing training dummy.

### CPU opponent (`Assets/Characters/Scripts/AI/`, namespace `Characters.AI`)
- Decisions are made by a finite state machine only (no utility scoring or behaviour trees). `CpuController` implements `IInputSource` (`Input/IInputSource.cs`). While `FighterInput.Source` is set, `FighterInput.Sample()` returns the CPU's frame instead of the device's, so the CPU goes through motion detection, the buffer and cancel rules like a pad. It runs inside the fighter's FixedUpdate and has no update loop of its own.
- Each tick: `CpuSenses.Capture` records a `CpuSnapshot`, then the FSM reads the one from `CpuProfile.reactionTicks` ago (own state is read live). Global transitions come first (KO/lock → Inactive, hit → Hurt, Blockstun → Block, a noticed threat → Block, jump in → AntiAir, punishable recovery → Punish). Then the state's own tick runs. Output is the playing `InputScript`, else the state's lever and buttons, all relative to facing.
- States (`CpuState`): Inactive, Neutral (the hub; weighted roll by range band), Approach, Retreat, Zone, JumpIn, Poke, Pressure, Combo, Throw, AntiAir, Block, Punish, Hurt, WakeupChoice, Okizeme. Randomness only picks between transitions, with one roll per opponent move, jump or projectile (not per tick).
- `InputScript.Notation("236B")` turns numpad notation into lever/button steps. `StartScript` adds neutral or held-down ticks first, so 236 isn't read as 623/41236, 214 as 421/63214, or 2A > 2B as 22B.
- `CpuMoveBook` measures each move's startup and reach from its hitboxes, and lists the moves used for each role, plus combo routes (on hit) and blockstrings (on block) by `displayName`. Names the character doesn't have are skipped. Chains press the next move after `confirmTicks` of contact, once hitstop ends (an earlier press would expire from the buffer).
- Difficulty: `CpuProfile.For(CpuDifficulty)` (Easy/Normal/Hard), from `GameSession.CpuDifficulty` (Normal; there's no menu option yet). `PlayerJoinManager.BindSession` attaches the CPU to non-human slots in Versus only. When the fight scene is opened directly, F4 toggles a CPU on the last unjoined slot (F3 is fill meter), and joining that slot replaces it. `CpuDebugView` shows the state and last transition with the F2 HUD; `logTransitions` logs them.
- Testing from the CLI: add the CPU only after Play mode has really started. An attach that runs while Play mode is still starting adds the components to the Edit-mode scene.

### Combat and animation (`Assets/Characters/Scripts/Combat/`, namespace `Characters.Combat`)
- Data model (ScriptableObjects):
  - `FrameSequence`: frames of `{sprite, ticks, hurtboxes, hitboxes, hitIndex, velocity, invuln}`; used for movement and reaction animations.
  - `MoveData : FrameSequence`: a normal or throw. Holds input (`button`, `stance`, `commandDir`, `isThrow`), `hits` (`HitData`: damage, guard Mid/Low/High/Unblockable, hitstop, hitstun, blockstun, pushback, launch, knockdown, proration), cancel rules, charge version and air landing rules, plus the wiki's frame data strings for reference.
  - `CharacterData`: movement profile, health, throw range, an `AnimationSet` (one sequence per state) and the move list. Aoko's is `Aoko/Data/AokoData.asset`.
- Box convention (`Box`, `BoxSpace`): sprite-canvas pixels as in the PNG (x right, y down, top-left origin), authored facing right and mirrored around the canvas centre (the sprite pivot) when facing left. Aoko's canvas is 256×256 at 100 PPU and prefab scale 2, so 1 px = 0.02 units.
- Tick convention: a sequence's start tick is its tick 0, i.e. the wiki's frame 1. A move's startup frames sum to (wiki first active − 1) ticks; blockstun = active + recovery + wiki advantage; hitstun = blockstun + 4.
- `MoveSelector`: air → j.X; a matching `commandDir` (3C, 4C) → that move; lever down → 2X; else 5X. C with 4/6 close to a throwable opponent → throw. Specials aren't implemented; their motions come out as the normal for the final direction.
- Cancels: once the move made contact (or from its first active frame if `whiffCancel`), into a normal of the same air/ground family with `chainLevel` ≥ current and not used yet in the chain; `selfChain` moves chain into each other; `jumpCancelOnHit` allows a jump or air jump on hit. Holding the button past `chargeHoldTicks` swaps to `chargedVersion` at the same tick (4C → 4[C]).
- `CombatSystem`: created automatically after scene load (with a `BoxDebugView`). Plain AABB tests of the attacker's hitboxes against the defender's hurtboxes, both directions computed before either is applied (trades). Guard: lever back in a guardable state; Low needs crouching, High needs standing, air guard only if `airGuardable`. Counter hit if the defender is in Attack. Damage scaling = combo proration × max(0.3, 1 − 0.08 × hits).
- Pushboxes: the fighters' colliders ignore each other (`Physics.IgnoreCollision`, so PhysX depenetration can't launch anyone). `CombatSystem.ResolvePushboxes` separates them each tick instead, using `FighterController.PushboxAt` (width and per-stance heights are fields on the controller), predicted positions, and the stage walls; it moves positions directly, never velocity.
- `FighterHealth`: refills when a combo ends while `trainingRefill` is on (the default). Matches turn it off; then 0 health is `IsDefeated`: the KO hit always knocks down, the fighter stays in Knockdown and is strike/throw invulnerable.
- Meter: `FighterMeter` (required by the controller) with rules in a `MeterProfile` (`Aoko/AokoMeter.asset`, set on `CharacterData.meter`). Units match MBAACC's Circuit %: cap 300, EX costs 50, Arc Drive 100.
  - Gain per hit = `HitData.meterGain` (the wiki's Circuit value), or the profile default when negative. The attacker gets 50% of it on block; the defender gets 40% on hit and 25% on block. Walking forward gives 0.1 per tick.
  - Moves with a `meterCost` give no gain.
- Specials (`MoveData.kind` Special/EX/ArcDrive, `motion` = a `CommandId`):
  - `MoveSelector.SelectSpecial` matches motion + button + air/ground. It follows `fallback` while meter is short (41236C → 236C → 236B; each EX → its B version). Charged and branch versions are never picked directly.
  - When no special matches (e.g. 41236A), `TryConsume` falls back to the next-priority reading (236A).
  - Cancels: normal → special needs `specialCancel`; → EX/Arc Drive needs `exCancel`; special → EX/Arc Drive needs `exCancel`.
  - Frame events (`SequenceFrame`): `setVelocityY`/`velocityY` (hops; > 0 lifts off), and `spawn` (an index into `MoveData.spawns`).
  - `continueOnLanding` lets grounded moves that hop keep playing on landing.
  - `branchIfNoHit` at `branchAtTick` switches to another version if there has been no contact (a whiffed Arc Drive fires only one beam).
- Superflash: at `superflashAtTick`, `CombatSystem.Superflash` calls `Freeze` on both fighters (like hitstop; input keeps buffering) and pauses projectiles. `SuperflashOverlay` dims the screen with OnGUI.
  - A wiki startup of "a+b" means the flash is on tick a−1 and the first active tick is a+b−1, counted in move time (the owner is frozen during the flash).
- Projectiles: `ProjectileData : FrameSequence` and pooled `Projectile` objects, ticked by `CombatSystem` before hit detection.
  - Effect sprites use their own image as the box canvas (`canvasFromSprite`) and have a per-projectile `scale`. The PS2 effects are drawn at about half Aoko's pixel size.
  - Behaviours: multi-hit (`maxHits`, `hitInterval`), clashes (`strength`), `followOwner` + `vanishWhenOwnerHit` (beams), children (the 236C circle), and orbs:
    - `detectRadius` → `detonateInto` after `detonateDelay`;
    - `pushWhileHeld` (hold to push the 214 orb);
    - `heldDormant` (421: harmless while any attack is held, explodes on release, but not before `minDetonateAge`).
  - Projectile pushback follows the projectile's facing.
  - `SpawnData.offset` is in the owner's canvas pixels (x forward, y up) to the effect image's centre; `count`/`interval`/`step` make waves.

### Audio
- `Tools > Guidjy Kombat > Setup Audio` (`Scripts/Editor/AudioSetup.cs`): sets import settings (Aoko's clips decompress on load, battle themes stream as Vorbis), builds `Aoko/Data/AokoSounds.asset` from the clip file names in `Aoko/Assets/Audio/` (the move → clip table is `MoveVoices`) and sets it on `CharacterData.sounds`, and puts a `StageMusic` object with every clip in `Assets/Stages/Assets/Music/` into `TohnoMansion.unity`. Rerun it after adding clips.
- `CharacterSounds` (`Scripts/Audio/`, namespace `Characters.Audio`): per-move voice line and projectile sound matched by `displayName`, plus the hit sounds (light/medium/heavy, guard, throw) and the throw connect/whiff voices.
- `FighterAudio` is added by `FighterController.Awake`. It plays the voice on `FighterController.MoveStarted` (one voice at a time), projectile sounds on `CombatSystem.SpawnStarted`, and the attacker's hit sounds on `HitResolved` (`HitEvent.Move`; strength from the move's button, EX/Arc Drive heavy, counter hit +1). Beam sounds (`vanishWhenOwnerHit`) stop when the owner is hit.
- `StageMusic` (`Assets/Stages/Scripts/`) picks a random battle theme when the fight scene starts (so each match and rematch), never the same one twice in a row, and loops it across rounds. Each theme has its own volume: Setup Audio measures the WAVs (16-bit PCM; mean RMS of the loudest 30% of 0.4 s windows) and turns the louder themes down to the quietest one's level (the files already peak near 0 dBFS, so the quiet ones can't be boosted). Pausing sets `AudioListener.pause` (fighter sounds); the music ignores it and only gets quieter.

### Palettes
- The character sprites are 8-bit indexed PNGs that share one palette (`palettes/01.pal`). `Tools/make_index_textures.py <sprites> <palettes> <out>` writes `Aoko/Assets/PaletteData/Indexed/*_idx.png` (R8, value = palette index) and `PaletteData/Palettes/*.png` (256×1 RGBA from the RIFF `.pal` files; alpha from the sprites' tRNS). `PaletteTexturePostprocessor` sets their import settings by path.
- `Tools > Guidjy Kombat > Import Aoko Palettes` (`Scripts/Editor/PaletteImporter.cs`, also run by Import Aoko Data): attaches each index texture as the sprite's `_IndexTex` secondary texture, builds `Aoko/Data/AokoPalettes.asset` (`CharacterPalettes`, set on `CharacterData.palettes`) and the materials in `Assets/Characters/Shaders/`, and adds `FighterPalette` to the prefab.
- Shaders: `Guidjy Kombat/Palette Sprite` (SpriteRenderer; `_IndexTex` is bound automatically) and `Guidjy Kombat/Palette UI` (UI `Image`; `PalettePreview` sets `_IndexTex` per frame). Both look up `_PaletteTex` with a hand-made 4-tap bilinear filter (`PaletteLookup.hlsl`), so palette 01 matches the original sprites.
- `FighterPalette` swaps the renderer to the palette material at runtime and sets `_PaletteTex` with a property block. Projectiles use its `BaseMaterial` (effects aren't indexed).

### Menus (`Assets/Menus/`, namespace `Menus`)
- UI is uGUI + TextMeshPro, built from code (`MenuUI`, colours in `MenuStyle`). `Tools > Guidjy Kombat > Setup Menus` (`Menus/Editor/MenuSetup.cs`) sets the art/music import settings, recreates `Menus.unity` (a camera and `MenusRoot`) and the build scene list.
- `MenusRoot` builds `MainMenuScreen` (Play, Training, Settings, Exit) and `CharacterSelectScreen`, and loops `Music/main_theme.wav`, which stops when the fight scene loads.
- Character select: the first fight button pressed joins as P1 (Medium/Pause with nobody joined goes back). Players use their own fight controls: Left/Right colour, Light confirm, Medium back. Heavy (P1) switches P2 between CPU and Player; a second device joins as P2. P1 picks the CPU's colour. The result goes to `GameSession` (mode, per-slot device/scheme/palette), and `SceneFlow` loads the fight. `GameMode.Training` has no rounds (health refills, debug overlays on).
- `MenuOverlay` (DontDestroyOnLoad, created on first use) owns the EventSystem with fixed menu bindings (separate from the remappable fight controls), `SettingsWindow` (tabs; only Controls, `ControlsTab`), `PauseMenu` and `ConfirmDialog`.
- `MenuPanel` is a stack: the top panel owns the selection and receives Cancel, and only it is interactable (CanvasGroup), so navigation can't leave a pop-up. Input is ignored briefly after a panel opens or regains focus.
- Matches (`MatchController`, created in fight scenes when the session's mode is Versus): first to 2 rounds (`RoundsToWin`). Each round: "ROUND n"/"FINAL ROUND", "FIGHT!" (fighters have `InputLocked` until then), play until a KO or the 99-second timer runs out (`RoundSeconds`; counted in fixed ticks, so it stops while paused, and held during superflash). On a KO the loser lies down and the other side scores (a double KO scores nobody and the round is replayed); on time over the side with more health (fraction of max) scores, and equal health is a draw that's replayed. Then fade, `FighterController.ResetForRound` (start spot, full health, meter kept) and `CombatSystem.ResetForRound` (projectiles, superflash). `MatchHud` (uGUI, sort order 10) draws the timer, health with a damage trail, round markers, meter and banners; the OnGUI debug views are hidden (F1/F2 still toggle them). At the end `MatchResults` (in `MenuOverlay`) offers Rematch (`SceneFlow.Rematch`, same session), Character Select and Main Menu; pausing is disabled while it's open.
- `PauseController` (created in fight scenes) reads `FighterInput.PausePressed` in FixedUpdate. The pause menu's Character Select and Main Menu ask for confirmation. The OnGUI debug views don't draw while `Time.timeScale` is 0.
- Testing from the CLI: with the Editor unfocused, the Input System drops keyboard events (`backgroundBehavior`). Drive uGUI with `ExecuteEvents` instead, or set `IgnoreFocus` temporarily (in memory).

### Character data pipeline
- `Tools/wiki_moves.py <saved wiki html> Tools/out/aoko_moves.json`: parses the locally saved Mizuumi page (kept in `Reference/`, git-ignored).
- `Tools/wiki_boxes.py` → `Tools/out/aoko_boxes.json`: reads the wiki's hitbox images (from the saved page's `_files` folder), aligns our sprite by silhouette IoU (the images have transparent backgrounds and translucent box fills), and un-blends the box colours into canvas-pixel boxes. Check images go to `Tools/out/boxcheck/`.
- `Tools/build_aoko_spec.py`: uses those wiki boxes on active frames when the alignment IoU is ≥ 0.85 and the matched sprite is in the move's mapped group; otherwise boxes are generated as below. the sprite mapping (which `aokGGFF` frames each animation/normal uses) plus the wiki frame data → `Aoko/Data/aoko_spec.json`. Boxes are generated from sprite alpha: two hurtboxes (upper/lower body, hair excluded by colour), and on active frames a hitbox around the limb tip that sticks out past a reference pose. Run with `python -I`.
- `build_aoko_spec.py` also builds the specials (`SPECIALS`, one per version) and projectiles (`projectile_specs`).
  - Specials are laid out tick by tick from the wiki's startup ("a+b" = superflash), active segments ("2, 2, 5" = three hits; "1 (10) 8" = a hit, a gap, a hit), recovery and invulnerability ("Full 1-11").
  - Damage, proration and Circuit strings are split per hit. Proration only applies to the hits it lists.
  - `place()` computes spawn offsets from where the effect's visible content should land.
  - The Arc Drive's wiki row is hardcoded (`ARC_DRIVE_WIKI`), since `wiki_moves.py` skips the Arc Drive sections.
  - Specials and normals whose generated or wiki hitbox is wrong get a `hitbox=` override (the Moonsault and sweep boxes; 3C's `LAUNCHER_BOX`, which reaches back so it hits at point blank).
- `Tools/sprite_sheets.py <sprite folder> <out dir> [group ...]`: contact sheets of sprite groups, used to map frames to moves.
- `Tools > Guidjy Kombat > Import Aoko Data` (`Scripts/Editor/AokoDataImporter.cs`): reimports the sprite folder as single centre-pivot sprites (except `aok0000`), writes `Aoko/Data/Animations/*.asset`, `Moves/*.asset`, `Specials/*.asset`, `Projectiles/*.asset`, `AokoData.asset` and `Aoko/AokoMeter.asset`, and wires the prefab (adding `FighterMeter`). Assets with `handEdited` set are skipped. Run `AssetDatabase.Refresh()` first when calling it from script eval, or it reads a stale `aoko_spec.json`.
- `Tools > Guidjy Kombat > Box Editor` (`Scripts/Editor/FrameSequenceEditorWindow.cs`): edit boxes, ticks and frame flags; edits set `handEdited`.

### Stage (`Assets/Stages/TohnoMansion/`). See its `README.md`
- The stage is an FBX with **PS2-style lighting baked into vertex colours** and rendered by the custom unlit shaders `PS2Stage/VertexLit` and `PS2Stage/Glow` (`Assets/Shaders/`). It does not use realtime lights, so characters must be lit separately.
- `Editor/PS2StageImporter.cs` is an `AssetPostprocessor` that only acts on paths containing `Stages/TohnoMansion/`. It sets model/texture import settings, assigns the PS2 shaders to materials, and **cuts the front pillar nearest the camera on each side out of the `Pillars` mesh at import time**. It also adds the menu items `Tools → PS2 Stage → Reimport Tohno Mansion` (use it if materials are pink/grey because the shaders weren't compiled yet) and `Add Tohno Mansion To Scene`. Don't move the folder, because the importer keys off the path.
- The FBX contains marker empties (`MK_CameraStart`, `MK_CameraPanLeft/Right`, `MK_FightLine_Left/Right`, `MK_P1_Spawn`/`MK_P2_Spawn`). The fight line is at floor height 0, ±9 m.
- `Scripts/FightingStageCamera.cs` (`[ExecuteAlways]`) finds those markers by name under `stageRoot`. It slides the camera along the pan rail following the fighters' midpoint and exposes `FightLineLeft/Right` and `P1Spawn/P2Spawn` for clamping and spawning fighters. `player1`/`player2` are assigned in the inspector.
- The README mentions a Blender generator (`Blender/build_tohno_mansion.py`), but it is not included in this repo; only the exported FBX and textures are here.
