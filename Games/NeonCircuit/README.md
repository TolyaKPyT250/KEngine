# NEON CIRCUIT

A small 3D arcade maze game made with the KEngine Player runtime.

## Objective

Recover all five energy cores, avoid the red patrol drone and reach the green exit gate.

## Controls

- **WASD** or **Arrow keys** — move around the arena.
- **Shift** — sprint.
- **Esc** — close the game.

You have three lives. Touching the patrol drone costs one life and sends you back to the start. The exit only opens after every energy core has been collected.

## Run from the repository

From the repository root:

```powershell
dotnet run --project KEngine.Player -- --scene Games/NeonCircuit/Assets/Scenes/MainScene.json --assets Games/NeonCircuit/Assets
```

Or run `Run-NeonCircuit.ps1` from this folder.

## Build a standalone Windows game

Run:

```powershell
.\Build-NeonCircuit.ps1
```

The self-contained Windows x64 game is written to `Games/NeonCircuit/Build`. Start `KEngine.Player.exe` from that folder. It includes the .NET runtime; a graphics driver with OpenGL 3.3 support is still required.

## Project structure

- `Assets/Scenes/MainScene.json` — level geometry and scene objects.
- `Assets/Scripts/NeonCircuitGame.cs` — gameplay controller written against KEngine's script API.
- `Build-NeonCircuit.ps1` — creates a standalone Windows x64 build.
- `Run-NeonCircuit.ps1` — starts the game from source.
