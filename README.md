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
- **Reverse** direction on every track.
- **Extra tracks** with an automatic racing-line tracer that builds the AI line and lap triggers.
- **Flow**: result screen at the finish, Esc back to the menu, Enter to restart.

## Files

| File | Purpose |
|---|---|
| `Assets/GP90/GP90Game.cs` | Menu, modes, reverse, HUD hookup, scene-reload handling |
| `Assets/GP90/GP90Tracks.cs` | Track list: add a scene to Build Settings and one line here |
| `Assets/GP90/GP90TrackData.cs` | Per-track data |
| `Assets/GP90/GP90Centerline.cs` | Racing-line tracer for added tracks |
| `Assets/GP90/Editor/GP90ContentBuilder.cs` | Editor menu **GP90 > Rebuild Added Tracks And Car**: builds track and car prefabs from models |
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
| Brake / drift | E |
| Pause | Space |
| Menu | Esc |

See `PROGRESS.md` for the current state and known issues.
