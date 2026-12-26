using System.Globalization;
using System.Numerics;

namespace KEngine.Editor;

internal static class ObjMeshLoader
{
    public static float[] LoadTrianglePositions(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("OBJ file was not found.", path);

        var positions = new List<Vector3>();
        var triangles = new List<float>();

        foreach (string rawLine in File.ReadLines(path))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            string[] parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
                continue;

            if (parts[0] == "v")
            {
                if (parts.Length < 4 ||
                    !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) ||
                    !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) ||
                    !float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
                    throw new InvalidDataException($"Invalid vertex in OBJ file: {rawLine}");

                positions.Add(new Vector3(x, y, z));
            }
            else if (parts[0] == "f")
            {
                if (parts.Length < 4)
                    throw new InvalidDataException($"A face must have at least three vertices: {rawLine}");

                var face = new List<int>(parts.Length - 1);
                for (int i = 1; i < parts.Length; i++)
                {
                    string vertexIndexText = parts[i].Split('/')[0];
                    if (!int.TryParse(vertexIndexText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) || index == 0)
                        throw new InvalidDataException($"Invalid face index in OBJ file: {rawLine}");

                    int resolvedIndex = index > 0 ? index - 1 : positions.Count + index;
                    if (resolvedIndex < 0 || resolvedIndex >= positions.Count)
                        throw new InvalidDataException($"Face references a vertex that does not exist: {rawLine}");

                    face.Add(resolvedIndex);
                }

                // OBJ supports polygons; fan-triangulate them for the GPU.
                for (int i = 1; i < face.Count - 1; i++)
                {
                    Append(positions[face[0]], triangles);
                    Append(positions[face[i]], triangles);
                    Append(positions[face[i + 1]], triangles);
                }
            }
        }

        if (positions.Count == 0 || triangles.Count == 0)
            throw new InvalidDataException("The OBJ file contains no renderable triangle faces.");

        return triangles.ToArray();
    }

    private static void Append(Vector3 value, List<float> target)
    {
        target.Add(value.X);
        target.Add(value.Y);
        target.Add(value.Z);
    }
}
