# GP90s_Demo — progress notes

Last session: 2026-11-16 (ended at the usage limit while adding the new tracks and car).
Unity 6000.3.16f1. Project: `D:\Ripping\GP90s_Demo` (the 90s GP scene split out of the full game, ~3.6 GB).

## Done and tested (script-driven tests, no real driven laps)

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

## Built but NOT tested

- **COTA**: prefab built (100 materials, ported the FBX material-link fix). Never loaded in game; racing-line trace may fail like Suzuka's first attempt did.
- **Ferrari F40**: body prefab built (29 materials). Never shown in game. Look-only swap over the original car; wheels don't spin or steer.
- Reverse, Free Run and Hot Lap on Suzuka and COTA.
- How the new tracks look: Suzuka screenshots were captured but not reviewed.
- Reverse lap counting in general (should work, line trigger is direction-agnostic). AI cornering speeds in reverse may be off.

## Known quirks

- Free Run / Hot Lap lap counter shows "x/99" and stops counting at lap 10 (original lap logic limit).
- New tracks are scaled 1.5x because the car is tuned for the island's wide road (one value per track in `GP90Tracks.cs`).
- Per-lap countdown scales with track length (134 s Suzuka vs 50 s island).
- The racing-line tracer (`GP90Centerline.cs`) still prints debug lines to the Console on each load.
- If a track fails to trace, the menu shows a red message naming it.
- `Bonus9OsGPStandalone.cs` was to be removed (replaced by GP90Game) — check whether it is still in the project.

## Key files

- `Assets/GP90/GP90Game.cs` — menu, modes, reverse, reload handling.
- `Assets/GP90/GP90Tracks.cs` — track list (add a scene to Build Settings + one line here; both directions offered automatically).
- `Assets/GP90/GP90TrackData.cs`, `GP90Centerline.cs` — new-track data and racing-line tracer.
- `Assets/GP90/Editor/` — content builder: Unity menu **GP90 > Rebuild Added Tracks And Car**.

## Controls

Steer Left/Right arrows · Accelerate R · Brake/drift E · Pause Space · Menu Esc

## Next steps

1. Load COTA in game; fix the racing-line trace if it fails.
2. Show the F40 in game and check it.
3. Review the Suzuka screenshots (and take COTA ones).
4. Test Reverse, Free Run and Hot Lap on both new tracks.
5. Remove the tracer's debug logging.
