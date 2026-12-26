using SFML.Graphics;
using SFML.System;
using SFML.Window;
using System;
using System.Numerics; // Для матриц
using System.Runtime.InteropServices; // Для быстрой работы с памятью

namespace KEngine
{
    class Program
    {
        static void Main(string[] args)
        {
            GameEngine engine = new GameEngine();
            engine.Run();
        }
    }
}
/*
namespace KEngine
{
    public struct Vector3
    {
        public float X, Y, Z;
        public Vector3(float x, float y, float z) { X = x; Y = y; Z = z; }
    }

    class Program
    {
        const uint WIDTH = 640;
        const uint HEIGHT = 480;

        static void Main(string[] args)
        {

            Vector2u windowSize = new Vector2u(WIDTH, HEIGHT);

            VideoMode mode = new VideoMode(windowSize);
            RenderWindow window = new RenderWindow(mode, "K-Engine PS1 Style");
            window.SetFramerateLimit(60);
            window.Closed += (s, e) => window.Close();

            // Буфер пикселей (RGBA)
            byte[] pixels = new byte[WIDTH * HEIGHT * 4];

            // Z-буфер (глубина)
            float[] depthBuffer = new float[WIDTH * HEIGHT];

            // Текстура для вывода на экран
            Texture screenTexture = new Texture(windowSize);
            Sprite canvas = new Sprite(screenTexture);

            // Загрузка текстуры (файл должен быть в папке с программой)
            Image textureImage = new Image("texture.png");
            // Позиция и вращение камеры
            System.Numerics.Vector3 camPos = new System.Numerics.Vector3(0, 0, 5);
            float camYaw = 0f;   // Поворот влево-вправо
            float camPitch = 0f; // Поворот вверх-вниз

            // Для захвата мыши
            window.SetMouseCursorVisible(false);
            Vector2i centerMouse = new Vector2i((int)WIDTH / 2, (int)HEIGHT / 2);
            Mouse.SetPosition(centerMouse, window);

            // Вершины куба
            Vector3[] cubeVertices = {
                new Vector3(-1, -1, -1), new Vector3( 1, -1, -1),
                new Vector3( 1,  1, -1), new Vector3(-1,  1, -1),
                new Vector3(-1, -1,  1), new Vector3( 1, -1,  1),
                new Vector3( 1,  1,  1), new Vector3(-1,  1,  1)
            };

            // UV-координаты для текстуры (для каждой вершины)
            Vector2f[] uv = {
                new Vector2f(0,0), new Vector2f(1,0), new Vector2f(1,1), new Vector2f(0,1)
            };

            // Индексы треугольников (12 треугольников)
            int[] triangles = {
                0,1,2, 0,2,3,   // передняя
                4,5,6, 4,6,7,   // задняя
                0,4,7, 0,7,3,   // левая
                1,5,6, 1,6,2,   // правая
                3,2,6, 3,6,7,   // верхняя
                0,1,5, 0,5,4    // нижняя
            };

            float rotation = 0;

            while (window.IsOpen)
            {
                window.DispatchEvents();

                // Очистка Z-буфера (максимальная глубина)
                Array.Fill(depthBuffer, float.MaxValue);

                rotation += 0f;

                // 1. Поворот мыши (оставляем, но добавим чувствительность)
                Vector2i mousePos = Mouse.GetPosition(window);
                float mouseSensitivity = 0.002f;
                camYaw += (mousePos.X - centerMouse.X) * mouseSensitivity;
                camPitch -= (mousePos.Y - centerMouse.Y) * mouseSensitivity;
                camPitch = Math.Clamp(camPitch, -1.5f, 1.5f);
                Mouse.SetPosition(centerMouse, window);

                // 2. Векторы направления
                Matrix4x4 rotY = Matrix4x4.CreateRotationY(camYaw);
                Matrix4x4 rotFull = rotY * Matrix4x4.CreateRotationX(camPitch);

                // Forward для отрисовки (куда смотрим)
                System.Numerics.Vector3 lookDir = System.Numerics.Vector3.Transform(-System.Numerics.Vector3.UnitZ, rotFull);
                // Forward для ходьбы (только по горизонтали)
                System.Numerics.Vector3 walkForward = System.Numerics.Vector3.Transform(-System.Numerics.Vector3.UnitZ, rotY);
                System.Numerics.Vector3 walkRight = System.Numerics.Vector3.Normalize(System.Numerics.Vector3.Cross(walkForward, System.Numerics.Vector3.UnitY));

                // 3. Клавиатура
                float speed = 0.1f;
                if (Keyboard.IsKeyPressed(Keyboard.Key.W)) camPos += walkForward * speed;
                if (Keyboard.IsKeyPressed(Keyboard.Key.S)) camPos -= walkForward * speed;
                if (Keyboard.IsKeyPressed(Keyboard.Key.A)) camPos -= walkRight * speed;
                if (Keyboard.IsKeyPressed(Keyboard.Key.D)) camPos += walkRight * speed;

                // Вертикаль отдельно
                if (Keyboard.IsKeyPressed(Keyboard.Key.Space)) camPos.Y += speed;
                if (Keyboard.IsKeyPressed(Keyboard.Key.LControl)) camPos.Y -= speed;

                // Матрица вида теперь использует честный lookDir
                Matrix4x4 view = Matrix4x4.CreateLookAt(camPos, camPos + lookDir, System.Numerics.Vector3.UnitY);

                DrawSkybox(pixels, view);

                // Рисуем сетку (теперь передаем правильное количество аргументов)
                DrawGrid(pixels, depthBuffer, view);

                // Проекция вершин + запоминаем глубину Z (в пространстве камеры)
                Vector2f[] screenPoints = new Vector2f[8];
                float[] camZ = new float[8];

                Matrix4x4 model = Matrix4x4.CreateRotationY(rotation) * Matrix4x4.CreateRotationX(rotation * 0.5f);
                Matrix4x4 modelView = model * view;

                // Отрисовка неба (вместо обычной очистки цветом)
                DrawSkybox(pixels, view);
                for (int i = 0; i < 8; i++)
                {
                    // Переводим вершину в пространство камеры
                    Vector3 local = cubeVertices[i];
                    var viewV = System.Numerics.Vector3.Transform(new System.Numerics.Vector3(local.X, local.Y, local.Z), modelView);
                    camZ[i] = viewV.Z;  // глубина в пространстве камеры (положительная, если камера смотрит вдоль -Z)

                    // Проекция и экранные координаты
                    var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, (float)WIDTH / HEIGHT, 0.1f, 100f);
                    var clipV = System.Numerics.Vector4.Transform(new System.Numerics.Vector4(viewV, 1.0f), proj);
                    float invW = 1.0f / clipV.W;
                    float ndcX = clipV.X * invW;
                    float ndcY = clipV.Y * invW;
                    screenPoints[i] = new Vector2f(
                        (ndcX + 1) * 0.5f * WIDTH,
                        (1 - (ndcY + 1) * 0.5f) * HEIGHT
                    );
                }
                // Рисуем все треугольники
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    int i0 = triangles[i];
                    int i1 = triangles[i + 1];
                    int i2 = triangles[i + 2];

                    DrawTriangleTextured(
                        pixels, depthBuffer,
                        screenPoints[i0], screenPoints[i1], screenPoints[i2],
                        camZ[i0], camZ[i1], camZ[i2],
                        uv[0], uv[1], uv[2],
                        textureImage);
                }

                screenTexture.Update(pixels);
                window.Clear();
                window.Draw(canvas);
                window.Display();
            }
        }

        // Функция отрисовки текстурированного треугольника с Z-буфером
        static void DrawTriangleTextured(
    byte[] pixels, float[] depthBuffer,
    Vector2f p0, Vector2f p1, Vector2f p2,
    float z0, float z1, float z2,
    Vector2f uv0, Vector2f uv1, Vector2f uv2,
    Image texture)
        {
            // 1. Сортировка (оставляем твою)
            if (p0.Y > p1.Y) { Swap(ref p0, ref p1); Swap(ref z0, ref z1); Swap(ref uv0, ref uv1); }
            if (p0.Y > p2.Y) { Swap(ref p0, ref p2); Swap(ref z0, ref z2); Swap(ref uv0, ref uv2); }
            if (p1.Y > p2.Y) { Swap(ref p1, ref p2); Swap(ref z1, ref z2); Swap(ref uv1, ref uv2); }

            int totalHeight = (int)(p2.Y - p0.Y);
            if (totalHeight <= 0) return;

            // 2. Важное исправление: Near Plane Clipping (чтобы не делили на 0 или минус)
            if (z0 < 0.1f) z0 = 0.1f;
            if (z1 < 0.1f) z1 = 0.1f;
            if (z2 < 0.1f) z2 = 0.1f;

            float invZ0 = 1.0f / z0;
            float invZ1 = 1.0f / z1;
            float invZ2 = 1.0f / z2;
            Vector2f uv0z = uv0 * invZ0;
            Vector2f uv1z = uv1 * invZ1;
            Vector2f uv2z = uv2 * invZ2;

            uint texW = texture.Size.X;
            uint texH = texture.Size.Y;

            for (int i = 0; i <= totalHeight; i++)
            {
                bool secondHalf = i > (p1.Y - p0.Y) || Math.Abs(p1.Y - p0.Y) < 0.001f;
                float segmentHeight = secondHalf ? p2.Y - p1.Y : p1.Y - p0.Y;
                if (segmentHeight <= 0) continue;

                float alpha = (float)i / totalHeight;
                float beta = (i - (secondHalf ? p1.Y - p0.Y : 0)) / segmentHeight;

                Vector2f A = p0 + (p2 - p0) * alpha;
                Vector2f B = secondHalf ? p1 + (p2 - p1) * beta : p0 + (p1 - p0) * beta;

                float invZA = invZ0 + (invZ2 - invZ0) * alpha;
                float invZB = secondHalf ? invZ1 + (invZ2 - invZ1) * beta : invZ0 + (invZ1 - invZ0) * beta;

                Vector2f uvAz = uv0z + (uv2z - uv0z) * alpha;
                Vector2f uvBz = secondHalf ? uv1z + (uv2z - uv1z) * beta : uv0z + (uv1z - uv0z) * beta;

                if (A.X > B.X) { Swap(ref A, ref B); Swap(ref invZA, ref invZB); Swap(ref uvAz, ref uvBz); }

                int y = (int)(p0.Y + i);
                if (y < 0 || y >= HEIGHT) continue;

                int startX = (int)MathF.Max(0, MathF.Ceiling(A.X));
                int endX = (int)MathF.Min(WIDTH - 1, MathF.Floor(B.X));

                for (int x = startX; x <= endX; x++)
                {
                    float t = (B.X - A.X) < 0.01f ? 0 : (x - A.X) / (B.X - A.X);
                    float currentInvZ = invZA + (invZB - invZA) * t;
                    float z = 1.0f / currentInvZ;

                    int pixelIndex = y * (int)WIDTH + x;
                    if (z < depthBuffer[pixelIndex])
                    {
                        depthBuffer[pixelIndex] = z;
                        Vector2f uvCurrZ = uvAz + (uvBz - uvAz) * t;
                        Vector2f uv = uvCurrZ / currentInvZ;

                        // Clamp UV в диапазон 0-1, чтобы GetPixel не ругался
                        uint tx = (uint)(Math.Clamp(uv.X, 0, 1) * (texW - 1));
                        uint ty = (uint)(Math.Clamp(uv.Y, 0, 1) * (texH - 1));

                        Color c = texture.GetPixel(new Vector2u(tx, ty));
                        int idx = pixelIndex * 4;
                        pixels[idx] = c.R;
                        pixels[idx + 1] = c.G;
                        pixels[idx + 2] = c.B;
                    }
                }
            }
        }
        static void DrawSkybox(byte[] pixels, Matrix4x4 viewMatrix)
        {
            // Инвертируем матрицу вида
            Matrix4x4.Invert(viewMatrix, out Matrix4x4 invView);

            for (uint y = 0; y < HEIGHT; y++)
            {
                for (uint x = 0; x < WIDTH; x++)
                {
                    // NDC координаты [-1, 1]
                    float ndcX = (2.0f * x / WIDTH - 1.0f);
                    float ndcY = (1.0f - 2.0f * y / HEIGHT);

                    // Направление луча в пространстве камеры (ось Z = -1)
                    System.Numerics.Vector3 rayDirCam = new System.Numerics.Vector3(ndcX, ndcY, -1.0f);
                    rayDirCam = System.Numerics.Vector3.Normalize(rayDirCam);

                    // Поворачиваем луч в мировое пространство
                    System.Numerics.Vector3 worldDir = System.Numerics.Vector3.TransformNormal(rayDirCam, invView);
                    worldDir = System.Numerics.Vector3.Normalize(worldDir);

                    // Цвет зависит от высоты (Y)
                    float t = 0.5f * (worldDir.Y + 1.0f);
                    byte r = (byte)((1.0f - t) * 40 + t * 100);
                    byte g = (byte)((1.0f - t) * 40 + t * 150);
                    byte b = (byte)((1.0f - t) * 40 + t * 255);

                    int idx = (int)(y * WIDTH + x) * 4;
                    pixels[idx] = r;
                    pixels[idx + 1] = g;
                    pixels[idx + 2] = b;
                    pixels[idx + 3] = 255;
                }
            }
        }
        static void DrawGrid(byte[] pixels, float[] depthBuffer, Matrix4x4 view)
        {
            float gridY = -1.2f;
            Matrix4x4 proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, (float)WIDTH / HEIGHT, 0.1f, 100f);
            Matrix4x4 viewProj = view * proj;

            // Рисуем линии сетки
            for (float i = -15; i <= 15; i += 1.0f)
            {
                for (float j = -15; j <= 15; j += 0.1f) // 0.1 для плотности линий
                {
                    // Линии вдоль Z
                    DrawPoint(pixels, depthBuffer, new System.Numerics.Vector3(i, gridY, j), viewProj, new Color(150, 150, 150));
                    // Линии вдоль X
                    DrawPoint(pixels, depthBuffer, new System.Numerics.Vector3(j, gridY, i), viewProj, new Color(150, 150, 150));
                }
            }
        }

        static void DrawPoint(byte[] pixels, float[] depthBuffer, System.Numerics.Vector3 worldPos, Matrix4x4 viewProj, Color color)
        {
            var clipV = System.Numerics.Vector4.Transform(new System.Numerics.Vector4(worldPos, 1.0f), viewProj);

            // Отсечение: точка должна быть перед камерой
            if (clipV.W <= 0.1f) return;

            float ndcX = clipV.X / clipV.W;
            float ndcY = clipV.Y / clipV.W;

            // Проверка границ экрана
            if (ndcX < -1 || ndcX > 1 || ndcY < -1 || ndcY > 1) return;

            int x = (int)((ndcX + 1) * 0.5f * WIDTH);
            int y = (int)((1 - (ndcY + 1) * 0.5f) * HEIGHT);

            if (x >= 0 && x < (int)WIDTH && y >= 0 && y < (int)HEIGHT)
            {
                int idx = y * (int)WIDTH + x;
                // Проверка Z-буфера (чтобы куб мог закрывать сетку)
                if (clipV.W < depthBuffer[idx])
                {
                    depthBuffer[idx] = clipV.W;
                    int pIdx = idx * 4;
                    pixels[pIdx] = color.R;
                    pixels[pIdx + 1] = color.G;
                    pixels[pIdx + 2] = color.B;
                    pixels[pIdx + 3] = 255;
                }
            }
        }
        static void DrawPointSimple(byte[] pixels, System.Numerics.Vector3 worldPos, Matrix4x4 viewProj, Color color)
        {
            var clipV = System.Numerics.Vector4.Transform(new System.Numerics.Vector4(worldPos, 1.0f), viewProj);
            if (clipV.W <= 0) return;

            float ndcX = clipV.X / clipV.W;
            float ndcY = clipV.Y / clipV.W;
            if (ndcX < -1 || ndcX > 1 || ndcY < -1 || ndcY > 1) return;

            int x = (int)((ndcX + 1) * 0.5f * WIDTH);
            int y = (int)((1 - (ndcY + 1) * 0.5f) * HEIGHT);

            if (x >= 0 && x < WIDTH && y >= 0 && y < HEIGHT)
            {
                int idx = (y * (int)WIDTH + x) * 4;
                pixels[idx] = color.R;
                pixels[idx + 1] = color.G;
                pixels[idx + 2] = color.B;
                // альфа не трогаем (уже 255)
            }
        }
        static void Swap<T>(ref T a, ref T b) => (a, b) = (b, a);
    }
}
*/