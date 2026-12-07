using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LfsModCreator.Core;

public sealed class LfsProjectDocument
{
    public required string Name { get; set; }
    public int FormatVersion { get; set; } = ProjectStore.CurrentFormatVersion;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? ProjectPath { get; set; }
    [JsonIgnore] public string? RecoverySourcePath { get; set; }
    public required SceneModel Scene { get; set; }
    public LodGeneratorSettings LodSettings { get; set; }=new();
    public VehicleValidationSettings ValidationSettings { get; set; }=new();
    public LfsPreparationSettings LfsPreparationSettings { get; set; }=new();
    public Dictionary<string,JsonElement> UnknownProperties { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Versioned zip package: JSON scene/project metadata plus compressed binary mesh records.</summary>
public static class ProjectStore
{
    public const int CurrentFormatVersion=1;
    private const string MetadataEntry="project.json";
    private const string GeometryEntry="geometry.bin";
    private const int MaxObjects=200_000,MaxVerticesPerMesh=20_000_000,MaxIndicesPerMesh=100_000_000,MaxJsonBytes=128*1024*1024;
    private const long MaxGeometryRecordBytes=2L*1024*1024*1024;
    private static readonly JsonSerializerOptions JsonOptions=new(){WriteIndented=true,PropertyNameCaseInsensitive=true,DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull};

    public static LfsProjectDocument Create(string name,string? path=null)=>new(){Name=string.IsNullOrWhiteSpace(name)?"Untitled Project":name.Trim(),ProjectPath=path,Scene=new SceneModel{SourcePath=path??string.Empty}};

    public static void Save(string path,LfsProjectDocument project,bool backupExisting=true)
    { lock(ProjectOperationLocks.Gate)SaveCore(path,project,backupExisting); }

    private static void SaveCore(string path,LfsProjectDocument project,bool backupExisting)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);ArgumentNullException.ThrowIfNull(project);var full=Path.GetFullPath(path);if(!full.EndsWith(".lfsproject",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Project files must use the .lfsproject extension.");var directory=Path.GetDirectoryName(full)!;Directory.CreateDirectory(directory);
        var temp=Path.Combine(directory,$".{Path.GetFileNameWithoutExtension(full)}.{Guid.NewGuid():N}.lfsproject");var oldPath=project.ProjectPath;
        try
        {
            ValidateStructure(project.Scene);project.ProjectPath=full;project.UpdatedAt=DateTimeOffset.UtcNow;var metadata=Capture(project,full);
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))using(var archive=new ZipArchive(file,ZipArchiveMode.Create,true))
            {
                var geoEntry=archive.CreateEntry(GeometryEntry,CompressionLevel.Optimal);using(var raw=geoEntry.Open())using(var counted=new CountingStream(raw))using(var writer=new BinaryWriter(counted,Encoding.UTF8,true))
                {
                    var projectDirectory=Path.GetDirectoryName(full)!;var records=metadata.Objects!;foreach(var obj in project.Scene.Objects){var start=counted.Count;WriteGeometry(writer,obj);records.Add(CaptureObject(obj,projectDirectory));records[^1].GeometryLength=counted.Count-start;}metadata.GeometrySha256=counted.FinishHash();
                }
                var jsonEntry=archive.CreateEntry(MetadataEntry,CompressionLevel.Optimal);using var jsonStream=jsonEntry.Open();JsonSerializer.Serialize(jsonStream,metadata,JsonOptions);
            }
            _=Load(temp); // validate the complete temporary package before replacing a valid project
            if(backupExisting&&File.Exists(full)){var backup=full+".bak";File.Copy(full,backup,true);}
            File.Move(temp,full,true);project.ProjectPath=full;
        }
        catch{project.ProjectPath=oldPath;try{if(File.Exists(temp))File.Delete(temp);}catch{}throw;}
    }

