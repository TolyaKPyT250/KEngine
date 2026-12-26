using System.Reflection;
using StbImageSharp;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;
using NVector4 = System.Numerics.Vector4;
using OVector3 = OpenTK.Mathematics.Vector3;

namespace KEngine.Player;

public sealed class SceneObject
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ParentId { get; set; }
    public string Name { get; set; } = "GameObject";
    public string Type { get; set; } = "Cube";
    public NVector3 Position { get; set; } = NVector3.Zero;
    public NVector3 Rotation { get; set; } = NVector3.Zero;
    public NVector3 Scale { get; set; } = NVector3.One;
    public string ScriptPath { get; set; } = "";
    public string ModelPath { get; set; } = "";
    public string Tag { get; set; } = "";
    public string InteractionType { get; set; } = "";
    public string InteractionPrompt { get; set; } = "";
    public string InteractionText { get; set; } = "";
    public string DataId { get; set; } = "";
    public bool Visible { get; set; } = true;
    public NVector4 Color { get; set; } = new NVector4(0.35f, 0.68f, 0.92f, 1f);
    public bool ColliderEnabled { get; set; } = true;
    public bool BlocksMovement { get; set; } = true;
    public bool IsTrigger { get; set; }
    public NVector3 ColliderSize { get; set; } = NVector3.Zero;
    public NVector3 ColliderCenter { get; set; } = NVector3.Zero;
    public float FieldOfView { get; set; } = 60f;
    public bool LightEnabled { get; set; } = true;
    public float LightRange { get; set; } = 14f;
    public float LightAngle { get; set; } = 65f;
    public float LightIntensity { get; set; } = 1f;
}

public sealed class SceneDocument
{
    public string Name { get; set; } = "Main Scene";
    public List<SceneObject> Objects { get; set; } = new();
}

public enum GameKey
{
    W, A, S, D, Up, Down, Left, Right, Space, Shift, Escape,
    E, F, R, Q, C, Tab, Enter, LeftControl
}

public enum GameMouseButton
{
    Left, Right, Middle
}

public sealed class GameInput
{
    private readonly Func<GameKey, bool> isKeyDown;
    private readonly Func<GameKey, bool> isKeyPressed;
    private readonly Func<NVector2> mouseDelta;
    private readonly Func<GameMouseButton, bool> isMouseButtonDown;

    internal GameInput(
        Func<GameKey, bool> isKeyDown,
        Func<GameKey, bool> isKeyPressed,
        Func<NVector2> mouseDelta,
        Func<GameMouseButton, bool> isMouseButtonDown)
    {
        this.isKeyDown = isKeyDown;
        this.isKeyPressed = isKeyPressed;
        this.mouseDelta = mouseDelta;
        this.isMouseButtonDown = isMouseButtonDown;
    }

    public bool IsKeyDown(GameKey key) => isKeyDown(key);
    public bool IsKeyPressed(GameKey key) => isKeyPressed(key);
    public NVector2 MouseDelta => mouseDelta();
    public bool IsMouseButtonDown(GameMouseButton button) => isMouseButtonDown(button);
}

public sealed class GameHudData
{
    public string Objective { get; set; } = "Explore the facility.";
    public string Status { get; set; } = "";
    public string InteractionPrompt { get; set; } = "";
    public string InventoryText { get; set; } = "";
    public string NoteTitle { get; set; } = "";
    public string NoteText { get; set; } = "";
    public string FlashlightLabel { get; set; } = "OFF";
    public float BatteryPercent { get; set; }
    public bool IsPaused { get; set; }
    public bool NoteOpen { get; set; }
    public bool ShowCrosshair { get; set; } = true;
}

public sealed class GameRaycastHit
{
    public SceneObject Object { get; }
    public float Distance { get; }
    public NVector3 Point { get; }

    internal GameRaycastHit(SceneObject obj, float distance, NVector3 point)
    {
        Object = obj;
        Distance = distance;
        Point = point;
    }
}

public sealed class GameScriptContext
{
    private readonly Action<string> logger;
    private readonly Action<string> setWindowTitle;
    private readonly Action<bool> setCursorCaptured;

    public SceneObject GameObject { get; }
    public IReadOnlyList<SceneObject> Objects { get; }
    public GameInput Input { get; }
    public GameHudData Hud { get; }
    public string PersistentDataPath { get; }
    public float DeltaTime { get; internal set; }
    public float Time { get; internal set; }

    internal GameScriptContext(
        SceneObject gameObject,
        IReadOnlyList<SceneObject> objects,
        GameInput input,
        GameHudData hud,
        string persistentDataPath,
        Action<string> logger,
        Action<string> setWindowTitle,
        Action<bool> setCursorCaptured)
    {
        GameObject = gameObject;
        Objects = objects;
        Input = input;
        Hud = hud;
        PersistentDataPath = persistentDataPath;
        this.logger = logger;
        this.setWindowTitle = setWindowTitle;
        this.setCursorCaptured = setCursorCaptured;
    }

