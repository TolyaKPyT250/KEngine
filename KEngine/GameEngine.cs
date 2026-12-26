using SFML.Graphics;
using SFML.System;
using SFML.Window;
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

namespace KEngine
{
    /// <summary>
    /// Класс представляющий объект на сцене
    /// </summary>
    public class GameObject
    {
        public string Name { get; set; } = "Object";
        public Mesh Mesh { get; set; }
        public Image Texture { get; set; }
        public Vector3 Position { get; set; } = Vector3.Zero;
        public Vector3 Rotation { get; set; } = Vector3.Zero;
        public Vector3 Scale { get; set; } = Vector3.One;

        public GameObject(Mesh mesh, Image texture, string name = "Object")
        {
            Mesh = mesh;
            Texture = texture;
            Name = name;
        }

        public Matrix4x4 GetModelMatrix()
        {
            return Matrix4x4.CreateScale(Scale) *
                   Matrix4x4.CreateRotationX(Rotation.X) *
                   Matrix4x4.CreateRotationY(Rotation.Y) *
                   Matrix4x4.CreateRotationZ(Rotation.Z) *
                   Matrix4x4.CreateTranslation(Position);
        }
    }

    public class GameEngine
    {
        private const uint WIDTH = 640;
        private const uint HEIGHT = 480;

        private RenderWindow? window;
        private byte[] pixels = null!;
        private float[] depthBuffer = null!;
        private Texture screenTexture = null!;
        private Sprite canvas = null!;

        private Camera camera = null!;

        // Список всех объектов на сцене
        private List<GameObject> sceneObjects = new List<GameObject>();

        private GameObject playerEntity = null!;
        private Mesh objPlayerMesh = null!;
        private Mesh spherePlayerMesh = null!;
        private bool useSphere = false;

        private Image cubeTexture = null!;
        private Image playerTexture = null!;

        private bool isCameraLocked = false;
        private const float playerSpeed = 9.0f; // единиц в секунду

        // Статистика
        private Clock frameClock = new Clock();
        private float fps = 0;
        private int totalVertices = 0;
        private int totalPolygons = 0;
        private Font debugFont = null!;
        private Text debugText = null!;

        public void Run()
        {
            Initialize();
            MainLoop();
        }

        private void Initialize()
        {
            Vector2u windowSize = new Vector2u(WIDTH, HEIGHT);
            window = new RenderWindow(new VideoMode(windowSize), "K-Engine: Entity System");
            window.SetFramerateLimit(0);
            window.Closed += (s, e) => window.Close();

            pixels = new byte[WIDTH * HEIGHT * 4];
            depthBuffer = new float[WIDTH * HEIGHT];
            screenTexture = new Texture(windowSize);
            canvas = new Sprite(screenTexture);

            cubeTexture = CreateCheckerTexture(64, 64);
            camera = new Camera(window, (int)WIDTH, (int)HEIGHT);

            try
            {
                debugFont = new Font("C:\\Windows\\Fonts\\consola.ttf");
            }
            catch
            {
                Console.WriteLine("Шрифт не найден.");
            }

            if (debugFont != null)
            {
                debugText = new Text(debugFont, "");
                debugText.CharacterSize = 14;
                debugText.FillColor = Color.Yellow;
                debugText.OutlineColor = Color.Black;
                debugText.OutlineThickness = 1;
                debugText.Position = new Vector2f(10, 10);
            }

            // Создаем меши
            var cubeMesh = PrimitiveGenerator.CreateCube();
            spherePlayerMesh = PrimitiveGenerator.CreateSphere(1.0f, 16, 16);

            string meshPath = "Character.obj";
            string texPath = "character_texture.png";
            playerTexture = File.Exists(texPath) ? new Image(texPath) : cubeTexture;

            if (File.Exists(meshPath))
            {
                try { objPlayerMesh = ObjLoader.Load(meshPath); }
                catch { objPlayerMesh = spherePlayerMesh; }
            }
            else { objPlayerMesh = spherePlayerMesh; }

            // Инициализация инструментов (добавление объектов на сцену)
            AddObject(cubeMesh, cubeTexture, "Decorative Cube", new Vector3(3, 0, -3));

            playerEntity = new GameObject(objPlayerMesh, playerTexture, "Player");
            sceneObjects.Add(playerEntity);

            UpdateStats();
        }

        // Инструмент для быстрого добавления объекта
        public void AddObject(Mesh mesh, Image tex, string name, Vector3 pos)
        {
            var obj = new GameObject(mesh, tex, name) { Position = pos };
            sceneObjects.Add(obj);
            UpdateStats();
        }

