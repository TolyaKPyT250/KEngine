using System;
using System.Collections.Generic;
using System.Numerics;
using SFML.System;

namespace KEngine
{
    public class Mesh
    {
        public Vector3[] Vertices { get; set; }
        public Vector2f[] UVs { get; set; }
        public int[] Triangles { get; set; }

        public Mesh(Vector3[] vertices, Vector2f[] uvs, int[] triangles)
        {
            Vertices = vertices;
            UVs = uvs;
            Triangles = triangles;
        }
    }

    public static class PrimitiveGenerator
    {
        public static Mesh CreateCube()
        {
            Vector3[] vertices = {
                new Vector3(-1, -1, -1), new Vector3( 1, -1, -1), new Vector3( 1,  1, -1), new Vector3(-1,  1, -1),
                new Vector3(-1, -1,  1), new Vector3( 1, -1,  1), new Vector3( 1,  1,  1), new Vector3(-1,  1,  1)
            };
            Vector2f[] uvs = {
                new Vector2f(0, 0), new Vector2f(1, 0), new Vector2f(1, 1), new Vector2f(0, 1),
                new Vector2f(0, 0), new Vector2f(1, 0), new Vector2f(1, 1), new Vector2f(0, 1)
            };
            int[] indices = {
                0,1,2, 0,2,3, 4,5,6, 4,6,7, 0,4,7, 0,7,3, 1,5,6, 1,6,2, 3,2,6, 3,6,7, 0,1,5, 0,5,4
            };
            return new Mesh(vertices, uvs, indices);
        }

        public static Mesh CreateSphere(float radius, int sectors, int stacks)
        {
            var vertices = new List<Vector3>();
            var uvs = new List<Vector2f>();
            var indices = new List<int>();

            for (int i = 0; i <= stacks; i++)
            {
                float stackAngle = MathF.PI / 2 - i * MathF.PI / stacks;
                float xy = radius * MathF.Cos(stackAngle);
                float z = radius * MathF.Sin(stackAngle);

                for (int j = 0; j <= sectors; j++)
                {
                    float sectorAngle = j * 2 * MathF.PI / sectors;
                    float x = xy * MathF.Cos(sectorAngle);
                    float y = xy * MathF.Sin(sectorAngle);
                    vertices.Add(new Vector3(x, y, z));
                    uvs.Add(new Vector2f((float)j / sectors, (float)i / stacks));
                }
            }

            for (int i = 0; i < stacks; i++)
            {
                int k1 = i * (sectors + 1);
                int k2 = k1 + sectors + 1;
                for (int j = 0; j < sectors; j++, k1++, k2++)
                {
                    if (i != 0) { indices.Add(k1); indices.Add(k2); indices.Add(k1 + 1); }
                    if (i != (stacks - 1)) { indices.Add(k1 + 1); indices.Add(k2); indices.Add(k2 + 1); }
                }
            }
            return new Mesh(vertices.ToArray(), uvs.ToArray(), indices.ToArray());
        }
    }
}