    public static LfsProjectDocument Load(string path)
    {
        var full=Path.GetFullPath(path);if(!File.Exists(full))throw new FileNotFoundException("Project file was not found.",full);if(!full.EndsWith(".lfsproject",StringComparison.OrdinalIgnoreCase)&&!full.EndsWith(".lfsproject.bak",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Select a .lfsproject file.");
        try
        {
            using var file=File.OpenRead(full);using var archive=new ZipArchive(file,ZipArchiveMode.Read,false);var json=archive.GetEntry(MetadataEntry)??throw new InvalidDataException("Project metadata is missing.");if(json.Length>MaxJsonBytes)throw new InvalidDataException("Project metadata is too large.");
            using var jsonStream=json.Open();var meta=JsonSerializer.Deserialize<ProjectDto>(jsonStream,JsonOptions)??throw new InvalidDataException("Project metadata is empty.");if(meta.FormatVersion!=CurrentFormatVersion)throw new NotSupportedException($"Project format version {meta.FormatVersion} is not supported by this version (supported: {CurrentFormatVersion}).");
            if(meta.Name is null||meta.Objects is null||meta.Objects.Count>MaxObjects)throw new InvalidDataException("Project metadata failed validation.");var geo=archive.GetEntry(GeometryEntry)??throw new InvalidDataException("Binary geometry data is missing.");var geoHash=ComputeSha256(geo);if(!string.Equals(geoHash,meta.GeometrySha256,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Project geometry integrity check failed.");
            var baseDir=Path.GetDirectoryName(full)!;var scene=new SceneModel{SourcePath=DecodePath(meta.SceneSourcePath,baseDir)};foreach(var source in meta.SourceFiles??[])scene.SourceFiles.Add(DecodePath(source,baseDir));if(scene.SourceFiles.Count==0&&!string.IsNullOrWhiteSpace(scene.SourcePath))scene.SourceFiles.Add(scene.SourcePath);
            var materialIds=new HashSet<string>(StringComparer.OrdinalIgnoreCase);foreach(var material in meta.Materials??[]){if(string.IsNullOrWhiteSpace(material.Name)||scene.Materials.ContainsKey(material.Name)||ValidId(material.Id)&&!materialIds.Add(material.Id!))throw new InvalidDataException("Project contains duplicate or invalid material names or IDs.");var restored=RestoreMaterial(material,baseDir);materialIds.Add(restored.Id);scene.Materials.Add(material.Name,restored);}
            var ids=new HashSet<string>(StringComparer.Ordinal);using(var geoStream=geo.Open())using(var reader=new BinaryReader(geoStream,Encoding.UTF8,true))
            {
                long remaining=geo.Length;
                foreach(var dto in meta.Objects)
                {
                    if(!ValidId(dto.Id)||!ids.Add(dto.Id!))throw new InvalidDataException("Project contains duplicate or invalid object IDs.");if(dto.GeometryLength<=0||dto.GeometryLength>MaxGeometryRecordBytes||dto.GeometryLength>remaining)throw new InvalidDataException("Mesh geometry record is invalid.");var bytes=reader.ReadBytes(checked((int)dto.GeometryLength));if(bytes.LongLength!=dto.GeometryLength)throw new EndOfStreamException("Mesh geometry record ended unexpectedly.");remaining-=dto.GeometryLength;
                    using var record=new MemoryStream(bytes,false);using var meshReader=new BinaryReader(record);var obj=RestoreObject(dto,meshReader);if(record.Position!=record.Length)throw new InvalidDataException("Mesh geometry record contains unexpected trailing data.");scene.Objects.Add(obj);
                }
                if(remaining!=0)throw new InvalidDataException("Project geometry contains unexpected trailing data.");
            }
            var objects=scene.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);foreach(var nodeDto in meta.RootNodes??[])scene.RootNodes.Add(RestoreNode(nodeDto,null,objects,ids));
            var collectionNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase);foreach(var c in meta.Collections??[]){if(!ValidId(c.Id)||!ids.Add(c.Id!)||!collectionNames.Add(c.Name??string.Empty)||string.IsNullOrWhiteSpace(c.Name))throw new InvalidDataException("Project contains an invalid or duplicate collection.");var collection=new SceneCollection{Id=c.Id!,Name=c.Name!,IsVisible=c.IsVisible};foreach(var objectId in c.ObjectIds??[]){if(!objects.ContainsKey(objectId))throw new InvalidDataException($"Collection references missing object ID '{objectId}'.");collection.ObjectIds.Add(objectId);}scene.Collections.Add(collection);}
            if(meta.UnknownProperties is not null)foreach(var pair in meta.UnknownProperties)scene.ImportWarnings.Add($"Project contains unrecognized property '{pair.Key}', preserved when re-saving.");
            var lodSettings=meta.LodSettings??new LodGeneratorSettings();lodSettings.Validate();var validationSettings=meta.ValidationSettings??new VehicleValidationSettings();validationSettings.Validate();var prepSettings=meta.LfsPreparationSettings??new LfsPreparationSettings();prepSettings.ObjectLodRoles ??= new(StringComparer.Ordinal);prepSettings.ObjectLodRoles=new(prepSettings.ObjectLodRoles.Where(p=>scene.Objects.Any(o=>o.Id==p.Key)).ToDictionary(p=>p.Key,p=>p.Value),StringComparer.Ordinal);return new LfsProjectDocument{Name=meta.Name,FormatVersion=meta.FormatVersion,CreatedAt=meta.CreatedAt,UpdatedAt=meta.UpdatedAt,ProjectPath=full,Scene=scene,LodSettings=lodSettings,ValidationSettings=validationSettings,LfsPreparationSettings=prepSettings,UnknownProperties=meta.UnknownProperties??new(StringComparer.OrdinalIgnoreCase)};
        }
        catch(NotSupportedException){throw;}catch(InvalidDataException){throw;}catch(Exception ex)when(ex is JsonException or IOException or ArgumentException or OverflowException or FormatException or EndOfStreamException){throw new InvalidDataException($"Project '{Path.GetFileName(full)}' is corrupt or invalid: {ex.Message}",ex);}
    }

    public static ProjectLoadResult LoadWithBackupFallback(string path)
    {
        var full=Path.GetFullPath(path);
        try{return new(Load(full),false,null);}
        catch(Exception primary) when(primary is InvalidDataException or IOException)
        {
            var backup=full+".bak";if(!File.Exists(backup))throw;
            try{var restored=Load(backup);restored.ProjectPath=full;return new(restored,true,primary.Message);}
            catch(Exception backupFailure) when(backupFailure is InvalidDataException or IOException or NotSupportedException){throw new InvalidDataException($"Project and recovery backup are invalid. Project: {primary.Message} Backup: {backupFailure.Message}",new AggregateException(primary,backupFailure));}
        }
    }

    private static ProjectDto Capture(LfsProjectDocument project,string fullPath)
    {
        var dir=Path.GetDirectoryName(fullPath)!;project.LodSettings.Validate();project.ValidationSettings.Validate();var dto=new ProjectDto{FormatVersion=CurrentFormatVersion,Name=project.Name,CreatedAt=project.CreatedAt,UpdatedAt=DateTimeOffset.UtcNow,ProjectDirectory=dir,SceneSourcePath=EncodePath(project.Scene.SourcePath,dir),SourceFiles=project.Scene.SourceFiles.Select(p=>EncodePath(p,dir)!).ToList(),Materials=project.Scene.Materials.Values.Select(m=>CaptureMaterial(m,dir)).ToList(),RootNodes=project.Scene.RootNodes.Select(CaptureNode).ToList(),Collections=project.Scene.Collections.Select(c=>new CollectionDto{Id=c.Id,Name=c.Name,IsVisible=c.IsVisible,ObjectIds=c.ObjectIds.Order().ToList()}).ToList(),LodSettings=project.LodSettings,ValidationSettings=project.ValidationSettings,LfsPreparationSettings=project.LfsPreparationSettings,UnknownProperties=project.UnknownProperties};return dto;
    }
    private static void ValidateStructure(SceneModel scene)
    {
        var ids=new HashSet<string>(StringComparer.Ordinal);foreach(var item in scene.Objects){if(!ValidId(item.Id)||!ids.Add(item.Id))throw new InvalidDataException("Cannot save: scene contains an invalid or duplicate object ID.");}
        foreach(var material in scene.Materials.Values)if(!ValidId(material.Id)||!ids.Add(material.Id))throw new InvalidDataException("Cannot save: scene contains an invalid or duplicate material ID.");
        foreach(var collection in scene.Collections)if(!ValidId(collection.Id)||!ids.Add(collection.Id)||string.IsNullOrWhiteSpace(collection.Name))throw new InvalidDataException("Cannot save: scene contains an invalid collection ID or name.");
        var visited=new HashSet<SceneNode>(ReferenceEqualityComparer.Instance);var nodeIds=new HashSet<string>(StringComparer.Ordinal);var stack=new Stack<SceneNode>(scene.RootNodes);while(stack.Count>0){var node=stack.Pop();if(!visited.Add(node))throw new InvalidDataException("Cannot save: scene hierarchy contains a cycle or shared node reference.");if(!ValidId(node.Id)||!ids.Add(node.Id)||!nodeIds.Add(node.Id)||string.IsNullOrWhiteSpace(node.Name))throw new InvalidDataException("Cannot save: scene contains an invalid or duplicate node ID or name.");foreach(var obj in node.Objects)if(!scene.Objects.Contains(obj))throw new InvalidDataException("Cannot save: hierarchy references an object outside the scene.");foreach(var child in node.Children)stack.Push(child);}
        foreach(var collection in scene.Collections)if(collection.ObjectIds.Any(id=>scene.Objects.All(o=>o.Id!=id)))throw new InvalidDataException($"Cannot save: collection '{collection.Name}' references a missing object.");
    }
    private static ObjectDto CaptureObject(SceneObject o,string dir)=>new(){Id=o.Id,Name=o.Name,OriginalName=o.OriginalName,NodeId=o.NodeId,MaterialName=o.MaterialName,OptimizationMode=o.OptimizationMode,Position=o.Position,Rotation=o.RotationDegrees,Scale=o.Scale,Pivot=o.Pivot,IsVisible=o.IsVisible,IsLocked=o.IsLocked};
    private static MaterialDto CaptureMaterial(SceneMaterial m,string dir)=>new(){Id=m.Id,Name=m.Name,DiffuseTexture=EncodePath(m.DiffuseTexture,dir),ResolvedTexturePath=EncodePath(m.ResolvedTexturePath,dir),NormalTexture=EncodePath(m.NormalTexture,dir),SpecularTexture=EncodePath(m.SpecularTexture,dir),DiffuseColor=m.DiffuseColor,AmbientColor=m.AmbientColor,SpecularColor=m.SpecularColor,Shininess=m.Shininess,Opacity=m.Opacity,IlluminationModel=m.IlluminationModel,UvScaleU=m.UvScaleU,UvScaleV=m.UvScaleV,UvOffsetU=m.UvOffsetU,UvOffsetV=m.UvOffsetV,UvRotationDegrees=m.UvRotationDegrees,UnsupportedProperties=m.UnsupportedProperties};
    private static NodeDto CaptureNode(SceneNode n)=>new(){Id=n.Id,Name=n.Name,ParentId=n.ParentId,IsGroup=n.IsGroup,IsLocked=n.IsLocked,IsVisible=n.IsVisible,LocalTransform=n.LocalTransform,ObjectIds=n.Objects.Select(o=>o.Id).ToList(),Children=n.Children.Select(CaptureNode).ToList()};
    private static SceneMaterial RestoreMaterial(MaterialDto dto,string dir){var material=new SceneMaterial{Id=ValidId(dto.Id)?dto.Id!:Guid.NewGuid().ToString("N"),Name=dto.Name!,DiffuseTexture=DecodeNullablePath(dto.DiffuseTexture,dir),ResolvedTexturePath=DecodeNullablePath(dto.ResolvedTexturePath,dir),NormalTexture=DecodeNullablePath(dto.NormalTexture,dir),SpecularTexture=DecodeNullablePath(dto.SpecularTexture,dir),DiffuseColor=ReadColor(dto.DiffuseColor,[0.72f,0.72f,0.72f]),AmbientColor=ReadColor(dto.AmbientColor,[0,0,0]),SpecularColor=ReadColor(dto.SpecularColor,[0,0,0]),Shininess=dto.Shininess,Opacity=dto.Opacity,IlluminationModel=dto.IlluminationModel,UvScaleU=dto.UvScaleU,UvScaleV=dto.UvScaleV,UvOffsetU=dto.UvOffsetU,UvOffsetV=dto.UvOffsetV,UvRotationDegrees=dto.UvRotationDegrees};if(dto.UnsupportedProperties is not null)foreach(var pair in dto.UnsupportedProperties)material.UnsupportedProperties[pair.Key]=pair.Value;return material;}
    private static SceneNode RestoreNode(NodeDto dto,string? parent,Dictionary<string,SceneObject> objects,HashSet<string> ids)
    {
        if(!ValidId(dto.Id)||!ids.Add(dto.Id!)||string.IsNullOrWhiteSpace(dto.Name))throw new InvalidDataException("Project contains an invalid or duplicate node ID.");var node=new SceneNode{Id=dto.Id!,Name=dto.Name!,ParentId=parent,IsGroup=dto.IsGroup,IsLocked=dto.IsLocked,IsVisible=dto.IsVisible,LocalTransform=ReadFloatArray(dto.LocalTransform,16,"node transform")};foreach(var id in dto.ObjectIds??[]){if(!objects.TryGetValue(id,out var obj))throw new InvalidDataException($"Node references missing object ID '{id}'.");node.Objects.Add(obj);}foreach(var child in dto.Children??[])node.Children.Add(RestoreNode(child,node.Id,objects,ids));return node;
    }
    private static SceneObject RestoreObject(ObjectDto dto,BinaryReader reader)
    {
        var count=ReadCount(reader,MaxVerticesPerMesh,"vertex");var obj=new SceneObject{Id=dto.Id!,Name=dto.Name??throw new InvalidDataException("Mesh name is missing."),OriginalName=dto.OriginalName,NodeId=dto.NodeId,MaterialName=dto.MaterialName,OptimizationMode=dto.OptimizationMode,Position=ReadFloatArray(dto.Position,3,"object position"),RotationDegrees=ReadFloatArray(dto.Rotation,3,"object rotation"),Scale=ReadFloatArray(dto.Scale,3,"object scale"),Pivot=dto.Pivot is null?null:ReadFloatArray(dto.Pivot,3,"object pivot"),IsVisible=dto.IsVisible,IsLocked=dto.IsLocked};for(var i=0;i<count;i++)obj.Positions.Add(ReadVector(reader,3));ReadNullableVectors(reader,obj.TextureCoordinates,MaxVerticesPerMesh);ReadNullableVectors(reader,obj.Normals,MaxVerticesPerMesh);ReadNullableVectors(reader,obj.Tangents,MaxVerticesPerMesh);var channels=ReadCount(reader,16,"UV channel");for(var c=0;c<channels;c++){var uv=new List<float[]?>();ReadNullableVectors(reader,uv,MaxVerticesPerMesh);obj.AdditionalUvChannels.Add(uv);}var indices=ReadCount(reader,MaxIndicesPerMesh,"index");for(var i=0;i<indices;i++){var index=reader.ReadInt32();if(index<0||index>=count)throw new InvalidDataException("Mesh contains an out-of-range triangle index.");obj.TriangleIndices.Add(index);}if(obj.TriangleIndices.Count%3!=0)throw new InvalidDataException("Mesh index count is not divisible by three.");return obj;
    }
    private static void WriteGeometry(BinaryWriter w,SceneObject o)
    {
        w.Write(o.Positions.Count);foreach(var p in o.Positions)WriteVector(w,p,3);WriteNullableVectors(w,o.TextureCoordinates);WriteNullableVectors(w,o.Normals);WriteNullableVectors(w,o.Tangents);w.Write(o.AdditionalUvChannels.Count);foreach(var channel in o.AdditionalUvChannels)WriteNullableVectors(w,channel);w.Write(o.TriangleIndices.Count);foreach(var i in o.TriangleIndices)w.Write(i);
    }
    private static void WriteNullableVectors(BinaryWriter w,IReadOnlyList<float[]?> values){w.Write(values.Count);foreach(var value in values){w.Write(value is not null);if(value is not null)WriteVector(w,value,value.Length);}}
    private static void ReadNullableVectors(BinaryReader r,List<float[]?> values,int limit){var count=ReadCount(r,limit,"vertex attribute");for(var i=0;i<count;i++)values.Add(r.ReadBoolean()?ReadVector(r,4):null);}
    private static void WriteVector(BinaryWriter w,float[] value,int length){if(value.Length!=length)throw new InvalidDataException($"Expected a {length}-component vector.");w.Write(length);foreach(var x in value){if(!float.IsFinite(x))throw new InvalidDataException("Project geometry contains a non-finite value.");w.Write(x);}}
    private static float[] ReadVector(BinaryReader r,int maxLength){var length=r.ReadInt32();if(length<1||length>maxLength)throw new InvalidDataException("Mesh attribute vector has an invalid size.");var result=new float[length];for(var i=0;i<length;i++){result[i]=r.ReadSingle();if(!float.IsFinite(result[i]))throw new InvalidDataException("Mesh geometry contains a non-finite value.");}return result;}
    private static int ReadCount(BinaryReader r,int max,string kind){var n=r.ReadInt32();if(n<0||n>max)throw new InvalidDataException($"Invalid {kind} count ({n}).");return n;}
    private static float[] ReadFloatArray(float[]? value,int length,string label){if(value is null||value.Length!=length||value.Any(v=>!float.IsFinite(v)))throw new InvalidDataException($"Invalid {label}.");return [..value];}
    private static float[] ReadColor(float[]? value,float[] fallback)=>value is null?fallback:ReadFloatArray(value,3,"material color");
    private static bool ValidId(string? id)=>!string.IsNullOrWhiteSpace(id)&&id.Length<=64&&id.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_');
    private static string? EncodePath(string? value,string projectDir){if(string.IsNullOrWhiteSpace(value))return value;if(!Path.IsPathRooted(value))return value;var full=Path.GetFullPath(value);var relative=Path.GetRelativePath(projectDir,full);return relative!=".."&&!relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal)&&!Path.IsPathRooted(relative)?relative:full;}
    private static string DecodePath(string? value,string projectDir)=>string.IsNullOrWhiteSpace(value)?string.Empty:Path.GetFullPath(Path.IsPathRooted(value)?value:Path.Combine(projectDir,value));
    private static string? DecodeNullablePath(string? value,string projectDir)=>string.IsNullOrWhiteSpace(value)?null:DecodePath(value,projectDir);
    private static string ComputeSha256(ZipArchiveEntry entry){using var stream=entry.Open();return Convert.ToHexString(SHA256.HashData(stream));}

    private sealed class CountingStream(Stream inner):Stream
    {
        private readonly IncrementalHash _hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);public long Count{get;private set;}public override bool CanRead=>false;public override bool CanSeek=>false;public override bool CanWrite=>true;public override long Length=>Count;public override long Position{get=>Count;set=>throw new NotSupportedException();}public override void Flush()=>inner.Flush();public override int Read(byte[] buffer,int offset,int count)=>throw new NotSupportedException();public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();public override void SetLength(long value)=>throw new NotSupportedException();public override void Write(byte[] buffer,int offset,int count){inner.Write(buffer,offset,count);_hash.AppendData(buffer,offset,count);Count+=count;}public override void Write(ReadOnlySpan<byte> buffer){inner.Write(buffer);_hash.AppendData(buffer);Count+=buffer.Length;}public string FinishHash()=>Convert.ToHexString(_hash.GetHashAndReset());protected override void Dispose(bool disposing){if(disposing){inner.Flush();_hash.Dispose();}base.Dispose(disposing);}
    }
    private sealed class ProjectDto
    {
        public int FormatVersion{get;set;}public string? Name{get;set;}public DateTimeOffset CreatedAt{get;set;}public DateTimeOffset UpdatedAt{get;set;}public string? ProjectDirectory{get;set;}public string? SceneSourcePath{get;set;}public List<string>? SourceFiles{get;set;}public List<ObjectDto>? Objects{get;set;}= [];public List<MaterialDto>? Materials{get;set;}=[];public List<NodeDto>? RootNodes{get;set;}=[];public List<CollectionDto>? Collections{get;set;}public LodGeneratorSettings? LodSettings{get;set;}public VehicleValidationSettings? ValidationSettings{get;set;}public LfsPreparationSettings? LfsPreparationSettings{get;set;}public string? GeometrySha256{get;set;}[JsonExtensionData]public Dictionary<string,JsonElement>? UnknownProperties{get;set;}
    }
    private sealed class ObjectDto
    {
        public string? Id{get;set;}public string? Name{get;set;}public string? OriginalName{get;set;}public string? NodeId{get;set;}public string? MaterialName{get;set;}public GeometryOptimizationMode OptimizationMode{get;set;}public float[]? Position{get;set;}public float[]? Rotation{get;set;}public float[]? Scale{get;set;}public float[]? Pivot{get;set;}public bool IsVisible{get;set;}public bool IsLocked{get;set;}public long GeometryLength{get;set;}
    }
    private sealed class MaterialDto
    {
        public string? Id{get;set;}public string? Name{get;set;}public string? DiffuseTexture{get;set;}public string? ResolvedTexturePath{get;set;}public string? NormalTexture{get;set;}public string? SpecularTexture{get;set;}public float[]? DiffuseColor{get;set;}public float[]? AmbientColor{get;set;}public float[]? SpecularColor{get;set;}public float Shininess{get;set;}public float Opacity{get;set;}=1;public int? IlluminationModel{get;set;}public float UvScaleU{get;set;}=1;public float UvScaleV{get;set;}=1;public float UvOffsetU{get;set;}public float UvOffsetV{get;set;}public float UvRotationDegrees{get;set;}public Dictionary<string,string>? UnsupportedProperties{get;set;}
    }
    private sealed class NodeDto
    {
        public string? Id{get;set;}public string? Name{get;set;}public string? ParentId{get;set;}public bool IsGroup{get;set;}public bool IsLocked{get;set;}public bool IsVisible{get;set;}=true;public float[]? LocalTransform{get;set;}public List<string>? ObjectIds{get;set;}=[];public List<NodeDto>? Children{get;set;}=[];
    }
    private sealed class CollectionDto{public string? Id{get;set;}public string? Name{get;set;}public bool IsVisible{get;set;}=true;public List<string>? ObjectIds{get;set;}=[];}
}

public sealed record ProjectLoadResult(LfsProjectDocument Project,bool UsedBackup,string? PrimaryFailure);
