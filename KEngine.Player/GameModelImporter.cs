using System.Numerics;
using Assimp;

namespace KEngine.Player;

public sealed record ImportedRenderMesh(float[] Vertices, string? DiffuseTexturePath, Vector4 DiffuseColor);

public static class GameModelImporter
{
    // Interleaved vertex layout: position (3), UV (2), normal (3).
    public static IReadOnlyList<ImportedRenderMesh> LoadRenderMeshes(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Model file was not found.", path);

        using var importer = new AssimpContext();
        var flags = PostProcessSteps.Triangulate |
                    PostProcessSteps.PreTransformVertices |
                    PostProcessSteps.JoinIdenticalVertices |
                    PostProcessSteps.SortByPrimitiveType |
                    PostProcessSteps.GenerateSmoothNormals |
                    PostProcessSteps.FlipUVs;

        Scene imported;
        try
        {
            imported = importer.ImportFile(path, flags);
        }
        catch (Exception ex)
        {
            throw new InvalidDataException($"Assimp could not import '{Path.GetFileName(path)}': {ex.Message}", ex);
        }

        if (imported is null || !imported.HasMeshes)
            throw new InvalidDataException($"No renderable meshes were found in '{Path.GetFileName(path)}'.");

        var result = new List<ImportedRenderMesh>();
        foreach (var mesh in imported.Meshes)
        {
            var vertices = new List<float>(Math.Max(128, mesh.VertexCount * 24));
            bool hasUv = mesh.HasTextureCoords(0);
            bool hasNormals = mesh.HasNormals;

            foreach (var face in mesh.Faces)
            {
                if (face.IndexCount < 3) continue;
                for (int i = 1; i < face.IndexCount - 1; i++)
                {
                    AppendVertex(face.Indices[0]);
                    AppendVertex(face.Indices[i]);
                    AppendVertex(face.Indices[i + 1]);
                }
            }

            if (vertices.Count == 0) continue;

            string? texturePath = null;
            var diffuse = new Vector4(1f, 1f, 1f, 1f);
            if (mesh.MaterialIndex >= 0 && mesh.MaterialIndex < imported.Materials.Count)
            {
                var material = imported.Materials[mesh.MaterialIndex];
                if (material.HasTextureDiffuse && !string.IsNullOrWhiteSpace(material.TextureDiffuse.FilePath))
                    texturePath = material.TextureDiffuse.FilePath;
                if (material.HasColorDiffuse)
                {
                    var color = material.ColorDiffuse;
                    diffuse = new Vector4(color.R, color.G, color.B, color.A);
                }
            }

            result.Add(new ImportedRenderMesh(vertices.ToArray(), texturePath, diffuse));

            void AppendVertex(int index)
            {
                var position = mesh.Vertices[index];
                vertices.Add(position.X); vertices.Add(position.Y); vertices.Add(position.Z);
                if (hasUv)
                {
                    var uv = mesh.TextureCoordinateChannels[0][index];
                    vertices.Add(uv.X); vertices.Add(uv.Y);
                }
                else { vertices.Add(0f); vertices.Add(0f); }

                if (hasNormals)
                {
                    var normal = mesh.Normals[index];
                    vertices.Add(normal.X); vertices.Add(normal.Y); vertices.Add(normal.Z);
                }
                else { vertices.Add(0f); vertices.Add(1f); vertices.Add(0f); }
            }
        }

        if (result.Count == 0)
            throw new InvalidDataException($"The imported model '{Path.GetFileName(path)}' contains no triangle vertices.");

        return result;
    }

    public static float[] LoadTrianglePositions(string path)
    {
        var meshes = LoadRenderMeshes(path);
        var positions = new List<float>();
        foreach (var mesh in meshes)
        {
            for (int i = 0; i < mesh.Vertices.Length; i += 8)
            {
                positions.Add(mesh.Vertices[i]);
                positions.Add(mesh.Vertices[i + 1]);
                positions.Add(mesh.Vertices[i + 2]);
            }
        }
        return positions.ToArray();
    }
}
