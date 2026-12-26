using System.Numerics;
using StbImageSharp;
using System.Text.Json;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using ImGuiNET;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;
using Vector2 = System.Numerics.Vector2;
using Vector3 = System.Numerics.Vector3;
using Vector4 = System.Numerics.Vector4;

namespace KEngine.Editor;

public sealed class SceneObject
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ParentId { get; set; }
    public string Name { get; set; } = "GameObject";
    public string Type { get; set; } = "Cube";
    public Vector3 Position { get; set; } = Vector3.Zero;
    public Vector3 Rotation { get; set; } = Vector3.Zero;
    public Vector3 Scale { get; set; } = Vector3.One;
    public string ScriptPath { get; set; } = "";
    public string ModelPath { get; set; } = "";
    public string Tag { get; set; } = "";
    public string InteractionType { get; set; } = "";
    public string InteractionPrompt { get; set; } = "";
    public string InteractionText { get; set; } = "";
    public string DataId { get; set; } = "";
    public bool Visible { get; set; } = true;
    public Vector4 Color { get; set; } = new Vector4(0.35f, 0.68f, 0.92f, 1f);
    public bool ColliderEnabled { get; set; } = true;
    public bool BlocksMovement { get; set; } = true;
    public bool IsTrigger { get; set; }
    public Vector3 ColliderSize { get; set; } = Vector3.Zero;
    public Vector3 ColliderCenter { get; set; } = Vector3.Zero;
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

public static class Program
{
    public static void Main(string[] args)
    {
        using var editor = new EditorWindow(ReadArgument(args, "--scene"), ReadArgument(args, "--assets"));
        editor.Run();
    }

    private static string? ReadArgument(string[] args, string name)
    {
        for (int i = 0; i + 1 < args.Length; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        return null;
    }
}

public sealed class EditorWindow : GameWindow
{
    private sealed record GpuSubmesh(int Vao, int Vbo, int Texture, int VertexCount, System.Numerics.Vector4 DiffuseColor);
    private sealed record GpuModel(List<GpuSubmesh> Submeshes);
    private readonly record struct GpuPrimitive(int Vao, int Vbo, int VertexCount);

    private SceneDocument scene = new();
    private Guid? selectedId;
    private bool playing;
    private bool showConsole = true;
    private bool showProject = true;
    private string status = "Ready";
    private string hierarchyFilter = "";
    private readonly string scenePath;
    private readonly string? assetsDirectoryOverride;
    private ImGuiController? gui;
    private int shader, vao, vbo, ebo;
    private int sceneFramebuffer, sceneColorTexture, sceneDepthBuffer;
    private int sceneTextureWidth, sceneTextureHeight;
    private byte[] diagnosticPixels = Array.Empty<byte>();
    private bool sceneCoverageMeasured;
    private string sceneDiagnostic = "Scene renderer not initialized";
    private int modelLocation, viewLocation, projectionLocation, colorLocation, textureLocation, useTextureLocation;
    private readonly Dictionary<string, int> materialTextureCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> resolvedTexturePaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> missingTexturePaths = new(StringComparer.OrdinalIgnoreCase);
    private int cameraLineVao, cameraLineVbo, cameraLineVertexCount;
    private readonly Dictionary<string, GpuModel> importedModels = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> failedModelPaths = new(StringComparer.OrdinalIgnoreCase);
    private int gridVao, gridVbo, gridVertexCount;
    private GpuPrimitive spherePrimitive, planePrimitive;
    private float yaw = -0.65f, pitch = 0.35f, distance = 8f;
    private Vector3 cameraTarget = Vector3.Zero;
    private OpenTK.Mathematics.Vector2 lastMouse;
    private bool orbiting;
    private bool sceneViewHovered;
    private bool cursorCaptured;
    private bool blockFlyCaptureUntilRelease;
    private Vector2 sceneImageMin;
    private Vector2 sceneImageSize;
    private string transformTool = "Move";
    private bool gizmoDragging;
    private Vector3 gizmoAxis;
    private Vector3 gizmoStartPosition;
    private Vector3 gizmoStartRotation;
    private Vector3 gizmoStartScale;
    private Vector2 gizmoStartMouse;
    private float gizmoPixelsPerUnit;
    private bool snapEnabled = true;
    private float moveSnap = 0.5f;
    private float rotateSnap = 15f;
    private float scaleSnap = 0.1f;
    private bool scriptCreatePopupOpen;
    private Guid? scriptCreateTargetId;
    private string scriptNameInput = "NewBehaviour";
    private string scriptCreateError = "";
    private bool showScriptEditor;
    private string scriptEditorPath = "";
    private string scriptEditorContent = "";
    private bool scriptEditorDirty;
    private string modelImportPath = "";
    private string modelImportError = "";
    private bool modelImportPopupOpen;
    private Process? gameProcess;
    private Process? buildProcess;
    private readonly ConcurrentQueue<string> pendingBuildOutput = new();
    private readonly ConcurrentQueue<string> pendingGameOutput = new();
    private readonly List<string> log = new() { "KEngine Editor started.", "Create objects from the GameObject menu." };

    private string EditorDirectory => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
    private string RepositoryDirectory => Directory.GetParent(EditorDirectory)!.FullName;
    private string AssetsDirectory => assetsDirectoryOverride ?? Path.Combine(EditorDirectory, "Assets");
    private string PlayerProjectPath => Path.Combine(RepositoryDirectory, "KEngine.Player", "KEngine.Player.csproj");
    private string BuildDirectory => Path.Combine(RepositoryDirectory, "Build");

    public EditorWindow(string? requestedScenePath = null, string? requestedAssetsDirectory = null) : base(GameWindowSettings.Default,
        new NativeWindowSettings { Title = "KEngine Editor", ClientSize = new Vector2i(1440, 900), APIVersion = new Version(3, 3), Profile = ContextProfile.Core })
    {
        string defaultScene = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Assets", "Scenes", "MainScene.json");
        scenePath = Path.GetFullPath(requestedScenePath ?? defaultScene);
        assetsDirectoryOverride = requestedAssetsDirectory is null
            ? null
            : Path.GetFullPath(requestedAssetsDirectory);
    }

    protected override void OnLoad()
    {
        base.OnLoad();
        GL.ClearColor(0.105f, 0.115f, 0.135f, 1f);
        GL.Enable(EnableCap.DepthTest);
        CreateCubeBuffers();
        CreatePrimitiveMeshes();
        CreateGridBuffers();
        CreateShader();
        gui = new ImGuiController(ClientSize.X, ClientSize.Y);
        TextInput += HandleTextInput;
        Directory.CreateDirectory(Path.GetDirectoryName(scenePath)!);
        if (File.Exists(scenePath)) LoadScene(scenePath);
        else
        {
            scene.Objects.Add(new SceneObject { Name = "Main Camera", Type = "Camera", Position = new Vector3(0, 1, 5) });
            scene.Objects.Add(new SceneObject { Name = "Directional Light", Type = "Light", Position = new Vector3(2, 4, 2) });
            scene.Objects.Add(new SceneObject { Name = "Cube", Type = "Cube" });
            selectedId = scene.Objects.Last().Id;
            FrameAllObjects();
        }
    }

    protected override void OnResize(ResizeEventArgs e)
    {
        base.OnResize(e);
        GL.Viewport(0, 0, e.Width, e.Height);
        gui?.WindowResized(e.Width, e.Height);
    }

    private void HandleTextInput(TextInputEventArgs e)
    {
        if (e.Unicode == '\t')
            return;

        if (e.Unicode >= 0x20 && e.Unicode != 0x7f)
            ImGui.GetIO().AddInputCharacter((uint)e.Unicode);
    }

    protected override void OnUpdateFrame(FrameEventArgs args)
    {
        base.OnUpdateFrame(args);

        float deltaTime = Math.Clamp((float)args.Time, 0f, 0.1f);

        while (pendingBuildOutput.TryDequeue(out var line))
            Log("[Build] " + line);
        while (pendingGameOutput.TryDequeue(out var gameLine))
            Log("[Game] " + gameLine);

        if (buildProcess is { HasExited: true })
        {
            int exitCode = buildProcess.ExitCode;
            buildProcess.Dispose();
            buildProcess = null;

            if (exitCode == 0)
            {
                try
                {
                    CopyDirectory(AssetsDirectory, Path.Combine(BuildDirectory, "Assets"));
                    status = "Build completed: " + BuildDirectory;
                    Log(status);
                }
                catch (Exception ex)
                {
                    status = "Build succeeded, but Assets copy failed.";
                    Log(ex.GetBaseException().Message);
                }
            }
            else
            {
                status = $"Build failed (exit code {exitCode}).";
                Log(status);
            }
        }

        if (gameProcess is { HasExited: true })
        {
            Log($"Game process exited with code {gameProcess.ExitCode}.");
            gameProcess.Dispose();
            gameProcess = null;
            playing = false;
        }

        bool rightButtonDown = MouseState.IsButtonDown(MouseButton.Right);

        if (!rightButtonDown)
            blockFlyCaptureUntilRelease = false;

        if (KeyboardState.IsKeyPressed(Keys.Escape) && cursorCaptured)
        {
            CursorState = OpenTK.Windowing.Common.CursorState.Normal;
            cursorCaptured = false;
            blockFlyCaptureUntilRelease = true;
        }

        if (KeyboardState.IsKeyDown(Keys.LeftControl) && KeyboardState.IsKeyPressed(Keys.S))
        {
            if (showScriptEditor)
                SaveScriptEditor();
            else
                SaveScene();
        }

        if (sceneViewHovered && MouseState.IsButtonPressed(MouseButton.Middle))
            orbiting = true;
        if (MouseState.IsButtonReleased(MouseButton.Middle))
            orbiting = false;

        if (sceneViewHovered && rightButtonDown && !cursorCaptured && !blockFlyCaptureUntilRelease)
        {
            CursorState = OpenTK.Windowing.Common.CursorState.Grabbed;
            cursorCaptured = true;
        }
        else if (!rightButtonDown && cursorCaptured)
        {
            CursorState = OpenTK.Windowing.Common.CursorState.Normal;
            cursorCaptured = false;
        }

        // Once captured, RMB fly mode remains active even if the hidden pointer
        // crosses over another ImGui panel. Releasing RMB always restores it.
        bool flyLook = cursorCaptured;

        if (sceneViewHovered && KeyboardState.IsKeyPressed(Keys.F))
            FrameSelectedObject();

        if (sceneViewHovered && KeyboardState.IsKeyPressed(Keys.Home))
            FrameAllObjects();

        if (sceneViewHovered && KeyboardState.IsKeyDown(Keys.LeftControl) && KeyboardState.IsKeyPressed(Keys.D))
            DuplicateSelectedObject();

        if (sceneViewHovered && KeyboardState.IsKeyPressed(Keys.Delete))
        {
            scene.Objects.RemoveAll(o => o.Id == selectedId);
            selectedId = scene.Objects.FirstOrDefault()?.Id;
            gizmoDragging = false;
            status = "Deleted selected object";
        }

        if (orbiting || flyLook)
        {
            var mouseDelta = flyLook ? MouseState.Delta : MouseState.Position - lastMouse;
            yaw += mouseDelta.X * 0.0035f;
            pitch = Math.Clamp(pitch - mouseDelta.Y * 0.0035f, -1.45f, 1.45f);
        }

        lastMouse = MouseState.Position;

        if (sceneViewHovered && !flyLook)
            distance = Math.Clamp(distance - MouseState.ScrollDelta.Y * MathF.Max(0.5f, distance * 0.08f), 1f, 5000f);

        if (flyLook && deltaTime > 0f)
        {
            float cosPitch = MathF.Cos(pitch);
            var outward = new Vector3(
                cosPitch * MathF.Sin(yaw),
                MathF.Sin(pitch),
                cosPitch * MathF.Cos(yaw));

            var forward = -Vector3.Normalize(outward);
            var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
            var movement = Vector3.Zero;

            if (KeyboardState.IsKeyDown(Keys.W)) movement += forward;
            if (KeyboardState.IsKeyDown(Keys.S)) movement -= forward;
            if (KeyboardState.IsKeyDown(Keys.D)) movement += right;
            if (KeyboardState.IsKeyDown(Keys.A)) movement -= right;
            if (KeyboardState.IsKeyDown(Keys.E)) movement += Vector3.UnitY;
            if (KeyboardState.IsKeyDown(Keys.Q)) movement -= Vector3.UnitY;

            if (movement.LengthSquared() > 0f)
            {
                movement = Vector3.Normalize(movement);
                float speed = KeyboardState.IsKeyDown(Keys.LeftShift) ||
                              KeyboardState.IsKeyDown(Keys.RightShift) ? 24f : 8f;
                cameraTarget += movement * speed * deltaTime;
            }
        }
    }

