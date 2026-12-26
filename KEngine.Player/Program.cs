using System.Reflection;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;
using NVector3 = System.Numerics.Vector3;
using NVector4 = System.Numerics.Vector4;
using OVector3 = OpenTK.Mathematics.Vector3;

namespace KEngine.Player;

public sealed class SceneObject
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "GameObject";
    public string Type { get; set; } = "Cube";
    public NVector3 Position { get; set; } = NVector3.Zero;
    public NVector3 Rotation { get; set; } = NVector3.Zero;
    public NVector3 Scale { get; set; } = NVector3.One;
    public string ScriptPath { get; set; } = "";
    public string ModelPath { get; set; } = "";
    public string Tag { get; set; } = "";
    public bool Visible { get; set; } = true;
    public NVector4 Color { get; set; } = new NVector4(0.35f, 0.68f, 0.92f, 1f);
}

public sealed class SceneDocument
{
    public string Name { get; set; } = "Main Scene";
    public List<SceneObject> Objects { get; set; } = new();
}

public enum GameKey
{
    W, A, S, D, Up, Down, Left, Right, Space, Shift, Escape
}

public sealed class GameInput
{
    private readonly Func<GameKey, bool> isKeyDown;
    internal GameInput(Func<GameKey, bool> isKeyDown) => this.isKeyDown = isKeyDown;
    public bool IsKeyDown(GameKey key) => isKeyDown(key);
}

public sealed class GameScriptContext
{
    private readonly Action<string> logger;
    private readonly Action<string> setWindowTitle;

    public SceneObject GameObject { get; }
    public IReadOnlyList<SceneObject> Objects { get; }
    public GameInput Input { get; }
    public float DeltaTime { get; internal set; }
    public float Time { get; internal set; }

    internal GameScriptContext(
        SceneObject gameObject,
        IReadOnlyList<SceneObject> objects,
        GameInput input,
        Action<string> logger,
        Action<string> setWindowTitle)
    {
        GameObject = gameObject;
        Objects = objects;
        Input = input;
        this.logger = logger;
        this.setWindowTitle = setWindowTitle;
    }