    public SceneObject? FindObject(string name) =>
        Objects.FirstOrDefault(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase));

    public IEnumerable<SceneObject> FindByTag(string tag) =>
        Objects.Where(o => string.Equals(o.Tag, tag, StringComparison.OrdinalIgnoreCase));

    public bool Overlaps(SceneObject a, SceneObject b, float padding = 0f)
    {
        var ac = a.Position + a.ColliderCenter;
        var bc = b.Position + b.ColliderCenter;
        var ah = GetHalfExtents(a) + new NVector3(padding);
        var bh = GetHalfExtents(b);
        return MathF.Abs(ac.X - bc.X) <= ah.X + bh.X &&
               MathF.Abs(ac.Y - bc.Y) <= ah.Y + bh.Y &&
               MathF.Abs(ac.Z - bc.Z) <= ah.Z + bh.Z;
    }

    public bool OverlapsXZ(SceneObject a, SceneObject b, float padding = 0f)
    {
        var ac = a.Position + a.ColliderCenter;
        var bc = b.Position + b.ColliderCenter;
        var ah = GetHalfExtents(a) + new NVector3(padding);
        var bh = GetHalfExtents(b);
        return MathF.Abs(ac.X - bc.X) <= ah.X + bh.X &&
               MathF.Abs(ac.Z - bc.Z) <= ah.Z + bh.Z;
    }

    public GameRaycastHit? Raycast(
        NVector3 origin,
        NVector3 direction,
        float maxDistance,
        SceneObject? ignore = null)
    {
        if (direction.LengthSquared() < 0.000001f || maxDistance <= 0f)
            return null;

        direction = NVector3.Normalize(direction);
        GameRaycastHit? closest = null;

        foreach (var obj in Objects)
        {
            if (ReferenceEquals(obj, ignore) || !obj.Visible || !obj.ColliderEnabled ||
                obj.Type is "Camera" or "Light" or "Empty")
                continue;

            var center = obj.Position + obj.ColliderCenter;
            var half = GetHalfExtents(obj);
            var min = center - half;
            var max = center + half;

            if (RayIntersectsBox(origin, direction, min, max, maxDistance, out float distance) &&
                (closest is null || distance < closest.Distance))
            {
                closest = new GameRaycastHit(obj, distance, origin + direction * distance);
            }
        }

        return closest;
    }

    public NVector3 MoveWithCollisions(SceneObject mover, NVector3 delta)
    {
        NVector3 start = mover.Position;
        NVector3 candidate = start;

        // Resolve each axis separately, allowing the player to slide along walls.
        candidate.X += delta.X;
        if (!Collides(mover, candidate))
            mover.Position = candidate;
        else
            candidate.X = mover.Position.X;

        candidate.Y += delta.Y;
        if (!Collides(mover, candidate))
            mover.Position = candidate;
        else
            candidate.Y = mover.Position.Y;

        candidate.Z += delta.Z;
        if (!Collides(mover, candidate))
            mover.Position = candidate;
        else
            candidate.Z = mover.Position.Z;

        return mover.Position - start;
    }

    public void SetCursorCaptured(bool captured) => setCursorCaptured(captured);
    public void SetWindowTitle(string title) => setWindowTitle(title);
    public void Log(string message) => logger($"[{GameObject.Name}] {message}");

    private bool Collides(SceneObject mover, NVector3 testPosition)
    {
        var old = mover.Position;
        var testCenter = testPosition + mover.ColliderCenter;
        var testHalf = GetHalfExtents(mover);

        foreach (var other in Objects)
        {
            if (ReferenceEquals(other, mover) || !other.Visible || !other.ColliderEnabled ||
                !other.BlocksMovement || other.IsTrigger ||
                other.Type is "Camera" or "Light" or "Empty")
                continue;

            var otherCenter = other.Position + other.ColliderCenter;
            var otherHalf = GetHalfExtents(other);
            if (MathF.Abs(testCenter.X - otherCenter.X) < testHalf.X + otherHalf.X - 0.0001f &&
                MathF.Abs(testCenter.Y - otherCenter.Y) < testHalf.Y + otherHalf.Y - 0.0001f &&
                MathF.Abs(testCenter.Z - otherCenter.Z) < testHalf.Z + otherHalf.Z - 0.0001f)
                return true;
        }

        return false;
    }

    private static NVector3 GetHalfExtents(SceneObject obj)
    {
        var size = obj.ColliderSize.LengthSquared() > 0.000001f
            ? obj.ColliderSize
            : obj.Scale;
        return new NVector3(
            MathF.Max(0.005f, MathF.Abs(size.X) * 0.5f),
            MathF.Max(0.005f, MathF.Abs(size.Y) * 0.5f),
            MathF.Max(0.005f, MathF.Abs(size.Z) * 0.5f));
    }

    private static bool RayIntersectsBox(
        NVector3 origin,
        NVector3 direction,
        NVector3 min,
        NVector3 max,
        float maxDistance,
        out float distance)
    {
        float near = 0f;
        float far = maxDistance;

        for (int axis = 0; axis < 3; axis++)
        {
            float o = axis == 0 ? origin.X : axis == 1 ? origin.Y : origin.Z;
            float d = axis == 0 ? direction.X : axis == 1 ? direction.Y : direction.Z;
            float lo = axis == 0 ? min.X : axis == 1 ? min.Y : min.Z;
            float hi = axis == 0 ? max.X : axis == 1 ? max.Y : max.Z;

            if (MathF.Abs(d) < 0.000001f)
            {
                if (o < lo || o > hi)
                {
                    distance = 0f;
                    return false;
                }
                continue;
            }

            float a = (lo - o) / d;
            float b = (hi - o) / d;
            if (a > b) (a, b) = (b, a);
            near = MathF.Max(near, a);
            far = MathF.Min(far, b);

            if (near > far)
            {
                distance = 0f;
                return false;
            }
        }

        distance = near;
        return far >= 0f && near <= maxDistance;
    }
}

