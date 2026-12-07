using System.Globalization;
using LfsModCreator.Core;

namespace LfsModCreator.Importers;

/// <summary>Imports OBJ geometry and its MTL diffuse materials without changing source files.</summary>
public sealed class ObjImporter
{
    public async Task<SceneModel> ImportAsync(string path, CancellationToken cancellationToken = default)
    {
        var fullPath = Path.GetFullPath(path);
        if(!File.Exists(fullPath))throw new FileNotFoundException("OBJ file was not found.",fullPath);
        if(!string.Equals(Path.GetExtension(fullPath),".obj",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Select an .obj file.");
        var directory = Path.GetDirectoryName(fullPath)!;
        var scene = new SceneModel { SourcePath = fullPath };
        scene.SourceFiles.Add(fullPath);
        var vertices = new List<float[]>();
        var texCoords = new List<float[]>();
        var normals = new List<float[]>();
        SceneObject? current = null;
        string? material = null;

        using var reader=new StreamReader(new FileStream(fullPath,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous|FileOptions.SequentialScan));
        while(await reader.ReadLineAsync(cancellationToken) is{} raw)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            switch (parts[0])
            {
                case "v" when parts.Length >= 4:
                    vertices.Add([F(parts[1]), F(parts[2]), F(parts[3])]); break;
                case "vt" when parts.Length >= 3:
                    texCoords.Add([F(parts[1]), F(parts[2])]); break;
                case "vn" when parts.Length >= 4:
                    normals.Add([F(parts[1]), F(parts[2]), F(parts[3])]); break;
                case "mtllib" when parts.Length >= 2:
                    var mtlPath = Path.GetFullPath(Path.Combine(directory, string.Join(' ', parts.Skip(1))));
                    if (File.Exists(mtlPath)){await ReadMtlAsync(mtlPath, scene, cancellationToken);TextureResolver.Resolve(scene,Path.GetDirectoryName(mtlPath)!,cancellationToken);}
                    break;
                case "o": case "g":
                    var name = parts.Length > 1 ? string.Join(' ', parts.Skip(1)) : "Object";
                    if (current is null || current.Positions.Count == 0) { current = NewObject(name, material); scene.Objects.Add(current); }
                    else { current = NewObject(name, material); scene.Objects.Add(current); }
                    break;
                case "usemtl" when parts.Length > 1:
                    material = string.Join(' ', parts.Skip(1));
                    current ??= AddObject(scene, "Object", material);
                    if (current.Positions.Count > 0) current = AddObject(scene, current.Name, material);
                    current.MaterialName = material;
                    break;
                case "f" when parts.Length >= 4:
                    current ??= AddObject(scene, "Object", material);
                    var face = new List<(float[] Position, float[]? Uv, float[]? Normal)>();
                    foreach (var token in parts.Skip(1))
                    {
                        var components = token.Split('/');
                        if (!TryIndex(components[0], vertices.Count, out var vi)) { face.Clear(); break; }
                        float[]? uv = components.Length > 1 && components[1].Length > 0 && TryIndex(components[1], texCoords.Count, out var ti) ? texCoords[ti] : null;
                        float[]? normal = components.Length > 2 && components[2].Length > 0 && TryIndex(components[2], normals.Count, out var ni) ? normals[ni] : null;
                        face.Add((vertices[vi], uv, normal));
                    }
                    // Expand each polygon corner so independent OBJ indices and UV seams survive.
                    var faceIndices = new List<int>(face.Count);
                    foreach (var corner in face)
                    {
                        faceIndices.Add(current.Positions.Count);
                        current.Positions.Add(corner.Position);
                        current.TextureCoordinates.Add(corner.Uv);
                        current.Normals.Add(corner.Normal);
                    }
                    for (var i = 1; i + 1 < faceIndices.Count; i++) { current.TriangleIndices.Add(faceIndices[0]); current.TriangleIndices.Add(faceIndices[i]); current.TriangleIndices.Add(faceIndices[i + 1]); }
                    break;
            }
        }
        scene.Objects.RemoveAll(x => x.TriangleIndices.Count == 0);
        TextureResolver.Resolve(scene, directory, cancellationToken);
        return scene;
    }

    private static float F(string value) => float.Parse(value, CultureInfo.InvariantCulture);
    private static SceneObject NewObject(string name, string? material) => new() { Name = name, MaterialName = material };
    private static SceneObject AddObject(SceneModel model, string name, string? material) { var item = NewObject(name, material); model.Objects.Add(item); return item; }

    private static async Task ReadMtlAsync(string path, SceneModel scene, CancellationToken token)
    {
        SceneMaterial? current = null;
        using var reader=new StreamReader(new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,32768,FileOptions.Asynchronous|FileOptions.SequentialScan));
        while(await reader.ReadLineAsync(token) is{} raw)
        {
            var p = raw.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length == 0 || p[0].StartsWith('#')) continue;
            if (p[0] == "newmtl" && p.Length > 1)
            {
                current = new SceneMaterial { Name = string.Join(' ', p.Skip(1)) };
                scene.Materials[current.Name] = current;
            }
            else if (current is not null && p[0] == "Kd" && p.Length >= 4)
                current.DiffuseColor = [F(p[1]), F(p[2]), F(p[3])];
            else if (current is not null && p[0] == "Ka" && p.Length >= 4) current.AmbientColor = [F(p[1]), F(p[2]), F(p[3])];
            else if (current is not null && p[0] == "Ks" && p.Length >= 4) current.SpecularColor = [F(p[1]), F(p[2]), F(p[3])];
            else if (current is not null && p[0] == "Ns" && p.Length >= 2) current.Shininess = F(p[1]);
            else if (current is not null && p[0] == "d" && p.Length >= 2) current.Opacity = Math.Clamp(F(p[1]), 0, 1);
            else if (current is not null && p[0] == "Tr" && p.Length >= 2) current.Opacity = Math.Clamp(1 - F(p[1]), 0, 1);
            else if (current is not null && p[0] == "illum" && p.Length >= 2 && int.TryParse(p[1], out var illum)) current.IlluminationModel = illum;
            else if (current is not null && (p[0].Equals("map_Kd",StringComparison.OrdinalIgnoreCase))) current.DiffuseTexture = MapFilename(p);
            else if (current is not null && (p[0].Equals("map_Bump",StringComparison.OrdinalIgnoreCase)||p[0].Equals("bump",StringComparison.OrdinalIgnoreCase))) current.NormalTexture = MapFilename(p);
            else if (current is not null && p[0].Equals("map_Ks",StringComparison.OrdinalIgnoreCase)) current.SpecularTexture = MapFilename(p);
            else if (current is not null) current.UnsupportedProperties[p[0]] = string.Join(' ', p.Skip(1));
        }
    }

    private static string MapFilename(string[] parts)
    {
        // Preserve ordinary filenames with spaces; skip the common MTL map options.
        var i = 1;
        while (i < parts.Length && parts[i].StartsWith('-'))
        {
            var option = parts[i++];
            var count = option is "-o" or "-s" or "-t" ? Math.Min(3, parts.Length - i) : 1;
            i += count;
        }
        return string.Join(' ', parts.Skip(i));
    }

    private static bool TryIndex(string text, int count, out int index)
    {
        index = -1;
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var raw) || raw == 0) return false;
        index = raw > 0 ? raw - 1 : count + raw;
        return index >= 0 && index < count;
    }

}
