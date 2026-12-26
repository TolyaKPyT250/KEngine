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
- Select objects and edit Name / Position / Rotation / Scale; Transform values can be typed directly into the X / Y / Z numeric fields
- Save and load JSON scenes (`Assets/Scenes/MainScene.json`)
- Play launches the separate game player; Stop closes it; Build publishes a Windows x64 executable
- Scene orbit with middle mouse button, free-fly camera with right mouse button + WASD/QE, Shift acceleration, F focus and Home reset
- Cursor capture while free-flying in the Scene View
- Attach a C# script to a scene object from the Inspector; scripts implement `IKEngineScript` with `Start` and `Update`
- Separate `KEngine.Player` window for running the saved scene and executing attached scripts
- `Build` publishes a Windows x64 game to `Build/` and copies the current Assets folder

The editor and player are still an early prototype. The player currently renders cube placeholders; asset import, real materials, lighting, physics, audio, input abstraction, robust play-mode isolation and a full game-camera component remain future work.


## C# scripts

1. Select the object in **Hierarchy**.
2. In **Inspector → Script**, press **Add C# Script**.
3. Enter a class name, for example `RotateCube`, and choose **Create and Edit**.
4. The built-in **C# Script Editor** opens with an empty `Start` / `Update` template. Edit the code and press **Save Script**.
5. Press **Play**. The Player compiles attached scripts when the game starts.

Every script implements `IKEngineScript`:

- `Start(context)` runs once when the object is initialized.
- `Update(context)` runs every frame.
- `context.DeltaTime` is the elapsed time in seconds since the previous frame.
- `context.GameObject` is the object this script is attached to.
- `context.Log("message")` writes to the Player output, which the editor forwards to Console.

For example, rotate an object at 90 degrees per second:

```csharp
using KEngine.Player;

public sealed class RotateCube : IKEngineScript
{
    public void Start(GameScriptContext context)
    {
        context.Log("Started");
    }

    public void Update(GameScriptContext context)
    {
        var rotation = context.GameObject.Rotation;
        rotation.Y += 90f * context.DeltaTime;
        context.GameObject.Rotation = rotation;
    }
}
```

The script file is stored in `KEngine.Editor/Assets/Scripts` and its path is saved on the scene object. **Edit Script** opens it in the built-in editor; **Remove Script** detaches it without deleting the source file.

Scripts are regular C# code and run with the same permissions as the game. Only run scripts you wrote or have reviewed.

## Importing 3D models

1. Open **Project → Models → Import OBJ...**.
2. Paste the full path to a Wavefront `.obj` file from your computer.
3. Press **Import and Create Object**. KEngine copies the model into `KEngine.Editor/Assets/Models`, creates a scene object and saves the scene.
4. Select the new object in Hierarchy and adjust Position, Rotation and Scale in Inspector.

The first importer supports OBJ vertex positions and polygon faces (including negative face indices); polygons are triangulated for rendering. OBJ materials, textures, animation, skeletons and other companion files are not imported yet. The model uses the current simple editor/game material color.

The Main Camera is shown in Scene View as a cyan camera body and viewing frustum. Select it in Hierarchy and press **F** to focus it.

## Play and build

- **Play** starts `KEngine.Player` in a separate window using the saved scene.
- The game Player uses the scene object's `Main Camera` position and rotation for Play and published builds; if no camera exists, it uses a fallback view.
- **Stop** closes the game process.
- **Build** in the editor publishes a self-contained Windows x64 player to `Build/` and copies the current `Assets` folder next to it; the target PC does not need a separately installed .NET 8 Runtime, but still needs OpenGL 3.3 support.
- GitHub Actions also publishes a self-contained Windows x64 ZIP artifact named `KEngine-Windows-x64`; it includes the .NET runtime and the project's `Assets` folder. Download it from the successful workflow run's **Artifacts** section. Open `KEngine.Player.exe` to run the game. OpenGL 3.3 support is still required.

## Sample game: NEON CIRCUIT

The repository includes a playable 3D arcade maze built on the KEngine Player runtime.

**Objective:** collect five energy cores, avoid the moving red patrol drone and reach the green exit gate. You have three lives.

**Controls:** WASD or arrow keys to move; hold Shift to sprint; Escape closes the game.

Run it from the repository root:

```powershell
dotnet run --project KEngine.Player -- --scene Games/NeonCircuit/Assets/Scenes/MainScene.json --assets Games/NeonCircuit/Assets
```

Or run `Games/NeonCircuit/Run-NeonCircuit.ps1`.

Build a standalone Windows x64 game:

```powershell
.\Games\NeonCircuit\Build-NeonCircuit.ps1
```

The executable and Assets are written to `Games/NeonCircuit/Build`. GitHub Actions also creates a downloadable `NEON-CIRCUIT-Windows-x64` artifact for successful branch builds.

The sample adds the gameplay API used by scripts: keyboard input, scene lookups by name/tag, simple XZ overlap checks, per-object colors/visibility and window-title updates. The level is built from cube objects; it is intended as a first playable prototype rather than a finished commercial game.

## Sample game port: SHUNT

A first-person exploration prototype ported from the Unity repository `TolyaKPyT250/SHUNT` into KEngine is included in `Games/SHUNT`.

The current vertical slice is based on the opening maintenance-wing area: explore, use a rechargeable flashlight and UV mode, find two fuse cartridges, restore the breaker, read notes and the terminal, save at the station and open the exit. A patrol scanner uses a non-violent line-of-sight detection mechanic; no combat or attack system is included.

**Controls:** WASD + mouse to move/look, Shift to sprint, C to crouch, E to interact, F flashlight, R UV, Q spare battery, Escape pause.

Run:
```powershell
dotnet run --project KEngine.Player -- --scene Games/SHUNT/Assets/Scenes/MainScene.json --assets Games/SHUNT/Assets
```

Or run `Games/SHUNT/Run-SHUNT.ps1`. Build a standalone Windows x64 game with `Games/SHUNT/Build-SHUNT.ps1`.

The port includes selected original static FBX models from the Unity project. It is a first playable segment, not a complete conversion of every Unity scene, prefab, material, animation or timeline. See `Games/SHUNT/README.md` for current scope and limitations.

## Project layout

- `KEngine/` — original KEngine prototype; retained for reference and backwards compatibility.
- `KEngine.Editor/` — OpenGL editor and project tools.
- `KEngine.Player/` — standalone OpenGL scene player and C# script loader.

## Performance and input fixes

- Camera and player movement in the original SFML runtime use frame delta time, so movement speed is stable across different FPS values.
- Decorative object rotation is time-based rather than frame-based.
- The editor currently draws each object separately while the basic renderer is being validated; instancing will be reintroduced after the player pipeline is stable.
- The editor reads the mouse wheel delta rather than the accumulated scroll position, preventing repeated zoom on subsequent frames.
- The software rasterizer transforms each mesh vertex once per draw and only parallelizes sufficiently large triangles to avoid per-triangle task overhead.
