# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

Guidjy Kombat: a 2.5D fighting game (2D sprite fighters in a 3D stage) built in **Unity 6000.6.7f1** with **URP 17** and the **new Input System**. Final project for UFSM course ELC1051 (Advanced Computer Graphics). The git root is the course repo two levels up (`C:/UFSM/ELC1051-Computacao-Grafica-Avancada`), so git paths are prefixed with `Trabalhos/tfinal/Guidjy_Kombat/`.

There is no build script, lint setup, or test assembly; building and play-testing happen in the Unity Editor (the `unity-cli` skill can drive a running Editor). The main scene is `Assets/Stages/TohnoMansion/TohnoMansion.unity`. Note: `ProjectSettings/EditorBuildSettings.asset` still lists a nonexistent `Assets/Scenes/SampleScene.unity`.

## Architecture

### Fighters (`Assets/Characters/`)
Melty Blood style controls: 8-way lever, Light/Medium/Heavy, and Dash (ground run, back dash, air dash). Everything runs at a **60 Hz fixed timestep** (`ProjectSettings/TimeManager.asset`), and all windows and durations are counted in ticks. `PlayerJoinManager` switches the Input System to `ProcessEventsInFixedUpdate` at startup, so `WasPressedThisFrame` is exact per tick. Don't read fighter input in `Update`.

Per-tick flow (inside `FighterController.FixedUpdate`): `FighterInput.Sample()` → `MotionInput.Tick(frame, facingRight)` → state machine pulls commands with `TryConsume` → write `rigidBody.linearVelocity`. Input is pushed in and commands are pulled out; a command that isn't consumed stays pending for `bufferTicks` (the input buffer).

- `Scripts/FighterController.cs` (namespace `Characters.Movement`; renamed from `CharacterController`, keeping its GUID): drives a **3D `Rigidbody` + `Collider` with a `SpriteRenderer`**.
  - States are in `CharacterStates.cs` (`MovementState`): Idle, Walk, Crouch, PreJump, Airborne, Run, RunBrake, Backdash, AirDash, Landing.
  - Gravity is applied by the script (Rigidbody `useGravity` is off), so the global `-14` in `DynamicsManager.asset` doesn't affect fighters.
  - Facing only updates while grounded and actionable (Idle/Walk/Crouch/Landing).
  - The opponent is found in `Start`, so exactly **two** fighters must be in the scene.
  - All lever reads are relative to facing (6 = forward).
- `Scripts/MovementProfile.cs`: a per-character ScriptableObject holding speeds, tick durations, gravity, and the air jump/air dash counts (e.g. `Aoko/AokoMovement.asset`).
- `Scripts/Input/` (namespace `Characters.InputHandling`; not `Characters.Input`, which would shadow `UnityEngine.Input`):
  - `Numpad`: direction helpers and bitmasks (bit n = direction n).
  - `InputFrame`, `InputBuffer`: per-tick input in a ring buffer, where age 0 is the newest frame.
  - `FighterInput`: one player's actions. While unbound it returns neutral frames, so the fighter acts as a dummy.
  - `PlayerJoinManager`: press-to-join. A gamepad joins with the `Gamepad` scheme; a key joins with whichever of `KeyboardLeft`/`KeyboardRight` binds it. Each player gets a cloned actions asset restricted with `devices` and `bindingMask`. The manager is created automatically after the first scene loads if the scene has fighters.
  - `MotionPattern`, `MotionLibrary`, `MotionInput`: motion recognition by backward scan from the trigger, as in the critpoints.net article.
    - Each pattern is a list of checkpoint steps (direction mask plus a tick window), with a trigger (button press or direction entered) and a priority. The highest priority wins: DP > QCF.
    - Steps marked `contiguous` (used by 66/44) fail on foreign directions, so 6236 isn't read as 66.
  - `MotionInputDebugView`: an OnGUI input history with recent commands (P1 on the left, P2 on the right).
- Input actions (`Assets/InputSystem_Actions.inputactions`, `Player` map): `Move`, `Light`, `Medium`, `Heavy`, `Dash`.
  - `KeyboardLeft`: WASD, J/K/L, Space.
  - `KeyboardRight`: arrows, Numpad 1/2/3/0 or , . / RightShift.
  - `Gamepad`: stick or d-pad; West/North/East = L/M/H, South or RB = Dash.
  - The asset is also the project-wide actions; that copy isn't used for gameplay.
- Each character gets its own folder (e.g. `Aoko/` with `Prefabs/` and `Assets/Sprites/`). Shared physics materials live in `Characters/Assets/`.
- In `TohnoMansion.unity`, the second fighter's `FighterController` is disabled by a scene override (a leftover from when both fighters shared input).

### Stage (`Assets/Stages/TohnoMansion/`). See its `README.md`
- The stage is an FBX with **PS2-style lighting baked into vertex colours** and rendered by the custom unlit shaders `PS2Stage/VertexLit` and `PS2Stage/Glow` (`Assets/Shaders/`). It does not use realtime lights, so characters must be lit separately.
- `Editor/PS2StageImporter.cs` is an `AssetPostprocessor` that only acts on paths containing `Stages/TohnoMansion/`. It sets model/texture import settings, assigns the PS2 shaders to materials, and **cuts the front pillar nearest the camera on each side out of the `Pillars` mesh at import time**. It also adds the menu items `Tools → PS2 Stage → Reimport Tohno Mansion` (use it if materials are pink/grey because the shaders weren't compiled yet) and `Add Tohno Mansion To Scene`. Don't move the folder, because the importer keys off the path.
- The FBX contains marker empties (`MK_CameraStart`, `MK_CameraPanLeft/Right`, `MK_FightLine_Left/Right`, `MK_P1_Spawn`/`MK_P2_Spawn`). The fight line is at floor height 0, ±9 m.
- `Scripts/FightingStageCamera.cs` (`[ExecuteAlways]`) finds those markers by name under `stageRoot`. It slides the camera along the pan rail following the fighters' midpoint and exposes `FightLineLeft/Right` and `P1Spawn/P2Spawn` for clamping and spawning fighters. `player1`/`player2` are assigned in the inspector.
- The README mentions a Blender generator (`Blender/build_tohno_mansion.py`), but it is not included in this repo; only the exported FBX and textures are here.
