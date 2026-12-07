using System.Text.Json;
using System.IO.Compression;
using LfsModCreator.Core;

namespace LfsModCreator.Tests;

public sealed class LfsPreparationTests
{
    [Fact]
    public void SkinNameAndDimensionsFollowDocumentedPattern()
    {
        Assert.True(LfsPreparationValidation.IsSkinFileNameValid("ABC123_DEFAULT.jpg"));
        Assert.False(LfsPreparationValidation.IsSkinFileNameValid("DEFAULT.jpg"));
        Assert.True(LfsPreparationValidation.IsSupportedSkinSize(1024,1024));
        Assert.True(LfsPreparationValidation.IsSupportedSkinSize(2048,2048));
        Assert.False(LfsPreparationValidation.IsSupportedSkinSize(1024,512));
    }

    [Fact]
    public void PackageCreatesOnlyAssignedLodDirectoriesAndWritesManifest()
    {
        var root=Path.Combine(Path.GetTempPath(),"lfs-prep-test-"+Guid.NewGuid().ToString("N"));
        try
        {
            LfsPreparationPackage.CreateLayout(root,["LOD1"],false,false,true,false);
            var manifest=new LfsPreparationManifest{Objects=["Body"],LodAssignments=new(){{"LOD1",["Body"]}}};
            LfsPreparationPackage.WriteManifest(root,manifest);LfsPreparationPackage.WriteImportGuide(root);
            Assert.True(Directory.Exists(Path.Combine(root,"GEOMETRY","LOD1")));
            Assert.False(Directory.Exists(Path.Combine(root,"GEOMETRY","LOD2")));
            Assert.False(Directory.Exists(Path.Combine(root,"TEXTURES")));
            Assert.Equal("Body",JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"manifest.json"))).RootElement.GetProperty("Objects")[0].GetString());
            Assert.Contains("not a native vehicle",File.ReadAllText(Path.Combine(root,"README_LFS_IMPORT.md")));
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }

    [Fact]
    public void PreparationZipContainsPackageFilesAndIsWrittenOutsideSource()
    {
        var root=Path.Combine(Path.GetTempPath(),"lfs-prep-zip-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);var zip=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".zip");
        try{Directory.CreateDirectory(Path.Combine(root,"GEOMETRY","LOD1"));File.WriteAllText(Path.Combine(root,"manifest.json"),"{}");File.WriteAllText(Path.Combine(root,"GEOMETRY","LOD1","car.obj"),"o car");var created=LfsPreparationPackage.CreateZip(root,zip);Assert.Equal(zip,created);using var archive=ZipFile.OpenRead(zip);var folder=Path.GetFileName(root)+"/";Assert.Contains(archive.Entries,e=>e.FullName==folder+"manifest.json");Assert.Contains(archive.Entries,e=>e.FullName==folder+"GEOMETRY/LOD1/car.obj");Assert.Throws<InvalidOperationException>(()=>LfsPreparationPackage.CreateZip(root,Path.Combine(root,"package.zip")));}
        finally{Directory.Delete(root,true);if(File.Exists(zip))File.Delete(zip);}
    }

    [Fact]
    public void GeometryAnalysisReportsDegenerateFacesAndInvalidUvs()
    {
        var mesh=new SceneObject{Name="Body"};mesh.Positions.AddRange([[0,0,0],[1,0,0],[2,0,0]]);mesh.TriangleIndices.AddRange([0,1,2]);mesh.TextureCoordinates.AddRange([[0,0],[float.NaN,0],[1,1]]);
        var issues=LfsPreparationValidation.AnalyzeGeometry([mesh]);
        Assert.Contains(issues,i=>i.Code=="DEGENERATE_FACE");Assert.Contains(issues,i=>i.Code=="INVALID_UV");
    }
}
