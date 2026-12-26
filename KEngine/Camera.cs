using SFML.Graphics;
using SFML.System;
using SFML.Window;
using System;
using System.Numerics;

namespace KEngine
{
    public class Camera
    {
        public Vector3 Position { get; set; }
        public float Yaw { get; private set; }   // В радианах
        public float Pitch { get; private set; } // В радианах

        public Matrix4x4 ViewMatrix { get; private set; }

        private Vector2i centerMouse;
        private float mouseSensitivity = 0.002f;
        private const float MoveSpeed = 6.0f; // единиц в секунду

        public bool InvertMouseX { get; set; } = false;
        public bool InvertMouseY { get; set; } = false;

        public Camera(RenderWindow window, int screenWidth, int screenHeight)
        {
            Position = new Vector3(0, 0, 5);
            // Yaw = -PI/2 смотрит в сторону -Z (стандарт для OpenGL/System.Numerics)
            Yaw = -MathF.PI / 2f;
            Pitch = 0;

            centerMouse = new Vector2i(screenWidth / 2, screenHeight / 2);
            window.SetMouseCursorVisible(false);
            Mouse.SetPosition(centerMouse, window);
            UpdateViewMatrix();
        }

        public void Update(RenderWindow window, float deltaTime)
        {
            // Ограничиваем скачок времени после паузы/подвисания окна.
            float dt = Math.Clamp(deltaTime, 0f, 0.1f);

            // --- Управление мышью ---
            Vector2i mousePos = Mouse.GetPosition(window);
            float dx = mousePos.X - centerMouse.X;
            float dy = mousePos.Y - centerMouse.Y;

            if (dx != 0 || dy != 0)
            {
                float deltaX = dx * mouseSensitivity;
                float deltaY = dy * mouseSensitivity;

                if (InvertMouseX) deltaX = -deltaX;
                // Обычно в экранных координатах Y растет вниз, 
                // поэтому движение мыши вниз (dy > 0) должно увеличивать Pitch (взгляд вниз)
                if (!InvertMouseY) Pitch -= deltaY;
                else Pitch += deltaY;

                Yaw += deltaX;

                // Ограничение наклона (не даем перевернуться)
                Pitch = Math.Clamp(Pitch, -MathF.PI / 2.1f, MathF.PI / 2.1f);

                // Возвращаем мышь в центр
                Mouse.SetPosition(centerMouse, window);
            }

            // --- Расчет векторов направления ---
            // Сферические координаты:
            // X = cos(yaw) * cos(pitch)
            // Y = sin(pitch)
            // Z = sin(yaw) * cos(pitch)
            Vector3 front;
            front.X = MathF.Cos(Yaw) * MathF.Cos(Pitch);
            front.Y = MathF.Sin(Pitch);
            front.Z = MathF.Sin(Yaw) * MathF.Cos(Pitch);

            Vector3 lookDir = Vector3.Normalize(front);

            // Вектор "право" для стрейфа (перпендикуляр взгляда и оси Y)
            Vector3 walkRight = Vector3.Normalize(Vector3.Cross(lookDir, Vector3.UnitY));
            // Вектор "вперед" для ходьбы по плоскости (без учета наклона головы по Y)
            Vector3 walkForward = Vector3.Normalize(new Vector3(lookDir.X, 0, lookDir.Z));

            // --- Движение WASD ---
            Vector3 moveDir = Vector3.Zero;
            if (Keyboard.IsKeyPressed(Keyboard.Key.W)) moveDir += walkForward;
            if (Keyboard.IsKeyPressed(Keyboard.Key.S)) moveDir -= walkForward;
            if (Keyboard.IsKeyPressed(Keyboard.Key.A)) moveDir -= walkRight;
            if (Keyboard.IsKeyPressed(Keyboard.Key.D)) moveDir += walkRight;

            if (moveDir != Vector3.Zero)
            {
                Position += Vector3.Normalize(moveDir) * MoveSpeed * dt;
            }

            if (Keyboard.IsKeyPressed(Keyboard.Key.Space)) Position += Vector3.UnitY * MoveSpeed * dt;
            if (Keyboard.IsKeyPressed(Keyboard.Key.LControl)) Position -= Vector3.UnitY * MoveSpeed * dt;

            // --- Обновление матрицы вида ---
            UpdateViewMatrix();
        }

        private void UpdateViewMatrix()
        {
            Vector3 front;
            front.X = MathF.Cos(Yaw) * MathF.Cos(Pitch);
            front.Y = MathF.Sin(Pitch);
            front.Z = MathF.Sin(Yaw) * MathF.Cos(Pitch);

            // CreateLookAt(откуда, куда, где верх)
            ViewMatrix = Matrix4x4.CreateLookAt(Position, Position + front, Vector3.UnitY);
        }
    }
}