public interface IKEngineScript
{
    void Start(GameScriptContext context);
    void Update(GameScriptContext context);
}

internal sealed class RunningScript
{
    public IKEngineScript Instance { get; }
    public GameScriptContext Context { get; }
    public bool Enabled { get; set; } = true;

    public RunningScript(IKEngineScript instance, GameScriptContext context)
    {
        Instance = instance;
        Context = context;
    }
}

public static class Program
{
    public static void Main(string[] args)
    {
        string? scenePath = ReadArgument(args, "--scene");
        string? assetsPath = ReadArgument(args, "--assets");

        string baseDirectory = AppContext.BaseDirectory;
        string assetsDirectory = assetsPath is not null
            ? Path.GetFullPath(assetsPath)
            : Path.Combine(baseDirectory, "Assets");
        string resolvedScenePath = scenePath is not null
            ? Path.GetFullPath(scenePath)
            : Path.Combine(assetsDirectory, "Scenes", "MainScene.json");

        using var game = new PlayerGameWindow(resolvedScenePath, assetsDirectory);
        game.Run();
    }

    private static string? ReadArgument(string[] args, string name)
    {
        for (int i = 0; i + 1 < args.Length; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        return null;
    }
}

internal sealed class PlayerGameWindow : GameWindow
{
    private sealed record GpuSubmesh(int Vao, int Vbo, int Texture, int VertexCount, NVector4 DiffuseColor);
    private sealed record GpuModel(List<GpuSubmesh> Submeshes);

    private readonly string scenePath;
    private readonly string assetsDirectory;
    private readonly SceneDocument scene = new();
    private readonly List<RunningScript> scripts = new();
    private readonly Dictionary<string, GpuModel> importedModels = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> materialTextureCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> resolvedTexturePaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> failedModelPaths = new(StringComparer.OrdinalIgnoreCase);
    private int shader;
    private int vao;
    private int vbo;
    private int ebo;
    private int modelLocation;
    private int viewLocation;
    private int projectionLocation;
    private int colorLocation;
    private int textureLocation;
    private int useTextureLocation;
    private int lightPositionLocation;
    private int lightDirectionLocation;
    private int lightColorLocation;
    private int lightRangeLocation;
    private int lightInnerCutoffLocation;
    private int lightOuterCutoffLocation;
    private int lightIntensityLocation;
    private int lightEnabledLocation;
    private float elapsedTime;

    public PlayerGameWindow(string scenePath, string assetsDirectory)
        : base(GameWindowSettings.Default, new NativeWindowSettings
        {
            Title = "KEngine Game",
            ClientSize = new Vector2i(1280, 720),
            APIVersion = new Version(3, 3),
            Profile = ContextProfile.Core
        })
    {
        this.scenePath = scenePath;
        this.assetsDirectory = assetsDirectory;
    }

    protected override void OnLoad()
    {
        base.OnLoad();
        GL.Enable(EnableCap.DepthTest);
        GL.ClearColor(0.10f, 0.11f, 0.14f, 1f);
        CreateCube();
        CreateShader();
        hudOverlay = new ImGuiPlayerOverlay(ClientSize.X, ClientSize.Y);
        LoadScene();
        LoadScripts();
        Console.WriteLine($"KEngine Player started. Scene: {scene.Name}; objects: {scene.Objects.Count}");
    }

    protected override void OnUpdateFrame(FrameEventArgs args)
    {
        base.OnUpdateFrame(args);
        float deltaTime = Math.Clamp((float)args.Time, 0f, 0.1f);
        elapsedTime += deltaTime;

        foreach (var script in scripts)
        {
            if (!script.Enabled)
                continue;

            try
            {
                script.Context.DeltaTime = deltaTime;
                script.Context.Time = elapsedTime;
                script.Instance.Update(script.Context);
            }
            catch (Exception ex)
            {
                script.Enabled = false;
                Console.WriteLine($"Script disabled after Update error: {ex.GetBaseException().Message}");
            }
        }

        hudOverlay?.Update(this, deltaTime, hud);
    }

    protected override void OnResize(ResizeEventArgs e)
    {
        base.OnResize(e);
        GL.Viewport(0, 0, e.Width, e.Height);
        hudOverlay?.WindowResized(e.Width, e.Height);
    }

