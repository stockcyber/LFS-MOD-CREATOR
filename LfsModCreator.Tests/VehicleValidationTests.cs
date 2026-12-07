using LfsModCreator.Core;
using System.IO.Compression;
using System.Text.Json.Nodes;

namespace LfsModCreator.Tests;

public sealed class VehicleValidationTests
{
    private static LfsProjectDocument Project()=>ProjectStore.Create("Validation fixture");
    private static SceneObject Triangle(string name="Body")
    {
        var o=new SceneObject{Name=name};o.Positions.AddRange([[0,0,0],[1,0,0],[0,1,0]]);o.TriangleIndices.AddRange([0,1,2]);o.TextureCoordinates.AddRange([[0,0],[1,0],[0,1]]);o.Normals.AddRange([[0,0,1],[0,0,1],[0,0,1]]);return o;
    }

    [Fact]
    public void GeometryAndTransformsAreReportedWithObjectAndSeverity()
    {
        var p=Project();var mesh=Triangle();mesh.TriangleIndices.AddRange([0,0,1]);mesh.Scale=[0,-1,50_000];mesh.Position=[200_000,0,0];p.Scene.Objects.Add(mesh);
        var report=VehicleValidator.Analyze(p,new VehicleValidationSettings());
        Assert.Contains(report.Issues,i=>i.Code=="DEGENERATE_FACES"&&i.ObjectId==mesh.Id&&i.Severity==ValidationSeverity.Error);
        Assert.Contains(report.Issues,i=>i.Code=="ZERO_SCALE");Assert.Contains(report.Issues,i=>i.Code=="NEGATIVE_SCALE");Assert.Contains(report.Issues,i=>i.Code=="OUTSIDE_PROFILE_BOUNDS");
    }

