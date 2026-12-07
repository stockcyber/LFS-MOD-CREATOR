namespace LfsModCreator.Core;

public sealed class SceneModel
{
    public required string SourcePath { get; init; }
    public List<string> SourceFiles { get; } = [];
    public List<SceneObject> Objects { get; } = [];
    public List<SceneNode> RootNodes { get; } = [];
    public List<SceneCollection> Collections { get; } = [];
    public Dictionary<string, SceneMaterial> Materials { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> ImportWarnings { get; } = [];
    public int VertexCount => Objects.Sum(x => x.Positions.Count);
    public int TriangleCount => Objects.Sum(x => x.TriangleIndices.Count / 3);
}

public sealed record LodLevel(string Name,double ReductionPercent,IReadOnlyList<SceneObject> Objects,int SourceTriangles,int ResultTriangles)
{
    public IReadOnlyList<string> Failures { get; init; } = [];
}

/// <summary>Imported source hierarchy. LocalTransform stores the original matrix; FBX mesh vertices are also transformed to scene space for the current renderer.</summary>
public sealed class SceneNode
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public required string Name { get; set; }
    public string? ParentId { get; set; }
    public bool IsGroup { get; set; }
    public bool IsLocked { get; set; }
    public bool IsVisible { get; set; }=true;
    public float[] LocalTransform { get; set; } = [1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1];
    public List<SceneNode> Children { get; } = [];
    public List<SceneObject> Objects { get; } = [];
}

public sealed class SceneObject
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public required string Name { get; set; }
    public string? OriginalName { get; set; }
    public string? NodeId { get; set; }
    public string? MaterialName { get; set; }
    public GeometryOptimizationMode OptimizationMode { get; set; } = GeometryOptimizationMode.AllowOptimization;
    public List<float[]> Positions { get; } = [];
    // OBJ uses independent indices for positions, UVs and normals. These arrays
    // align with the expanded render vertices; null records an absent channel.
    public List<float[]?> TextureCoordinates { get; } = [];
    public List<float[]?> Normals { get; } = [];
    public List<float[]?> Tangents { get; } = [];
    /// <summary>UV channels beyond the primary TextureCoordinates channel.</summary>
    public List<List<float[]?>> AdditionalUvChannels { get; } = [];
    public List<int> TriangleIndices { get; } = [];
    public float[] Position { get; set; } = [0, 0, 0];
    public float[] RotationDegrees { get; set; } = [0, 0, 0];
    public float[] Scale { get; set; } = [1, 1, 1];
    public float[]? Pivot { get; set; }
    public bool IsVisible { get; set; } = true;
    public bool IsLocked { get; set; }

    public SceneObject Duplicate(string? name = null)
    {
        var copy = new SceneObject { Name = name ?? Name + " Copy", OriginalName = OriginalName, NodeId = NodeId, MaterialName = MaterialName, OptimizationMode = OptimizationMode, Position = [.. Position], RotationDegrees = [.. RotationDegrees], Scale = [.. Scale], Pivot = Pivot is null ? null : [.. Pivot] };
        copy.Positions.AddRange(Positions.Select(x => (float[])x.Clone()));
        copy.TextureCoordinates.AddRange(TextureCoordinates.Select(x => x is null ? null : (float[])x.Clone()));
        copy.Normals.AddRange(Normals.Select(x => x is null ? null : (float[])x.Clone()));
        copy.Tangents.AddRange(Tangents.Select(x => x is null ? null : (float[])x.Clone()));
        foreach(var channel in AdditionalUvChannels)copy.AdditionalUvChannels.Add(channel.Select(x=>x is null?null:(float[])x.Clone()).ToList());
        copy.TriangleIndices.AddRange(TriangleIndices);
        return copy;
    }
}

/// <summary>Named non-hierarchical set of scene object references.</summary>
public sealed class SceneCollection
{
    public string Id { get; init; }=Guid.NewGuid().ToString("N");
    public required string Name { get; set; }
    public bool IsVisible { get; set; }=true;
    public HashSet<string> ObjectIds { get; }=new(StringComparer.Ordinal);
    public override string ToString()=>$"{Name}  ·  {ObjectIds.Count} object(s){(IsVisible?"":"  [hidden]" )}";
}

public enum GeometryOptimizationMode { AllowOptimization, ProtectGeometry, Ignore }

public sealed class SceneMaterial
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public required string Name { get; set; }
    public string? DiffuseTexture { get; set; }
    public string? ResolvedTexturePath { get; set; }
    public string? NormalTexture { get; set; }
    public string? SpecularTexture { get; set; }
    public float[] DiffuseColor { get; set; } = [0.72f, 0.72f, 0.72f];
    public float[] AmbientColor { get; set; } = [0f, 0f, 0f];
    public float[] SpecularColor { get; set; } = [0f, 0f, 0f];
    public float Shininess { get; set; }
    public float Opacity { get; set; } = 1f;
    public int? IlluminationModel { get; set; }
    public float UvScaleU { get; set; } = 1f;
    public float UvScaleV { get; set; } = 1f;
    public float UvOffsetU { get; set; }
    public float UvOffsetV { get; set; }
    public float UvRotationDegrees { get; set; }
    public Dictionary<string, string> UnsupportedProperties { get; } = new(StringComparer.OrdinalIgnoreCase);
}