    protected override void OnUnload()
    {
        TextInput -= HandleTextInput;
        if (cursorCaptured)
            CursorState = OpenTK.Windowing.Common.CursorState.Normal;
        StopGame();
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
        if (gridVao != 0) GL.DeleteVertexArray(gridVao);
        if (gridVbo != 0) GL.DeleteBuffer(gridVbo);
        if (spherePrimitive.Vao != 0) GL.DeleteVertexArray(spherePrimitive.Vao);
        if (spherePrimitive.Vbo != 0) GL.DeleteBuffer(spherePrimitive.Vbo);
        if (planePrimitive.Vao != 0) GL.DeleteVertexArray(planePrimitive.Vao);
        if (planePrimitive.Vbo != 0) GL.DeleteBuffer(planePrimitive.Vbo);
        if (cameraLineVao != 0) GL.DeleteVertexArray(cameraLineVao);
        if (cameraLineVbo != 0) GL.DeleteBuffer(cameraLineVbo);
        if (buildProcess is not null)
        {
            try
            {
                if (!buildProcess.HasExited)
                    buildProcess.Kill(entireProcessTree: true);
            }
            catch { }
            buildProcess.Dispose();
            buildProcess = null;
        }
        base.OnUnload();
    }

    protected override void OnRenderFrame(FrameEventArgs args)
    {
        base.OnRenderFrame(args);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        GL.Viewport(0, 0, ClientSize.X, ClientSize.Y);
        GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        gui!.Update(this, (float)args.Time);
        DrawEditorUI();
        gui.Render();
        SwapBuffers();
    }