    protected override void OnRenderFrame(FrameEventArgs args)
    {
        base.OnRenderFrame(args);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        GL.Viewport(0, 0, ClientSize.X, ClientSize.Y);
        GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

        // Use the scene's Main Camera transform for both Play and published builds.
        var mainCamera = scene.Objects.FirstOrDefault(o =>
            o.Type == "Camera" &&
            string.Equals(o.Name, "Main Camera", StringComparison.OrdinalIgnoreCase))
            ?? scene.Objects.FirstOrDefault(o => o.Type == "Camera");

        OVector3 eye;
        OVector3 forward;
        OVector3 up;
        if (mainCamera is not null)
        {
            eye = new OVector3(
                mainCamera.Position.X,
                mainCamera.Position.Y,
                mainCamera.Position.Z);

            // Match the editor's object transform convention: X, then Y, then Z Euler rotation.
            var cameraRotation =
                Matrix4.CreateRotationX(MathHelper.DegreesToRadians(mainCamera.Rotation.X)) *
                Matrix4.CreateRotationY(MathHelper.DegreesToRadians(mainCamera.Rotation.Y)) *
                Matrix4.CreateRotationZ(MathHelper.DegreesToRadians(mainCamera.Rotation.Z));

            // The camera looks along its local -Z axis; local +Y is its up direction.
            forward = new OVector3(
                -cameraRotation.M31,
                -cameraRotation.M32,
                -cameraRotation.M33);
            up = new OVector3(
                cameraRotation.M21,
                cameraRotation.M22,
                cameraRotation.M23);

            if (forward.LengthSquared < 0.000001f)
                forward = new OVector3(0f, 0f, -1f);
            else
                forward = OVector3.Normalize(forward);

            if (up.LengthSquared < 0.000001f)
                up = OVector3.UnitY;
            else
                up = OVector3.Normalize(up);

            Console.WriteLine(
                $"Using {mainCamera.Name}: position={mainCamera.Position}, rotation={mainCamera.Rotation}");
        }
        else
        {
            // Fallback only for scenes that do not contain a Camera object.
            eye = new OVector3(4.5f, 3.2f, 6f);
            forward = OVector3.Normalize(-eye);
            up = OVector3.UnitY;
            Console.WriteLine("No Camera object found; using the default fallback camera.");
        }

        var view = Matrix4.LookAt(eye, eye + forward, up);
        float fieldOfView = mainCamera is not null && mainCamera.FieldOfView is >= 20f and <= 120f
            ? mainCamera.FieldOfView
            : 60f;
        var projection = Matrix4.CreatePerspectiveFieldOfView(
            MathHelper.DegreesToRadians(fieldOfView),
            Math.Max(1f, (float)ClientSize.X / ClientSize.Y),
            0.1f,
            500f);

        GL.UseProgram(shader);
        GL.UniformMatrix4(viewLocation, true, ref view);
        GL.UniformMatrix4(projectionLocation, true, ref projection);

        var flashlight = scene.Objects.FirstOrDefault(o => o.Type == "Light" && o.Visible && o.LightEnabled);
        if (flashlight is not null)
        {
            var lightRotation =
                Matrix4.CreateRotationX(MathHelper.DegreesToRadians(flashlight.Rotation.X)) *
                Matrix4.CreateRotationY(MathHelper.DegreesToRadians(flashlight.Rotation.Y)) *
                Matrix4.CreateRotationZ(MathHelper.DegreesToRadians(flashlight.Rotation.Z));
            var lightDirection = new OVector3(-lightRotation.M31, -lightRotation.M32, -lightRotation.M33);
            if (lightDirection.LengthSquared < 0.000001f)
                lightDirection = new OVector3(0f, 0f, -1f);
            else
                lightDirection = OVector3.Normalize(lightDirection);

            GL.Uniform3(lightPositionLocation, flashlight.Position.X, flashlight.Position.Y, flashlight.Position.Z);
            GL.Uniform3(lightDirectionLocation, lightDirection.X, lightDirection.Y, lightDirection.Z);
            GL.Uniform3(lightColorLocation, flashlight.Color.X, flashlight.Color.Y, flashlight.Color.Z);
            GL.Uniform1(lightRangeLocation, Math.Max(0.5f, flashlight.LightRange));
            float outerAngle = Math.Clamp(flashlight.LightAngle, 5f, 85f);
            GL.Uniform1(lightInnerCutoffLocation, MathF.Cos(MathHelper.DegreesToRadians(outerAngle * 0.75f)));
            GL.Uniform1(lightOuterCutoffLocation, MathF.Cos(MathHelper.DegreesToRadians(outerAngle)));
            GL.Uniform1(lightIntensityLocation, Math.Max(0f, flashlight.LightIntensity));
            GL.Uniform1(lightEnabledLocation, 1);
        }
        else
        {
            GL.Uniform1(lightEnabledLocation, 0);
        }

        foreach (var obj in scene.Objects)
        {
            if (!obj.Visible || obj.Type is "Camera" or "Light" or "Empty")
                continue;

            var model =
                Matrix4.CreateScale(obj.Scale.X, obj.Scale.Y, obj.Scale.Z) *
                Matrix4.CreateRotationX(MathHelper.DegreesToRadians(obj.Rotation.X)) *
                Matrix4.CreateRotationY(MathHelper.DegreesToRadians(obj.Rotation.Y)) *
                Matrix4.CreateRotationZ(MathHelper.DegreesToRadians(obj.Rotation.Z)) *
                Matrix4.CreateTranslation(obj.Position.X, obj.Position.Y, obj.Position.Z) *
                GetParentWorldTransform(obj);

            GL.UniformMatrix4(modelLocation, true, ref model);
            GL.Uniform4(colorLocation, obj.Color.X, obj.Color.Y, obj.Color.Z, obj.Color.W);

            if (!string.IsNullOrWhiteSpace(obj.ModelPath))
            {
                try
                {
                    var imported = GetImportedGpuModel(obj.ModelPath);
                    foreach (var submesh in imported.Submeshes)
                    {
                        GL.Uniform4(colorLocation,
                            obj.Color.X * submesh.DiffuseColor.X,
                            obj.Color.Y * submesh.DiffuseColor.Y,
                            obj.Color.Z * submesh.DiffuseColor.Z,
                            obj.Color.W * submesh.DiffuseColor.W);
                        bool hasTexture = submesh.Texture != 0;
                        GL.Uniform1(useTextureLocation, hasTexture ? 1 : 0);
                        if (hasTexture)
                        {
                            GL.ActiveTexture(TextureUnit.Texture0);
                            GL.BindTexture(TextureTarget.Texture2D, submesh.Texture);
                        }
                        GL.BindVertexArray(submesh.Vao);
                        GL.DrawArrays(PrimitiveType.Triangles, 0, submesh.VertexCount);
                    }
                    GL.BindTexture(TextureTarget.Texture2D, 0);
                }
                catch (Exception ex)
                {
                    if (failedModelPaths.Add(obj.ModelPath))
                        Console.WriteLine($"Model fallback ({obj.ModelPath}): {ex.GetBaseException().Message}");
                    GL.Uniform4(colorLocation, obj.Color.X, obj.Color.Y, obj.Color.Z, obj.Color.W);
                    GL.BindVertexArray(vao);
                    GL.DrawElements(PrimitiveType.Triangles, 36, DrawElementsType.UnsignedInt, IntPtr.Zero);
                }
                GL.Uniform1(useTextureLocation, 0);
            }
            else
            {
                GL.Uniform1(useTextureLocation, 0);
                GL.BindVertexArray(vao);
                GL.DrawElements(PrimitiveType.Triangles, 36, DrawElementsType.UnsignedInt, IntPtr.Zero);
            }
        }

        GL.BindVertexArray(0);
        hudOverlay?.Render();
        SwapBuffers();
    }

