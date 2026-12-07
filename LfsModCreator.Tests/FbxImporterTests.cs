using LfsModCreator.Importers;

namespace LfsModCreator.Tests;

public sealed class FbxImporterTests
{
    [Fact]
    public async Task MissingFile_ReportsClearFileError()
    {
        var importer=new FbxImporter();
        await Assert.ThrowsAsync<FileNotFoundException>(()=>importer.ImportAsync(Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".fbx")));
    }

    [Fact]
    public async Task NonFbxFile_IsRejected()
    {
        var file=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".obj"); await File.WriteAllTextAsync(file,"v 0 0 0");
        try { await Assert.ThrowsAsync<InvalidDataException>(()=>new FbxImporter().ImportAsync(file)); }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task PreCancelledImport_DoesNotStartNativeRead()
    {
        using var cancellation=new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>new FbxImporter().ImportAsync("missing.fbx",cancellationToken:cancellation.Token));
    }

    [Fact]
    public async Task InvalidScale_IsRejected()
    {
        var file=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".fbx"); await File.WriteAllTextAsync(file,"fixture");
        try { await Assert.ThrowsAsync<ArgumentOutOfRangeException>(()=>new FbxImporter().ImportAsync(file,new FbxImportOptions{Scale=0})); }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task ValidAsciiFixture_ImportsMeshesMaterialsUvHierarchyAndTransforms()
    {
        var path=Path.Combine(AppContext.BaseDirectory,"Fixtures","hierarchy.fbx");
        var scene=await new FbxImporter().ImportAsync(path,new FbxImportOptions{Scale=2});
        Assert.Equal(2,scene.Objects.Count);
        Assert.True(scene.Objects.Select(o=>o.MaterialName).Distinct().Count()==2,string.Join(";",scene.Objects.Select(o=>$"{o.Name}:{o.MaterialName}"))+" / "+string.Join(",",scene.Materials.Keys));
        Assert.Equal("BodyMesh",scene.Objects[0].OriginalName);
        Assert.Equal("WheelMesh",scene.Objects[1].OriginalName);
        Assert.Equal(3,scene.Objects[0].TriangleIndices.Count);
        Assert.Equal(3,scene.Objects[0].TextureCoordinates.Count);
        Assert.Equal(new float[]{0,1,0},scene.Objects[0].Normals[0]);
        Assert.Contains(scene.Materials.Keys,n=>n.Contains("Paint",StringComparison.OrdinalIgnoreCase));
        var paint=scene.Materials.Values.Single(m=>m.Name.Contains("Paint",StringComparison.OrdinalIgnoreCase));
        Assert.Contains("paint_missing.png",paint.DiffuseTexture,StringComparison.OrdinalIgnoreCase);
        Assert.Null(paint.ResolvedTexturePath);
        var vehicle=Find(scene.RootNodes,"Vehicle");
        Assert.NotNull(vehicle);
        Assert.Equal(2,vehicle!.Children.Count);
        Assert.True(Math.Abs(20-scene.Objects[0].Positions[0][0])<0.001,string.Join(";",scene.RootNodes.SelectMany(Flatten).Select(n=>$"{n.Name}=[{string.Join(',',n.LocalTransform)}]"))+" objs="+string.Join(";",scene.Objects.Select(o=>$"{o.Name}={string.Join(',',o.Positions[0])}")));
        Assert.Equal(4,scene.Objects[0].Positions[0][1],3);
        Assert.Equal(-6,scene.Objects[1].Positions[0][2],3);

        static LfsModCreator.Core.SceneNode? Find(IEnumerable<LfsModCreator.Core.SceneNode> nodes,string name)
        {
            foreach(var node in nodes){if(node.Name.Contains(name,StringComparison.OrdinalIgnoreCase))return node;var nested=Find(node.Children,name);if(nested is not null)return nested;}return null;
        }
        static IEnumerable<LfsModCreator.Core.SceneNode> Flatten(LfsModCreator.Core.SceneNode n){yield return n;foreach(var c in n.Children)foreach(var d in Flatten(c))yield return d;}
    }

    [Fact]
    public async Task CorruptFbx_IsReportedAsInvalidData()
    {
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".fbx"); await File.WriteAllTextAsync(path,"this is not an FBX scene");
        try { await Assert.ThrowsAsync<InvalidDataException>(()=>new FbxImporter().ImportAsync(path)); }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task RepeatedImports_ReleaseNativeContexts()
    {
        var path=Path.Combine(AppContext.BaseDirectory,"Fixtures","hierarchy.fbx");var importer=new FbxImporter();
        for(var i=0;i<4;i++)
        {
            var scene=await importer.ImportAsync(path);
            Assert.Equal(2,scene.Objects.Count);
        }
    }

}
