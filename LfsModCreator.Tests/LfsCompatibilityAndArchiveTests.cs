using LfsModCreator.Core;

namespace LfsModCreator.Tests;

public sealed class LfsCompatibilityAndArchiveTests
{
    [Fact]
    public void CompatibilityReportSeparatesMissingRolesAndManualEditorReview()
    {
        var scene=new SceneModel{SourcePath="demo.obj"};var body=new SceneObject{Name="body"};body.Positions.AddRange([[0,0,0],[1,0,0],[0,1,0]]);body.TriangleIndices.AddRange([0,1,2]);scene.Objects.Add(body);
        var project=new LfsProjectDocument{Name="demo",Scene=scene};var report=LfsCompatibilityService.Build(project,project.LfsPreparationSettings,new("demo",DateTimeOffset.UtcNow,"test","Vehicle",[],[]));
        Assert.Equal(LfsCompatibilityState.Red,report.State);Assert.Contains(report.Findings,f=>f.Code=="LFS_LOD1_MISSING");Assert.Contains(report.Findings,f=>f.Code=="LFS_MATERIAL_MAPPING_MANUAL"&&f.Basis==LfsRuleBasis.RequiresLfsEditor);Assert.DoesNotContain(report.Summary,"approved",StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ArchiveValidatorReportsNameSizeSignatureOriginAndOptionalIntegrity()
    {
        var root=Path.Combine(Path.GetTempPath(),"lfs-archive-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);var file=Path.Combine(root,"Demo.7z");await File.WriteAllBytesAsync(file,[0x37,0x7A,0xBC,0xAF,0x27,0x1C,0]);var tester=new FakeTester(new(true,true,true,"Archive test passed."));
        try{var report=await new LfsArchiveValidator(tester).ValidateAsync(file,"Demo",100,root,true,true);Assert.Equal(LfsArchiveState.ValidToContinue,report.State);Assert.Equal(1,tester.Calls);Assert.All(report.Checks.Where(c=>c.Name!="7z integrity"),c=>Assert.NotEqual("Error",c.State));}
        finally{Directory.Delete(root,true);}
    }

    [Fact]
    public async Task ArchiveValidatorFlagsWrongNameLimitAndUnconfirmedOrigin()
    {
        var root=Path.Combine(Path.GetTempPath(),"lfs-archive-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);var file=Path.Combine(root,"Other.7z");await File.WriteAllBytesAsync(file,[0x37,0x7A,0xBC,0xAF,0x27,0x1C,0,0]);
        try{var report=await new LfsArchiveValidator(new FakeTester(new(false,false,false,"missing"))).ValidateAsync(file,"Demo",5,root,false,false);Assert.Equal(LfsArchiveState.Invalid,report.State);Assert.Contains(report.Checks,c=>c.Name=="Name"&&c.State=="Error");Assert.Contains(report.Checks,c=>c.Name=="Size"&&c.State=="Error");Assert.Contains(report.Checks,c=>c.Name=="Origin"&&c.State=="Warning");}
        finally{Directory.Delete(root,true);}
    }

    [Fact]
    public async Task ArchiveValidatorExplainsIntegrityLimitWithoutEditorBinary()
    {
        var root=Path.Combine(Path.GetTempPath(),"lfs-archive-no-tool-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);var file=Path.Combine(root,"Demo.7z");await File.WriteAllBytesAsync(file,[0x37,0x7A,0xBC,0xAF,0x27,0x1C,0]);
        try{var result=await new LfsArchiveValidator().ValidateAsync(file,"Demo",100,null,true,true);var check=Assert.Single(result.Checks.Where(c=>c.Name=="7z integrity"));Assert.Equal("Warning",check.State);Assert.Contains("No independent",check.Detail);}
        finally{Directory.Delete(root,true);}
    }

    private sealed class FakeTester(SevenZipTestResult result):ISevenZipIntegrityTester
    {public int Calls{get;private set;}public Task<SevenZipTestResult> TestAsync(string executablePath,string archivePath,CancellationToken token=default){Calls++;return Task.FromResult(result);}}
}
