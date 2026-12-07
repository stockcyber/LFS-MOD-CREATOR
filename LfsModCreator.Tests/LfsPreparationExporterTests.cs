using LfsModCreator.Core;
using LfsModCreator.Importers;

namespace LfsModCreator.Tests;

public sealed class LfsPreparationExporterTests
{
    [Fact]
    public void ExportsSelectedLodInMetresWithLfsAxisConventionAndUvs()
    {
        var root=Path.Combine(Path.GetTempPath(),"lfs-prep-export-"+Guid.NewGuid().ToString("N"));
        try
        {
            var scene=new SceneModel{SourcePath=Path.Combine(root,"source.obj")};var mesh=new SceneObject{Id="body",Name="Body"};
            mesh.Positions.AddRange([[1,0,0],[0,0,1],[0,1,0]]);mesh.TextureCoordinates.AddRange([[0,0],[1,0],[0,1]]);mesh.Normals.AddRange([[0,1,0],[0,1,0],[0,1,0]]);mesh.TriangleIndices.AddRange([0,1,2]);scene.Objects.Add(mesh);
            var lod=new LfsLodExport("LOD1",LfsLodRole.VisualLod1,["body"]);
            var result=LfsPreparationExporter.Export(scene,[lod],new(root,0.01f,LfsAxisDirection.NegativeZ,LfsAxisDirection.PositiveY));
            var text=File.ReadAllText(Assert.Single(result.ObjFiles));
            Assert.Contains("v 0.01 0 0",text);Assert.Contains("v 0 -0.01 0",text);Assert.Contains("vt 1 0",text);Assert.Contains("vn 0 0 1",text);Assert.Contains("f 1/1/1 2/2/2 3/3/3",text);
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }

    [Fact]
    public void RejectsParallelForwardAndUpAxes()
    {
        var scene=new SceneModel{SourcePath=""};var mesh=new SceneObject{Name="Body"};mesh.Positions.AddRange([[0,0,0],[1,0,0],[0,1,0]]);mesh.TriangleIndices.AddRange([0,1,2]);scene.Objects.Add(mesh);
        Assert.Throws<ArgumentException>(()=>LfsPreparationExporter.Export(scene,[new("LOD1",LfsLodRole.VisualLod1,[mesh.Id])],new(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")),1,LfsAxisDirection.PositiveY,LfsAxisDirection.NegativeY)));
    }

    [Fact]
    public void HonorsCancellationBeforeWriting()
    {
        var scene=new SceneModel{SourcePath=""};var mesh=new SceneObject{Name="Body"};mesh.Positions.AddRange([[0,0,0],[1,0,0],[0,1,0]]);mesh.TriangleIndices.AddRange([0,1,2]);scene.Objects.Add(mesh);using var source=new CancellationTokenSource();source.Cancel();
        Assert.Throws<OperationCanceledException>(()=>LfsPreparationExporter.Export(scene,[new("LOD1",LfsLodRole.VisualLod1,[mesh.Id])],new(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"))),cancellationToken:source.Token));
    }

    [Fact]
    public void IncludesMtlAndCopiesReferencedTextureOnlyWhenRequested()
    {
        var root=Path.Combine(Path.GetTempPath(),"lfs-prep-mtl-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);var texture=Path.Combine(root,"paint.png");File.WriteAllBytes(texture,[137,80,78,71]);
        try
        {
            var scene=new SceneModel{SourcePath=Path.Combine(root,"source.obj")};var mesh=new SceneObject{Name="Body",MaterialName="Paint"};mesh.Positions.AddRange([[0,0,0],[1,0,0],[0,1,0]]);mesh.TriangleIndices.AddRange([0,1,2]);scene.Objects.Add(mesh);scene.Materials.Add("Paint",new SceneMaterial{Name="Paint",DiffuseTexture=texture});
            var lod=new LfsLodExport("LOD1",LfsLodRole.VisualLod1,[mesh.Id]);var exported=LfsPreparationExporter.Export(scene,[lod],new(root,IncludeMaterials:true,CopyTextures:true));
            var mtl=Assert.Single(exported.MtlFiles);Assert.True(File.Exists(mtl));var copied=Assert.Single(exported.CopiedTextures);Assert.True(File.Exists(copied));Assert.Contains("map_Kd ../TEXTURES/",File.ReadAllText(mtl));
            var without=LfsPreparationExporter.Export(scene,[lod],new(Path.Combine(root,"without"),IncludeMaterials:false,CopyTextures:false));Assert.Empty(without.MtlFiles);Assert.Empty(without.CopiedTextures);
        }
        finally{Directory.Delete(root,true);}
    }

    [Fact]
    public async Task PreparationPackageCopiesPngAndJpgUsesRelativeMtlPathsAndReimports()
    {
        var root=Path.Combine(Path.GetTempPath(),"lfs-prep-texture-package-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        var originalPng=Path.Combine(root,"body.png");var originalJpg=Path.Combine(root,"normal.jpg");byte[] png=[137,80,78,71,13,10,26,10,1,2,3];byte[] jpg=[255,216,255,4,5,6,255,217];await File.WriteAllBytesAsync(originalPng,png);await File.WriteAllBytesAsync(originalJpg,jpg);
        try
        {
            var scene=TriangleScene(Path.Combine(root,"input.obj"));scene.Materials["Paint"].DiffuseTexture="missing/body.png";scene.Materials["Paint"].ResolvedTexturePath=originalPng;scene.Materials["Paint"].NormalTexture=originalJpg;scene.Materials["Paint"].SpecularTexture=originalJpg;scene.Materials["Paint"].UnsupportedProperties["map_d"]="-imfchan a "+originalPng;
            var mesh=scene.Objects[0];var result=LfsPreparationExporter.Export(scene,[new("LOD1",LfsLodRole.VisualLod1,[mesh.Id])],new(root));
            Assert.Equal(2,result.CopiedTextures.Count);Assert.All(result.CopiedTextures,p=>Assert.True(File.Exists(p)));Assert.True(File.Exists(originalPng));Assert.True(File.Exists(originalJpg));Assert.Equal(png,await File.ReadAllBytesAsync(originalPng));Assert.Equal(jpg,await File.ReadAllBytesAsync(originalJpg));
            var mtl=Assert.Single(result.MtlFiles);var lines=File.ReadAllLines(mtl).Where(l=>l.StartsWith("map_",StringComparison.Ordinal)).ToArray();Assert.Equal(4,lines.Length);Assert.All(lines,l=>Assert.Contains("../TEXTURES/",l));Assert.All(lines,l=>Assert.False(Path.IsPathRooted(l[(l.IndexOf(' ')+1)..])));
            foreach(var line in lines){var reference=line[(line.IndexOf(' ')+1)..];Assert.True(File.Exists(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(mtl)!,reference))));}
            var objPath=Assert.Single(result.ObjFiles);var libraryReference=File.ReadAllLines(objPath).Single(line=>line.StartsWith("mtllib ",StringComparison.Ordinal))[7..];Assert.True(File.Exists(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(objPath)!,libraryReference))));Assert.Contains(Path.Combine(root,"MATERIALS"),mtl,StringComparison.OrdinalIgnoreCase);
            var imported=await new ObjImporter().ImportAsync(Assert.Single(result.ObjFiles));Assert.True(File.Exists(imported.Materials["Paint"].ResolvedTexturePath));Assert.True(File.Exists(imported.Materials["Paint"].NormalTexture));Assert.True(File.Exists(imported.Materials["Paint"].SpecularTexture));var opacityPath=imported.Materials["Paint"].UnsupportedProperties["map_d"].Split(' ').Last();Assert.True(File.Exists(opacityPath));
        }
        finally{Directory.Delete(root,true);}
    }

    [Fact]
    public async Task PreparationPackageDeduplicatesImagesAndReportsMissingMaterialObjectAndPath()
    {
        var root=Path.Combine(Path.GetTempPath(),"lfs-prep-texture-missing-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);var image=Path.Combine(root,"same.jpg");await File.WriteAllBytesAsync(image,[1,2,3,4]);
        try
        {
            var scene=TriangleScene(Path.Combine(root,"input.obj"));var material=scene.Materials["Paint"];material.DiffuseTexture="absent.png";material.ResolvedTexturePath=null;material.NormalTexture=image;material.SpecularTexture=image;
            var result=LfsPreparationExporter.Export(scene,[new("LOD1",LfsLodRole.VisualLod1,[scene.Objects[0].Id])],new(root));
            Assert.Single(result.CopiedTextures);var issue=Assert.Single(result.Issues.Where(i=>i.Code=="TEXTURE_MISSING"));Assert.Equal(scene.Objects[0].Id,issue.ObjectId);Assert.Contains("Paint",issue.Message);Assert.Contains("Body",issue.Message);Assert.Contains("absent.png",issue.Message);Assert.Contains(Path.Combine(root,"absent.png"),issue.Message);
            Assert.DoesNotContain("map_Kd",File.ReadAllText(Assert.Single(result.MtlFiles)));
        }
        finally{Directory.Delete(root,true);}
    }

    [Fact]
    public async Task ResolvedTexturesCanComeFromAnotherFolderAndOriginalsRemainUntouched()
    {
        var root=Path.Combine(Path.GetTempPath(),"lfs-prep-texture-external-"+Guid.NewGuid().ToString("N"));var sourceFolder=Path.Combine(root,"assets");var output=Path.Combine(root,"out");Directory.CreateDirectory(sourceFolder);Directory.CreateDirectory(output);var original=Path.Combine(sourceFolder,"paint.png");byte[] bytes=[9,8,7,6];await File.WriteAllBytesAsync(original,bytes);
        try
        {
            var scene=TriangleScene(Path.Combine(root,"source.obj"));scene.Materials["Paint"].DiffuseTexture=original;
            var exported=LfsPreparationExporter.Export(scene,[new("LOD1",LfsLodRole.VisualLod1,[scene.Objects[0].Id])],new(output));
            Assert.Single(exported.CopiedTextures);Assert.NotEqual(original,exported.CopiedTextures[0]);Assert.Equal(bytes,await File.ReadAllBytesAsync(original));Assert.True(File.Exists(exported.CopiedTextures[0]));
        }
        finally{Directory.Delete(root,true);}
    }

    [Fact]
    public void MaterialWithoutTextureExportsNormallyWithoutInventingImages()
    {
        var root=Path.Combine(Path.GetTempPath(),"lfs-prep-no-texture-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try
        {
            var scene=TriangleScene();var result=LfsPreparationExporter.Export(scene,[new("LOD1",LfsLodRole.VisualLod1,[scene.Objects[0].Id])],new(root));
            Assert.Empty(result.CopiedTextures);Assert.DoesNotContain(result.Issues,i=>i.Code=="TEXTURE_MISSING");Assert.DoesNotContain(File.ReadAllLines(Assert.Single(result.MtlFiles)),line=>line.StartsWith("map_",StringComparison.OrdinalIgnoreCase));Assert.False(Directory.Exists(Path.Combine(root,"TEXTURES")));
        }
        finally{Directory.Delete(root,true);}
    }

    private static SceneModel TriangleScene(string sourcePath="")
    {
        var scene=new SceneModel{SourcePath=sourcePath};var mesh=new SceneObject{Name="Body",MaterialName="Paint"};mesh.Positions.AddRange([[0,0,0],[1,0,0],[0,1,0]]);mesh.TextureCoordinates.AddRange([[0,0],[1,0],[0,1]]);mesh.Normals.AddRange([[0,0,1],[0,0,1],[0,0,1]]);mesh.TriangleIndices.AddRange([0,1,2]);scene.Objects.Add(mesh);scene.Materials.Add("Paint",new SceneMaterial{Name="Paint"});return scene;
    }
}
