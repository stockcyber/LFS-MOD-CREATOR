using System.Globalization;
using System.Security.Cryptography;
using LfsModCreator.Core;

namespace LfsModCreator.Importers;

public enum LfsAxisDirection { PositiveX, NegativeX, PositiveY, NegativeY, PositiveZ, NegativeZ }
public sealed record LfsLodExport(string Name, LfsLodRole Role, IReadOnlyCollection<string> ObjectIds);
public sealed record LfsPreparationExportOptions(string OutputDirectory, float UnitsToMetres = 1, LfsAxisDirection SourceForward = LfsAxisDirection.NegativeZ, LfsAxisDirection SourceUp = LfsAxisDirection.PositiveY, bool Overwrite = false, bool IncludeMaterials = true, bool CopyTextures = true, IReadOnlyList<string>? AdditionalTexturePaths = null);
public sealed record LfsPreparationExportResult(IReadOnlyList<string> ObjFiles, IReadOnlyList<string> MtlFiles, IReadOnlyList<string> CopiedTextures, IReadOnlyList<string> Objects, IReadOnlyList<LfsPreparationIssue> Issues);

/// <summary>Writes documented OBJ intermediates; it does not write native LFS formats.</summary>
public static class LfsPreparationExporter
{
    public static LfsPreparationExportResult Export(SceneModel scene, IEnumerable<LfsLodExport> lods, LfsPreparationExportOptions options, string? projectDirectory = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scene); ArgumentNullException.ThrowIfNull(lods);
        if (!float.IsFinite(options.UnitsToMetres) || options.UnitsToMetres <= 0) throw new ArgumentOutOfRangeException(nameof(options.UnitsToMetres));
        var basis = BuildBasis(options.SourceForward, options.SourceUp);
        var root = Path.GetFullPath(options.OutputDirectory); var files = new List<string>(); var mtls = new List<string>(); var textures = new List<string>(); var included = new HashSet<string>(StringComparer.Ordinal); var issues = new List<LfsPreparationIssue>();
        var textureDirectory=Path.Combine(root,"TEXTURES");var textureByHash=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (var lod in lods)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var objects = scene.Objects.Where(o => lod.ObjectIds.Contains(o.Id)).ToArray();
            if (objects.Length == 0) continue;
            var dir = Path.Combine(root, "GEOMETRY", lod.Name); Directory.CreateDirectory(dir);
            var target = Path.Combine(dir, lod.Name + ".obj");
            var targetMtl = Path.Combine(root,"MATERIALS",lod.Name+".mtl");
            if (!options.Overwrite && (File.Exists(target)||options.IncludeMaterials&&File.Exists(targetMtl))) throw new IOException($"One or more export files already exist for {lod.Name}.");
            var tempDir = Path.Combine(dir, ".lfs-prep-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(tempDir);
            try
            {
                var intermediate = Path.Combine(tempDir, lod.Name + ".obj");
                var objResult=ObjExporter.Export(scene, new ObjExportOptions { OutputPath = intermediate, SelectedObjectIds = objects.Select(o => o.Id).ToArray(), IncludeMaterials = options.IncludeMaterials, CopyTextures = options.IncludeMaterials, ApplyTransforms = true, ProjectDirectory = projectDirectory, OverwriteExisting = true }, cancellationToken: cancellationToken);
                var lines = File.ReadAllLines(intermediate);
                for (var i = 0; i < lines.Length; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var parts = lines[i].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if(parts.Length>=2&&parts[0]=="mtllib"){lines[i]=$"mtllib ../../MATERIALS/{lod.Name}.mtl";continue;}
                    if (parts.Length < 4 || parts[0] is not ("v" or "vn")) continue;
                    var v = new[] { float.Parse(parts[1], CultureInfo.InvariantCulture), float.Parse(parts[2], CultureInfo.InvariantCulture), float.Parse(parts[3], CultureInfo.InvariantCulture) };
                    var x = Dot(basis.Right, v); var y = Dot(basis.Forward, v); var z = Dot(basis.Up, v);
                    if (parts[0] == "v") { x *= options.UnitsToMetres; y *= options.UnitsToMetres; z *= options.UnitsToMetres; }
                    else { var length = MathF.Sqrt(x*x+y*y+z*z); if (length > 1e-12f) { x/=length; y/=length; z/=length; } }
                    lines[i] = FormattableString.Invariant($"{parts[0]} {x:R} {y:R} {z:R}");
                }
                File.WriteAllLines(target, lines, new System.Text.UTF8Encoding(false)); files.Add(target);
                if(objResult.MtlPath is not null)
                {
                    var mtlLines=File.ReadAllLines(objResult.MtlPath);
                    var copiedByName=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                    foreach(var texture in objResult.CopiedTextures)
                    {
                        cancellationToken.ThrowIfCancellationRequested();Directory.CreateDirectory(textureDirectory);using var input=File.OpenRead(texture);var hash=Convert.ToHexString(SHA256.HashData(input));
                        if(!textureByHash.TryGetValue(hash,out var finalPath))
                        {
                            var fileName=Path.GetFileName(texture);var candidate=Path.Combine(textureDirectory,fileName);
                            if(File.Exists(candidate)){using var existing=File.OpenRead(candidate);if(Convert.ToHexString(SHA256.HashData(existing))!=hash)candidate=Path.Combine(textureDirectory,Path.GetFileNameWithoutExtension(fileName)+"_"+hash[..8]+Path.GetExtension(fileName));}
                            if(!File.Exists(candidate))File.Copy(texture,candidate,false);finalPath=candidate;textureByHash[hash]=finalPath;textures.Add(finalPath);
                        }
                        copiedByName[Path.GetFileName(texture)]="../TEXTURES/"+Path.GetFileName(finalPath);
                    }
                    for(var lineIndex=0;lineIndex<mtlLines.Length;lineIndex++)
                    {
                        var separator=mtlLines[lineIndex].IndexOf(' ');if(separator<0||!mtlLines[lineIndex].StartsWith("map_",StringComparison.OrdinalIgnoreCase))continue;
                        var oldReference=mtlLines[lineIndex][(separator+1)..].Trim();var oldName=Path.GetFileName(oldReference);
                        if(copiedByName.TryGetValue(oldName,out var portableReference))mtlLines[lineIndex]=mtlLines[lineIndex][..(separator+1)]+portableReference;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(targetMtl)!);File.WriteAllLines(targetMtl,mtlLines,new System.Text.UTF8Encoding(false));mtls.Add(targetMtl);
                }
                foreach(var item in objects)foreach(var missing in MissingMaps(scene,item,projectDirectory))issues.Add(new("TEXTURE_MISSING",$"Material '{missing.Material}' on object '{item.Name}' references missing texture '{missing.Reference}' (searched path: {missing.SearchedPath}).",item.Id,"Error"));
                foreach (var item in objects) included.Add(item.Name);
                issues.AddRange(LfsPreparationValidation.AnalyzeGeometry(objects));
            }
            finally { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); }
        }
        foreach(var extra in options.AdditionalTexturePaths??[])
        {
            cancellationToken.ThrowIfCancellationRequested();if(!File.Exists(extra)){issues.Add(new("TEXTURE_MISSING",$"Additional texture file was not found: {extra}",Severity:"Error"));continue;}
            Directory.CreateDirectory(textureDirectory);using var input=File.OpenRead(extra);var hash=Convert.ToHexString(SHA256.HashData(input));if(textureByHash.ContainsKey(hash))continue;
            var name=Path.GetFileName(extra);var destination=Path.Combine(textureDirectory,name);if(File.Exists(destination)){using var existing=File.OpenRead(destination);if(Convert.ToHexString(SHA256.HashData(existing))!=hash)destination=Path.Combine(textureDirectory,Path.GetFileNameWithoutExtension(name)+"_"+hash[..8]+Path.GetExtension(name));}
            if(!File.Exists(destination))File.Copy(extra,destination,false);textureByHash[hash]=destination;textures.Add(destination);
        }
        if (files.Count == 0) throw new InvalidOperationException("Assign at least one scene mesh to an LOD before exporting.");
        return new(files, mtls, textures, included.Order(StringComparer.OrdinalIgnoreCase).ToArray(), issues);
    }

    private static IEnumerable<(string Material,string Reference,string SearchedPath)> MissingMaps(SceneModel scene,SceneObject obj,string? projectDirectory)
    {
        if(obj.MaterialName is null||!scene.Materials.TryGetValue(obj.MaterialName,out var material))yield break;
        foreach(var reference in ObjExporter.TextureReferences(material))
        {
            if(Resolve(reference.Path,projectDirectory,scene.SourcePath) is not null||(!string.IsNullOrWhiteSpace(reference.FallbackPath)&&Resolve(reference.FallbackPath,projectDirectory,scene.SourcePath) is not null))continue;
            var searched=Path.IsPathRooted(reference.Path)?reference.Path:string.Join(" or ",new[]{projectDirectory,Path.GetDirectoryName(scene.SourcePath)}.Where(folder=>!string.IsNullOrWhiteSpace(folder)).Distinct(StringComparer.OrdinalIgnoreCase).Select(folder=>Path.GetFullPath(Path.Combine(folder!,reference.Path))));
            if(string.IsNullOrWhiteSpace(searched))searched=Path.GetFullPath(reference.Path);
            yield return(material.Name,reference.Path,searched);
        }
    }
    private static string? Resolve(string reference,string? projectDirectory,string sourcePath)
    {
        if(Path.IsPathRooted(reference))return File.Exists(reference)?Path.GetFullPath(reference):null;
        foreach(var folder in new[]{projectDirectory,Path.GetDirectoryName(sourcePath)})if(!string.IsNullOrWhiteSpace(folder)){var candidate=Path.GetFullPath(Path.Combine(folder,reference));if(File.Exists(candidate))return candidate;}
        return null;
    }

    private static (float[] Right,float[] Forward,float[] Up) BuildBasis(LfsAxisDirection forward, LfsAxisDirection up)
    {
        var f = Vector(forward); var u = Vector(up);
        if (Math.Abs(Dot(f,u)) > 0.001f) throw new ArgumentException("Source forward and up axes must be different and perpendicular.");
        var r = Cross(f,u);
        return (r,f,u);
    }
    private static float[] Vector(LfsAxisDirection value) => value switch { LfsAxisDirection.PositiveX=>[1,0,0],LfsAxisDirection.NegativeX=>[-1,0,0],LfsAxisDirection.PositiveY=>[0,1,0],LfsAxisDirection.NegativeY=>[0,-1,0],LfsAxisDirection.PositiveZ=>[0,0,1],_=>[0,0,-1] };
    private static float Dot(float[] a,float[] b)=>a[0]*b[0]+a[1]*b[1]+a[2]*b[2];
    private static float[] Cross(float[] a,float[] b)=>[a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0]];
}
