using System.Security.Cryptography;

namespace LfsModCreator.Core;

public static class MaterialLibrary
{
    public static SceneMaterial Create(SceneModel scene, UndoRedoHistory history, string name, Action? refresh = null) =>
        Change(scene, history, "Create material", () =>
        {
            var clean = CleanName(name);
            if (scene.Materials.ContainsKey(clean)) throw new InvalidOperationException("A material with that name already exists.");
            var material = new SceneMaterial { Name = clean };
            scene.Materials.Add(clean, material);
            return material;
        }, refresh)!;

    public static SceneMaterial Duplicate(SceneModel scene, UndoRedoHistory history, SceneMaterial source, string name, Action? refresh = null) =>
        Change(scene, history, "Duplicate material", () =>
        {
            var clean = CleanName(name);
            if (scene.Materials.ContainsKey(clean)) throw new InvalidOperationException("A material with that name already exists.");
            var copy = Copy(source, clean, Guid.NewGuid().ToString("N"));
            scene.Materials.Add(clean, copy);
            return copy;
        }, refresh)!;

    public static void Rename(SceneModel scene, UndoRedoHistory history, SceneMaterial material, string name, Action? refresh = null) =>
        Change(scene, history, "Rename material", () =>
        {
            var clean = CleanName(name);
            if (scene.Materials.TryGetValue(clean, out var existing) && !ReferenceEquals(existing, material))
                throw new InvalidOperationException("A material with that name already exists.");
            var old = scene.Materials.First(pair => ReferenceEquals(pair.Value, material)).Key;
            scene.Materials.Remove(old); material.Name = clean; scene.Materials.Add(clean, material);
            foreach (var obj in scene.Objects.Where(o => string.Equals(o.MaterialName, old, StringComparison.OrdinalIgnoreCase))) obj.MaterialName = clean;
            return 0;
        }, refresh);

    public static void Apply(SceneModel scene, UndoRedoHistory history, SceneMaterial material, IEnumerable<SceneObject> objects, Action? refresh = null) =>
        Change(scene, history, "Apply material", () =>
        {
            foreach (var obj in objects.Where(scene.Objects.Contains)) obj.MaterialName = material.Name;
            return 0;
        }, refresh);

