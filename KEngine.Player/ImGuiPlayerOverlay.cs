using NVector2 = System.Numerics.Vector2;
using NVector4 = System.Numerics.Vector4;
using ImGuiNET;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;

namespace KEngine.Player;

internal sealed class ImGuiPlayerOverlay : IDisposable
{
    private int vao;
    private int vbo;
    private int ebo;
    private int program;
    private int fontTexture;
    private int locTexture;
    private int locProjection;
    private int width;
    private int height;

    public ImGuiPlayerOverlay(int width, int height)
    {
        this.width = width;
        this.height = height;

        ImGui.CreateContext();
        ImGui.StyleColorsDark();
        var io = ImGui.GetIO();
        io.DisplaySize = new NVector2(width, height);
        io.Fonts.AddFontDefault();
        io.ConfigFlags |= ImGuiConfigFlags.NoMouseCursorChange;

        CreateDeviceObjects();
        io.Fonts.GetTexDataAsRGBA32(out IntPtr pixels, out int fontWidth, out int fontHeight, out _);
        fontTexture = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, fontTexture);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba, fontWidth, fontHeight, 0,
            PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        io.Fonts.SetTexID((IntPtr)fontTexture);
        io.Fonts.ClearTexData();
    }

    public void WindowResized(int newWidth, int newHeight)
    {
        width = Math.Max(1, newWidth);
        height = Math.Max(1, newHeight);
    }

    public void Update(GameWindow window, float deltaTime, GameHudData hud)
    {
        var io = ImGui.GetIO();
        io.DisplaySize = new NVector2(width, height);
        io.DeltaTime = Math.Max(deltaTime, 1f / 1000f);

        var mouse = window.MouseState;
        io.MousePos = new NVector2(mouse.X, mouse.Y);
        io.MouseDown[0] = mouse.IsButtonDown(MouseButton.Left);
        io.MouseDown[1] = mouse.IsButtonDown(MouseButton.Right);
        io.MouseDown[2] = mouse.IsButtonDown(MouseButton.Middle);
        io.MouseWheel = mouse.ScrollDelta.Y;

        var keyboard = window.KeyboardState;
        io.AddKeyEvent(ImGuiKey.Tab, keyboard.IsKeyDown(Keys.Tab));
        io.AddKeyEvent(ImGuiKey.Enter, keyboard.IsKeyDown(Keys.Enter));
        io.AddKeyEvent(ImGuiKey.Escape, keyboard.IsKeyDown(Keys.Escape));
        io.AddKeyEvent(ImGuiKey.Backspace, keyboard.IsKeyDown(Keys.Backspace));
        io.AddKeyEvent(ImGuiKey.Space, keyboard.IsKeyDown(Keys.Space));
        io.AddKeyEvent(ImGuiKey.A, keyboard.IsKeyDown(Keys.A));
        io.AddKeyEvent(ImGuiKey.C, keyboard.IsKeyDown(Keys.C));
        io.AddKeyEvent(ImGuiKey.V, keyboard.IsKeyDown(Keys.V));
        io.AddKeyEvent(ImGuiKey.X, keyboard.IsKeyDown(Keys.X));
        io.AddKeyEvent(ImGuiKey.Y, keyboard.IsKeyDown(Keys.Y));
        io.AddKeyEvent(ImGuiKey.Z, keyboard.IsKeyDown(Keys.Z));
        io.AddKeyEvent(ImGuiKey.LeftArrow, keyboard.IsKeyDown(Keys.Left));
        io.AddKeyEvent(ImGuiKey.RightArrow, keyboard.IsKeyDown(Keys.Right));
        io.AddKeyEvent(ImGuiKey.UpArrow, keyboard.IsKeyDown(Keys.Up));
        io.AddKeyEvent(ImGuiKey.DownArrow, keyboard.IsKeyDown(Keys.Down));

        bool ctrl = keyboard.IsKeyDown(Keys.LeftControl) || keyboard.IsKeyDown(Keys.RightControl);
        bool shift = keyboard.IsKeyDown(Keys.LeftShift) || keyboard.IsKeyDown(Keys.RightShift);
        io.AddKeyEvent(ImGuiKey.LeftCtrl, keyboard.IsKeyDown(Keys.LeftControl));
        io.AddKeyEvent(ImGuiKey.RightCtrl, keyboard.IsKeyDown(Keys.RightControl));
        io.AddKeyEvent(ImGuiKey.LeftShift, keyboard.IsKeyDown(Keys.LeftShift));
        io.AddKeyEvent(ImGuiKey.RightShift, keyboard.IsKeyDown(Keys.RightShift));
        io.AddKeyEvent(ImGuiKey.ModCtrl, ctrl);
        io.AddKeyEvent(ImGuiKey.ModShift, shift);

        ImGui.NewFrame();
        DrawHud(hud);
    }

    private void DrawHud(GameHudData hud)
    {
        ImGui.SetNextWindowPos(new NVector2(16f, 16f), ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(0.72f);
        ImGui.Begin("SHUNT", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove |
                              ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoInputs |
                              ImGuiWindowFlags.AlwaysAutoResize);
        ImGui.TextColored(new NVector4(0.48f, 0.83f, 0.92f, 1f), "SHUNT  /  KENGINE PORT");
        ImGui.Separator();
        ImGui.TextWrapped(hud.Objective);
        ImGui.Spacing();
        ImGui.Text($"FLASHLIGHT  {hud.FlashlightLabel}");
        ImGui.ProgressBar(Math.Clamp(hud.BatteryPercent, 0f, 1f), new NVector2(210f, 12f),
            $"{Math.Clamp(hud.BatteryPercent, 0f, 1f) * 100f:0}%");
        if (!string.IsNullOrWhiteSpace(hud.InventoryText))
            ImGui.TextWrapped(hud.InventoryText);
        if (!string.IsNullOrWhiteSpace(hud.InteractionPrompt))
            ImGui.TextColored(new NVector4(0.95f, 0.83f, 0.48f, 1f), hud.InteractionPrompt);
        if (!string.IsNullOrWhiteSpace(hud.Status))
            ImGui.TextWrapped(hud.Status);
        ImGui.End();

        if (hud.NoteOpen)
        {
            ImGui.SetNextWindowPos(new NVector2(width * 0.5f, height * 0.5f), ImGuiCond.Always, new NVector2(0.5f));
            ImGui.SetNextWindowSize(new NVector2(Math.Min(560f, width - 48f), 300f), ImGuiCond.Always);
            ImGui.SetNextWindowBgAlpha(0.94f);
            ImGui.Begin("DOCUMENT", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove |
                                    ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoInputs);
            ImGui.TextColored(new NVector4(0.72f, 0.85f, 0.91f, 1f), hud.NoteTitle);
            ImGui.Separator();
            ImGui.TextWrapped(hud.NoteText);
            ImGui.Spacing();
            ImGui.TextDisabled("Press E to close");
            ImGui.End();
        }

        if (hud.IsPaused)
        {
            ImGui.SetNextWindowPos(new NVector2(width * 0.5f, height * 0.5f), ImGuiCond.Always, new NVector2(0.5f));
            ImGui.SetNextWindowSize(new NVector2(300f, 150f), ImGuiCond.Always);
            ImGui.SetNextWindowBgAlpha(0.96f);
            ImGui.Begin("PAUSED", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove |
                                  ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoInputs);
            ImGui.TextColored(new NVector4(0.48f, 0.83f, 0.92f, 1f), "SHUNT");
            ImGui.Separator();
            ImGui.Text("PAUSED");
            ImGui.TextDisabled("Press Escape to continue");
            ImGui.End();
        }
    }

    public void Render()
    {
        ImGui.Render();
        RenderDrawData(ImGui.GetDrawData());
    }

    private void CreateDeviceObjects()
    {
        const string vertexSource = "#version 330 core\nuniform mat4 ProjMtx; layout(location=0) in vec2 Position; layout(location=1) in vec2 UV; layout(location=2) in vec4 Color; out vec2 Frag_UV; out vec4 Frag_Color; void main(){Frag_UV=UV;Frag_Color=Color;gl_Position=ProjMtx*vec4(Position,0,1);}";
        const string fragmentSource = "#version 330 core\nuniform sampler2D Texture; in vec2 Frag_UV; in vec4 Frag_Color; out vec4 Out_Color; void main(){Out_Color=Frag_Color*texture(Texture,Frag_UV);}";

        int vertex = GL.CreateShader(ShaderType.VertexShader);
        GL.ShaderSource(vertex, vertexSource);
        GL.CompileShader(vertex);
        CheckShader(vertex);

        int fragment = GL.CreateShader(ShaderType.FragmentShader);
        GL.ShaderSource(fragment, fragmentSource);
        GL.CompileShader(fragment);
        CheckShader(fragment);

        program = GL.CreateProgram();
        GL.AttachShader(program, vertex);
        GL.AttachShader(program, fragment);
        GL.LinkProgram(program);
        GL.GetProgram(program, GetProgramParameterName.LinkStatus, out int linked);
        GL.DeleteShader(vertex);
        GL.DeleteShader(fragment);
        if (linked == 0)
            throw new InvalidOperationException("HUD shader link failed: " + GL.GetProgramInfoLog(program));

        locTexture = GL.GetUniformLocation(program, "Texture");
        locProjection = GL.GetUniformLocation(program, "ProjMtx");
        vao = GL.GenVertexArray();
        vbo = GL.GenBuffer();
        ebo = GL.GenBuffer();
        GL.BindVertexArray(vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
        GL.BindBuffer(BufferTarget.ElementArrayBuffer, ebo);
        GL.EnableVertexAttribArray(0);
        GL.EnableVertexAttribArray(1);
        GL.EnableVertexAttribArray(2);
        GL.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 20, 0);
        GL.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, 20, 8);
        GL.VertexAttribPointer(2, 4, VertexAttribPointerType.UnsignedByte, true, 20, 16);
        GL.BindVertexArray(0);
    }

    private static void CheckShader(int shaderId)
    {
        GL.GetShader(shaderId, ShaderParameter.CompileStatus, out int success);
        if (success == 0)
            throw new InvalidOperationException("HUD shader compilation failed: " + GL.GetShaderInfoLog(shaderId));
    }

    private unsafe void RenderDrawData(ImDrawDataPtr draw)
    {
        if (draw.CmdListsCount == 0)
            return;

        GL.Disable(EnableCap.DepthTest);
        GL.Enable(EnableCap.Blend);
        GL.BlendEquation(BlendEquationMode.FuncAdd);
        GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        GL.Disable(EnableCap.CullFace);
        GL.Enable(EnableCap.ScissorTest);
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.UseProgram(program);
        GL.Uniform1(locTexture, 0);

        var displayPosition = draw.DisplayPos;
        var displayRight = new NVector2(displayPosition.X + draw.DisplaySize.X, displayPosition.Y + draw.DisplaySize.Y);
        var projection = Matrix4.CreateOrthographicOffCenter(
            displayPosition.X, displayRight.X, displayRight.Y, displayPosition.Y, -1f, 1f);
        GL.UniformMatrix4(locProjection, false, ref projection);
        GL.BindVertexArray(vao);

        for (int n = 0; n < draw.CmdListsCount; n++)
        {
            var list = draw.CmdLists[n];
            GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
            GL.BufferData(BufferTarget.ArrayBuffer, list.VtxBuffer.Size * sizeof(ImDrawVert),
                list.VtxBuffer.Data, BufferUsageHint.StreamDraw);
            GL.BindBuffer(BufferTarget.ElementArrayBuffer, ebo);
            GL.BufferData(BufferTarget.ElementArrayBuffer, list.IdxBuffer.Size * sizeof(ushort),
                list.IdxBuffer.Data, BufferUsageHint.StreamDraw);

            for (int commandIndex = 0; commandIndex < list.CmdBuffer.Size; commandIndex++)
            {
                var command = list.CmdBuffer[commandIndex];
                if (command.UserCallback != IntPtr.Zero)
                    continue;

                var clip = command.ClipRect;
                GL.Scissor(
                    (int)(clip.X - displayPosition.X),
                    (int)(height - (clip.W - displayPosition.Y)),
                    (int)(clip.Z - clip.X),
                    (int)(clip.W - clip.Y));
                GL.BindTexture(TextureTarget.Texture2D, (int)command.TextureId);
                GL.DrawElementsBaseVertex(PrimitiveType.Triangles, (int)command.ElemCount,
                    DrawElementsType.UnsignedShort, (IntPtr)(command.IdxOffset * sizeof(ushort)),
                    (int)command.VtxOffset);
            }
        }

        GL.Disable(EnableCap.ScissorTest);
        GL.Enable(EnableCap.DepthTest);
        GL.BindVertexArray(0);
    }

    public void Dispose()
    {
        GL.DeleteVertexArray(vao);
        GL.DeleteBuffer(vbo);
        GL.DeleteBuffer(ebo);
        GL.DeleteProgram(program);
        GL.DeleteTexture(fontTexture);
        ImGui.DestroyContext();
    }
}