    private void DrawEditorUI()
    {
        var mainViewport = ImGui.GetMainViewport();
        var viewportPos = mainViewport.WorkPos;
        var workSize = mainViewport.WorkSize;
        float leftWidth = Math.Clamp(workSize.X * 0.19f, 210f, 280f);
        float rightWidth = Math.Clamp(workSize.X * 0.19f, 210f, 280f);
        float bottomHeight = Math.Clamp(workSize.Y * 0.22f, 130f, 220f);
        float toolbarHeight = 42f;
        ImGui.DockSpaceOverViewport(0, mainViewport);
        if (ImGui.BeginMainMenuBar())
        {
            if (ImGui.BeginMenu("File"))
            {
                if (ImGui.MenuItem("New Scene")) NewScene();
                if (ImGui.MenuItem("Save Scene", "Ctrl+S")) SaveScene();
                if (ImGui.MenuItem("Load Scene")) LoadScene(scenePath);
                ImGui.Separator();
                if (ImGui.MenuItem("Exit")) Close();
                ImGui.EndMenu();
            }
            if (ImGui.BeginMenu("GameObject"))
            {
                if (ImGui.MenuItem("Create Empty")) AddObject("Empty");
                if (ImGui.MenuItem("3D Object / Cube")) AddObject("Cube");
                if (ImGui.MenuItem("3D Object / Sphere")) AddObject("Sphere");
                if (ImGui.MenuItem("3D Object / Plane")) AddObject("Plane");
                if (ImGui.MenuItem("Camera")) AddObject("Camera");
                if (ImGui.MenuItem("Directional Light")) AddObject("Light");
                ImGui.EndMenu();
            }
            if (ImGui.BeginMenu("Window"))
            {
                ImGui.MenuItem("Project", null, ref showProject);
                ImGui.MenuItem("Console", null, ref showConsole);
                ImGui.EndMenu();
            }
            ImGui.EndMainMenuBar();
        }

        ImGui.SetNextWindowPos(new Vector2(viewportPos.X + leftWidth, viewportPos.Y), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new Vector2(workSize.X - leftWidth - rightWidth, toolbarHeight), ImGuiCond.FirstUseEver);
        ImGui.Begin("Toolbar", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollbar);
        if (ImGui.Button("▶ Play")) StartGame();
        ImGui.SameLine();
        if (ImGui.Button("■ Stop")) StopGame();
        ImGui.SameLine();
        if (ImGui.Button("Build")) StartBuild();
        ImGui.SameLine();
        if (ImGui.Button("Move")) transformTool = "Move";
        ImGui.SameLine();
        if (ImGui.Button("Rotate")) transformTool = "Rotate";
        ImGui.SameLine();
        if (ImGui.Button("Scale")) transformTool = "Scale";
        ImGui.SameLine();
        ImGui.Checkbox("Snap", ref snapEnabled);
        ImGui.SameLine();
        if (ImGui.Button("Frame All")) FrameAllObjects();
        ImGui.SameLine();
        ImGui.TextDisabled("|  " + (playing ? "PLAYING" : "EDITING") + "  |  " + scene.Name);
        ImGui.End();

        ImGui.SetNextWindowPos(new Vector2(viewportPos.X + workSize.X - rightWidth, viewportPos.Y), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new Vector2(rightWidth, (workSize.Y - bottomHeight) * 0.62f), ImGuiCond.FirstUseEver);
        ImGui.Begin("Hierarchy");
        if (ImGui.Button("+ Create")) ImGui.OpenPopup("create-object");
        if (ImGui.BeginPopup("create-object"))
        {
            foreach (var type in new[] { "Empty", "Cube", "Sphere", "Plane", "Camera", "Light" })
                if (ImGui.MenuItem(type)) AddObject(type);
            ImGui.EndPopup();
        }
        ImGui.SetNextItemWidth(-1f);
        ImGui.InputTextWithHint("##hierarchy-search", "Search objects...", ref hierarchyFilter, 128);
        ImGui.TextDisabled($"{scene.Objects.Count} objects in scene");
        ImGui.Separator();
        foreach (var obj in scene.Objects.Where(o =>
                     string.IsNullOrWhiteSpace(hierarchyFilter) ||
                     o.Name.Contains(hierarchyFilter, StringComparison.OrdinalIgnoreCase) ||
                     o.Type.Contains(hierarchyFilter, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            ImGui.PushID(obj.Id.ToString());
            if (ImGui.SmallButton(obj.Visible ? "●" : "○"))
                obj.Visible = !obj.Visible;
            ImGui.SameLine();
            int depth = GetHierarchyDepth(obj);
            if (depth > 0) ImGui.Indent(Math.Min(depth * 14f, 84f));
            bool isSelected = selectedId == obj.Id;
            string parentLabel = obj.ParentId is Guid ? "↳ " : "";
            if (ImGui.Selectable($"{parentLabel}{IconFor(obj.Type)}  {obj.Name}", isSelected))
                selectedId = obj.Id;
            if (depth > 0) ImGui.Unindent(Math.Min(depth * 14f, 84f));
            ImGui.SameLine();
            if (ImGui.SmallButton("×"))
            {
                scene.Objects.Remove(obj);
                if (selectedId == obj.Id) selectedId = scene.Objects.FirstOrDefault()?.Id;
            }
            ImGui.PopID();
        }
        ImGui.End();

        ImGui.SetNextWindowPos(viewportPos, ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new Vector2(leftWidth, workSize.Y - bottomHeight), ImGuiCond.FirstUseEver);
        ImGui.Begin("Inspector");
        var selected = scene.Objects.FirstOrDefault(o => o.Id == selectedId);
        if (selected == null) ImGui.TextDisabled("Select an object in the Hierarchy.");
        else
        {
            ImGui.Text(selected.Name); ImGui.SameLine(); ImGui.TextDisabled("(" + selected.Type + ")");
            if (ImGui.BeginCombo("Parent", selected.ParentId is Guid parentId
                    ? scene.Objects.FirstOrDefault(o => o.Id == parentId)?.Name ?? "(Missing parent)"
                    : "(Root)"))
            {
                if (ImGui.Selectable("(Root)", selected.ParentId is null))
                    SetParent(selected, null);
                foreach (var candidate in scene.Objects.Where(o => o.Id != selected.Id && !IsDescendant(o.Id, selected.Id)))
                    if (ImGui.Selectable(candidate.Name, selected.ParentId == candidate.Id))
                        SetParent(selected, candidate.Id);
                ImGui.EndCombo();
            }
            ImGui.TextDisabled("Child objects inherit the parent's transform.");
            if (ImGui.Button("Focus")) FrameSelectedObject();
            ImGui.SameLine();
            if (ImGui.Button("Duplicate")) DuplicateSelectedObject();
            ImGui.Separator();
            var name = selected.Name;
            if (ImGui.InputText("Name", ref name, 128)) selected.Name = name;
            var tag = selected.Tag;
            if (ImGui.InputText("Tag", ref tag, 128)) selected.Tag = tag;
            bool visible = selected.Visible;
            if (ImGui.Checkbox("Visible", ref visible)) selected.Visible = visible;
            var objectColor = selected.Color;
            if (ImGui.ColorEdit4("Color", ref objectColor)) selected.Color = objectColor;
            ImGui.Separator();
            ImGui.Text("Transform");
            // InputFloat3 provides three directly editable numeric fields (X, Y, Z).
            // Users can click a field, type an exact value, and press Enter to apply it.
            var p = selected.Position;
            if (ImGui.DragFloat3("Position", ref p, 0.05f, 0f, 0f, "%.3f")) selected.Position = p;
            ImGui.SameLine();
            if (ImGui.SmallButton("P##reset")) selected.Position = Vector3.Zero;
            var r = selected.Rotation;
            if (ImGui.DragFloat3("Rotation", ref r, 0.5f, 0f, 0f, "%.1f°")) selected.Rotation = r;
            ImGui.SameLine();
            if (ImGui.SmallButton("R##reset")) selected.Rotation = Vector3.Zero;
            var s = selected.Scale;
            if (ImGui.DragFloat3("Scale", ref s, 0.01f, 0f, 0f, "%.3f")) selected.Scale = s;
            ImGui.SameLine();
            if (ImGui.SmallButton("S##reset")) selected.Scale = Vector3.One;
            ImGui.TextDisabled("Drag values to adjust. Hold Shift for finer control.");
            {
                ImGui.Separator();
                ImGui.Text("Mesh Renderer");
                string currentModel = selected.ModelPath;
                string modelLabel = string.IsNullOrWhiteSpace(currentModel) ? "None" : currentModel;
                if (ImGui.BeginCombo("Model Asset", modelLabel))
                {
                    if (ImGui.Selectable("None", string.IsNullOrWhiteSpace(currentModel)))
                        selected.ModelPath = "";
                    string modelDirectory = Path.Combine(AssetsDirectory, "Models");
                    if (Directory.Exists(modelDirectory))
                    {
                        foreach (string modelFile in Directory.GetFiles(modelDirectory, "*", SearchOption.AllDirectories)
                                     .Where(file => new[] { ".obj", ".fbx" }.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                                     .OrderBy(file => file, StringComparer.OrdinalIgnoreCase))
                        {
                            string relative = Path.GetRelativePath(AssetsDirectory, modelFile).Replace('\\', '/');
                            if (ImGui.Selectable(relative, string.Equals(relative, currentModel, StringComparison.OrdinalIgnoreCase)))
                            {
                                selected.ModelPath = relative;
                                failedModelPaths.Remove(relative);
                            }
                        }
                    }
                    ImGui.EndCombo();
                }
                ImGui.TextDisabled("Model files are read from Assets/Models.");
            }
            ImGui.Separator();
            if (selected.Type == "Light")
            {
                ImGui.Text("Light");
                bool lightEnabled = selected.LightEnabled;
                if (ImGui.Checkbox("Light Enabled", ref lightEnabled)) selected.LightEnabled = lightEnabled;
                var lightRange = selected.LightRange;
                if (ImGui.DragFloat("Range", ref lightRange, 0.1f, 0.1f, 500f)) selected.LightRange = lightRange;
                var lightAngle = selected.LightAngle;
                if (ImGui.DragFloat("Spot Angle", ref lightAngle, 0.5f, 1f, 179f)) selected.LightAngle = lightAngle;
                var lightIntensity = selected.LightIntensity;
                if (ImGui.DragFloat("Intensity", ref lightIntensity, 0.05f, 0f, 20f)) selected.LightIntensity = lightIntensity;
            }
            ImGui.Text("Collider");
            bool colliderEnabled = selected.ColliderEnabled;
            if (ImGui.Checkbox("Collider Enabled", ref colliderEnabled)) selected.ColliderEnabled = colliderEnabled;
            if (selected.ColliderEnabled)
            {
                bool trigger = selected.IsTrigger;
                if (ImGui.Checkbox("Is Trigger", ref trigger)) selected.IsTrigger = trigger;
                bool blocksMovement = selected.BlocksMovement;
                if (ImGui.Checkbox("Blocks Movement", ref blocksMovement)) selected.BlocksMovement = blocksMovement;
                var colliderSize = selected.ColliderSize;
                if (ImGui.DragFloat3("Collider Size", ref colliderSize, 0.05f, 0f, 0f, "%.2f")) selected.ColliderSize = colliderSize;
                var colliderCenter = selected.ColliderCenter;
                if (ImGui.DragFloat3("Collider Center", ref colliderCenter, 0.05f, 0f, 0f, "%.2f")) selected.ColliderCenter = colliderCenter;
            }
            ImGui.Separator();
            ImGui.Text("Components");
            ImGui.TextDisabled("Transform (built-in)");
            if (selected.Type is "Cube" or "Sphere" or "Plane" || !string.IsNullOrWhiteSpace(selected.ModelPath))
                ImGui.TextDisabled("Mesh Renderer (built-in)");

            ImGui.Separator();
            ImGui.Text("Script");
            if (string.IsNullOrWhiteSpace(selected.ScriptPath))
            {
                if (ImGui.Button("Add C# Script"))
                {
                    scriptCreateTargetId = selected.Id;
                    scriptNameInput = "NewBehaviour";
                    scriptCreateError = "";
                    scriptCreatePopupOpen = true;
                    ImGui.OpenPopup("Create C# Script");
                }
            }
            else
            {
                ImGui.TextWrapped(selected.ScriptPath);
                if (ImGui.Button("Edit Script")) OpenScript(selected);
                ImGui.SameLine();
                if (ImGui.Button("Remove Script"))
                {
                    selected.ScriptPath = "";
                    SaveScene();
                }
                ImGui.TextWrapped("Start() runs once. Update() runs every frame. Use DeltaTime for frame-independent movement.");
            }

            if (ImGui.Button("Remove Object")) { scene.Objects.Remove(selected); selectedId = scene.Objects.FirstOrDefault()?.Id; }
        }
        ImGui.End();

        ImGui.SetNextWindowPos(new Vector2(viewportPos.X + leftWidth, viewportPos.Y + toolbarHeight), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new Vector2(workSize.X - leftWidth - rightWidth, workSize.Y - bottomHeight - toolbarHeight), ImGuiCond.FirstUseEver);
        ImGui.Begin("Scene View");
        sceneViewHovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows);
        ImGui.TextDisabled("MMB: orbit | RMB + WASD: fly | Scroll: zoom | F: focus | Home: frame all | Drag gizmo axes to edit");
        ImGui.TextDisabled(sceneDiagnostic);
        var sceneSize = ImGui.GetContentRegionAvail();
        int renderWidth = Math.Max(1, (int)sceneSize.X);
        int renderHeight = Math.Max(1, (int)sceneSize.Y);
        if (sceneSize.X > 1 && sceneSize.Y > 1)
        {
            EnsureSceneFramebuffer(renderWidth, renderHeight);
            try
            {
                RenderScene(renderWidth, renderHeight);
            }
            catch (Exception ex)
            {
                sceneDiagnostic = "Scene render error: " + ex.GetBaseException().Message;
                Log(sceneDiagnostic);
                GL.BindFramebuffer(FramebufferTarget.Framebuffer, sceneFramebuffer);
                GL.Viewport(0, 0, renderWidth, renderHeight);
                GL.ClearColor(0.18f, 0.035f, 0.035f, 1f);
                GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
                GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            }
            sceneImageMin = ImGui.GetCursorScreenPos();
            sceneImageSize = sceneSize;
            ImGui.Image((IntPtr)sceneColorTexture, sceneSize, new Vector2(0, 1), new Vector2(1, 0));
            DrawViewportGizmo();
        }
        ImGui.End();

        if (showProject)
        {
            ImGui.SetNextWindowPos(new Vector2(viewportPos.X + workSize.X - rightWidth, viewportPos.Y + (workSize.Y - bottomHeight) * 0.62f), ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowSize(new Vector2(rightWidth, (workSize.Y - bottomHeight) * 0.38f + bottomHeight), ImGuiCond.FirstUseEver);
            ImGui.Begin("Project");
            ImGui.Text("Assets");
            if (ImGui.TreeNode("Scenes"))
            {
                if (ImGui.Selectable("MainScene.json")) LoadScene(scenePath);
                ImGui.TreePop();
            }
            if (ImGui.TreeNode("Models"))
            {
                if (ImGui.Button("Import Model..."))
                {
                    modelImportPath = "";
                    modelImportError = "";
                    modelImportPopupOpen = true;
                    ImGui.OpenPopup("Import OBJ Model");
                }

                string modelsDirectory = Path.Combine(AssetsDirectory, "Models");
                if (Directory.Exists(modelsDirectory))
                {
                    foreach (string modelFile in Directory.GetFiles(modelsDirectory).Where(file => new[] { ".obj", ".fbx" }.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)).OrderBy(x => x))
                        ImGui.BulletText(Path.GetFileName(modelFile));
                }
                ImGui.TextDisabled("Supported formats: OBJ and FBX");
                ImGui.TreePop();
            }
            if (ImGui.TreeNode("Textures"))
            {
                string[] textureExtensions = { ".png", ".jpg", ".jpeg", ".tga", ".bmp" };
                if (Directory.Exists(AssetsDirectory))
                {
                    foreach (string textureFile in Directory.GetFiles(AssetsDirectory, "*", SearchOption.AllDirectories)
                                 .Where(file => textureExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                                 .OrderBy(file => file, StringComparer.OrdinalIgnoreCase).Take(250))
                        ImGui.BulletText(Path.GetRelativePath(AssetsDirectory, textureFile).Replace('\\', '/'));
                }
                ImGui.TreePop();
            }
            if (ImGui.TreeNode("Materials"))
            {
                ImGui.TextDisabled("Materials are currently read from imported model files.");
                ImGui.TextDisabled("Standalone material editing is not implemented yet.");
                ImGui.TreePop();
            }
            ImGui.End();
        }
        if (showConsole)
        {
            ImGui.SetNextWindowPos(new Vector2(viewportPos.X + leftWidth, viewportPos.Y + workSize.Y - bottomHeight), ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowSize(new Vector2(workSize.X - leftWidth - rightWidth, bottomHeight), ImGuiCond.FirstUseEver);
            ImGui.Begin("Console");
            foreach (var line in log.TakeLast(100)) ImGui.TextUnformatted(line);
            ImGui.End();
        }
        ImGui.SetNextWindowPos(new Vector2(8, ClientSize.Y - 26), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(ClientSize.X - 16, 20), ImGuiCond.Always);
        ImGui.Begin("Status", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoSavedSettings);
        ImGui.TextDisabled(status + $"    Objects: {scene.Objects.Count}    FPS: {1f / Math.Max((float)ImGui.GetIO().DeltaTime, 0.0001f):F0}");
        ImGui.End();

        DrawCreateScriptPopup();
        DrawModelImportPopup();
        DrawScriptEditorWindow();
    }

    private void DrawViewportGizmo()
    {
        var draw = ImGui.GetWindowDrawList();
        var imageMax = sceneImageMin + sceneImageSize;
        var mouse = ImGui.GetIO().MousePos;
        bool insideImage = mouse.X >= sceneImageMin.X && mouse.X <= imageMax.X &&
                           mouse.Y >= sceneImageMin.Y && mouse.Y <= imageMax.Y;
        var selected = scene.Objects.FirstOrDefault(o => o.Id == selectedId);

        Vector3 outward = new(
            MathF.Cos(pitch) * MathF.Sin(yaw),
            MathF.Sin(pitch),
            MathF.Cos(pitch) * MathF.Cos(yaw));
        Vector3 eye = cameraTarget + outward * distance;
        Vector3 forward = Vector3.Normalize(cameraTarget - eye);
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        Vector3 up = Vector3.Normalize(Vector3.Cross(right, forward));
        float focal = sceneImageSize.Y / (2f * MathF.Tan(MathHelper.DegreesToRadians(30f)));

        bool Project(Vector3 world, out Vector2 screen, out float depth)
        {
            Vector3 relative = world - eye;
            depth = Vector3.Dot(relative, forward);
            if (depth <= 0.05f)
            {
                screen = Vector2.Zero;
                return false;
            }
            screen = sceneImageMin + sceneImageSize * 0.5f +
                     new Vector2(Vector3.Dot(relative, right) * focal / depth,
                                 -Vector3.Dot(relative, up) * focal / depth);
            return true;
        }

        if (selected is not null && selected.Visible && Project(selected.Position, out var center, out float depth))
        {
            float axisLength = Math.Clamp(focal / depth * 1.15f, 28f, 110f);
            var axes = new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
            var colors = new uint[]
            {
                ImGui.ColorConvertFloat4ToU32(new Vector4(0.95f, 0.25f, 0.22f, 1f)),
                ImGui.ColorConvertFloat4ToU32(new Vector4(0.25f, 0.9f, 0.35f, 1f)),
                ImGui.ColorConvertFloat4ToU32(new Vector4(0.25f, 0.55f, 1f, 1f))
            };

            for (int i = 0; i < axes.Length; i++)
            {
                Vector3 axis = axes[i];
                Vector2 projected = new(Vector3.Dot(axis, right), -Vector3.Dot(axis, up));
                float projectedLength = projected.Length();
                if (projectedLength < 0.08f) continue;
                Vector2 direction = projected / projectedLength;
                Vector2 end = center + direction * axisLength;
                draw.AddLine(center, end, colors[i], 4f);
                draw.AddCircleFilled(end, 5f, colors[i]);
            }
            draw.AddCircle(center, 7f, ImGui.GetColorU32(ImGuiCol.Text), 16, 1.5f);

            if (insideImage && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                bool hitGizmo = false;
                for (int i = 0; i < axes.Length; i++)
                {
                    Vector2 projected = new(Vector3.Dot(axes[i], right), -Vector3.Dot(axes[i], up));
                    float projectedLength = projected.Length();
                    if (projectedLength < 0.08f) continue;
                    Vector2 direction = projected / projectedLength;
                    Vector2 end = center + direction * axisLength;
                    Vector2 segment = end - center;
                    float t = Math.Clamp(Vector2.Dot(mouse - center, segment) / Math.Max(segment.LengthSquared(), 0.001f), 0f, 1f);
                    float distanceToAxis = Vector2.Distance(mouse, center + segment * t);
                    if (distanceToAxis > 9f) continue;

                    gizmoDragging = true;
                    gizmoAxis = axes[i];
                    gizmoStartPosition = selected.Position;
                    gizmoStartRotation = selected.Rotation;
                    gizmoStartScale = selected.Scale;
                    gizmoStartMouse = mouse;
                    gizmoPixelsPerUnit = Math.Max(0.001f, projectedLength * focal / depth);
                    hitGizmo = true;
                    break;
                }

                if (!hitGizmo)
                {
                    SceneObject? picked = null;
                    float bestDistance = 22f;
                    foreach (var candidate in scene.Objects.Where(o => o.Visible && o.Type is not ("Light" or "Empty")))
                    {
                        if (!Project(candidate.Position, out var candidateScreen, out float candidateDepth)) continue;
                        float radius = Math.Clamp(focal * Math.Max(0.2f, candidate.Scale.Length() * 0.25f) / candidateDepth, 8f, 34f);
                        float d = Vector2.Distance(mouse, candidateScreen);
                        if (d <= Math.Max(12f, radius) && d < bestDistance)
                        {
                            picked = candidate;
                            bestDistance = d;
                        }
                    }
                    if (picked is not null) selectedId = picked.Id;
                    else selectedId = null;
                }
            }

            if (gizmoDragging && ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                Vector2 projected = new(Vector3.Dot(gizmoAxis, right), -Vector3.Dot(gizmoAxis, up));
                float length = projected.Length();
                if (length > 0.08f)
                {
                    Vector2 direction = projected / length;
                    float pixels = Vector2.Dot(mouse - gizmoStartMouse, direction);
                    if (transformTool == "Move")
                    {
                        Vector3 value = gizmoStartPosition + gizmoAxis * (pixels / gizmoPixelsPerUnit);
                        selected.Position = snapEnabled
                            ? new Vector3(Snap(value.X, moveSnap), Snap(value.Y, moveSnap), Snap(value.Z, moveSnap))
                            : value;
                    }
                    else if (transformTool == "Rotate")
                    {
                        Vector3 value = gizmoStartRotation + gizmoAxis * (pixels * 0.65f);
                        selected.Rotation = snapEnabled
                            ? new Vector3(Snap(value.X, rotateSnap), Snap(value.Y, rotateSnap), Snap(value.Z, rotateSnap))
                            : value;
                    }
                    else
                    {
                        float factor = Math.Max(0.01f, 1f + pixels / 100f);
                        Vector3 value = new(
                            gizmoAxis.X != 0 ? Math.Max(0.01f, gizmoStartScale.X * factor) : gizmoStartScale.X,
                            gizmoAxis.Y != 0 ? Math.Max(0.01f, gizmoStartScale.Y * factor) : gizmoStartScale.Y,
                            gizmoAxis.Z != 0 ? Math.Max(0.01f, gizmoStartScale.Z * factor) : gizmoStartScale.Z);
                        selected.Scale = snapEnabled
                            ? new Vector3(Snap(value.X, scaleSnap), Snap(value.Y, scaleSnap), Snap(value.Z, scaleSnap))
                            : value;
                    }
                }
            }
        }

        if (selected is null && insideImage && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            SceneObject? picked = null;
            float bestDistance = 24f;
            foreach (var candidate in scene.Objects.Where(o => o.Visible && o.Type is not ("Light" or "Empty")))
            {
                if (!Project(candidate.Position, out var candidateScreen, out float candidateDepth)) continue;
                float radius = Math.Clamp(focal * Math.Max(0.2f, candidate.Scale.Length() * 0.25f) / candidateDepth, 8f, 34f);
                float d = Vector2.Distance(mouse, candidateScreen);
                if (d <= Math.Max(12f, radius) && d < bestDistance)
                {
                    picked = candidate;
                    bestDistance = d;
                }
            }
            if (picked is not null) selectedId = picked.Id;
        }

        if (ImGui.IsMouseReleased(ImGuiMouseButton.Left))
            gizmoDragging = false;
    }

    private static float Snap(float value, float step) =>
        step <= 0f ? value : MathF.Round(value / step) * step;

    private void EnsureSceneFramebuffer(int width, int height)
    {
        if (sceneFramebuffer != 0 && sceneTextureWidth == width && sceneTextureHeight == height)
            return;

        if (sceneFramebuffer != 0)
        {
            GL.DeleteFramebuffer(sceneFramebuffer);
            GL.DeleteTexture(sceneColorTexture);
            GL.DeleteRenderbuffer(sceneDepthBuffer);
        }

        sceneTextureWidth = width;
        sceneTextureHeight = height;
        diagnosticPixels = new byte[checked(width * height * 4)];
        sceneCoverageMeasured = false;
        sceneFramebuffer = GL.GenFramebuffer();
        sceneColorTexture = GL.GenTexture();
        sceneDepthBuffer = GL.GenRenderbuffer();

        GL.BindTexture(TextureTarget.Texture2D, sceneColorTexture);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, width, height, 0,
            PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);

        GL.BindFramebuffer(FramebufferTarget.Framebuffer, sceneFramebuffer);
        GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
            TextureTarget.Texture2D, sceneColorTexture, 0);
        GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, sceneDepthBuffer);
        GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, RenderbufferStorage.DepthComponent24, width, height);
        GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment,
            RenderbufferTarget.Renderbuffer, sceneDepthBuffer);