    protected override void OnUnload()
    {
        hudOverlay?.Dispose();
        if (cursorCaptured)
            SetCursorCaptured(false);
        foreach (var model in importedModels.Values)
            foreach (var submesh in model.Submeshes)
            {
                GL.DeleteVertexArray(submesh.Vao);
                GL.DeleteBuffer(submesh.Vbo);
            }
        importedModels.Clear();
        foreach (var texture in materialTextureCache.Values)
            GL.DeleteTexture(texture);
        materialTextureCache.Clear();
        base.OnUnload();
    }


    private void LoadScene()
    {
        if (!File.Exists(scenePath))
        {
            Console.WriteLine($"Scene file not found: {scenePath}");
            scene.Objects.Add(new SceneObject { Name = "Cube", Type = "Cube" });
            return;
        }

        try
        {
            var loaded = JsonSerializer.Deserialize<SceneDocument>(
                File.ReadAllText(scenePath),
                new JsonSerializerOptions { IncludeFields = true });

            if (loaded is not null)
            {
                scene.Name = loaded.Name;
                scene.Objects = loaded.Objects ?? new List<SceneObject>();
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Scene load failed: {ex.GetBaseException().Message}");
            throw;
        }
    }

    private bool cursorCaptured;
    private readonly GameHudData hud = new();
    private ImGuiPlayerOverlay? hudOverlay;

    private bool IsGameKeyDown(GameKey key) => MapKey(key) is { } mapped && KeyboardState.IsKeyDown(mapped);
    private bool IsGameKeyPressed(GameKey key) => MapKey(key) is { } mapped && KeyboardState.IsKeyPressed(mapped);
    private static Keys? MapKey(GameKey key) => key switch
    {
        GameKey.W => Keys.W, GameKey.A => Keys.A, GameKey.S => Keys.S, GameKey.D => Keys.D,
        GameKey.Up => Keys.Up, GameKey.Down => Keys.Down, GameKey.Left => Keys.Left, GameKey.Right => Keys.Right,
        GameKey.Space => Keys.Space, GameKey.Shift => Keys.LeftShift, GameKey.Escape => Keys.Escape,
        GameKey.E => Keys.E, GameKey.F => Keys.F, GameKey.R => Keys.R, GameKey.Q => Keys.Q,
        GameKey.C => Keys.C, GameKey.Tab => Keys.Tab, GameKey.Enter => Keys.Enter, GameKey.LeftControl => Keys.LeftControl,
        _ => null
    };

    private NVector2 GetMouseDelta() => cursorCaptured
        ? new NVector2(MouseState.Delta.X, MouseState.Delta.Y)
        : NVector2.Zero;

    private bool IsMouseButtonDown(GameMouseButton button) => button switch
    {
        GameMouseButton.Left => MouseState.IsButtonDown(OpenTK.Windowing.GraphicsLibraryFramework.MouseButton.Left),
        GameMouseButton.Right => MouseState.IsButtonDown(OpenTK.Windowing.GraphicsLibraryFramework.MouseButton.Right),
        GameMouseButton.Middle => MouseState.IsButtonDown(OpenTK.Windowing.GraphicsLibraryFramework.MouseButton.Middle),
        _ => false
    };

    private void SetCursorCaptured(bool captured)
    {
        cursorCaptured = captured;
        CursorState = captured
            ? OpenTK.Windowing.Common.CursorState.Grabbed
            : OpenTK.Windowing.Common.CursorState.Normal;
    }

    private void LoadScripts()
    {
        foreach (var obj in scene.Objects)
        {
            if (string.IsNullOrWhiteSpace(obj.ScriptPath))
                continue;

            string fullPath = Path.GetFullPath(Path.Combine(assetsDirectory, obj.ScriptPath));
            if (!fullPath.StartsWith(Path.GetFullPath(assetsDirectory) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine($"Script path is outside Assets and was skipped: {obj.ScriptPath}");
                continue;
            }

            if (!File.Exists(fullPath))
            {
                Console.WriteLine($"Script not found for {obj.Name}: {fullPath}");
                continue;
            }

            try
            {
                var script = CompileScript(fullPath);
                var scriptType = script.GetTypes().FirstOrDefault(t =>
                    !t.IsAbstract && typeof(IKEngineScript).IsAssignableFrom(t));

                if (scriptType is null)
                    throw new InvalidOperationException("No public class implementing IKEngineScript was found.");

                if (Activator.CreateInstance(scriptType) is not IKEngineScript instance)
                    throw new InvalidOperationException("Script must have a public parameterless constructor.");

                var context = new GameScriptContext(
                    obj,
                    scene.Objects,
                    new GameInput(IsGameKeyDown, IsGameKeyPressed, GetMouseDelta, IsMouseButtonDown),
                    hud,
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KEngine", "SHUNT"),
                    message => Console.WriteLine(message),
                    title => Title = title,
                    SetCursorCaptured);
                instance.Start(context);
                scripts.Add(new RunningScript(instance, context));
                Console.WriteLine($"Attached script {scriptType.Name} to {obj.Name}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Script compile/load failed ({obj.Name}): {ex.GetBaseException().Message}");
            }
        }
    }

    private GpuModel GetImportedGpuModel(string relativePath)
    {
        string fullPath = Path.GetFullPath(Path.Combine(assetsDirectory, relativePath));
        string assetsRoot = Path.GetFullPath(assetsDirectory) + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(assetsRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Model path is outside the Assets folder.");

        if (importedModels.TryGetValue(fullPath, out var cached))
            return cached;

        var meshes = GameModelImporter.LoadRenderMeshes(fullPath);
        var submeshes = new List<GpuSubmesh>();
        foreach (var mesh in meshes)
        {
            int meshVao = GL.GenVertexArray();
            int meshVbo = GL.GenBuffer();
            GL.BindVertexArray(meshVao);
            GL.BindBuffer(BufferTarget.ArrayBuffer, meshVbo);
            GL.BufferData(BufferTarget.ArrayBuffer, mesh.Vertices.Length * sizeof(float), mesh.Vertices, BufferUsageHint.StaticDraw);
            const int stride = 8 * sizeof(float);
            GL.EnableVertexAttribArray(0);
            GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, 0);
            GL.EnableVertexAttribArray(1);
            GL.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, stride, 3 * sizeof(float));
            GL.EnableVertexAttribArray(2);
            GL.VertexAttribPointer(2, 3, VertexAttribPointerType.Float, false, stride, 5 * sizeof(float));
            GL.BindVertexArray(0);
            GL.BindBuffer(BufferTarget.ArrayBuffer, 0);

            int texture = LoadMaterialTexture(mesh.DiffuseTexturePath, fullPath);
            submeshes.Add(new GpuSubmesh(meshVao, meshVbo, texture, mesh.Vertices.Length / 8, mesh.DiffuseColor));
        }

        var loaded = new GpuModel(submeshes);
        importedModels.Add(fullPath, loaded);
        Console.WriteLine($"Loaded model {Path.GetFileName(fullPath)} ({submeshes.Sum(m => m.VertexCount) / 3} triangles, {submeshes.Count} material parts).");
        return loaded;
    }

    private string? ResolveMaterialTexture(string? reference, string modelPath)
    {
        if (string.IsNullOrWhiteSpace(reference) || reference.StartsWith("*", StringComparison.Ordinal))
            return null;
        string cleaned = reference.Replace('\\', '/');
        string candidate = Path.IsPathRooted(cleaned)
            ? cleaned
            : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(modelPath)!, cleaned));
        if (File.Exists(candidate)) return candidate;

