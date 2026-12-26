using SFML.Graphics;
using SFML.System;
using System.Numerics;

namespace KEngine
{
    public static class Grid
    {
        public static void Render(byte[] pixels, float[] depthBuffer, Matrix4x4 view, Matrix4x4 projection,
            uint screenWidth, uint screenHeight)
        {
            float gridY = -1.2f;

            // В System.Numerics ПРАВИЛЬНЫЙ порядок для Row-Major: World * View * Projection
            // Так как мы рисуем точки напрямую в мировых координатах, World здесь Identity.
            Matrix4x4 viewProj = view * projection;

            // Рисуем линии сетки как набор точек (PS1 Style)
            for (float i = -15; i <= 15; i += 1.0f)
            {
                for (float j = -15; j <= 15; j += 0.2f)
                {
                    // Линии вдоль X
                    DrawPoint(pixels, depthBuffer, new Vector3(j, gridY, i), viewProj,
                        new Color(150, 150, 150), screenWidth, screenHeight);
                    // Линии вдоль Z
                    DrawPoint(pixels, depthBuffer, new Vector3(i, gridY, j), viewProj,
                        new Color(150, 150, 150), screenWidth, screenHeight);
                }
            }
        }

        private static void DrawPoint(byte[] pixels, float[] depthBuffer, Vector3 worldPos, Matrix4x4 viewProj,
            Color color, uint screenWidth, uint screenHeight)
        {
            // Трансформируем точку из мировых координат сразу в Clip Space
            Vector4 clipV = Vector4.Transform(new Vector4(worldPos, 1.0f), viewProj);

            // Проверка на Near Plane (W > 0)
            if (clipV.W <= 0.1f) return;

            // Переход в NDC (Normalized Device Coordinates)
            float invW = 1.0f / clipV.W;
            float ndcX = clipV.X * invW;
            float ndcY = clipV.Y * invW;

            // Отсечение по пирамиде видимости (Frustum Culling)
            if (ndcX < -1 || ndcX > 1 || ndcY < -1 || ndcY > 1) return;

            // Перевод в экранные координаты
            int x = (int)((ndcX + 1) * 0.5f * screenWidth);
            int y = (int)((1 - (ndcY + 1) * 0.5f) * screenHeight);

            if (x >= 0 && x < (int)screenWidth && y >= 0 && y < (int)screenHeight)
            {
                int idx = y * (int)screenWidth + x;

                // Проверка Z-буфера. Используем W как глубину.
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
    }
}