using Assimp;

namespace KEngine.Player;

public static class GameModelImporter
{
    public static float[] LoadTrianglePositions(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Model file was not found.", path);

        string extension = Path.GetExtension(path);
        if (string.Equals(extension, ".obj", StringComparison.OrdinalIgnoreCase))
            return ObjMeshLoader.LoadTrianglePositions(path);

        using var importer = new AssimpContext();
        var flags = PostProcessSteps.Triangulate |
                    PostProcessSteps.PreTransformVertices |
                    PostProcessSteps.JoinIdenticalVertices |
                    PostProcessSteps.SortByPrimitiveType;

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

        var positions = new List<float>(Math.Max(128, imported.Meshes.Sum(mesh => mesh.VertexCount) * 3));

        foreach (var mesh in imported.Meshes)
        {
            foreach (var face in mesh.Faces)
            {
                if (face.IndexCount < 3)
                    continue;

                // Triangulate is requested above; keep a fan fallback for unusual importers.
                for (int i = 1; i < face.IndexCount - 1; i++)
                {
                    Append(mesh.Vertices[face.Indices[0]], positions);
                    Append(mesh.Vertices[face.Indices[i]], positions);
                    Append(mesh.Vertices[face.Indices[i + 1]], positions);
                }
            }
        }

        if (positions.Count == 0)
            throw new InvalidDataException($"The imported model '{Path.GetFileName(path)}' contains no triangle vertices.");

        return positions.ToArray();
    }

    private static void Append(Assimp.Vector3D vertex, List<float> target)
    {
        target.Add(vertex.X);
        target.Add(vertex.Y);
        target.Add(vertex.Z);
    }
}