    [Fact]
    public void MaterialTextureUvAndNormalsCategoriesProduceActionableFindings()
    {
        var p=Project();var mesh=Triangle();mesh.MaterialName="missing";mesh.TextureCoordinates[1]=[2,0];mesh.Normals.Clear();p.Scene.Objects.Add(mesh);var mat=new SceneMaterial{Name="Paint",Opacity=2,DiffuseTexture=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".png")};p.Scene.Materials.Add(mat.Name,mat);
        var report=VehicleValidator.Analyze(p,new VehicleValidationSettings());
        Assert.Contains(report.Issues,i=>i.Category==ValidationCategory.Materials&&i.Code=="INVALID_MATERIAL_REFERENCE"&&i.ObjectName==mesh.Name);
        Assert.Contains(report.Issues,i=>i.Code=="INVALID_OPACITY");Assert.Contains(report.Issues,i=>i.Code=="TEXTURE_MISSING"&&i.Path==mat.DiffuseTexture);
        Assert.Contains(report.Issues,i=>i.Category==ValidationCategory.UvMapping&&i.Code=="UV_OUT_OF_RANGE");Assert.Contains(report.Issues,i=>i.Category==ValidationCategory.Normals&&i.Code=="INVALID_NORMALS");
    }

    [Fact]
    public void HierarchyLodAndProjectAssetsAreCheckedWithoutClaimingLfsCompatibility()
    {
        var p=Project();var mesh=Triangle();p.Scene.Objects.Add(mesh);var group=new SceneNode{Name="Empty",IsGroup=true};p.Scene.RootNodes.Add(group);p.Scene.Collections.Add(new SceneCollection{Name="unused"});
        var report=VehicleValidator.Analyze(p,VehicleValidationSettings.CreateProfile("Vehicle Model"));
        Assert.Contains(report.Issues,i=>i.Code=="EMPTY_GROUP");Assert.Contains(report.Issues,i=>i.Code=="EMPTY_COLLECTION");Assert.Contains(report.Issues,i=>i.Code=="UNORGANIZED_OBJECT");
        Assert.Contains(report.Issues,i=>i.Code=="LOD_INTERNAL_ONLY"&&i.Severity==ValidationSeverity.Information);Assert.Contains(report.Issues,i=>i.Code=="LOD1_ABSENT");
    }

    [Fact]
    public void HierarchyCycleAndDuplicateIdsAreReportedSafely()
    {
        var p=Project();var first=new SceneNode{Id="same",Name="A",IsGroup=true};var second=new SceneNode{Id="same",Name="B",IsGroup=true,ParentId="same"};first.Children.Add(second);second.Children.Add(first);p.Scene.RootNodes.Add(first);
        var report=VehicleValidator.Analyze(p,new VehicleValidationSettings());
        Assert.Contains(report.Issues,i=>i.Code=="HIERARCHY_CYCLE");Assert.Contains(report.Issues,i=>i.Code=="DUPLICATE_NODE_ID");
    }

    [Fact]
    public void ProfileBoundsAndSeverityAreValidated()
    {
        var settings=VehicleValidationSettings.CreateProfile("Vehicle Model");settings.MaximumObjectDimension=1;
        var p=Project();var mesh=Triangle();mesh.Positions[1]=[2,0,0];p.Scene.Objects.Add(mesh);
        var report=VehicleValidator.Analyze(p,settings);Assert.Contains(report.Issues,i=>i.Code=="OUTSIDE_PROFILE_BOUNDS"&&i.Severity==ValidationSeverity.Warning);
        settings.MaximumScaleMagnitude=0;Assert.Throws<ArgumentOutOfRangeException>(()=>VehicleValidator.Analyze(p,settings));
    }

    [Fact]
    public void WarningIgnoreStateAndProfilesAreConfigurable()
    {
        var p=Project();var mesh=Triangle();mesh.Position=[900,0,0];p.Scene.Objects.Add(mesh);var settings=VehicleValidationSettings.CreateProfile("Custom Profile");settings.MaximumAbsoluteCoordinate=10;settings.Units="cm";settings.VerticalAxis="Z";
        var first=VehicleValidator.Analyze(p,settings);var issue=Assert.Single(first.Issues.Where(i=>i.Code=="OUTSIDE_PROFILE_BOUNDS"));settings.IgnoredIssueKeys.Add(issue.Key);
        var again=VehicleValidator.Analyze(p,settings);Assert.True(Assert.Single(again.Issues.Where(i=>i.Code==issue.Code)).IsIgnored);Assert.Equal("cm",settings.Units);Assert.Equal("Z",settings.VerticalAxis);
    }

    [Fact]
    public void ReportsExportHtmlJsonAndText()
    {
        var report=VehicleValidator.Analyze(Project(),new VehicleValidationSettings());
        Assert.Contains("<table>",ValidationReportWriter.ToHtml(report));Assert.Contains("ProjectName",ValidationReportWriter.ToJson(report));Assert.Contains("Vehicle Validation Report",ValidationReportWriter.ToText(report));
    }

    [Fact]
    public async Task AnalysisCanBeCancelledAndProfilePersistsInLegacyCompatibleProjectFormat()
    {
        var p=Project();p.ValidationSettings.Profile="Vehicle Model";p.ValidationSettings.Units="cm";p.ValidationSettings.IgnoredIssueKeys.Add("key");p.ValidationSettings.PreparationSteps[VehicleValidator.WorkflowSteps[0]]=true;
        var dir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);var path=Path.Combine(dir,"profile.lfsproject");
        try{ProjectStore.Save(path,p);var restored=ProjectStore.Load(path);Assert.Equal("Vehicle Model",restored.ValidationSettings.Profile);Assert.Equal("cm",restored.ValidationSettings.Units);Assert.Contains("key",restored.ValidationSettings.IgnoredIssueKeys);Assert.True(restored.ValidationSettings.PreparationSteps[VehicleValidator.WorkflowSteps[0]]);using var cts=new CancellationTokenSource();cts.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>VehicleValidator.AnalyzeAsync(restored,restored.ValidationSettings,token:cts.Token));}
        finally{Directory.Delete(dir,true);}
    }

    [Fact]
    public void ProjectsWithoutValidationSettingsLoadWithDefaults()
    {
        var dir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);var path=Path.Combine(dir,"old.lfsproject");
        try
        {
            ProjectStore.Save(path,Project());using(var archive=ZipFile.Open(path,ZipArchiveMode.Update)){var entry=archive.GetEntry("project.json")!;string json;using(var reader=new StreamReader(entry.Open()))json=reader.ReadToEnd();var metadata=JsonNode.Parse(json)!.AsObject();metadata.Remove("ValidationSettings");entry.Delete();var updated=archive.CreateEntry("project.json",CompressionLevel.Optimal);using var writer=new StreamWriter(updated.Open());writer.Write(metadata.ToJsonString());}
            var restored=ProjectStore.Load(path);Assert.Equal("General 3D Model",restored.ValidationSettings.Profile);Assert.Empty(restored.ValidationSettings.IgnoredIssueKeys);
        }
        finally{Directory.Delete(dir,true);}
    }
}
