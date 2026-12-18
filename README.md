# 90s Arcade Racer

A standalone mod layer for the "90s GP" racing bonus stage of *Takeover 2*, built in Unity **6000.3.16f1**.
It turns the bonus stage into a small arcade racer with a menu, several modes and extra tracks.

> **No game assets are included.** This repository holds only the C# code. The models, textures, audio
> and scene come from the game and are not redistributed here. You need your own copy of the game
> and to extract the 90s GP stage into a Unity project yourself.

## Features

- **Menu** over the intro cameras: Mode, Track, Car, Direction, Start (keyboard, mouse or gamepad).
- **Modes**
  - **Race**: against the clock and AI cars (6 laps on Island Circuit, 3 on added tracks).
  - **Free Run**: no countdown, no lap limit.
  - **Hot Lap**: warm-up lap, then one timed lap on an empty track; best time saved per direction.
  - **Practice**: alone on the track, no timer, every lap timed (last / session / best). Track-checking keys:
    **T** back on the track, **F** mark the spot (screenshot + Blender position in `GP90_track_notes/notes.txt`
    next to the game, or the project folder in the editor), **C** show the collision walls in red.
- **Reverse** direction on every track.
- **Extra tracks** with an automatic racing-line tracer that builds the AI line and lap triggers.
- **Flow**: result screen at the finish, Esc back to the menu, Enter to restart. Quit in the pause menu returns to this menu.
- **Handling** rewritten in C# (replaces the stage's drive/steer/drift state machines), with two brake setups:
  - **A: Drift brake**: one brake button; above drift speed, brake + steer drifts, and brake pressure sets the drift angle.
  - **B: Brake + handbrake**: a normal brake that locks the wheels (and loses steering) if pressed too hard, and a handbrake for drifts.
- **Car setup panel** (Q, pauses the race): switch setup and tune power, top speed, steering, grip, drift and brakes live; saved between sessions.
- **Swapped car bodies** get steering, spinning wheels; broken drift-smoke particles are given a working smoke material.

## Files

| File | Purpose |
|---|---|
| `Assets/GP90/GP90Game.cs` | Menu, modes, reverse, HUD hookup, scene-reload handling |
| `Assets/GP90/GP90Tracks.cs` | Track list: add a scene to Build Settings and one line here |
| `Assets/GP90/GP90TrackData.cs` | Per-track data |
| `Assets/GP90/GP90Centerline.cs` | Racing-line tracer for added tracks |
| `Assets/GP90/Editor/GP90ContentBuilder.cs` | Editor menu **GP90 > Rebuild Added Tracks And Car** (and **Rebuild Daytona Only**): builds track and car prefabs from models |
| `Assets/GP90/Editor/GP90BuildPlayer.cs` | Editor menu **GP90 > Build Windows Player** |
| `Tools/daytona_blender_build.py` | Blender script: turns the Daytona `.blend` into a visual model and collider model for the content builder |
| `Assets/GP90/GP90Car.cs` | Car controller, drift smoke fix, wheel rig for swapped bodies |
| `Assets/GP90/GP90Practice.cs` | Practice mode: lap timing along the racing line, reset, spot marking, wall view |
| `Assets/GP90/GP90Tuning.cs` | Handling settings, presets and saving |
| `Assets/GP90/GP90TuningPanel.cs` | In-race car setup panel (Q) |
| `PROGRESS.md` | Development notes: what is done, what is untested, known quirks |

## Setup

1. Extract the 90s GP bonus stage from your copy of the game into a Unity 6000.3.16f1 project.
2. Copy `Assets/GP90` from this repository into the project's `Assets` folder.
3. Put your track and car models under `Assets/GP90/Models` and run **GP90 > Rebuild Added Tracks And Car**.
4. Open the stage scene and press Play.

## Controls

| Action | Key |
|---|---|
| Steer | Left / Right arrows |
| Accelerate | R |
| Brake (setup A: brake + drift) | E |
| Handbrake (setup B) | W (pad: B) |
| Pause | Space |
| Car setup panel | Q |
| Menu | Esc |

See `PROGRESS.md` for the current state and known issues.
