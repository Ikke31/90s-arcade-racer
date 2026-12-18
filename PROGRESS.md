# GP90s_Demo — progress notes

Last session: 2026-12-18 (Daytona track added with full colliders, Windows build).
Unity 6000.3.16f1. Project: `D:\Ripping\GP90s_Demo` (the 90s GP scene split out of the full game).
Code repository: https://github.com/Ikke31/90s-arcade-racer (code and docs only, no game assets).

## 2026-12-18 session: Daytona track

- Source: `Assets/GP90/Models/Daytona track.blend` (ripped model: ~6,300 small meshes, 279 unnamed materials m0..m278,
  packed textures, mixed face winding, 743 exact duplicate meshes). Lap ~1,540 m, banked turns up to ~9 m, pit lane.
- `Tools/daytona_blender_build.py` (headless Blender 3.4, never saves the .blend) writes to `Assets/GP90/Models/Daytona/`:
  - `Daytona.glb`: visuals, duplicates removed, down-facing flats turned up (materials are also made double-sided in Unity).
  - `Daytona_colliders.glb`: Road (asphalt m104/m109/m110/m111 + painted inserts), Pit (pit lane, kept out of the
    racing-line trace), Offroad (flat opaque ground, tag sand), Wall (model walls standing on drivable ground + a
    40 m perimeter round the drivable area, all as thin two-sided slabs: the model's walls face away from the track and
    PhysX pushed cars through them), WallAI (see below), Spawn/SpawnAhead markers, optional AI line markers.
  - `--` args: output folder, optional debug json, `colliders-only` (skips the slow visual export, ~20 s instead of ~7 min).
- WallAI: the AI bodies (layer enemy) ignore Default walls and get no corner triggers on added tracks, so at ~300 km/h
  they were launched off the banking and fell out of the world. A tall invisible barrier on layer 21 (player_parent:
  collides with enemy, not with the player) encloses the asphalt plus up to 6 m of level ground beside it (never across
  a drop or a model wall). A barrier exactly at the road edge made AI cars stall on the inside of corners; one round the
  whole drivable area let them land on the lake shore and fall out.
- Racing line: lane points on banked roads now follow the surface (`GP90Game.SetupAddedTrack`).
- Optional hand-drawn AI line: a closed curve named `AI track` in the .blend (driving direction, flat is fine) is exported
  as markers AI_000.. and used instead of the tracer (`GP90Centerline.FromLine`, `GP90TrackData.aiLine`).
- Content builder: **GP90 > Rebuild Daytona Only**; Daytona in `GP90Tracks` at scale 1 (road is already ~24 m wide), 3 laps.
- New mode **PRACTICE** (`GP90Practice.cs`): empty track, no timer, laps timed from progress along the racing line
  (not the original counter, so no lap-10 limit; laps with a reset or a wrong-way crossing are not timed), best lap
  shared with Hot Lap. T back on track, F mark spot (screenshot + Blender X/Y/Z in `GP90_track_notes/notes.txt`),
  C show collision walls (tag "wall") in red. Scripted check: reset, wall view and marking work on Daytona.
- Windows build: **GP90 > Build Windows Player** -> `D:/Ripping/GP90s_Demo_Build/GP90s_Demo.exe`.
- Unity also imports the .blend itself (unused); harmless.

### Tested (scripted play mode, Race, normal direction)
- Racing line traces a closed 1,537 m lap. Grid on the start straight, cars on the road (screenshots checked).
- 48 player-layer spheres fired sideways at 45 m/s into both walls at 24 points round the lap: all stay inside.
- 19 AI cars for 155 s: all keep going (8.6-9.1 km each), none stuck, none off the track surface.

### Not checked yet
- Driving it yourself; Reverse, Free Run and Hot Lap on Daytona; the drawn AI line (not drawn yet).
- The Windows build: the first build compiles all shader variants and took over 20 minutes; it was stopped
  unfinished. Practice HUD only checked in code, not on screen.
