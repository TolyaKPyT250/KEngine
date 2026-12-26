using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using SFML.System;

namespace KEngine
{
    public static class ObjLoader
    {
        public static Mesh Load(string filePath)
        {
            List<Vector3> temp_vertices = new List<Vector3>();
            List<Vector2f> temp_uvs = new List<Vector2f>();

            List<Vector3> out_vertices = new List<Vector3>();
            List<Vector2f> out_uvs = new List<Vector2f>();
            List<int> out_indices = new List<int>();

            // Словарь для повторного использования вершин (оптимизация и корректность индексов)
            // Ключ: строка "v/vt/vn", значение: индекс в out_vertices
            Dictionary<string, int> vertexCache = new Dictionary<string, int>();

            if (!File.Exists(filePath))
            {
                return PrimitiveGenerator.CreateCube();
            }

            string[] lines = File.ReadAllLines(filePath);

            foreach (string line in lines)
            {
                string trimmed = line.Trim();
                if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith("#")) continue;

                string[] parts = trimmed.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;

                switch (parts[0])
                {
                    case "v":
                        temp_vertices.Add(new Vector3(
                            float.Parse(parts[1], CultureInfo.InvariantCulture),
                            float.Parse(parts[2], CultureInfo.InvariantCulture),
                            float.Parse(parts[3], CultureInfo.InvariantCulture)));
                        break;
                    case "vt":
                        // Инверсия Y для корректного отображения в SFML (0,0 в левом верхнем углу)
                        temp_uvs.Add(new Vector2f(
                            float.Parse(parts[1], CultureInfo.InvariantCulture),
                            1.0f - float.Parse(parts[2], CultureInfo.InvariantCulture)));
                        break;
                    case "f":
                        // Поддержка полигонов с n-вершинами (триангуляция методом "fan")
                        List<int> faceIndices = new List<int>();

                        for (int i = 1; i < parts.Length; i++)
                        {
                            string vertexData = parts[i];
                            if (vertexCache.ContainsKey(vertexData))
                            {
                                faceIndices.Add(vertexCache[vertexData]);
                            }
                            else
                            {
                                string[] indices = vertexData.Split('/');

                                // Позиция (v)
                                int vIdx = int.Parse(indices[0]) - 1;
                                Vector3 pos = temp_vertices[vIdx];

                                // Текстурные координаты (vt)
                                Vector2f uv = new Vector2f(0, 0);
                                if (indices.Length > 1 && !string.IsNullOrEmpty(indices[1]))
                                {
                                    int uvIdx = int.Parse(indices[1]) - 1;
                                    if (uvIdx >= 0 && uvIdx < temp_uvs.Count)
                                        uv = temp_uvs[uvIdx];
                                }

                                int newIdx = out_vertices.Count;
                                out_vertices.Add(pos);
                                out_uvs.Add(uv);
                                vertexCache[vertexData] = newIdx;
                                faceIndices.Add(newIdx);
                            }
                        }

                        // Триангуляция: превращаем полигон (0, 1, 2, 3...) в треугольники (0, 1, 2), (0, 2, 3)...
                        for (int i = 1; i < faceIndices.Count - 1; i++)
                        {
                            out_indices.Add(faceIndices[0]);
                            out_indices.Add(faceIndices[i]);
                            out_indices.Add(faceIndices[i + 1]);
                        }
                        break;
                }
            }

            return new Mesh(out_vertices.ToArray(), out_uvs.ToArray(), out_indices.ToArray());
        }
    }
}