# SHUNT — KEngine port

A first playable port of the Unity project `TolyaKPyT250/SHUNT` to the KEngine Player runtime.

This is a new KEngine implementation of the first maintenance-wing exploration segment. The original Unity repository and its scenes are not modified.

## Current playable objective

Explore the maintenance wing, find two fuse cartridges, restore the local breaker, then open the emergency access gate.

The port preserves the exploration loop and several distinctive SHUNT systems:
- first-person mouse look and WASD movement with wall collisions;
- flashlight with normal and UV modes;
- flashlight battery drain and spare-battery pickups;
- E-key interaction with fuses, the terminal, notes, save station, breaker and exit;
- hidden UV maintenance marking;
- saved player position, flashlight charge, collected items and breaker state;
- a security scanner that patrols and detects movement in its field of view. It is an avoidance / line-of-sight mechanic; this port does not implement combat or attacks.

## Controls

| Key | Action |
| --- | --- |
| WASD | Walk |
| Mouse | Look around |
| Left Shift | Sprint |
| C | Crouch |
| E | Interact / close a document |
| F | Flashlight on / off |
| R | Switch normal / UV mode |
| Q | Use a spare battery |
| Escape | Pause / resume |

## Run from the repository

From the repository root:

```powershell
dotnet run --project KEngine.Player -- --scene Games/SHUNT/Assets/Scenes/MainScene.json --assets Games/SHUNT/Assets
```

Or run `Games/SHUNT/Run-SHUNT.ps1`.

## Build a standalone Windows x64 game

Run:

```powershell
.\Games\SHUNT\Build-SHUNT.ps1
```

The self-contained build is written to `Games/SHUNT/Build`. Start `KEngine.Player.exe` from that folder. The executable includes the .NET runtime; a graphics driver with OpenGL 3.3 support is still required.

GitHub Actions also publishes an artifact named `SHUNT-KEngine-Windows-x64` after a successful Windows build.

## Original assets

Selected static FBX models were copied from the Unity project's `Assets/Resources/Models` folder into `Assets/Models`. Assimp is used to import FBX and OBJ triangle geometry. The Assimp / AssimpNet licence notices are included at the repository's `ThirdPartyLicenses/StirlingLabs.Assimp.Net-LICENSE.txt`.

## Port status and known limitations

This is a playable vertical slice, not a complete conversion of every Unity scene and prefab:
- The first maintenance-wing layout is reconstructed from the original `SampleScene` start area and its object types; Unity prefab instances and full hierarchy are not imported automatically.
- The FBX pipeline imports static mesh geometry. Unity materials, external textures, skinned meshes, animation clips and complex prefab component graphs are not preserved yet.
- Cinemachine, NavMeshAgent, Unity Timeline, TextMeshPro UI and Unity's original save framework are replaced with KEngine-native code for this first segment.
- Audio playback and the remaining rooms / elevators / puzzle chains still need to be ported.

The game is designed to be expanded incrementally while the underlying KEngine runtime gains the missing features.
