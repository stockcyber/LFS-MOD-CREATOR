using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LfsModCreator.Core;

namespace LfsModCreator.Importers;

public sealed class ObjExportOptions
{
    public required string OutputPath { get; init; }
    public IReadOnlyCollection<string>? SelectedObjectIds { get; init; }
    public bool VisibleOnly { get; init; }
    public bool IncludeMaterials { get; init; } = true;
    public bool CopyTextures { get; init; } = true;
    public bool ApplyTransforms { get; init; } = true;
    public bool OverwriteExisting { get; init; }
    public string? ProjectDirectory { get; init; }
}

public sealed record ObjExportProgress(string Stage, int Completed, int Total);
public sealed record ObjExportResult(string ObjPath, string? MtlPath, int ObjectCount, int TriangleCount, IReadOnlyList<string> CopiedTextures, IReadOnlyList<string> MissingTextures);

/// <summary>Exports the editor's triangulated scene as Wavefront OBJ/MTL without editing source assets.</summary>
public static class ObjExporter
{
    public static ObjExportResult Export(SceneModel scene, ObjExportOptions options, IProgress<ObjExportProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scene); ArgumentNullException.ThrowIfNull(options);
        var output = Path.GetFullPath(options.OutputPath);
        if (!string.Equals(Path.GetExtension(output), ".obj", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("OBJ export requires an .obj file name.");
        var folder = Path.GetDirectoryName(output) ?? throw new InvalidDataException("The output folder is invalid.");
        Directory.CreateDirectory(folder);
        var stem = Path.GetFileNameWithoutExtension(output);
        var mtlPath = Path.Combine(folder, stem + ".mtl");
        var stagingDirectory = Path.Combine(folder, ".lfs-export-" + Guid.NewGuid().ToString("N"));
        var stagedObjPath = Path.Combine(stagingDirectory, stem + ".obj");
        var stagedMtlPath = Path.Combine(stagingDirectory, stem + ".mtl");
        var selected = options.SelectedObjectIds?.ToHashSet(StringComparer.Ordinal);
        var objects = scene.Objects.Where(o => (selected is null || selected.Contains(o.Id)) && (!options.VisibleOnly || SceneOrganization.IsVisible(scene, o))).ToArray();
        if (objects.Length == 0) throw new InvalidOperationException("There are no objects matching the export options.");
        if (objects.Any(o => o.TriangleIndices.Count % 3 != 0 || o.TriangleIndices.Any(i => i < 0 || i >= o.Positions.Count))) throw new InvalidDataException("The scene contains invalid or non-triangulated geometry.");
        if (objects.Any(o => o.Positions.Any(p => p.Length < 3 || p.Take(3).Any(v => !float.IsFinite(v))) || o.TextureCoordinates.Any(uv => uv is not null && uv.Take(2).Any(v => !float.IsFinite(v))) || o.Normals.Any(n => n is not null && n.Take(3).Any(v => !float.IsFinite(v)))))
            throw new InvalidDataException("The scene contains non-finite vertex, UV or normal values and cannot be exported safely.");
        if (options.ApplyTransforms && objects.Any(o => o.Position.Take(3).Concat(o.RotationDegrees.Take(3)).Concat(o.Scale.Take(3)).Any(v => !float.IsFinite(v))))
            throw new InvalidDataException("An object has a non-finite transform and cannot be exported with transforms applied.");
        var copyTextures = new List<string>();
        var missingTextures = new List<string>();
        var stagedTextures = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var outputTextureDirectory = Path.Combine(folder, stem + "_textures");
        if (!options.OverwriteExisting && (File.Exists(output) || (options.IncludeMaterials && File.Exists(mtlPath)))) throw new IOException("One or more export files already exist. Confirm overwrite in the export window to replace them.");

        var materials = objects.Select(o => o.MaterialName).Where(n => n is not null).Distinct(StringComparer.OrdinalIgnoreCase).Select(n => scene.Materials.GetValueOrDefault(n!)).Where(m => m is not null).Cast<SceneMaterial>().ToArray();
        var materialNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); var usedMaterialNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var material in materials) { var baseName = SafeName(material.Name); var exportedName = baseName; var suffix = 2; while (!usedMaterialNames.Add(exportedName)) exportedName = $"{baseName}_{suffix++}"; materialNames[material.Name] = exportedName; }
        var textureNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (options.IncludeMaterials && options.CopyTextures)
            {
                foreach (var material in materials)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    foreach (var reference in TextureReferences(material))
                    {
                        var source = ResolveTexture(reference.Path, options.ProjectDirectory, scene.SourcePath)
                            ?? (reference.FallbackPath is null ? null : ResolveTexture(reference.FallbackPath, options.ProjectDirectory, scene.SourcePath));
                        if (source is null) { missingTextures.Add(Path.GetFileName(reference.Path)); continue; }
                        using var textureStream = File.OpenRead(source);
                        var fullHash = Convert.ToHexString(SHA256.HashData(textureStream));
                        var hash = fullHash[..8].ToLowerInvariant();
                        var targetName = Path.GetFileName(source);
                        var target = Path.Combine(outputTextureDirectory, targetName);
                        var collision = stagedTextures.TryGetValue(target, out var stagedExisting);
                        if(collision)
                        {
                            using var prior=File.OpenRead(stagedExisting!);
                            if(Convert.ToHexString(SHA256.HashData(prior))!=fullHash){targetName=Path.GetFileNameWithoutExtension(source)+"_"+hash+Path.GetExtension(source);target=Path.Combine(outputTextureDirectory,targetName);}
                        }
                        if(File.Exists(target)&&!options.OverwriteExisting)
                        {
                            using var existing=File.OpenRead(target);
                            if(Convert.ToHexString(SHA256.HashData(existing))!=fullHash){targetName=Path.GetFileNameWithoutExtension(source)+"_"+hash+Path.GetExtension(source);target=Path.Combine(outputTextureDirectory,targetName);}
                        }
                        if (!File.Exists(target) || options.OverwriteExisting || stagedTextures.ContainsKey(target))
                        {
                            Directory.CreateDirectory(stagingDirectory);
                            var stagedTexture = Path.Combine(stagingDirectory, targetName);
                            File.Copy(source, stagedTexture, true);
                            stagedTextures[target] = stagedTexture;
                        }
                        textureNames[reference.Path] = Path.GetRelativePath(folder, target).Replace('\\', '/');
                        if (!copyTextures.Contains(target, StringComparer.OrdinalIgnoreCase)) copyTextures.Add(target);
                    }
                }
            }
            else if (options.IncludeMaterials)
            {
                foreach (var material in materials)
                    foreach (var reference in TextureReferences(material))
                        if ((ResolveTexture(reference.Path, options.ProjectDirectory, scene.SourcePath)
                            ?? (reference.FallbackPath is null ? null : ResolveTexture(reference.FallbackPath, options.ProjectDirectory, scene.SourcePath))) is { } source)
                            textureNames[reference.Path] = Path.GetRelativePath(folder, source).Replace('\\', '/');
                        else missingTextures.Add(Path.GetFileName(reference.Path));
            }
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(stagingDirectory);
            if (options.IncludeMaterials)
            {
                WriteMtl(stagedMtlPath, materials, textureNames, materialNames, options.CopyTextures, cancellationToken);
            }
            using (var writer = new StreamWriter(new FileStream(stagedObjPath, FileMode.CreateNew, FileAccess.Write, FileShare.None), new UTF8Encoding(false)))
            {
                writer.WriteLine($"# Exported by LFS Mod Creator; coordinates are preserved in the scene's current axis convention.");
                if (options.IncludeMaterials) writer.WriteLine($"mtllib {Path.GetFileName(mtlPath)}");
                var vertexOffset = 0; var uvOffset = 0; var normalOffset = 0;
                for (var objectIndex = 0; objectIndex < objects.Length; objectIndex++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var obj = objects[objectIndex];
                    writer.WriteLine($"o {SafeName(obj.Name)}");
                    var positions = options.ApplyTransforms ? SceneTransforms.GetTransformedPositions(obj) : obj.Positions.ToArray();
                    foreach (var p in positions) writer.WriteLine(FormattableString.Invariant($"v {p[0]:R} {p[1]:R} {p[2]:R}"));
                    foreach (var uv in obj.TextureCoordinates) writer.WriteLine(uv is { Length: >= 2 } ? FormattableString.Invariant($"vt {uv[0]:R} {uv[1]:R}") : "vt 0 0");
                    var transformedNormals = options.ApplyTransforms ? obj.Normals.Select(n => TransformNormal(obj, n)).ToArray() : obj.Normals.ToArray();
                    foreach (var normal in transformedNormals) if (normal is { Length: >= 3 }) writer.WriteLine(FormattableString.Invariant($"vn {normal[0]:R} {normal[1]:R} {normal[2]:R}"));
                    if (options.IncludeMaterials && obj.MaterialName is { } matName && materialNames.TryGetValue(matName, out var exportedMaterialName)) writer.WriteLine($"usemtl {exportedMaterialName}");
                    for (var i = 0; i < obj.TriangleIndices.Count; i += 3)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var a = obj.TriangleIndices[i]; var b = obj.TriangleIndices[i + 1]; var c = obj.TriangleIndices[i + 2];
                        if (options.ApplyTransforms && obj.Scale.Take(3).Aggregate(1f, (v, x) => v * x) < 0) (b, c) = (c, b);
                        writer.Write("f");
                        foreach (var index in new[] { a, b, c })
                        {
                            var positionIndex = vertexOffset + index + 1;
                            var hasUv = index < obj.TextureCoordinates.Count && obj.TextureCoordinates[index] is { Length: >= 2 };
                            var normalIndex = transformedNormals.Take(index + 1).Count(n => n is { Length: >= 3 });
                            var hasNormal = index < transformedNormals.Length && transformedNormals[index] is { Length: >= 3 };
                            if (hasUv && hasNormal) writer.Write($" {positionIndex}/{uvOffset + index + 1}/{normalOffset + normalIndex}");
                            else if (hasUv) writer.Write($" {positionIndex}/{uvOffset + index + 1}");
                            else if (hasNormal) writer.Write($" {positionIndex}//{normalOffset + normalIndex}");
                            else writer.Write($" {positionIndex}");
                        }
                        writer.WriteLine();
                    }
                    vertexOffset += obj.Positions.Count;
                    uvOffset += obj.TextureCoordinates.Count;
                    normalOffset += transformedNormals.Count(n => n is { Length: >= 3 });
                    progress?.Report(new("Writing OBJ", objectIndex + 1, objects.Length));
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var (target, staged) in stagedTextures) { Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.Move(staged, target, options.OverwriteExisting); }
            if (options.IncludeMaterials) File.Move(stagedMtlPath, mtlPath, options.OverwriteExisting);
            File.Move(stagedObjPath, output, options.OverwriteExisting);
            return new(output, options.IncludeMaterials ? mtlPath : null, objects.Length, objects.Sum(o => o.TriangleIndices.Count / 3), copyTextures, missingTextures.Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        }
        finally
        {
            try { if (Directory.Exists(stagingDirectory)) Directory.Delete(stagingDirectory, true); }
            catch (Exception cleanup) { AppLog.Write("ERROR", "OBJ export cleanup", "Could not remove temporary staging data.", cleanup); }
        }
    }

    private static void WriteMtl(string path, IEnumerable<SceneMaterial> materials, IReadOnlyDictionary<string, string> textureNames, IReadOnlyDictionary<string,string> materialNames, bool omitUnresolvedMaps, CancellationToken token)
    {
        using var writer = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None), new UTF8Encoding(false));
        foreach (var m in materials)
        {
            token.ThrowIfCancellationRequested();
            writer.WriteLine($"newmtl {materialNames[m.Name]}");
            writer.WriteLine(FormattableString.Invariant($"Ka {Color(m.AmbientColor, 0)} {Color(m.AmbientColor, 1)} {Color(m.AmbientColor, 2)}"));
            writer.WriteLine(FormattableString.Invariant($"Kd {Color(m.DiffuseColor, 0, 0.72f)} {Color(m.DiffuseColor, 1, 0.72f)} {Color(m.DiffuseColor, 2, 0.72f)}"));
            writer.WriteLine(FormattableString.Invariant($"Ks {Color(m.SpecularColor, 0)} {Color(m.SpecularColor, 1)} {Color(m.SpecularColor, 2)}"));
            writer.WriteLine(FormattableString.Invariant($"Ns {Math.Clamp(m.Shininess, 0, 1000):R}"));
            writer.WriteLine(FormattableString.Invariant($"d {Math.Clamp(m.Opacity, 0, 1):R}"));
            writer.WriteLine($"illum {m.IlluminationModel ?? (m.Shininess > 0 ? 2 : 1)}");
            if (m.DiffuseTexture is { } diffuse && textureNames.TryGetValue(diffuse, out var map)) writer.WriteLine($"map_Kd {map}");
            if (m.NormalTexture is { } normal && textureNames.TryGetValue(normal, out var normalMap)) writer.WriteLine($"map_Bump {normalMap}");
            if (m.SpecularTexture is { } specular && textureNames.TryGetValue(specular, out var specularMap)) writer.WriteLine($"map_Ks {specularMap}");
            foreach(var property in m.UnsupportedProperties)
            {
                if(property.Key.StartsWith("map_",StringComparison.OrdinalIgnoreCase))
                {
                    var mapPath=ExtractMapPath(property.Value);if(string.IsNullOrWhiteSpace(mapPath))continue;
                    if(textureNames.TryGetValue(mapPath,out var copied))writer.WriteLine($"{property.Key} {ReplaceMapPath(property.Value,copied)}");
                    else if(!omitUnresolvedMaps)writer.WriteLine($"{property.Key} {property.Value}");
                }
                else if(!property.Key.Any(char.IsWhiteSpace)&&!property.Value.Contains('\n')&&!property.Value.Contains('\r'))writer.WriteLine($"{property.Key} {property.Value}");
            }
            writer.WriteLine();
        }
    }

    private static string Color(float[] values, int index, float fallback = 0) => Math.Clamp(values.Length > index && float.IsFinite(values[index]) ? values[index] : fallback, 0, 1).ToString("R", CultureInfo.InvariantCulture);
    private static string SafeName(string value) { var s = new string(value.Select(c => char.IsControl(c) || char.IsWhiteSpace(c) ? '_' : c).ToArray()); return string.IsNullOrWhiteSpace(s) ? "unnamed" : s; }
    internal static IEnumerable<(string Path, string Slot, string? FallbackPath)> TextureReferences(SceneMaterial material)
    {
        if (material.DiffuseTexture is { Length: > 0 } diffuse) yield return (diffuse, "diffuse", material.ResolvedTexturePath is { Length: > 0 } resolved && !string.Equals(diffuse,resolved,StringComparison.OrdinalIgnoreCase) ? resolved : null);
        else if (material.ResolvedTexturePath is { Length: > 0 } resolved) yield return (resolved, "diffuse", null);
        if (material.NormalTexture is { Length: > 0 } normal) yield return (normal, "normal", null);
        if (material.SpecularTexture is { Length: > 0 } specular) yield return (specular, "specular", null);
        foreach(var map in material.UnsupportedProperties.Where(p=>p.Key.StartsWith("map_",StringComparison.OrdinalIgnoreCase)))if(ExtractMapPath(map.Value) is {Length:>0} path)yield return(path,map.Key,null);
    }
    internal static string? ExtractMapPath(string value)
    {
        var parts=value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);var i=0;
        while(i<parts.Length&&parts[i].StartsWith('-')){var option=parts[i++];i+=option is "-o" or "-s" or "-t"?Math.Min(3,parts.Length-i):1;}
        return i<parts.Length?string.Join(' ',parts.Skip(i)):null;
    }
    internal static string ReplaceMapPath(string value,string path){var old=ExtractMapPath(value);if(old is null)return path;var index=value.LastIndexOf(old,StringComparison.Ordinal);return index<0?path:value[..index]+path+value[(index+old.Length)..];}
    private static string? ResolveTexture(string reference, string? projectDirectory, string? sourcePath)
    {
        if (Path.IsPathRooted(reference) && File.Exists(reference)) return Path.GetFullPath(reference);
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(projectDirectory)) candidates.Add(Path.Combine(projectDirectory, reference));
        if (!string.IsNullOrWhiteSpace(sourcePath)) candidates.Add(Path.Combine(Path.GetDirectoryName(sourcePath)!, reference));
        foreach (var candidate in candidates) if (File.Exists(candidate)) return Path.GetFullPath(candidate);
        return null;
    }
    private static float[]? TransformNormal(SceneObject obj, float[]? normal)
    {
        if (normal is not { Length: >= 3 } || normal.Take(3).Any(v => !float.IsFinite(v))) return normal;
        var x = Math.Abs(obj.Scale[0]) < 1e-8f ? 0 : normal[0] / obj.Scale[0]; var y = Math.Abs(obj.Scale[1]) < 1e-8f ? 0 : normal[1] / obj.Scale[1]; var z = Math.Abs(obj.Scale[2]) < 1e-8f ? 0 : normal[2] / obj.Scale[2];
        var rx = obj.RotationDegrees[0] * MathF.PI / 180; var ry = obj.RotationDegrees[1] * MathF.PI / 180; var rz = obj.RotationDegrees[2] * MathF.PI / 180;
        var y1 = y * MathF.Cos(rx) - z * MathF.Sin(rx); var z1 = y * MathF.Sin(rx) + z * MathF.Cos(rx); var x2 = x * MathF.Cos(ry) + z1 * MathF.Sin(ry); var z2 = -x * MathF.Sin(ry) + z1 * MathF.Cos(ry); var nx = x2 * MathF.Cos(rz) - y1 * MathF.Sin(rz); var ny = x2 * MathF.Sin(rz) + y1 * MathF.Cos(rz); var length = MathF.Sqrt(nx * nx + ny * ny + z2 * z2);
        return length > 1e-12f ? [nx / length, ny / length, z2 / length] : [0, 0, 0];
    }
}
