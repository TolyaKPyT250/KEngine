using SFML.Graphics;
using SFML.System;
using System;
using System.Buffers;
using System.Numerics;
using System.Threading.Tasks;

namespace KEngine
{
    public static class TriangleRasterizer
    {
        public static bool EnableBackfaceCulling { get; set; } = false;
        public static bool CullClockwise { get; set; } = false;

        public static void RenderMesh(Mesh mesh, Matrix4x4 model, Matrix4x4 view, Matrix4x4 projection,
            byte[] pixels, float[] depthBuffer, Image texture, uint screenWidth, uint screenHeight)
        {
            Matrix4x4 mvp = model * view * projection;

            // Преобразуем каждую вершину один раз на меш, а не заново для каждого треугольника.
            // Это особенно заметно на плотных OBJ-моделях, где одна вершина используется многократно.
            Vector4[] clipVertices = ArrayPool<Vector4>.Shared.Rent(mesh.Vertices.Length);
            for (int vertexIndex = 0; vertexIndex < mesh.Vertices.Length; vertexIndex++)
                clipVertices[vertexIndex] = Vector4.Transform(new Vector4(mesh.Vertices[vertexIndex], 1.0f), mvp);

            try
            {
                for (int i = 0; i < mesh.Triangles.Length; i += 3)
                {
                    int i0 = mesh.Triangles[i];
                    int i1 = mesh.Triangles[i + 1];
                    int i2 = mesh.Triangles[i + 2];

                    Vector4 v0_clip = clipVertices[i0];
                    Vector4 v1_clip = clipVertices[i1];
                    Vector4 v2_clip = clipVertices[i2];

                // Отсечение по ближней плоскости
                if (v0_clip.W < 0.1f || v1_clip.W < 0.1f || v2_clip.W < 0.1f) continue;

                Vector3 p0 = Project(v0_clip, screenWidth, screenHeight);
                Vector3 p1 = Project(v1_clip, screenWidth, screenHeight);
                Vector3 p2 = Project(v2_clip, screenWidth, screenHeight);

                float area = (p1.X - p0.X) * (p2.Y - p0.Y) - (p1.Y - p0.Y) * (p2.X - p0.X);

                if (EnableBackfaceCulling)
                {
                    if (MathF.Abs(area) < 0.0001f) continue;
                    if (CullClockwise) { if (area < 0) continue; }
                    else { if (area > 0) continue; }
                }

                    DrawTriangleParallel(pixels, depthBuffer, p0, p1, p2,
                        mesh.UVs[i0], mesh.UVs[i1], mesh.UVs[i2],
                        texture, screenWidth, screenHeight);
                }
            }
            finally
            {
                ArrayPool<Vector4>.Shared.Return(clipVertices);
            }
        }

        private static Vector3 Project(Vector4 clip, uint width, uint height)
        {
            float invW = 1.0f / clip.W;
            return new Vector3(
                (clip.X * invW + 1.0f) * 0.5f * width,
                (1.0f - (clip.Y * invW + 1.0f) * 0.5f) * height,
                clip.W
            );
        }

        private static void DrawTriangleParallel(byte[] pixels, float[] depthBuffer,
            Vector3 p0, Vector3 p1, Vector3 p2,
            Vector2f uv0, Vector2f uv1, Vector2f uv2,
            Image texture, uint width, uint height)
        {
            // Сортировка вершин (оставляем как есть, она быстрая)
            if (p0.Y > p1.Y) { Swap(ref p0, ref p1); Swap(ref uv0, ref uv1); }
            if (p0.Y > p2.Y) { Swap(ref p0, ref p2); Swap(ref uv0, ref uv2); }
            if (p1.Y > p2.Y) { Swap(ref p1, ref p2); Swap(ref uv1, ref uv2); }

            float invZ0 = 1.0f / p0.Z;
            float invZ1 = 1.0f / p1.Z;
            float invZ2 = 1.0f / p2.Z;

            Vector2f uv0z = uv0 * invZ0;
            Vector2f uv1z = uv1 * invZ1;
            Vector2f uv2z = uv2 * invZ2;

            int startY = (int)Math.Max(0, Math.Ceiling(p0.Y));
            int endY = (int)Math.Min(height - 1, Math.Floor(p2.Y));

            Vector2u texSize = texture.Size;

            // Для крупных треугольников параллелим строки. Для мелких выполняем
            // простой цикл: запуск Parallel.For на каждый маленький треугольник дороже самой работы.
            Action<int> drawRow = y =>
            {
                float gradient1 = (p2.Y != p0.Y) ? (y - p0.Y) / (p2.Y - p0.Y) : 0;
                bool isLower = y >= p1.Y;
                float gradient2 = isLower
                    ? (p2.Y != p1.Y ? (y - p1.Y) / (p2.Y - p1.Y) : 0)
                    : (p1.Y != p0.Y ? (y - p0.Y) / (p1.Y - p0.Y) : 0);

                float ax = p0.X + (p2.X - p0.X) * gradient1;
                float bx = isLower ? p1.X + (p2.X - p1.X) * gradient2 : p0.X + (p1.X - p0.X) * gradient2;

                float az = invZ0 + (invZ2 - invZ0) * gradient1;
                float bz = isLower ? invZ1 + (invZ2 - invZ1) * gradient2 : invZ0 + (invZ1 - invZ0) * gradient2;

                Vector2f auv = uv0z + (uv2z - uv0z) * gradient1;
                Vector2f buv = isLower ? uv1z + (uv2z - uv1z) * gradient2 : uv0z + (uv1z - uv0z) * gradient2;

                if (ax > bx) { Swap(ref ax, ref bx); Swap(ref az, ref bz); Swap(ref auv, ref buv); }

                int startX = (int)Math.Max(0, Math.Ceiling(ax));
                int endX = (int)Math.Min(width - 1, Math.Floor(bx));

                int rowOffset = y * (int)width;

                for (int x = startX; x <= endX; x++)
                {
                    float t = (bx != ax) ? (x - ax) / (bx - ax) : 0;
                    float currentInvZ = az + (bz - az) * t;
                    float z = 1.0f / currentInvZ;

                    int idx = rowOffset + x;
                    // Прямое чтение из массива
                    if (z < depthBuffer[idx])
                    {
                        depthBuffer[idx] = z;

                        float u = (auv.X + (buv.X - auv.X) * t) * z;
                        float v = (auv.Y + (buv.Y - auv.Y) * t) * z;

                        uint tx = (uint)(u * (texSize.X - 1)) % texSize.X;
                        uint ty = (uint)(v * (texSize.Y - 1)) % texSize.Y;

                        Color c = texture.GetPixel(new Vector2u(tx, ty));

                        int pIdx = idx << 2; // idx * 4
                        pixels[pIdx] = c.R;
                        pixels[pIdx + 1] = c.G;
                        pixels[pIdx + 2] = c.B;
                        pixels[pIdx + 3] = 255;
                    }
                }
            };

            float triangleArea = MathF.Abs(
                (p1.X - p0.X) * (p2.Y - p0.Y) -
                (p1.Y - p0.Y) * (p2.X - p0.X)) * 0.5f;

            if (triangleArea >= 12000f)
                Parallel.For(startY, endY + 1, drawRow);
            else
                for (int y = startY; y <= endY; y++)
                    drawRow(y);
        }

        private static void Swap<T>(ref T a, ref T b) { T temp = a; a = b; b = temp; }
    }
}