        string fileName = Path.GetFileName(cleaned);
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        if (resolvedTexturePaths.TryGetValue(fileName, out var cached)) return cached;
        try
        {
            string? found = Directory.EnumerateFiles(assetsDirectory, fileName, SearchOption.AllDirectories).FirstOrDefault();
            resolvedTexturePaths[fileName] = found;
            return found;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Texture search failed ({fileName}): {ex.GetBaseException().Message}");
            resolvedTexturePaths[fileName] = null;
            return null;
        }
    }

    private int LoadMaterialTexture(string? reference, string modelPath)
    {
        string? path = ResolveMaterialTexture(reference, modelPath);
        if (path is null) return 0;
        if (materialTextureCache.TryGetValue(path, out int existing)) return existing;

        try
        {
            using var stream = File.OpenRead(path);
            var image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
            byte[] pixels = image.Data;
            int rowBytes = image.Width * 4;
            var flipped = new byte[pixels.Length];
            for (int y = 0; y < image.Height; y++)
                System.Buffer.BlockCopy(pixels, y * rowBytes, flipped, (image.Height - 1 - y) * rowBytes, rowBytes);

            int texture = GL.GenTexture();
            GL.BindTexture(TextureTarget.Texture2D, texture);
            GL.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
            GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, image.Width, image.Height, 0,
                PixelFormat.Rgba, PixelType.UnsignedByte, flipped);
            GL.GenerateMipmap(GenerateMipmapTarget.Texture2D);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
            GL.BindTexture(TextureTarget.Texture2D, 0);
            materialTextureCache[path] = texture;
            Console.WriteLine("Loaded material texture: " + Path.GetFileName(path));
            return texture;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Texture load failed ({Path.GetFileName(path)}): {ex.GetBaseException().Message}");
            return 0;
        }
    }

    private static Assembly CompileScript(string sourcePath)
    {
        string source = File.ReadAllText(sourcePath);
        var syntaxTree = CSharpSyntaxTree.ParseText(
            source,
            new CSharpParseOptions(LanguageVersion.Latest),
            sourcePath);

        string? trustedAssemblies = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string;
        if (string.IsNullOrWhiteSpace(trustedAssemblies))
            throw new InvalidOperationException("The .NET runtime did not provide trusted platform assemblies.");

        var references = trustedAssemblies
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(IKEngineScript).Assembly.Location)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path => MetadataReference.CreateFromFile(path));

        var compilation = CSharpCompilation.Create(
            "KEngineUserScript_" + Guid.NewGuid().ToString("N"),
            new[] { syntaxTree },
            references,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: OptimizationLevel.Debug));

        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        if (!result.Success)
        {
            var messages = string.Join(Environment.NewLine,
                result.Diagnostics
                    .Where(d => d.Severity == DiagnosticSeverity.Error)
                    .Select(d => d.ToString()));
            throw new InvalidOperationException(messages);
        }

        return Assembly.Load(stream.ToArray());
    }

    private void CreateCube()
    {
        float[] vertices =
        {
            -0.5f,-0.5f,-0.5f,  0.5f,-0.5f,-0.5f,  0.5f,0.5f,-0.5f, -0.5f,0.5f,-0.5f,
            -0.5f,-0.5f, 0.5f,  0.5f,-0.5f, 0.5f,  0.5f,0.5f, 0.5f, -0.5f,0.5f, 0.5f
        };
        uint[] indices =
        {
            0,1,2, 2,3,0, 4,6,5, 6,4,7,
            0,4,5, 5,1,0, 3,2,6, 6,7,3,
            1,5,6, 6,2,1, 0,3,7, 7,4,0
        };

        vao = GL.GenVertexArray();
        vbo = GL.GenBuffer();
        ebo = GL.GenBuffer();

        GL.BindVertexArray(vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
        GL.BufferData(BufferTarget.ArrayBuffer, vertices.Length * sizeof(float), vertices, BufferUsageHint.StaticDraw);
        GL.BindBuffer(BufferTarget.ElementArrayBuffer, ebo);
        GL.BufferData(BufferTarget.ElementArrayBuffer, indices.Length * sizeof(uint), indices, BufferUsageHint.StaticDraw);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 3 * sizeof(float), 0);
        GL.BindVertexArray(0);
    }

    private Matrix4 GetParentWorldTransform(SceneObject obj, HashSet<Guid>? resolving = null)
    {
        if (obj.ParentId is not Guid parentId) return Matrix4.Identity;
        resolving ??= new HashSet<Guid>();
        if (!resolving.Add(obj.Id)) return Matrix4.Identity;
        var parent = scene.Objects.FirstOrDefault(o => o.Id == parentId);
        if (parent is null) return Matrix4.Identity;

        var local =
            Matrix4.CreateScale(parent.Scale.X, parent.Scale.Y, parent.Scale.Z) *
            Matrix4.CreateRotationX(MathHelper.DegreesToRadians(parent.Rotation.X)) *
            Matrix4.CreateRotationY(MathHelper.DegreesToRadians(parent.Rotation.Y)) *
            Matrix4.CreateRotationZ(MathHelper.DegreesToRadians(parent.Rotation.Z)) *
            Matrix4.CreateTranslation(parent.Position.X, parent.Position.Y, parent.Position.Z);
        if (parent.ParentId is not null)
            local *= GetParentWorldTransform(parent, resolving);
        resolving.Remove(obj.Id);
        return local;
    }

    private void CreateShader()
    {
        const string vs = "#version 330 core\n" +
            "layout(location=0) in vec3 aPos; layout(location=1) in vec2 aUv; " +
            "uniform mat4 model; uniform mat4 view; uniform mat4 projection; out vec3 vWorldPos; out vec2 vUv; " +
            "void main(){ vec4 worldPos = vec4(aPos, 1.0) * model; vWorldPos = worldPos.xyz; vUv=aUv; gl_Position = worldPos * view * projection; }";
        const string fs = "#version 330 core\n" +
            "in vec3 vWorldPos; in vec2 vUv; uniform vec4 objectColor; uniform sampler2D diffuseTexture; uniform int useTexture; " +
            "uniform vec3 lightPosition; uniform vec3 lightDirection; uniform vec3 lightColor; " +
            "uniform float lightRange; uniform float lightInnerCutoff; uniform float lightOuterCutoff; " +
            "uniform float lightIntensity; uniform int lightEnabled; out vec4 FragColor; " +
            "void main(){ vec4 texel=useTexture==1 ? texture(diffuseTexture,vUv) : vec4(1.0); " +
            "vec3 base=objectColor.rgb*texel.rgb; vec3 result=base*0.10; " +
            "if(lightEnabled==1){ vec3 toLight=lightPosition-vWorldPos; float distanceToLight=length(toLight); " +
            "vec3 L=normalize(toLight); vec3 N=normalize(cross(dFdx(vWorldPos),dFdy(vWorldPos))); " +
            "float theta=dot(normalize(lightDirection),-L); float cone=smoothstep(lightOuterCutoff,lightInnerCutoff,theta); " +
            "float attenuation=clamp(1.0-distanceToLight/lightRange,0.0,1.0); " +
            "float diffuse=max(abs(dot(N,L)),0.08); result+=base*lightColor*lightIntensity*cone*attenuation*attenuation*diffuse; } " +
            "FragColor=vec4(result,objectColor.a*texel.a); }";

        int vertex = GL.CreateShader(ShaderType.VertexShader);
        GL.ShaderSource(vertex, vs);
        GL.CompileShader(vertex);
        CheckShader(vertex);

        int fragment = GL.CreateShader(ShaderType.FragmentShader);
        GL.ShaderSource(fragment, fs);
        GL.CompileShader(fragment);
        CheckShader(fragment);

        shader = GL.CreateProgram();
        GL.AttachShader(shader, vertex);
        GL.AttachShader(shader, fragment);
        GL.LinkProgram(shader);
        GL.GetProgram(shader, GetProgramParameterName.LinkStatus, out int linked);
        if (linked == 0)
            throw new InvalidOperationException("Game shader link failed: " + GL.GetProgramInfoLog(shader));

        GL.DeleteShader(vertex);
        GL.DeleteShader(fragment);
        modelLocation = GL.GetUniformLocation(shader, "model");
        viewLocation = GL.GetUniformLocation(shader, "view");
        projectionLocation = GL.GetUniformLocation(shader, "projection");
        colorLocation = GL.GetUniformLocation(shader, "objectColor");
        textureLocation = GL.GetUniformLocation(shader, "diffuseTexture");
        useTextureLocation = GL.GetUniformLocation(shader, "useTexture");
        GL.UseProgram(shader);
        GL.Uniform1(textureLocation, 0);
        lightPositionLocation = GL.GetUniformLocation(shader, "lightPosition");
        lightDirectionLocation = GL.GetUniformLocation(shader, "lightDirection");
        lightColorLocation = GL.GetUniformLocation(shader, "lightColor");
        lightRangeLocation = GL.GetUniformLocation(shader, "lightRange");
        lightInnerCutoffLocation = GL.GetUniformLocation(shader, "lightInnerCutoff");
        lightOuterCutoffLocation = GL.GetUniformLocation(shader, "lightOuterCutoff");
        lightIntensityLocation = GL.GetUniformLocation(shader, "lightIntensity");
        lightEnabledLocation = GL.GetUniformLocation(shader, "lightEnabled");
    }

    private static void CheckShader(int shaderId)
    {
        GL.GetShader(shaderId, ShaderParameter.CompileStatus, out int ok);
        if (ok == 0)
            throw new InvalidOperationException("Game shader compile failed: " + GL.GetShaderInfoLog(shaderId));
    }
}