        var framebufferStatus = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        GL.BindTexture(TextureTarget.Texture2D, 0);
        if (framebufferStatus != FramebufferErrorCode.FramebufferComplete)
        {
            sceneDiagnostic = $"FBO ERROR: {framebufferStatus}";
            throw new InvalidOperationException($"Scene framebuffer is incomplete: {framebufferStatus}");
        }
        sceneDiagnostic = $"FBO OK: {width}x{height}";
    }

    private void RenderScene(int width, int height)
    {
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, sceneFramebuffer);
        GL.Viewport(0, 0, width, height);
        GL.Disable(EnableCap.ScissorTest);
        GL.Disable(EnableCap.Blend);
        GL.Disable(EnableCap.CullFace);
        GL.Enable(EnableCap.DepthTest);
        GL.DepthMask(true);
        GL.DrawBuffer(DrawBufferMode.ColorAttachment0);
        GL.ClearColor(0.105f, 0.115f, 0.135f, 1f);
        GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

        var eyeOffset = new Vector3(
            MathF.Cos(pitch) * MathF.Sin(yaw),
            MathF.Sin(pitch),
            MathF.Cos(pitch) * MathF.Cos(yaw)) * distance;
        var eye = cameraTarget + eyeOffset;

        var view = Matrix4.LookAt(
            new OpenTK.Mathematics.Vector3(eye.X, eye.Y, eye.Z),
            new OpenTK.Mathematics.Vector3(cameraTarget.X, cameraTarget.Y, cameraTarget.Z),
            OpenTK.Mathematics.Vector3.UnitY);

        float farPlane = Math.Clamp(distance * 5f + 500f, 1000f, 15000f);
        var projection = Matrix4.CreatePerspectiveFieldOfView(
            MathHelper.DegreesToRadians(60),
            Math.Max(1f, (float)width / height),
            0.1f,
            farPlane);

        GL.UseProgram(shader);
        GL.UniformMatrix4(viewLocation, true, ref view);
        GL.UniformMatrix4(projectionLocation, true, ref projection);

        var gridTransform = Matrix4.CreateTranslation(cameraTarget.X, 0f, cameraTarget.Z);
        GL.UniformMatrix4(modelLocation, true, ref gridTransform);
        GL.Uniform4(colorLocation, 0.20f, 0.23f, 0.27f, 1f);
        GL.BindVertexArray(gridVao);
        GL.DrawArrays(PrimitiveType.Lines, 0, gridVertexCount);
        GL.BindVertexArray(0);

        int drawCount = 1;