- AI still hops at the start of the south-west banking (contained by the barrier).

## 2026-12-17 session

### Project clean-up
- Full backup before cleaning: `D:\Ripping\GP90s_Demo_backup_20261217` (keep it: may hold things needed later).
- `Assets` reduced from 3.6 GB to 844 MB by removing leftovers of the full game that the race never uses:
  - `PoolBoss_T2` pool trimmed from 261 items to the 9 the race spawns (beeps, click, punches, car crash, checkpoint, slow-mo, explosion, drum).
  - The two "add p1/p2" character FSMs on `PoolBoss_T2` disabled; `P1_obj` default (EthanPlayer) cleared in `PlayMakerGlobals`.
  - Music FSM: the 25 stage/boss/story tracks now point at `Racing90s_G.ogg` (fanfares, game over, menu kept).
  - 5,355 unreferenced files deleted, including the water-system data (the track has no water).
- No new broken references compared with the backup; the project imports and compiles cleanly.
- Test copy for experiments: `A:\GP90s_Demo_test` (no `.git`, safe to break).

### New car handling (`GP90Car.cs`)
- Replaces the stage's `accelerate brake`, `steer`, `drift` and `drift enter exit` state machines with C#.
  Everything else on the car keeps running: it writes the same FSM variables (`drifting`, `brakes_on`,
  `velocity`, body `drift_angle`) and sends the same `drift left/right/idle` events.
- Lateral grip and stronger steering at speed: in a 1 s full-steer test at ~250-400 km/h the travel direction
  changed 47° (new defaults) vs 17° (original handling).
- Two brake setups:
  - **A: Drift brake**: E is brake and drift; above drift speed, E + steer drifts; brake pressure (trigger, or how
    long E is held) sets the drift angle.
  - **B: Brake + handbrake** (default): E is a normal brake whose pressure builds while held; past the lock-up
    point the wheels lock and steering is mostly lost. Handbrake W (pad B) + steer drifts.
- Holding brake when stopped reverses, as in the original.

### Car setup panel (`GP90TuningPanel.cs`, `GP90Tuning.cs`)
- Q opens/closes during a race; the game pauses (time, audio, game controls) and the cursor is shown.
- Brake setup switch plus 14 settings: power, top speed, steering, steering at speed, grip, drift speed,
  drift turning, drift angle, drift grip, light-brake angle (A), brake force, brake build-up, lock-up point (B),
  steering when locked (B). Presets: "My defaults" and "Original feel".
- Keys and mouse are polled directly (the first version used GUI events, which never reached the panel in game).
- Settings saved in PlayerPrefs (`GP90.tune.*`) when the panel closes.

### Fixes
- **Pause menu QUIT** now returns to the 90s GP menu. The original quit sequence (pool reset, loading flag,
  transition effect, load of `T2_transition_scene`, which is not in the project) is switched off.
- **Drift smoke**: the smoke/dirt particles used a NatureManufacture shader whose textures were lost in the
  extraction (grey squares). They now use a copy of the tyre-smoke material (8x8 smoke sheet), dirt tinted brown.
  Also applied to particles that appear later (AI cars).
- **F40 wheels**: the four tyres are put on pivots; the fronts copy the original car's wheel steering and all
  spin with the speed.

### Tested
- Headless play-mode test in a scratch copy: controller takes over, no particles left on the broken shader,
  F40 wheel rig present, acceleration, steering, setup B lock-up, setup A drift (full angle), panel opens/changes
  values/presets/closes, pause QUIT back to the menu with no errors.
- By the user in the editor: race runs with the F40; first panel version could not be operated (fixed since).

### Not checked yet
- With real keys/mouse: the rebuilt panel (only driven from code in the test).
- By eye: F40 front wheels turning the right way and tyres spinning the right way; how the new smoke looks.
- Pad handbrake = joystick button 1 (B on an Xbox pad) is an assumption.
- Handling defaults are first guesses; brake force default 110 (original 50).

