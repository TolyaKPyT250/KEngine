# KEngine

KEngine is a work-in-progress 3D engine. The original software rasterizer project is preserved in `KEngine/`. A new editor prototype is added in `KEngine.Editor/`.

## Run the editor

Requirements: Windows/Linux with an OpenGL 3.3-capable graphics driver and .NET 8 SDK.

```bash
dotnet restore KEngine.sln
dotnet run --project KEngine.Editor/KEngine.Editor.csproj
```

## Current editor prototype

- OpenGL 3.3 viewport rendering
- ImGui-based editor panels: Hierarchy, Inspector, Project, Console
- Create Empty, Cube, Sphere placeholder, Camera and Light objects
- Select objects and edit Name / Position / Rotation / Scale
- Save and load JSON scenes (`Assets/Scenes/MainScene.json`)
- Basic Play / Stop state
- Scene orbit with middle mouse button, free-fly camera with right mouse button + WASD/QE, Shift acceleration, F focus and Home reset
- Cursor capture while free-flying in the Scene View
- Attach a C# script to a scene object from the Inspector; scripts implement `IKEngineScript` with `Start` and `Update`
- Separate `KEngine.Player` window for running the saved scene and executing attached scripts
- `Build` publishes a Windows x64 game to `Build/` and copies the current Assets folder

The editor and player are still an early prototype. The player currently renders cube placeholders; asset import, real materials, lighting, physics, audio, input abstraction, robust play-mode isolation and a full game-camera component remain future work.

## Project layout

- `KEngine/` — original KEngine prototype; retained for reference and backwards compatibility.
- `KEngine.Editor/` — OpenGL editor and project tools.
- `KEngine.Player/` — standalone OpenGL scene player and C# script loader.

## Performance and input fixes

- Camera and player movement in the original SFML runtime use frame delta time, so movement speed is stable across different FPS values.
- Decorative object rotation is time-based rather than frame-based.
- The editor submits visible scene mesh instances in one OpenGL instanced draw call instead of one draw call per object.
- The editor reads the mouse wheel delta rather than the accumulated scroll position, preventing repeated zoom on subsequent frames.
- The software rasterizer transforms each mesh vertex once per draw and only parallelizes sufficiently large triangles to avoid per-triangle task overhead.