        foreach (var obj in scene.Objects)
        {
            if (!obj.Visible || obj.Type is "Light" or "Empty")
                continue;

            var rotation =
                Matrix4.CreateRotationX(MathHelper.DegreesToRadians(obj.Rotation.X)) *
                Matrix4.CreateRotationY(MathHelper.DegreesToRadians(obj.Rotation.Y)) *
                Matrix4.CreateRotationZ(MathHelper.DegreesToRadians(obj.Rotation.Z));

            var objectTransform = rotation *
                Matrix4.CreateTranslation(obj.Position.X, obj.Position.Y, obj.Position.Z) *
                GetParentWorldTransform(obj);

            bool selected = selectedId == obj.Id;

            if (obj.Type == "Camera")
            {
                // Camera body.
                var bodyModel = Matrix4.CreateScale(0.28f, 0.22f, 0.20f) * objectTransform;
                GL.UniformMatrix4(modelLocation, true, ref bodyModel);
                GL.Uniform4(colorLocation, 0.20f, 0.82f, 0.95f, 1f);
                GL.BindVertexArray(vao);
                GL.DrawElements(PrimitiveType.Triangles, 36, DrawElementsType.UnsignedInt, IntPtr.Zero);

                // Frustum points forward along the camera's local -Z axis.
                GL.UniformMatrix4(modelLocation, true, ref objectTransform);
                GL.BindVertexArray(cameraLineVao);
                GL.LineWidth(2f);
                GL.DrawArrays(PrimitiveType.Lines, 0, cameraLineVertexCount);
                drawCount += 2;
                continue;
            }

            var model =
                Matrix4.CreateScale(obj.Scale.X, obj.Scale.Y, obj.Scale.Z) *
                objectTransform;

            GL.UniformMatrix4(modelLocation, true, ref model);
            GL.Uniform4(colorLocation,
                selected ? MathF.Min(obj.Color.X + 0.25f, 1f) : obj.Color.X,
                selected ? MathF.Min(obj.Color.Y + 0.25f, 1f) : obj.Color.Y,
                selected ? MathF.Min(obj.Color.Z + 0.25f, 1f) : obj.Color.Z,
                obj.Color.W);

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
                    GL.Uniform1(useTextureLocation, 0);
                }
                catch (Exception ex)
                {
                    if (failedModelPaths.Add(obj.ModelPath))
                        Log($"Model fallback: {obj.ModelPath} — {ex.GetBaseException().Message}");
                    GL.Uniform4(colorLocation, obj.Color.X, obj.Color.Y, obj.Color.Z, obj.Color.W);
                    GL.BindVertexArray(vao);
                    GL.DrawElements(PrimitiveType.Triangles, 36, DrawElementsType.UnsignedInt, IntPtr.Zero);
                }
            }
            else
            {
                GL.Uniform1(useTextureLocation, 0);
                if (obj.Type == "Sphere" && spherePrimitive.Vao != 0)
                {
                    GL.BindVertexArray(spherePrimitive.Vao);
                    GL.DrawArrays(PrimitiveType.Triangles, 0, spherePrimitive.VertexCount);
                }
                else if (obj.Type == "Plane" && planePrimitive.Vao != 0)
                {
                    GL.BindVertexArray(planePrimitive.Vao);
                    GL.DrawArrays(PrimitiveType.Triangles, 0, planePrimitive.VertexCount);
                }
                else
                {
                    GL.BindVertexArray(vao);
                    GL.DrawElements(PrimitiveType.Triangles, 36, DrawElementsType.UnsignedInt, IntPtr.Zero);
                }
            }

            drawCount++;
        }

        GL.BindVertexArray(0);

        var drawError = GL.GetError();

        if (!sceneCoverageMeasured)
        {
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, sceneFramebuffer);
            GL.ReadBuffer(ReadBufferMode.ColorAttachment0);
            GL.ReadPixels(0, 0, width, height, PixelFormat.Rgba, PixelType.UnsignedByte, diagnosticPixels);
            var readError = GL.GetError();

            const int clearR = 27, clearG = 29, clearB = 34;
            int changedPixels = 0;
            int minX = width, minY = height, maxX = -1, maxY = -1;

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int p = (y * width + x) * 4;
                    bool differsFromClear =
                        Math.Abs(diagnosticPixels[p] - clearR) > 3 ||
                        Math.Abs(diagnosticPixels[p + 1] - clearG) > 3 ||
                        Math.Abs(diagnosticPixels[p + 2] - clearB) > 3;

                    if (!differsFromClear) continue;
                    changedPixels++;
                    minX = Math.Min(minX, x);
                    minY = Math.Min(minY, y);
                    maxX = Math.Max(maxX, x);
                    maxY = Math.Max(maxY, y);
                }
            }

            int a0 = GL.GetAttribLocation(shader, "aPos");
            sceneDiagnostic =
                $"FBO OK {width}x{height} | draws: {drawCount} | pixels: {changedPixels} | " +
                $"bounds: [{minX},{minY}]-[{maxX},{maxY}] | aPos: {a0} | " +
                $"draw: {drawError} | read: {readError}";
            sceneCoverageMeasured = true;
        }

        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        GL.Viewport(0, 0, ClientSize.X, ClientSize.Y);
    }

    private void DuplicateSelectedObject()
    {
        var source = scene.Objects.FirstOrDefault(o => o.Id == selectedId);
        if (source is null) return;
        var copy = JsonSerializer.Deserialize<SceneObject>(
            JsonSerializer.Serialize(source, new JsonSerializerOptions { IncludeFields = true }),
            new JsonSerializerOptions { IncludeFields = true });
        if (copy is null) return;
        copy.Id = Guid.NewGuid();
        copy.Name = source.Name + " Copy";
        copy.Position += new Vector3(1f, 0f, 1f);
        scene.Objects.Add(copy);
        selectedId = copy.Id;
        status = "Duplicated " + source.Name;
        Log(status);
    }

    private void FrameSelectedObject()
    {
        var selected = scene.Objects.FirstOrDefault(o => o.Id == selectedId);
        if (selected is null) return;
        cameraTarget = GetWorldPosition(selected);
        float radius = MathF.Max(0.5f, selected.Scale.Length() * 0.5f);
        distance = Math.Clamp(radius * 3.5f, 2.5f, 250f);
        status = "Focused: " + selected.Name;
    }

    private void FrameAllObjects()
    {
        var visible = scene.Objects.Where(o => o.Visible && o.Type is not ("Camera" or "Light" or "Empty")).ToList();
        if (visible.Count == 0)
        {
            cameraTarget = Vector3.Zero;
            distance = 8f;
            yaw = -0.65f;
            pitch = 0.35f;
            return;
        }
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        foreach (var obj in visible)
        {
            var extent = Vector3.Max(new Vector3(0.15f), Vector3.Abs(obj.Scale) * 0.5f);
            min = Vector3.Min(min, obj.Position - extent);
            max = Vector3.Max(max, obj.Position + extent);
        }
        cameraTarget = (min + max) * 0.5f;
        float radius = MathF.Max(1f, (max - min).Length() * 0.5f);
        distance = Math.Clamp(radius * 2.5f, 4f, 5000f);
        yaw = -0.65f;
        pitch = 0.35f;
        status = $"Framed {visible.Count} visible objects";
        Log(status);
    }

    private void CreatePrimitiveMeshes()
    {
        const int latitudeSegments = 16;
        const int longitudeSegments = 24;
        var sphere = new List<float>();
        Vector3 Point(int lat, int lon)
        {
            float phi = MathF.PI * lat / latitudeSegments;
            float theta = 2f * MathF.PI * lon / longitudeSegments;
            return new Vector3(
                0.5f * MathF.Sin(phi) * MathF.Cos(theta),
                0.5f * MathF.Cos(phi),
                0.5f * MathF.Sin(phi) * MathF.Sin(theta));
        }
        void AddTriangle(Vector3 a, Vector3 b, Vector3 d)
        {
            sphere.AddRange(new[] { a.X, a.Y, a.Z, b.X, b.Y, b.Z, d.X, d.Y, d.Z });
        }
        for (int lat = 0; lat < latitudeSegments; lat++)
            for (int lon = 0; lon < longitudeSegments; lon++)
            {
                var a = Point(lat, lon);
                var b = Point(lat + 1, lon);
                var d = Point(lat + 1, lon + 1);
                var e = Point(lat, lon + 1);
                AddTriangle(a, b, e);
                AddTriangle(b, d, e);
            }
        spherePrimitive = CreatePositionMesh(sphere.ToArray());

        float[] plane =
        {
            -0.5f,0f,-0.5f, 0.5f,0f,-0.5f, 0.5f,0f,0.5f,
            -0.5f,0f,-0.5f, 0.5f,0f,0.5f, -0.5f,0f,0.5f
        };
        planePrimitive = CreatePositionMesh(plane);
    }

    private static GpuPrimitive CreatePositionMesh(float[] vertices)
    {
        int meshVao = GL.GenVertexArray();
        int meshVbo = GL.GenBuffer();
        GL.BindVertexArray(meshVao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, meshVbo);
        GL.BufferData(BufferTarget.ArrayBuffer, vertices.Length * sizeof(float), vertices, BufferUsageHint.StaticDraw);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 3 * sizeof(float), 0);
        GL.BindVertexArray(0);
        GL.BindBuffer(BufferTarget.ArrayBuffer, 0);
        return new GpuPrimitive(meshVao, meshVbo, vertices.Length / 3);
    }

    private void CreateGridBuffers()
    {
        const int half = 50;
        var vertices = new List<float>();
        for (int i = -half; i <= half; i++)
        {
            vertices.AddRange(new[] { (float)i, 0f, (float)-half, (float)i, 0f, (float)half });
            vertices.AddRange(new[] { (float)-half, 0f, (float)i, (float)half, 0f, (float)i });
        }
        gridVertexCount = vertices.Count / 3;
        gridVao = GL.GenVertexArray();
        gridVbo = GL.GenBuffer();
        GL.BindVertexArray(gridVao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, gridVbo);
        GL.BufferData(BufferTarget.ArrayBuffer, vertices.Count * sizeof(float), vertices.ToArray(), BufferUsageHint.StaticDraw);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 3 * sizeof(float), 0);
        GL.BindVertexArray(0);
        GL.BindBuffer(BufferTarget.ArrayBuffer, 0);
    }

    private void AddObject(string type)
    {
        var count = scene.Objects.Count(o => o.Type == type) + 1;
        var obj = new SceneObject { Name = type == "Light" ? "Directional Light" : type == "Camera" ? "Camera" : $"{type} {count}", Type = type, Position = new Vector3(count - 1, 0, 0) };
        scene.Objects.Add(obj); selectedId = obj.Id; status = $"Created {obj.Name}"; Log(status);
    }

    private void NewScene() { scene = new SceneDocument(); selectedId = null; status = "New scene"; Log(status); }
    private void StartGame()
    {
        if (gameProcess is { HasExited: false })
        {
            Log("The game is already running.");
            return;
        }

        if (buildProcess is { HasExited: false })
        {
            Log("Wait for the current build to finish before starting the game.");
            return;
        }

        SaveScene();
        gameProcess?.Dispose();
        gameProcess = null;

        try
        {
            var startInfo = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = RepositoryDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            startInfo.ArgumentList.Add("run");
            startInfo.ArgumentList.Add("--project");
            startInfo.ArgumentList.Add(PlayerProjectPath);
            startInfo.ArgumentList.Add("--");
            startInfo.ArgumentList.Add("--scene");
            startInfo.ArgumentList.Add(scenePath);
            startInfo.ArgumentList.Add("--assets");
            startInfo.ArgumentList.Add(AssetsDirectory);

            gameProcess = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            gameProcess.OutputDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data))
                    pendingGameOutput.Enqueue(e.Data);
            };
            gameProcess.ErrorDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data))
                    pendingGameOutput.Enqueue(e.Data);
            };

            if (!gameProcess.Start())
                throw new InvalidOperationException("Could not start the KEngine Player process.");
            gameProcess.BeginOutputReadLine();
            gameProcess.BeginErrorReadLine();
            playing = true;
            status = "Game started";
            Log(status);
        }
        catch (Exception ex)
        {
            gameProcess?.Dispose();
            gameProcess = null;
            playing = false;
            status = "Game start failed";
            Log(ex.GetBaseException().Message);
        }
    }

    private void StopGame()
    {
        if (gameProcess is not null)
        {
            try
            {
                if (!gameProcess.HasExited)
                    gameProcess.Kill(entireProcessTree: true);
            }
            catch (Exception ex)
            {
                Log("Could not stop game: " + ex.GetBaseException().Message);
            }
            finally
            {
                gameProcess.Dispose();
                gameProcess = null;
            }
        }

        playing = false;
        status = "Editing";
    }

    private void StartBuild()
    {
        if (buildProcess is { HasExited: false })
        {
            Log("A build is already running.");
            return;
        }

        if (gameProcess is { HasExited: false })
            StopGame();

        SaveScene();
        buildProcess?.Dispose();
        buildProcess = null;
        Directory.CreateDirectory(BuildDirectory);

        try
        {
            var startInfo = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = RepositoryDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            startInfo.ArgumentList.Add("publish");
            startInfo.ArgumentList.Add(PlayerProjectPath);
            startInfo.ArgumentList.Add("--configuration");
            startInfo.ArgumentList.Add("Release");
            startInfo.ArgumentList.Add("--runtime");
            startInfo.ArgumentList.Add("win-x64");
            // Publish a self-contained game so the target PC does not need
            // a separately installed .NET 8 Runtime.
            startInfo.ArgumentList.Add("--self-contained");
            startInfo.ArgumentList.Add("true");
            startInfo.ArgumentList.Add("-p:PublishTrimmed=false");
            startInfo.ArgumentList.Add("--output");
            startInfo.ArgumentList.Add(BuildDirectory);

            buildProcess = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            buildProcess.OutputDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data))
                    pendingBuildOutput.Enqueue(e.Data);
            };
            buildProcess.ErrorDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data))
                    pendingBuildOutput.Enqueue(e.Data);
            };

            if (!buildProcess.Start())
                throw new InvalidOperationException("Could not start dotnet publish.");

            buildProcess.BeginOutputReadLine();
            buildProcess.BeginErrorReadLine();
            status = "Building game...";
            Log(status);
        }
        catch (Exception ex)
        {
            if (buildProcess is not null)
            {
                try { buildProcess.Dispose(); } catch { }
            }
            buildProcess = null;
            status = "Build could not start";
            Log(ex.GetBaseException().Message);
        }
    }

    private void DrawCreateScriptPopup()
    {
        if (!ImGui.BeginPopupModal("Create C# Script", ref scriptCreatePopupOpen, ImGuiWindowFlags.AlwaysAutoResize))
            return;

        ImGui.Text("Choose a class name for the new component.");
        ImGui.SetNextItemWidth(300f);
        ImGui.InputText("Script name", ref scriptNameInput, 128);
        ImGui.TextDisabled("Example: RotateCube (the .cs extension is added automatically).");

        if (!string.IsNullOrWhiteSpace(scriptCreateError))
            ImGui.TextWrapped(scriptCreateError);

        if (ImGui.Button("Create and Edit"))
        {
            var target = scene.Objects.FirstOrDefault(o => o.Id == scriptCreateTargetId);
            if (target is null)
            {
                scriptCreateError = "The target scene object no longer exists.";
            }
            else if (CreateScriptForObject(target, scriptNameInput))
            {
                scriptCreatePopupOpen = false;
                ImGui.CloseCurrentPopup();
                OpenScript(target);
            }
        }

        ImGui.SameLine();
        if (ImGui.Button("Cancel"))
        {
            scriptCreatePopupOpen = false;
            ImGui.CloseCurrentPopup();
        }

        ImGui.EndPopup();
    }

    private void DrawModelImportPopup()
    {
        if (!ImGui.BeginPopupModal("Import OBJ Model", ref modelImportPopupOpen, ImGuiWindowFlags.AlwaysAutoResize))
            return;

        ImGui.TextWrapped("Paste the full path to an OBJ or FBX file. The model will be copied into Assets/Models and added to the current scene.");
        ImGui.SetNextItemWidth(440f);
        ImGui.InputText("OBJ file", ref modelImportPath, 1024);

        if (!string.IsNullOrWhiteSpace(modelImportError))
            ImGui.TextWrapped(modelImportError);

        if (ImGui.Button("Import and Create Object"))
        {
            if (ImportModelAsset(modelImportPath))
            {
                modelImportPopupOpen = false;
                ImGui.CloseCurrentPopup();
            }
        }

        ImGui.SameLine();
        if (ImGui.Button("Cancel"))
        {
            modelImportPopupOpen = false;
            ImGui.CloseCurrentPopup();
        }

        ImGui.EndPopup();
    }

    private void DrawScriptEditorWindow()
    {
        if (!showScriptEditor)
            return;

        ImGui.SetNextWindowSize(new Vector2(760f, 560f), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("C# Script Editor", ref showScriptEditor))
        {
            ImGui.TextWrapped(scriptEditorPath);
            ImGui.Separator();
            ImGui.TextDisabled("Start() is called once. Update() is called every frame. DeltaTime is the elapsed time in seconds.");
            float editorHeight = Math.Max(180f, ImGui.GetContentRegionAvail().Y - 38f);
            if (ImGui.InputTextMultiline("##script-source", ref scriptEditorContent, 262144,
                    new Vector2(-1f, editorHeight), ImGuiInputTextFlags.AllowTabInput))
                scriptEditorDirty = true;

            if (ImGui.Button("Save Script"))
                SaveScriptEditor();
            ImGui.SameLine();
            if (ImGui.Button("Reload From Disk"))
                ReloadScriptEditor();
            ImGui.SameLine();
            ImGui.TextDisabled(scriptEditorDirty ? "Unsaved changes" : "Saved");
        }
        ImGui.End();
    }

    private bool CreateScriptForObject(SceneObject target, string requestedName)
    {
        string className = requestedName.Trim();
        if (className.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            className = Path.GetFileNameWithoutExtension(className);

        if (!IsValidCSharpIdentifier(className))
        {
            scriptCreateError = "Use a C# name beginning with a letter or underscore, followed by letters, digits or underscores. Do not use spaces.";
            return false;
        }

        try
        {
            string scriptsDirectory = Path.Combine(AssetsDirectory, "Scripts");
            Directory.CreateDirectory(scriptsDirectory);
            string fileName = className + ".cs";
            string fullPath = Path.Combine(scriptsDirectory, fileName);

            if (File.Exists(fullPath))
            {
                scriptCreateError = "A script with this name already exists. Choose another name.";
                return false;
            }

            string source = $$"""
                using KEngine.Player;

                public sealed class {{className}} : IKEngineScript
                {
                    // Called once when the game starts.
                    public void Start(GameScriptContext context)
                    {
                        context.Log("{{className}} started on " + context.GameObject.Name);
                    }

                    // Called every frame while the game is running.
                    public void Update(GameScriptContext context)
                    {
                        // Put your game logic here.
                        // Example: move the object one unit per second:
                        // var position = context.GameObject.Position;
                        // position.X += 1f * context.DeltaTime;
                        // context.GameObject.Position = position;
                    }
                }
                """;

            File.WriteAllText(fullPath, source);
            target.ScriptPath = Path.Combine("Scripts", fileName).Replace('\\', '/');
            SaveScene();
            scriptCreateError = "";
            Log($"Created {fileName} and attached it to {target.Name}.");
            return true;
        }
        catch (Exception ex)
        {
            scriptCreateError = ex.GetBaseException().Message;
            Log("Script creation failed: " + scriptCreateError);
            return false;
        }
    }

    private static bool IsValidCSharpIdentifier(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        if (!(char.IsLetter(value[0]) || value[0] == '_'))
            return false;

        for (int i = 1; i < value.Length; i++)
            if (!(char.IsLetterOrDigit(value[i]) || value[i] == '_'))
                return false;

        string[] keywords =
        {
            "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char",
            "checked", "class", "const", "continue", "decimal", "default", "delegate",
            "do", "double", "else", "enum", "event", "explicit", "extern", "false",
            "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit",
            "in", "int", "interface", "internal", "is", "lock", "long", "namespace",
            "new", "null", "object", "operator", "out", "override", "params", "private",
            "protected", "public", "readonly", "ref", "return", "sbyte", "sealed",
            "short", "sizeof", "stackalloc", "static", "string", "struct", "switch",
            "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked",
            "unsafe", "ushort", "using", "virtual", "void", "volatile", "while"
        };

        return !keywords.Contains(value, StringComparer.Ordinal);
    }

    private void OpenScript(SceneObject target)
    {
        if (string.IsNullOrWhiteSpace(target.ScriptPath))
            return;

        string fullPath = Path.GetFullPath(Path.Combine(AssetsDirectory, target.ScriptPath));
        string assetsRoot = Path.GetFullPath(AssetsDirectory) + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(assetsRoot, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath))
        {
            Log("Script file was not found or its path is invalid: " + target.ScriptPath);
            return;
        }

        try
        {
            scriptEditorPath = fullPath;
            scriptEditorContent = File.ReadAllText(fullPath);
            scriptEditorDirty = false;
            showScriptEditor = true;
        }
        catch (Exception ex)
        {
            Log("Could not read script: " + ex.GetBaseException().Message);
        }
    }

    private void SaveScriptEditor()
    {
        if (string.IsNullOrWhiteSpace(scriptEditorPath))
            return;

        try
        {
            File.WriteAllText(scriptEditorPath, scriptEditorContent);
            scriptEditorDirty = false;
            Log("Saved script: " + scriptEditorPath);
        }
        catch (Exception ex)
        {
            Log("Script save failed: " + ex.GetBaseException().Message);
        }
    }

    private void ReloadScriptEditor()
    {
        if (scriptEditorDirty)
            Log("Reloading script discards unsaved editor changes.");

        try
        {
            scriptEditorContent = File.ReadAllText(scriptEditorPath);
            scriptEditorDirty = false;
        }
        catch (Exception ex)
        {
            Log("Script reload failed: " + ex.GetBaseException().Message);
        }
    }

    private bool ImportModelAsset(string sourcePath)
    {
        try
        {
            sourcePath = sourcePath.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
                throw new FileNotFoundException("Choose an existing model file using its full path.");

            string extension = Path.GetExtension(sourcePath);
            if (!new[] { ".obj", ".fbx" }.Contains(extension, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException("Supported model formats are OBJ and FBX.");

            var renderMeshes = KEngine.Player.GameModelImporter.LoadRenderMeshes(sourcePath);

            string modelsDirectory = Path.Combine(AssetsDirectory, "Models");
            Directory.CreateDirectory(modelsDirectory);

            string fileName = Path.GetFileName(sourcePath);
            string destination = Path.Combine(modelsDirectory, fileName);
            string nameWithoutExtension = Path.GetFileNameWithoutExtension(fileName);
            int suffix = 2;

            while (File.Exists(destination))
            {
                fileName = $"{nameWithoutExtension}_{suffix++}{extension}";
                destination = Path.Combine(modelsDirectory, fileName);
            }

            File.Copy(sourcePath, destination);
            CopyNearbyModelTextures(sourcePath);
            var mesh = CreateImportedGpuModel(renderMeshes, destination);
            importedModels[destination] = mesh;

            var obj = new SceneObject
            {
                Name = Path.GetFileNameWithoutExtension(fileName),
                Type = "Model",
                ModelPath = Path.Combine("Models", fileName).Replace('\\', '/'),
                Position = Vector3.Zero,
                Rotation = Vector3.Zero,
                Scale = Vector3.One
            };

            scene.Objects.Add(obj);
            selectedId = obj.Id;
            SaveScene();
            Log($"Imported model {fileName} ({mesh.Submeshes.Sum(m => m.VertexCount) / 3} triangles, {mesh.Submeshes.Count} material parts).");
            modelImportError = "";
            return true;
        }
        catch (Exception ex)
        {
            modelImportError = ex.GetBaseException().Message;
            Log("Model import failed: " + modelImportError);
            return false;
        }
    }

    private GpuModel CreateImportedGpuModel(IReadOnlyList<KEngine.Player.ImportedRenderMesh> meshes, string modelPath)
    {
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

            int texture = LoadMaterialTexture(mesh.DiffuseTexturePath, modelPath);
            submeshes.Add(new GpuSubmesh(meshVao, meshVbo, texture, mesh.Vertices.Length / 8, mesh.DiffuseColor));
        }
        return new GpuModel(submeshes);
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
        if (resolvedTexturePaths.TryGetValue(fileName, out var cachedPath)) return cachedPath;
        try
        {
            string? found = Directory.EnumerateFiles(AssetsDirectory, fileName, SearchOption.AllDirectories).FirstOrDefault();
            resolvedTexturePaths[fileName] = found;
            if (found is not null) return found;
        }
        catch (Exception ex) { Log("Texture search warning: " + ex.Message); }
        if (missingTexturePaths.Add(fileName))
            Log("Texture not found in Assets: " + fileName);
        resolvedTexturePaths[fileName] = null;
        return null;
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
            Log("Loaded texture: " + Path.GetRelativePath(AssetsDirectory, path));
            return texture;
        }
        catch (Exception ex)
        {
            Log($"Texture import failed ({Path.GetFileName(path)}): {ex.GetBaseException().Message}");
            return 0;
        }
    }

    private void CopyNearbyModelTextures(string sourceModelPath)
    {
        // Preserve the model's sibling texture files when importing a model from outside Assets.
        string sourceDirectory = Path.GetDirectoryName(sourceModelPath)!;
        string destinationDirectory = Path.Combine(AssetsDirectory, "Textures");
        Directory.CreateDirectory(destinationDirectory);
        foreach (string file in Directory.EnumerateFiles(sourceDirectory))
        {
            if (!new[] { ".png", ".jpg", ".jpeg", ".tga", ".bmp" }.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                continue;
            string destination = Path.Combine(destinationDirectory, Path.GetFileName(file));
            if (!File.Exists(destination)) File.Copy(file, destination);
        }
    }

    private GpuModel GetImportedGpuModel(string relativePath)
    {
        string fullPath = Path.GetFullPath(Path.Combine(AssetsDirectory, relativePath));
        string assetsRoot = Path.GetFullPath(AssetsDirectory) + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(assetsRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Model path is outside the Assets folder.");

        if (importedModels.TryGetValue(fullPath, out var cached))
            return cached;

        var meshes = KEngine.Player.GameModelImporter.LoadRenderMeshes(fullPath);
        var loaded = CreateImportedGpuModel(meshes, fullPath);
        importedModels.Add(fullPath, loaded);
        return loaded;
    }

    private static void CopyDirectory(string source, string destination)
    {
        if (!Directory.Exists(source))
            throw new DirectoryNotFoundException("Assets folder not found: " + source);

        Directory.CreateDirectory(destination);
        foreach (string file in Directory.GetFiles(source))
        {
            string targetFile = Path.Combine(destination, Path.GetFileName(file));
            File.Copy(file, targetFile, overwrite: true);
        }

        foreach (string directory in Directory.GetDirectories(source))
        {
            string targetDirectory = Path.Combine(destination, Path.GetFileName(directory));
            CopyDirectory(directory, targetDirectory);
        }
    }

    private int GetHierarchyDepth(SceneObject obj)
    {
        int depth = 0;
        var seen = new HashSet<Guid> { obj.Id };
        Guid? parent = obj.ParentId;
        while (parent is Guid id && depth < 64)
        {
            if (!seen.Add(id)) break;
            var parentObject = scene.Objects.FirstOrDefault(o => o.Id == id);
            if (parentObject is null) break;
            depth++;
            parent = parentObject.ParentId;
        }
        return depth;
    }

    private bool IsDescendant(Guid candidateId, Guid possibleAncestorId)
    {
        var seen = new HashSet<Guid>();
        var current = scene.Objects.FirstOrDefault(o => o.Id == candidateId);
        while (current?.ParentId is Guid parentId && seen.Add(parentId))
        {
            if (parentId == possibleAncestorId) return true;
            current = scene.Objects.FirstOrDefault(o => o.Id == parentId);
        }
        return false;
    }

    private void SetParent(SceneObject child, Guid? parentId)
    {
        if (parentId == child.Id || (parentId is Guid id && IsDescendant(id, child.Id)))
        {
            Log("Parent assignment rejected: hierarchy cycle.");
            return;
        }
        child.ParentId = parentId;
        status = parentId is Guid ? $"Parent assigned: {child.Name}" : $"Unparented: {child.Name}";
        Log(status);
    }

    private Matrix4 GetWorldTransform(SceneObject obj, HashSet<Guid>? resolving = null)
    {
        resolving ??= new HashSet<Guid>();
        if (!resolving.Add(obj.Id)) return Matrix4.Identity;
        var local =
            Matrix4.CreateScale(obj.Scale.X, obj.Scale.Y, obj.Scale.Z) *
            Matrix4.CreateRotationX(MathHelper.DegreesToRadians(obj.Rotation.X)) *
            Matrix4.CreateRotationY(MathHelper.DegreesToRadians(obj.Rotation.Y)) *
            Matrix4.CreateRotationZ(MathHelper.DegreesToRadians(obj.Rotation.Z)) *
            Matrix4.CreateTranslation(obj.Position.X, obj.Position.Y, obj.Position.Z);
        var parent = obj.ParentId is Guid parentId
            ? scene.Objects.FirstOrDefault(o => o.Id == parentId)
            : null;
        if (parent is not null) local *= GetWorldTransform(parent, resolving);
        resolving.Remove(obj.Id);
        return local;
    }

    private Matrix4 GetParentWorldTransform(SceneObject obj)
    {
        if (obj.ParentId is not Guid parentId) return Matrix4.Identity;
        var parent = scene.Objects.FirstOrDefault(o => o.Id == parentId);
        return parent is null ? Matrix4.Identity : GetWorldTransform(parent);
    }

    private Vector3 GetWorldPosition(SceneObject obj)
    {
        var world = GetWorldTransform(obj);
        return new Vector3(world.M41, world.M42, world.M43);
    }

    private void SaveScene()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(scenePath)!);
        File.WriteAllText(scenePath, JsonSerializer.Serialize(scene, new JsonSerializerOptions { WriteIndented = true, IncludeFields = true }));
        status = "Saved " + scenePath; Log(status);
    }
    private void LoadScene(string path)
    {
        if (!File.Exists(path)) { status = "Scene file not found: " + path; Log(status); return; }
        try
        {
            scene = JsonSerializer.Deserialize<SceneDocument>(File.ReadAllText(path), new JsonSerializerOptions { IncludeFields = true }) ?? new SceneDocument();
            var validIds = scene.Objects.Select(o => o.Id).ToHashSet();
            foreach (var obj in scene.Objects)
                if (obj.ParentId is Guid parentId && (!validIds.Contains(parentId) || parentId == obj.Id))
                    obj.ParentId = null;
            foreach (var obj in scene.Objects.ToList())
                if (IsDescendant(obj.Id, obj.Id))
                    obj.ParentId = null;
            selectedId = scene.Objects.FirstOrDefault()?.Id;
            importedModels.Clear();
            failedModelPaths.Clear();
            FrameAllObjects();
            status = $"Loaded {scene.Objects.Count} objects: {path}";
            Log(status);
        }
        catch (Exception ex) { status = "Load failed: " + ex.Message; Log(status); }
    }
    private void Log(string message) { log.Add($"[{DateTime.Now:HH:mm:ss}] {message}"); }
    private static string IconFor(string type) => type switch { "Camera" => "◉", "Light" => "☼", "Cube" => "▣", "Sphere" => "●", "Plane" => "▱", _ => "◇" };

    private void CreateCubeBuffers()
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
        GL.BindBuffer(BufferTarget.ArrayBuffer, 0);

        float[] cameraLines =
        {
            0f, 0f, 0f,  -0.55f, -0.36f, -0.9f,
            0f, 0f, 0f,   0.55f, -0.36f, -0.9f,
            0f, 0f, 0f,  -0.55f,  0.36f, -0.9f,
            0f, 0f, 0f,   0.55f,  0.36f, -0.9f,
            -0.55f, -0.36f, -0.9f,  0.55f, -0.36f, -0.9f,
             0.55f, -0.36f, -0.9f,  0.55f,  0.36f, -0.9f,
             0.55f,  0.36f, -0.9f, -0.55f,  0.36f, -0.9f,
            -0.55f,  0.36f, -0.9f, -0.55f, -0.36f, -0.9f
        };

        cameraLineVertexCount = cameraLines.Length / 3;
        cameraLineVao = GL.GenVertexArray();
        cameraLineVbo = GL.GenBuffer();
        GL.BindVertexArray(cameraLineVao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, cameraLineVbo);
        GL.BufferData(BufferTarget.ArrayBuffer, cameraLines.Length * sizeof(float), cameraLines, BufferUsageHint.StaticDraw);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 3 * sizeof(float), 0);
        GL.BindVertexArray(0);
        GL.BindBuffer(BufferTarget.ArrayBuffer, 0);
    }

    private void CreateShader()
    {
        const string vs = "#version 330 core\n" +
            "layout(location=0) in vec3 aPos; layout(location=1) in vec2 aUv; " +
            "uniform mat4 model; uniform mat4 view; uniform mat4 projection; out vec2 uv; " +
            "void main(){ uv=aUv; gl_Position = vec4(aPos, 1.0) * model * view * projection; }";

        const string fs = "#version 330 core\n" +
            "in vec2 uv; uniform vec4 objectColor; uniform sampler2D diffuseTexture; uniform int useTexture; " +
            "out vec4 FragColor; " +
            "void main(){ vec4 base=objectColor; if(useTexture==1) base*=texture(diffuseTexture,uv); FragColor=base; }";

        int v = GL.CreateShader(ShaderType.VertexShader);
        GL.ShaderSource(v, vs);
        GL.CompileShader(v);
        CheckShader(v);

        int f = GL.CreateShader(ShaderType.FragmentShader);
        GL.ShaderSource(f, fs);
        GL.CompileShader(f);
        CheckShader(f);

        shader = GL.CreateProgram();
        GL.AttachShader(shader, v);
        GL.AttachShader(shader, f);
        GL.LinkProgram(shader);
        GL.GetProgram(shader, GetProgramParameterName.LinkStatus, out int linked);
        if (linked == 0)
            throw new InvalidOperationException("Scene shader link failed: " + GL.GetProgramInfoLog(shader));

        GL.DeleteShader(v);
        GL.DeleteShader(f);

        modelLocation = GL.GetUniformLocation(shader, "model");
        viewLocation = GL.GetUniformLocation(shader, "view");
        projectionLocation = GL.GetUniformLocation(shader, "projection");
        colorLocation = GL.GetUniformLocation(shader, "objectColor");
        textureLocation = GL.GetUniformLocation(shader, "diffuseTexture");
        useTextureLocation = GL.GetUniformLocation(shader, "useTexture");
        GL.UseProgram(shader);
        GL.Uniform1(textureLocation, 0);

        if (modelLocation < 0 || viewLocation < 0 || projectionLocation < 0 || colorLocation < 0 || textureLocation < 0 || useTextureLocation < 0)
            throw new InvalidOperationException(
                $"Scene shader uniforms invalid: model={modelLocation}, view={viewLocation}, " +
                $"projection={projectionLocation}, color={colorLocation}");
    }
    private static void CheckShader(int id) { GL.GetShader(id, ShaderParameter.CompileStatus, out int ok); if (ok == 0) throw new Exception(GL.GetShaderInfoLog(id)); }
}

