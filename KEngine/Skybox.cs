using System;
using System.Numerics;
using System.Threading.Tasks;

namespace KEngine
{
    public static class Skybox
    {
        /// <summary>
        /// Оптимизированный рендеринг фона.
        /// Если FPS сильно падает при появлении объектов, основная нагрузка идет на TriangleRasterizer.
        /// Данный метод подготавливает пиксели экрана с минимальными затратами.
        /// </summary>
        public static void Render(byte[] pixels, Matrix4x4 viewMatrix, uint screenWidth, uint screenHeight)
        {
            // Извлекаем Pitch (наклон) напрямую из матрицы вида (View Matrix)
            // Это быстрее, чем вычислять арксинус, если нам нужно просто смещение
            float pitchOffset = viewMatrix.M23;

            // Используем Parallel.For для распределения нагрузки на все ядра CPU
            Parallel.For(0, (int)screenHeight, y =>
            {
                float t = (float)y / screenHeight;

                // Смещение горизонта в зависимости от наклона камеры
                // Множитель 0.5f регулирует "чувствительность" неба к наклону
                t = Math.Clamp(t + (pitchOffset * 0.5f), 0, 1);

                // Вычисляем цвета градиента (от голубого к темно-серому)
                byte r = (byte)((1.0f - t) * 100 + t * 40);
                byte g = (byte)((1.0f - t) * 150 + t * 40);
                byte b = (byte)((1.0f - t) * 255 + t * 40);

                int rowIdx = y * (int)screenWidth * 4;

                // Внутренний цикл отрисовки строки
                for (int x = 0; x < screenWidth; x++)
                {
                    int idx = rowIdx + (x << 2); // (x * 4)
                    pixels[idx] = r;
                    pixels[idx + 1] = g;
                    pixels[idx + 2] = b;
                    pixels[idx + 3] = 255;
                }
            });
        }
    }
}