    public SceneObject? FindObject(string name) =>
        Objects.FirstOrDefault(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase));

    public IEnumerable<SceneObject> FindByTag(string tag) =>
        Objects.Where(o => string.Equals(o.Tag, tag, StringComparison.OrdinalIgnoreCase));

    public bool OverlapsXZ(SceneObject a, SceneObject b, float padding = 0f)
    {
        float halfAx = MathF.Abs(a.Scale.X) * 0.5f + padding;
        float halfAz = MathF.Abs(a.Scale.Z) * 0.5f + padding;
        float halfBx = MathF.Abs(b.Scale.X) * 0.5f;
        float halfBz = MathF.Abs(b.Scale.Z) * 0.5f;

        return MathF.Abs(a.Position.X - b.Position.X) <= halfAx + halfBx &&
               MathF.Abs(a.Position.Z - b.Position.Z) <= halfAz + halfBz;
    }

    public void SetWindowTitle(string title) => setWindowTitle(title);
    public void Log(string message) => logger($"[{GameObject.Name}] {message}");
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
    private sealed record GpuModel(int Vao, int Vbo, int VertexCount);

    private readonly string scenePath;
    private readonly string assetsDirectory;
    private readonly SceneDocument scene = new();
    private readonly List<RunningScript> scripts = new();
    private readonly Dictionary<string, GpuModel> importedModels = new(StringComparer.OrdinalIgnoreCase);
    private int shader;
    private int vao;
    private int vbo;
    private int ebo;
    private int modelLocation;
    private int viewLocation;
    private int projectionLocation;
    private int colorLocation;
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
        LoadScene();
        LoadScripts();
        Console.WriteLine($"KEngine Player started. Scene: {scene.Name}; objects: {scene.Objects.Count}");
    }

    protected override void OnUpdateFrame(FrameEventArgs args)
    {
        base.OnUpdateFrame(args);
        if (KeyboardState.IsKeyPressed(Keys.Escape))
            Close();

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
        var projection = Matrix4.CreatePerspectiveFieldOfView(
            MathHelper.DegreesToRadians(60f),
            Math.Max(1f, (float)ClientSize.X / ClientSize.Y),
            0.1f,
            500f);

        GL.UseProgram(shader);
        GL.UniformMatrix4(viewLocation, true, ref view);
        GL.UniformMatrix4(projectionLocation, true, ref projection);

        foreach (var obj in scene.Objects)
        {
            if (!obj.Visible || obj.Type is "Camera" or "Light" or "Empty")
                continue;

            var model =
                Matrix4.CreateScale(obj.Scale.X, obj.Scale.Y, obj.Scale.Z) *
                Matrix4.CreateRotationX(MathHelper.DegreesToRadians(obj.Rotation.X)) *
                Matrix4.CreateRotationY(MathHelper.DegreesToRadians(obj.Rotation.Y)) *
                Matrix4.CreateRotationZ(MathHelper.DegreesToRadians(obj.Rotation.Z)) *
                Matrix4.CreateTranslation(obj.Position.X, obj.Position.Y, obj.Position.Z);

            GL.UniformMatrix4(modelLocation, true, ref model);
            GL.Uniform4(colorLocation, obj.Color.X, obj.Color.Y, obj.Color.Z, obj.Color.W);

            if (!string.IsNullOrWhiteSpace(obj.ModelPath))
            {
                var imported = GetImportedGpuModel(obj.ModelPath);
                GL.BindVertexArray(imported.Vao);
                GL.DrawArrays(PrimitiveType.Triangles, 0, imported.VertexCount);
            }
            else
            {
                GL.BindVertexArray(vao);
                GL.DrawElements(PrimitiveType.Triangles, 36, DrawElementsType.UnsignedInt, IntPtr.Zero);
            }
        }

        GL.BindVertexArray(0);
        SwapBuffers();
    }

    protected override void OnUnload()
    {
        foreach (var model in importedModels.Values)
        {
            GL.DeleteVertexArray(model.Vao);
            GL.DeleteBuffer(model.Vbo);
        }
        importedModels.Clear();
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

    private bool IsGameKeyDown(GameKey key) => key switch
    {
        GameKey.W => KeyboardState.IsKeyDown(Keys.W),
        GameKey.A => KeyboardState.IsKeyDown(Keys.A),
        GameKey.S => KeyboardState.IsKeyDown(Keys.S),
        GameKey.D => KeyboardState.IsKeyDown(Keys.D),
        GameKey.Up => KeyboardState.IsKeyDown(Keys.Up),
        GameKey.Down => KeyboardState.IsKeyDown(Keys.Down),
        GameKey.Left => KeyboardState.IsKeyDown(Keys.Left),
        GameKey.Right => KeyboardState.IsKeyDown(Keys.Right),
        GameKey.Space => KeyboardState.IsKeyDown(Keys.Space),
        GameKey.Shift => KeyboardState.IsKeyDown(Keys.LeftShift) || KeyboardState.IsKeyDown(Keys.RightShift),
        GameKey.Escape => KeyboardState.IsKeyDown(Keys.Escape),
        _ => false
    };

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
                    new GameInput(IsGameKeyDown),
                    message => Console.WriteLine(message),
                    title => Title = title);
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

        float[] vertices = ObjMeshLoader.LoadTrianglePositions(fullPath);
        int meshVao = GL.GenVertexArray();
        int meshVbo = GL.GenBuffer();
        GL.BindVertexArray(meshVao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, meshVbo);
        GL.BufferData(BufferTarget.ArrayBuffer, vertices.Length * sizeof(float), vertices, BufferUsageHint.StaticDraw);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 3 * sizeof(float), 0);
        GL.BindVertexArray(0);
        GL.BindBuffer(BufferTarget.ArrayBuffer, 0);

        var loaded = new GpuModel(meshVao, meshVbo, vertices.Length / 3);
        importedModels.Add(fullPath, loaded);
        Console.WriteLine($"Loaded model {Path.GetFileName(fullPath)} ({loaded.VertexCount / 3} triangles).");
        return loaded;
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

    private void CreateShader()
    {
        const string vs = "#version 330 core\n" +
            "layout(location=0) in vec3 aPos; uniform mat4 model; uniform mat4 view; uniform mat4 projection; " +
            "void main(){ gl_Position = vec4(aPos, 1.0) * model * view * projection; }";
        const string fs = "#version 330 core\n" +
            "uniform vec4 objectColor; out vec4 FragColor; void main(){ FragColor = objectColor; }";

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
    }

    private static void CheckShader(int shaderId)
    {
        GL.GetShader(shaderId, ShaderParameter.CompileStatus, out int ok);
        if (ok == 0)
            throw new InvalidOperationException("Game shader compile failed: " + GL.GetShaderInfoLog(shaderId));
    }
}
