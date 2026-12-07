using System.Numerics;
using Assimp;
using LfsModCreator.Core;

namespace LfsModCreator.Importers;

public sealed record FbxImportOptions
{
    public bool ImportMaterials { get; init; } = true;
    public bool ImportTextures { get; init; } = true;
    public bool PreserveHierarchy { get; init; } = true;
    public bool GenerateMissingNormals { get; init; }
    public bool ConvertZUpToYUp { get; init; }
    public float Scale { get; init; } = 1f;
}

public sealed record ImportProgress(string Stage, int Completed, int Total);

/// <summary>Imports FBX through Assimp, retaining separate mesh instances and source nodes.</summary>
public sealed class FbxImporter
{
    public Task<SceneModel> ImportAsync(string path, FbxImportOptions? options = null, IProgress<ImportProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        options ??= new FbxImportOptions();
        return Task.Run(() => Import(path, options, progress, cancellationToken), cancellationToken);
    }

    private static SceneModel Import(string path, FbxImportOptions options, IProgress<ImportProgress>? progress, CancellationToken token)
    {
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath)) throw new FileNotFoundException("FBX file was not found.", fullPath);
        if (!string.Equals(Path.GetExtension(fullPath), ".fbx", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Select a .fbx file.");
        if (!float.IsFinite(options.Scale) || options.Scale <= 0) throw new ArgumentOutOfRangeException(nameof(options), "Import scale must be a finite positive number.");
        token.ThrowIfCancellationRequested();
        var steps = PostProcessSteps.Triangulate | PostProcessSteps.ValidateDataStructure;
        if (options.GenerateMissingNormals) steps |= PostProcessSteps.GenerateSmoothNormals;
        using var context = new AssimpContext();
        Assimp.Scene imported;
        try { imported = context.ImportFile(fullPath, steps); }
        catch (Exception ex) { throw new InvalidDataException($"Assimp could not read '{Path.GetFileName(fullPath)}': {ex.Message}", ex); }
        if (imported?.RootNode is null) throw new InvalidDataException("FBX contains no scene root.");
        var result = new SceneModel { SourcePath = fullPath };
        result.SourceFiles.Add(fullPath);
        if (options.ImportMaterials) CopyMaterials(imported, result, Path.GetDirectoryName(fullPath)!, options.ImportTextures, token);
        var axis = options.ConvertZUpToYUp ? Matrix4x4.CreateRotationX(MathF.PI / 2) : Matrix4x4.Identity;
        var scale = Matrix4x4.CreateScale(options.Scale);
        var conversion = axis * scale;
        var seenNames = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var meshCount = imported.MeshCount;
        var done = 0;
        SceneNode Visit(Assimp.Node source, SceneNode? parent, Matrix4x4 parentWorld)
        {
            token.ThrowIfCancellationRequested();
            // Assimp's FBX node matrices expose translation in M14/M24/M34,
            // while System.Numerics transforms row vectors with translation in M41/M42/M43.
            var local = Matrix4x4.Transpose(source.Transform);
            var world = local * parentWorld;
            var node = new SceneNode { Name = source.Name, ParentId = parent?.Id, LocalTransform = [local.M11,local.M12,local.M13,local.M14, local.M21,local.M22,local.M23,local.M24, local.M31,local.M32,local.M33,local.M34, local.M41,local.M42,local.M43,local.M44] };
            foreach (var meshIndex in source.MeshIndices)
            {
                token.ThrowIfCancellationRequested();
                var mesh = imported.Meshes[meshIndex];
                if (mesh.VertexCount == 0 || mesh.Faces.Count == 0) { result.ImportWarnings.Add($"Mesh '{mesh.Name}' is empty and was skipped."); done++; continue; }
                var originalName = string.IsNullOrWhiteSpace(mesh.Name) ? source.Name : mesh.Name;
                seenNames.TryGetValue(originalName, out var duplicate); seenNames[originalName] = duplicate + 1;
                var obj = new SceneObject { Name = duplicate == 0 ? originalName : $"{originalName} ({duplicate + 1})", OriginalName = originalName, NodeId = node.Id,
                    MaterialName = options.ImportMaterials && mesh.MaterialIndex >= 0 && mesh.MaterialIndex < imported.MaterialCount ? imported.Materials[mesh.MaterialIndex].Name : null };
                var transform = world * conversion;
                for (var i = 0; i < mesh.VertexCount; i++)
                {
                    var v = Vector3.Transform(new Vector3(mesh.Vertices[i].X, mesh.Vertices[i].Y, mesh.Vertices[i].Z), transform);
                    if (!float.IsFinite(v.X) || !float.IsFinite(v.Y) || !float.IsFinite(v.Z)) { result.ImportWarnings.Add($"Mesh '{originalName}' has invalid vertex coordinates; invalid vertex was replaced with zero."); obj.Positions.Add([0,0,0]); }
                    else obj.Positions.Add([v.X,v.Y,v.Z]);
                    if (mesh.HasNormals) { var n = Vector3.TransformNormal(new Vector3(mesh.Normals[i].X,mesh.Normals[i].Y,mesh.Normals[i].Z), transform); if(n.LengthSquared()>0)n=Vector3.Normalize(n); obj.Normals.Add([n.X,n.Y,n.Z]); }
                    else obj.Normals.Add(null);
                    if (mesh.HasTangentBasis) { var t = Vector3.TransformNormal(new Vector3(mesh.Tangents[i].X,mesh.Tangents[i].Y,mesh.Tangents[i].Z),transform); obj.Tangents.Add([t.X,t.Y,t.Z]); }
                    else obj.Tangents.Add(null);
                    for (var channel=0; channel<mesh.TextureCoordinateChannelCount; channel++)
                    {
                        var uv=mesh.TextureCoordinateChannels[channel][i]; var pair=new float[]?[2]; pair[0]=[uv.X,uv.Y];
                        if(channel==0)obj.TextureCoordinates.Add(pair[0]);
                        else { while(obj.AdditionalUvChannels.Count<channel)obj.AdditionalUvChannels.Add(new List<float[]?>()); obj.AdditionalUvChannels[channel-1].Add(pair[0]); }
                    }
                    if (mesh.TextureCoordinateChannelCount==0) obj.TextureCoordinates.Add(null);
                }
                foreach (var face in mesh.Faces)
                {
                    if (face.Indices.Count != 3) { result.ImportWarnings.Add($"Non-triangle face in '{originalName}' was skipped."); continue; }
                    if (face.Indices.Any(i=>i<0||i>=obj.Positions.Count)) { result.ImportWarnings.Add($"Invalid face indices in '{originalName}' were skipped."); continue; }
                    if(face.Indices.Distinct().Count()<3){result.ImportWarnings.Add($"Degenerate face in '{originalName}' was skipped.");continue;}
                    obj.TriangleIndices.AddRange(face.Indices);
                }
                if(obj.TriangleIndices.Count==0)result.ImportWarnings.Add($"Mesh '{originalName}' has no valid triangles.");
                else { result.Objects.Add(obj); node.Objects.Add(obj); }
                if (!mesh.HasTextureCoords(0)) result.ImportWarnings.Add($"Mesh '{originalName}' has no UV channel.");
                if (!mesh.HasNormals) result.ImportWarnings.Add($"Mesh '{originalName}' has no normals.");
                done++; progress?.Report(new ImportProgress("Converting meshes",done,meshCount));
            }
            foreach (var childSource in source.Children) node.Children.Add(Visit(childSource,node,world));
            return node;
        }
        var root = Visit(imported.RootNode,null,Matrix4x4.Identity);
        result.RootNodes.Add(root);
        if (!options.PreserveHierarchy) result.RootNodes.Clear(); // geometry remains baked in scene coordinates
        token.ThrowIfCancellationRequested();
        if(result.Objects.Count==0)throw new InvalidDataException("FBX contains no valid triangle meshes.");
        TextureResolver.Resolve(result,Path.GetDirectoryName(fullPath)!,token);
        progress?.Report(new ImportProgress("Complete",meshCount,meshCount));
        return result;
    }

    private static void CopyMaterials(Assimp.Scene source, SceneModel destination, string directory, bool textures, CancellationToken token)
    {
        foreach(var material in source.Materials)
        {
            token.ThrowIfCancellationRequested();
            var name=string.IsNullOrWhiteSpace(material.Name)?$"Material {destination.Materials.Count+1}":material.Name;
            var copy=new SceneMaterial { Name=name, DiffuseColor=[material.ColorDiffuse.X,material.ColorDiffuse.Y,material.ColorDiffuse.Z], AmbientColor=[material.ColorAmbient.X,material.ColorAmbient.Y,material.ColorAmbient.Z], SpecularColor=[material.ColorSpecular.X,material.ColorSpecular.Y,material.ColorSpecular.Z], Opacity=material.Opacity, Shininess=material.Shininess };
            if(textures)
            {
                if(material.GetMaterialTexture(TextureType.Diffuse,0,out var diffuse))copy.DiffuseTexture=diffuse.FilePath;
                if(material.GetMaterialTexture(TextureType.Normals,0,out var normal))copy.NormalTexture=normal.FilePath;
                if(material.GetMaterialTexture(TextureType.Specular,0,out var specular))copy.SpecularTexture=specular.FilePath;
            }
            destination.Materials[name]=copy;
            foreach(var type in new[]{TextureType.Normals,TextureType.Specular})
                if(material.GetMaterialTexture(type,0,out _) && type!=TextureType.Normals) destination.ImportWarnings.Add($"Material '{name}' has a specular map reference; the viewport currently displays diffuse textures only.");
        }
    }
}