        private void UpdateStats()
        {
            totalVertices = 0;
            totalPolygons = 0;
            foreach (var obj in sceneObjects)
            {
                totalVertices += obj.Mesh.Vertices.Length;
                totalPolygons += obj.Mesh.Triangles.Length / 3;
            }
        }

        private Image CreateCheckerTexture(int w, int h)
        {
            Image img = new Image(new Vector2u((uint)w, (uint)h));
            for (uint y = 0; y < h; y++)
                for (uint x = 0; x < w; x++)
                {
                    bool white = ((x / 8) + (y / 8)) % 2 == 0;
                    img.SetPixel(new Vector2u(x, y), white ? new Color(200, 200, 200) : new Color(50, 50, 50));
                }
            return img;
        }

        private void MainLoop()
        {
            Matrix4x4 projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, (float)WIDTH / HEIGHT, 0.1f, 100f);
            bool fPressed = false;
            bool gPressed = false;

            while (window!.IsOpen)
            {
                float deltaTime = Math.Clamp(frameClock.Restart().AsSeconds(), 0f, 0.1f);
                fps = deltaTime > 0f ? 1.0f / deltaTime : 0f;

                window.DispatchEvents();
                if (Keyboard.IsKeyPressed(Keyboard.Key.Tab)) window.Close();

                HandleInput(ref fPressed, ref gPressed);

                if (!isCameraLocked) camera.Update(window, deltaTime);
                else UpdatePlayerMovement(deltaTime);

                // Очистка буферов
                Array.Fill(depthBuffer, float.MaxValue);
                Skybox.Render(pixels, camera.ViewMatrix, WIDTH, HEIGHT);
                Grid.Render(pixels, depthBuffer, camera.ViewMatrix, projection, WIDTH, HEIGHT);

                // Автоматический рендеринг всех объектов сцены
                foreach (var obj in sceneObjects)
                {
                    // Пример простой анимации для куба
                    if (obj.Name == "Decorative Cube")
                        obj.Rotation = new Vector3(0, obj.Rotation.Y + 1.2f * deltaTime, 0);

                    TriangleRasterizer.RenderMesh(
                        obj.Mesh,
                        obj.GetModelMatrix(),
                        camera.ViewMatrix,
                        projection,
                        pixels,
                        depthBuffer,
                        obj.Texture,
                        WIDTH,
                        HEIGHT
                    );
                }

                screenTexture.Update(pixels);
                window.Clear();
                window.Draw(canvas);

                debugText.DisplayedString = $"FPS: {fps:F1}\nObjects: {sceneObjects.Count}\nMesh: {(useSphere ? "Sphere" : "OBJ")}\nVertices: {totalVertices}\nPolygons: {totalPolygons}\nPos: {camera.Position.X:F1}, {camera.Position.Y:F1}, {camera.Position.Z:F1}";
                window.Draw(debugText);

                window.Display();
            }
        }

        private void HandleInput(ref bool fPressed, ref bool gPressed)
        {
            if (Keyboard.IsKeyPressed(Keyboard.Key.F))
            {
                if (!fPressed) { isCameraLocked = !isCameraLocked; window.SetMouseCursorVisible(isCameraLocked); fPressed = true; }
            }
            else fPressed = false;

            if (Keyboard.IsKeyPressed(Keyboard.Key.G))
            {
                if (!gPressed)
                {
                    useSphere = !useSphere;
                    playerEntity.Mesh = useSphere ? spherePlayerMesh : objPlayerMesh;
                    UpdateStats();
                    gPressed = true;
                }
            }
            else gPressed = false;
        }

        private void UpdatePlayerMovement(float deltaTime)
        {
            float movement = playerSpeed * deltaTime;
            Vector3 pos = playerEntity.Position;
            if (Keyboard.IsKeyPressed(Keyboard.Key.W)) pos.Z -= movement;
            if (Keyboard.IsKeyPressed(Keyboard.Key.S)) pos.Z += movement;
            if (Keyboard.IsKeyPressed(Keyboard.Key.A)) pos.X -= movement;
            if (Keyboard.IsKeyPressed(Keyboard.Key.D)) pos.X += movement;
            if (Keyboard.IsKeyPressed(Keyboard.Key.Space)) pos.Y += movement;
            if (Keyboard.IsKeyPressed(Keyboard.Key.LControl)) pos.Y -= movement;
            playerEntity.Position = pos;
        }
    }
}