    public static void RemoveUnused(SceneModel scene, UndoRedoHistory history, SceneMaterial material, Action? refresh = null) =>
        Change(scene, history, "Remove unused material", () =>
        {
            if (scene.Objects.Any(o => string.Equals(o.MaterialName, material.Name, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("A material used by a scene object cannot be removed.");
            scene.Materials.Remove(material.Name);
            return 0;
        }, refresh);

    public static IReadOnlyList<SceneMaterial> Search(SceneModel scene, string query) =>
        scene.Materials.Values.Where(m => m.Name.Contains(query ?? "", StringComparison.OrdinalIgnoreCase)).OrderBy(m => m.Name).ToArray();

    public static IReadOnlyList<TextureDiagnostic> DiagnoseTextures(SceneModel scene, int smallDimension = 16, int largeDimension = 16384,CancellationToken cancellationToken=default)
    {
        var result = new List<TextureDiagnostic>();
        var references = scene.Materials.Values.SelectMany(m => new[]
        {
            (Material:m, Kind:"Diffuse", Path:m.DiffuseTexture, Resolved:m.ResolvedTexturePath),
            (Material:m, Kind:"Normal", Path:m.NormalTexture, Resolved:(string?)null),
            (Material:m, Kind:"Specular", Path:m.SpecularTexture, Resolved:(string?)null)
        }).Where(r => !string.IsNullOrWhiteSpace(r.Path)).ToArray();
        foreach (var material in scene.Materials.Values.Where(m => string.IsNullOrWhiteSpace(m.DiffuseTexture)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.Add(new("MATERIAL_NO_DIFFUSE", material.Name, null, "Material has no diffuse texture reference."));
        }
        foreach (var reference in references)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidate = reference.Resolved ?? reference.Path!;
            if (!File.Exists(candidate))
            {
                result.Add(new("TEXTURE_MISSING", reference.Material.Name, candidate, $"{reference.Kind} texture file is missing."));
                continue;
            }
            try
            {
                var info = new FileInfo(candidate);
                if (info.Length == 0) result.Add(new("TEXTURE_INVALID", reference.Material.Name, candidate, "Texture file is empty."));
                var extension=Path.GetExtension(candidate);if(!new[]{".png",".jpg",".jpeg",".bmp",".tga",".dds"}.Contains(extension,StringComparer.OrdinalIgnoreCase))result.Add(new("TEXTURE_FORMAT_UNRECOGNIZED",reference.Material.Name,candidate,$"The application has no declared decoder profile for '{extension}'. The file is not presumed invalid."));
                var size = ReadImageSize(candidate);
                if (size is { } dimensions)
                {
                    if(dimensions.Width<=0||dimensions.Height<=0)result.Add(new("TEXTURE_INVALID_DIMENSIONS",reference.Material.Name,candidate,"Image header reports invalid dimensions."));
                    if (dimensions.Width < smallDimension || dimensions.Height < smallDimension)
                        result.Add(new("TEXTURE_SMALL", reference.Material.Name, candidate, $"Image is {dimensions.Width}×{dimensions.Height}."));
                    if (dimensions.Width > largeDimension || dimensions.Height > largeDimension)
                        result.Add(new("TEXTURE_LARGE", reference.Material.Name, candidate, $"Image is {dimensions.Width}×{dimensions.Height}."));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { result.Add(new("TEXTURE_INVALID_REFERENCE", reference.Material.Name, candidate, ex.Message)); }
        }
        foreach (var group in references.Select(r => r.Resolved ?? r.Path!).Where(File.Exists)
                     .Distinct(StringComparer.OrdinalIgnoreCase).Select(path => (Path:path, Hash:Hash(path,cancellationToken)))
                     .Where(item => item.Hash is not null).GroupBy(item => item.Hash!, StringComparer.Ordinal))
            if (group.Count() > 1)
                foreach (var item in group) result.Add(new("TEXTURE_DUPLICATE_CONTENT", null, item.Path, "Another referenced file has identical content."));
        return result;
    }

    private static (int Width, int Height)? ReadImageSize(string path)
    {
        using var stream = File.OpenRead(path); Span<byte> header = stackalloc byte[32];
        if (stream.Read(header) < 24) return null;
        if (header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            return (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header[16..20]), System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header[20..24]));
        if (header[0] == 'B' && header[1] == 'M')
        {
            stream.Position = 18; Span<byte> bmp = stackalloc byte[8]; if (stream.Read(bmp) == 8) return (Math.Abs(BitConverter.ToInt32(bmp[..4])), Math.Abs(BitConverter.ToInt32(bmp[4..])));
        }
        return null;
    }
    private static string? Hash(string path,CancellationToken token) { try { using var stream = File.OpenRead(path);using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);var buffer=new byte[1024*1024];int read;while((read=stream.Read(buffer,0,buffer.Length))>0){token.ThrowIfCancellationRequested();hash.AppendData(buffer,0,read);}return Convert.ToHexString(hash.GetHashAndReset()); } catch(OperationCanceledException){throw;}catch { return null; } }
    private static string CleanName(string name) => string.IsNullOrWhiteSpace(name) ? throw new ArgumentException("Material name cannot be empty.") : name.Trim();
    private static SceneMaterial Copy(SceneMaterial m, string name, string id)
    {
        var copy=new SceneMaterial
        {
            Id=id, Name=name, DiffuseTexture=m.DiffuseTexture, ResolvedTexturePath=m.ResolvedTexturePath, NormalTexture=m.NormalTexture,
            SpecularTexture=m.SpecularTexture, DiffuseColor=[..m.DiffuseColor], AmbientColor=[..m.AmbientColor], SpecularColor=[..m.SpecularColor],
            Shininess=m.Shininess, Opacity=m.Opacity, IlluminationModel=m.IlluminationModel, UvScaleU=m.UvScaleU, UvScaleV=m.UvScaleV,
            UvOffsetU=m.UvOffsetU, UvOffsetV=m.UvOffsetV, UvRotationDegrees=m.UvRotationDegrees
        };
        foreach(var pair in m.UnsupportedProperties)copy.UnsupportedProperties[pair.Key]=pair.Value;
        return copy;
    }
    private static T? Change<T>(SceneModel scene, UndoRedoHistory history, string label, Func<T> mutation, Action? refresh)
    {
        var before = Capture(scene); var result = mutation(); var after = Capture(scene);
        history.Record(label, () => { Restore(scene, before); refresh?.Invoke(); }, () => { Restore(scene, after); refresh?.Invoke(); });
        refresh?.Invoke(); return result;
    }
    private sealed record State(Dictionary<string, SceneMaterial> Materials, Dictionary<SceneObject, string?> Assignments);
    private static State Capture(SceneModel scene) => new(scene.Materials.ToDictionary(p => p.Key, p => Copy(p.Value, p.Value.Name, p.Value.Id), StringComparer.OrdinalIgnoreCase), scene.Objects.ToDictionary(o => o, o => o.MaterialName));
    private static void Restore(SceneModel scene, State snapshot)
    {
        scene.Materials.Clear(); foreach (var pair in snapshot.Materials) scene.Materials.Add(pair.Key, Copy(pair.Value, pair.Value.Name, pair.Value.Id));
        foreach (var pair in snapshot.Assignments) pair.Key.MaterialName = pair.Value;
    }
}

public sealed record TextureDiagnostic(string Code, string? Material, string? Path, string Message);