// Minimal ImGui.NET + OpenGL renderer/input backend for this editor.
public sealed class ImGuiController
{
    private int vao, vbo, ebo, program, fontTexture;
    private int locTexture, locProjection;
    private int width, height;
    public ImGuiController(int width, int height)
    {
        this.width = width; this.height = height;
        ImGui.CreateContext(); ImGui.StyleColorsDark();
        var io = ImGui.GetIO(); io.ConfigFlags |= ImGuiConfigFlags.DockingEnable;
        io.BackendFlags |= ImGuiBackendFlags.RendererHasVtxOffset;
        io.DisplaySize = new Vector2(width, height); io.Fonts.AddFontDefault();
        CreateDeviceObjects();
        io.Fonts.GetTexDataAsRGBA32(out IntPtr pixels, out int w, out int h, out _);
        fontTexture = GL.GenTexture(); GL.BindTexture(TextureTarget.Texture2D, fontTexture);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba, w, h, 0, PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        io.Fonts.SetTexID((IntPtr)fontTexture); io.Fonts.ClearTexData();
    }
    public void WindowResized(int w, int h) { width = w; height = h; }
    public void Update(EditorWindow window, float dt)
    {
        var io = ImGui.GetIO();
        io.DisplaySize = new Vector2(width, height);
        io.DeltaTime = Math.Max(dt, 1f / 1000f);

        var mouse = window.MouseState;
        io.MousePos = new Vector2(mouse.X, mouse.Y);
        io.MouseDown[0] = mouse.IsButtonDown(MouseButton.Left);
        io.MouseDown[1] = mouse.IsButtonDown(MouseButton.Right);
        io.MouseDown[2] = mouse.IsButtonDown(MouseButton.Middle);
        io.MouseWheel = mouse.ScrollDelta.Y;

        var keyboard = window.KeyboardState;
        io.AddKeyEvent(ImGuiKey.Tab, keyboard.IsKeyDown(Keys.Tab));
        io.AddKeyEvent(ImGuiKey.Enter, keyboard.IsKeyDown(Keys.Enter));
        io.AddKeyEvent(ImGuiKey.Escape, keyboard.IsKeyDown(Keys.Escape));
        io.AddKeyEvent(ImGuiKey.Backspace, keyboard.IsKeyDown(Keys.Backspace));
        io.AddKeyEvent(ImGuiKey.Delete, keyboard.IsKeyDown(Keys.Delete));
        io.AddKeyEvent(ImGuiKey.Space, keyboard.IsKeyDown(Keys.Space));

        io.AddKeyEvent(ImGuiKey.LeftArrow, keyboard.IsKeyDown(Keys.Left));
        io.AddKeyEvent(ImGuiKey.RightArrow, keyboard.IsKeyDown(Keys.Right));
        io.AddKeyEvent(ImGuiKey.UpArrow, keyboard.IsKeyDown(Keys.Up));
        io.AddKeyEvent(ImGuiKey.DownArrow, keyboard.IsKeyDown(Keys.Down));
        io.AddKeyEvent(ImGuiKey.Home, keyboard.IsKeyDown(Keys.Home));
        io.AddKeyEvent(ImGuiKey.End, keyboard.IsKeyDown(Keys.End));
        io.AddKeyEvent(ImGuiKey.PageUp, keyboard.IsKeyDown(Keys.PageUp));
        io.AddKeyEvent(ImGuiKey.PageDown, keyboard.IsKeyDown(Keys.PageDown));
        io.AddKeyEvent(ImGuiKey.Insert, keyboard.IsKeyDown(Keys.Insert));

        io.AddKeyEvent(ImGuiKey.A, keyboard.IsKeyDown(Keys.A));
        io.AddKeyEvent(ImGuiKey.C, keyboard.IsKeyDown(Keys.C));
        io.AddKeyEvent(ImGuiKey.V, keyboard.IsKeyDown(Keys.V));
        io.AddKeyEvent(ImGuiKey.X, keyboard.IsKeyDown(Keys.X));
        io.AddKeyEvent(ImGuiKey.Y, keyboard.IsKeyDown(Keys.Y));
        io.AddKeyEvent(ImGuiKey.Z, keyboard.IsKeyDown(Keys.Z));

        bool ctrl = keyboard.IsKeyDown(Keys.LeftControl) || keyboard.IsKeyDown(Keys.RightControl);
        bool shift = keyboard.IsKeyDown(Keys.LeftShift) || keyboard.IsKeyDown(Keys.RightShift);
        bool alt = keyboard.IsKeyDown(Keys.LeftAlt) || keyboard.IsKeyDown(Keys.RightAlt);
        io.AddKeyEvent(ImGuiKey.LeftCtrl, keyboard.IsKeyDown(Keys.LeftControl));
        io.AddKeyEvent(ImGuiKey.RightCtrl, keyboard.IsKeyDown(Keys.RightControl));
        io.AddKeyEvent(ImGuiKey.LeftShift, keyboard.IsKeyDown(Keys.LeftShift));
        io.AddKeyEvent(ImGuiKey.RightShift, keyboard.IsKeyDown(Keys.RightShift));
        io.AddKeyEvent(ImGuiKey.LeftAlt, keyboard.IsKeyDown(Keys.LeftAlt));
        io.AddKeyEvent(ImGuiKey.RightAlt, keyboard.IsKeyDown(Keys.RightAlt));
        io.AddKeyEvent(ImGuiKey.ModCtrl, ctrl);
        io.AddKeyEvent(ImGuiKey.ModShift, shift);
        io.AddKeyEvent(ImGuiKey.ModAlt, alt);

        ImGui.NewFrame();
    }
    public void Render() { ImGui.Render(); RenderDrawData(ImGui.GetDrawData()); }
    private void CreateDeviceObjects()
    {
        const string vs = "#version 330 core\nuniform mat4 ProjMtx; layout(location=0) in vec2 Position; layout(location=1) in vec2 UV; layout(location=2) in vec4 Color; out vec2 Frag_UV; out vec4 Frag_Color; void main(){Frag_UV=UV;Frag_Color=Color;gl_Position=ProjMtx*vec4(Position,0,1);}";
        const string fs = "#version 330 core\nuniform sampler2D Texture; in vec2 Frag_UV; in vec4 Frag_Color; out vec4 Out_Color; void main(){Out_Color=Frag_Color*texture(Texture,Frag_UV);}";
        int v=GL.CreateShader(ShaderType.VertexShader); GL.ShaderSource(v,vs); GL.CompileShader(v);
        int f=GL.CreateShader(ShaderType.FragmentShader); GL.ShaderSource(f,fs); GL.CompileShader(f);
        program=GL.CreateProgram(); GL.AttachShader(program,v); GL.AttachShader(program,f); GL.LinkProgram(program); GL.DeleteShader(v); GL.DeleteShader(f);
        locTexture=GL.GetUniformLocation(program,"Texture"); locProjection=GL.GetUniformLocation(program,"ProjMtx");
        vao=GL.GenVertexArray(); vbo=GL.GenBuffer(); ebo=GL.GenBuffer(); GL.BindVertexArray(vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer,vbo); GL.BindBuffer(BufferTarget.ElementArrayBuffer,ebo);
        GL.EnableVertexAttribArray(0); GL.EnableVertexAttribArray(1); GL.EnableVertexAttribArray(2);
        GL.VertexAttribPointer(0,2,VertexAttribPointerType.Float,false,20,0); GL.VertexAttribPointer(1,2,VertexAttribPointerType.Float,false,20,8); GL.VertexAttribPointer(2,4,VertexAttribPointerType.UnsignedByte,true,20,16);
        GL.BindVertexArray(0);
    }
    private unsafe void RenderDrawData(ImDrawDataPtr draw)
    {
        if (draw.CmdListsCount == 0) return;
        GL.Disable(EnableCap.DepthTest); GL.Enable(EnableCap.Blend); GL.BlendEquation(BlendEquationMode.FuncAdd); GL.BlendFunc(BlendingFactor.SrcAlpha,BlendingFactor.OneMinusSrcAlpha); GL.Disable(EnableCap.CullFace);
        GL.Enable(EnableCap.ScissorTest); GL.ActiveTexture(TextureUnit.Texture0); GL.UseProgram(program); GL.Uniform1(locTexture,0);
        var l=draw.DisplayPos; var r=new Vector2(l.X+draw.DisplaySize.X,l.Y+draw.DisplaySize.Y);
        var proj=Matrix4.CreateOrthographicOffCenter(l.X,r.X,r.Y,l.Y,-1,1); GL.UniformMatrix4(locProjection,false,ref proj);
        GL.BindVertexArray(vao);
        for(int n=0;n<draw.CmdListsCount;n++)
        {
            var list=draw.CmdLists[n]; GL.BindBuffer(BufferTarget.ArrayBuffer,vbo); GL.BufferData(BufferTarget.ArrayBuffer,list.VtxBuffer.Size*sizeof(ImDrawVert),list.VtxBuffer.Data,BufferUsageHint.StreamDraw);
            GL.BindBuffer(BufferTarget.ElementArrayBuffer,ebo); GL.BufferData(BufferTarget.ElementArrayBuffer,list.IdxBuffer.Size*sizeof(ushort),list.IdxBuffer.Data,BufferUsageHint.StreamDraw);
            for(int cmdi=0;cmdi<list.CmdBuffer.Size;cmdi++)
            {
                var cmd=list.CmdBuffer[cmdi]; if(cmd.UserCallback!=IntPtr.Zero) continue;
                var clip=cmd.ClipRect; GL.Scissor((int)(clip.X-l.X),(int)(height-(clip.W-l.Y)),(int)(clip.Z-clip.X),(int)(clip.W-clip.Y));
                GL.BindTexture(TextureTarget.Texture2D,(int)cmd.TextureId);
                GL.DrawElementsBaseVertex(PrimitiveType.Triangles,(int)cmd.ElemCount,DrawElementsType.UnsignedShort,(IntPtr)(cmd.IdxOffset*sizeof(ushort)),(int)cmd.VtxOffset);
            }
        }
        GL.Disable(EnableCap.ScissorTest); GL.Enable(EnableCap.DepthTest); GL.BindVertexArray(0);
    }
}