## Earlier work (up to 2026-11-16)

- **Menu** over the intro cameras: Mode, Track, Car, Direction, Start. Arrows+Enter, mouse or gamepad.
- **Modes**
  - Race: original race vs. clock and AI (6 laps on Island Circuit, 3 on the new tracks).
  - Free Run: no countdown timer (HUD box hidden), no lap limit.
  - Hot Lap: warm-up lap, then one timed lap, result screen; best time saved per direction.
    Runs on an empty track (20 AI cars removed; they return in Race). Position box hidden.
- **Reverse** (Island Circuit): car starts on the other side of the line facing backwards, AI runs backwards, no "wrong way".
- **CRT border removed**, full widescreen.
- **HUD**: real TextMeshPro shaders installed; lap/time/position/speed/lap-time labels render.
- **Visuals**: palm trees fixed. Stand-in shaders written for the unrecoverable custom sprite/foliage/car-paint shaders (no original rim lighting). Blood, decal and some effect shaders are still placeholders.
- **Flow**: finish → result screen; Esc → menu; Enter → restart. Scene-reload bug fixed (menu controller recreates itself); object pool cleared before reloads.
- **Suzuka** (new): loads from the menu, racing line traced a closed 8,637 m lap, cars sit on the road, lap counter reached 1/3 in a scripted Race test.

### Built but not tested
- **COTA**: prefab built (100 materials, ported the FBX material-link fix). Never loaded in game; racing-line trace may fail like Suzuka's first attempt did.
- Reverse, Free Run and Hot Lap on Suzuka and COTA.
- How the new tracks look: Suzuka screenshots were captured but not reviewed.
- Reverse lap counting in general (should work, line trigger is direction-agnostic). AI cornering speeds in reverse may be off.

## Known quirks

- Free Run / Hot Lap lap counter shows "x/99" and stops counting at lap 10 (original lap logic limit).
- New tracks are scaled 1.5x because the car is tuned for the island's wide road (one value per track in `GP90Tracks.cs`).
- Per-lap countdown scales with track length (134 s Suzuka vs 50 s island).
- The racing-line tracer (`GP90Centerline.cs`) still prints debug lines to the Console on each load.
- If a track fails to trace, the menu shows a red message naming it.

## Key files

- `Assets/GP90/GP90Game.cs` — menu, modes, reverse, reload handling, pause-menu quit fix.
- `Assets/GP90/GP90Car.cs` — car controller, drift smoke fix, wheel rig for swapped car bodies.
- `Assets/GP90/GP90Tuning.cs` — handling settings, presets, saving.
- `Assets/GP90/GP90TuningPanel.cs` — in-race car setup panel (Q).
- `Assets/GP90/GP90Tracks.cs` — track and car list (add a scene to Build Settings + one line here; both directions offered automatically).
- `Assets/GP90/GP90TrackData.cs`, `GP90Centerline.cs` — new-track data and racing-line tracer.
- `Assets/GP90/Editor/` — content builder: Unity menu **GP90 > Rebuild Added Tracks And Car**.

## Controls

Steer Left/Right arrows · Accelerate R · Brake E (setup A: brake + drift) · Handbrake W / pad B (setup B) · Pause Space · Car setup Q · Menu Esc

## Next steps

0. Draw the `AI track` curve in the Daytona .blend, rerun the Blender script and **Rebuild Daytona Only**.

1. Try the car setup panel with real keys and mouse; tune the handling defaults.
2. Check the F40 wheels and the new drift smoke by eye.
3. Load COTA in game; fix the racing-line trace if it fails.
4. Review the Suzuka screenshots (and take COTA ones).
5. Test Reverse, Free Run and Hot Lap on both new tracks.
6. Remove the tracer's debug logging.
