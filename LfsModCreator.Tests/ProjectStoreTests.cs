using LfsModCreator.Core;
using System.IO.Compression;
using System.Text.Json.Nodes;

namespace LfsModCreator.Tests;

public sealed class ProjectStoreTests
{
    [Fact]
    public void RoundTripsEditableSceneAndCreatesPreviousFileBackup()
    {
        var dir=Path.Combine(Path.GetTempPath(),"lfs-project-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);var file=Path.Combine(dir,"car.lfsproject");
        try
        {
            var p=ProjectStore.Create("Car",file);var obj=new SceneObject{Id="mesh_1",Name="Body",Position=[2,3,4],RotationDegrees=[10,20,30],Scale=[2,2,2],Pivot=[1,0,0],IsVisible=false,OptimizationMode=GeometryOptimizationMode.ProtectGeometry,MaterialName="paint"};obj.Positions.Add([0,0,0]);obj.Positions.Add([1,0,0]);obj.Positions.Add([0,1,0]);obj.TextureCoordinates.Add([0,0]);obj.TextureCoordinates.Add([1,0]);obj.TextureCoordinates.Add([0,1]);obj.TriangleIndices.AddRange([0,1,2]);p.Scene.Objects.Add(obj);p.Scene.Materials.Add("paint",new SceneMaterial{Name="paint",DiffuseTexture="paint.png",DiffuseColor=[1,0,0]});var node=new SceneNode{Id="node_1",Name="body"};node.Objects.Add(obj);p.Scene.RootNodes.Add(node);
            ProjectStore.Save(file,p);var loaded=ProjectStore.Load(file);var got=Assert.Single(loaded.Scene.Objects);Assert.Equal("mesh_1",got.Id);Assert.Equal(new[]{2f,3f,4f},got.Position);Assert.False(got.IsVisible);Assert.Equal(GeometryOptimizationMode.ProtectGeometry,got.OptimizationMode);Assert.Equal(new[]{1f,0f},got.TextureCoordinates[1]);Assert.Equal("body",Assert.Single(loaded.Scene.RootNodes).Name);Assert.Same(got,Assert.Single(loaded.Scene.RootNodes[0].Objects));Assert.Equal("paint.png",Path.GetFileName(loaded.Scene.Materials["paint"].DiffuseTexture));
            got.Position=[9,0,0];ProjectStore.Save(file,loaded);Assert.True(File.Exists(file+".bak"));Assert.Equal(new[]{9f,0f,0f},ProjectStore.Load(file).Scene.Objects[0].Position);
        }
        finally{Directory.Delete(dir,true);}
    }

    [Fact]
    public void RejectsCorruptAndUnsupportedPackages()
    {
        var dir=Path.Combine(Path.GetTempPath(),"lfs-project-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);var file=Path.Combine(dir,"bad.lfsproject");
        try{File.WriteAllText(file,"not a project");Assert.Throws<InvalidDataException>(()=>ProjectStore.Load(file));}
        finally{Directory.Delete(dir,true);}
    }

    [Fact]
    public void CorruptPrimaryRecoversValidatedPreviousProjectBackup()
    {
        var dir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);var path=Path.Combine(dir,"recover.lfsproject");
        try{var first=ProjectStore.Create("First",path);ProjectStore.Save(path,first);var second=ProjectStore.Create("Second",path);ProjectStore.Save(path,second);File.WriteAllText(path,"broken primary");var result=ProjectStore.LoadWithBackupFallback(path);Assert.True(result.UsedBackup);Assert.Equal("First",result.Project.Name);Assert.Equal(Path.GetFullPath(path),result.Project.ProjectPath);Assert.NotNull(result.PrimaryFailure);}
        finally{Directory.Delete(dir,true);}
    }

    [Fact]
    public void InvalidSceneIsRejectedBeforeReplacingExistingProject()
    {
        var dir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);var path=Path.Combine(dir,"safe.lfsproject");
        try{ProjectStore.Save(path,ProjectStore.Create("Keep"));var invalid=ProjectStore.Create("Invalid");invalid.Scene.RootNodes.Add(new SceneNode{Id="cycle",Name="Cycle",IsGroup=true});var cycle=invalid.Scene.RootNodes[0];cycle.Children.Add(cycle);Assert.Throws<InvalidDataException>(()=>ProjectStore.Save(path,invalid));Assert.Equal("Keep",ProjectStore.Load(path).Name);Assert.Equal("Invalid",invalid.Name);}
        finally{Directory.Delete(dir,true);}
    }

    [Fact]
    public void CollectCopiesAssetsAndUpdatesReferences()
    {
        var dir=Path.Combine(Path.GetTempPath(),"lfs-assets-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);var source=Path.Combine(dir,"source.png");File.WriteAllText(source,"texture");var proj=Path.Combine(dir,"project");Directory.CreateDirectory(proj);
        try{var p=ProjectStore.Create("Assets");p.Scene.Materials.Add("m",new SceneMaterial{Name="m",DiffuseTexture=source});var collected=Assert.Single(ProjectAssets.Collect(p,proj));Assert.True(File.Exists(collected));Assert.Equal("texture",File.ReadAllText(collected));Assert.Equal(collected,p.Scene.Materials["m"].DiffuseTexture);Assert.True(File.Exists(source));Assert.True(Assert.Single(ProjectAssets.List(p)).Found);}
        finally{Directory.Delete(dir,true);}
    }

    [Fact]
    public void RelinksMissingAssetAndWritesRecoverySnapshot()
    {
        var dir=Path.Combine(Path.GetTempPath(),"lfs-recovery-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);var recovery=Path.Combine(dir,"Recovery");var asset=Path.Combine(dir,"replacement.dds");File.WriteAllText(asset,"dds-data");var projectPath=Path.Combine(dir,"scene.lfsproject");
        try{var p=ProjectStore.Create("Recovery",projectPath);p.Scene.Materials.Add("m",new SceneMaterial{Name="m",DiffuseTexture=Path.Combine(dir,"gone.dds")});Assert.False(Assert.Single(ProjectAssets.List(p)).Found);Assert.Equal(1,ProjectAssets.Relink(p,Path.Combine(dir,"gone.dds"),asset));Assert.True(Assert.Single(ProjectAssets.List(p)).Found);ProjectStore.Save(projectPath,p);var manager=new ProjectBackupManager(recovery);var recoveryFile=manager.SaveRecovery(p);Assert.Contains(recoveryFile,manager.FindRecoveries());var restored=ProjectStore.Load(recoveryFile);Assert.Equal("Recovery",restored.Name);manager.DiscardRecovery(recoveryFile);Assert.Empty(manager.FindRecoveries());}
        finally{Directory.Delete(dir,true);}
    }

    [Fact]
    public void BackupPreferencesPersistValidateAndProjectBackupLimitIsEnforced()
    {
        var dir=Path.Combine(Path.GetTempPath(),"lfs-settings-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);try{var settingsFile=Path.Combine(dir,"settings.json");var store=new AutoBackupSettingsStore(settingsFile);var settings=new AutoBackupSettings{Enabled=false,IntervalMinutes=12,MaximumBackupFiles=2,BackupBeforeSave=false};store.Save(settings);var loaded=store.Load();Assert.False(loaded.Enabled);Assert.Equal(12,loaded.IntervalMinutes);Assert.Equal(2,loaded.MaximumBackupFiles);Assert.False(loaded.BackupBeforeSave);Assert.Throws<ArgumentOutOfRangeException>(()=>store.Save(new AutoBackupSettings{IntervalMinutes=0}));
        var projectPath=Path.Combine(dir,"car.lfsproject");var project=ProjectStore.Create("car",projectPath);ProjectStore.Save(projectPath,project);var backups=new ProjectBackupManager(Path.Combine(dir,"recovery"));backups.CreateBackup(project,2);Thread.Sleep(3);backups.CreateBackup(project,2);Thread.Sleep(3);backups.CreateBackup(project,2);Assert.Equal(2,Directory.GetFiles(Path.Combine(dir,"Backups"),"*.lfsproject").Length);}
        finally{Directory.Delete(dir,true);}
    }

    [Fact]
    public void RecentProjectsDeduplicateLimitAndRemoveWithoutDeletingProject()
    {
        var dir=Path.Combine(Path.GetTempPath(),"lfs-recent-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);try{var a=Path.Combine(dir,"a.lfsproject");var b=Path.Combine(dir,"b.lfsproject");File.WriteAllText(a,"a");File.WriteAllText(b,"b");var recent=new RecentProjectsStore(Path.Combine(dir,"recent.json"),2);recent.Record(a,"A");recent.Record(b,"B");recent.Record(a,"A2");Assert.Equal(new[]{"A2","B"},recent.Load().Select(x=>x.Name));Assert.True(recent.Load()[0].Exists);recent.Remove(a);Assert.Single(recent.Load());Assert.True(File.Exists(a));File.Delete(b);Assert.False(recent.Load()[0].Exists);}
        finally{Directory.Delete(dir,true);}
    }

    [Fact]
    public void LodSettingsRoundTripAndV06ProjectsDefaultSettings()
    {
        var dir=Path.Combine(Path.GetTempPath(),"lfs-lodsettings-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);var file=Path.Combine(dir,"lod.lfsproject");try{var p=ProjectStore.Create("lod",file);p.LodSettings=new(){ReductionPercent=[40,65,85],TargetTriangles=[100,50,null],PreserveBorders=false,PreserveUvSeams=true,PreserveNormals=false,NormalAngleDegrees=32,MaximumError=0.25};ProjectStore.Save(file,p);var loaded=ProjectStore.Load(file);Assert.Equal(new[]{40d,65d,85d},loaded.LodSettings.ReductionPercent);Assert.Equal(new int?[]{100,50,null},loaded.LodSettings.TargetTriangles);Assert.False(loaded.LodSettings.PreserveBorders);Assert.Equal(0.25,loaded.LodSettings.MaximumError);
            var old=Path.Combine(dir,"old.lfsproject");using(var input=ZipFile.OpenRead(file))using(var output=ZipFile.Open(old,ZipArchiveMode.Create)){foreach(var entry in input.Entries){var created=output.CreateEntry(entry.FullName);using var src=entry.Open();using var dst=created.Open();if(entry.FullName=="project.json"){var json=JsonNode.Parse(src)!.AsObject();json.Remove("LodSettings");System.Text.Json.JsonSerializer.Serialize(dst,json);}else src.CopyTo(dst);}}Assert.Equal(new[]{50d,75d,90d},ProjectStore.Load(old).LodSettings.ReductionPercent);}
        finally{Directory.Delete(dir,true);}
    }

    [Fact]
    public void LfsPreparationRolesPersistAndOlderProjectsDefaultThem()
    {
        var dir=Path.Combine(Path.GetTempPath(),"lfs-prep-project-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);var file=Path.Combine(dir,"prep.lfsproject");
        try
        {
            var project=ProjectStore.Create("prep",file);var mesh=new SceneObject{Name="Body"};mesh.Positions.AddRange([[0,0,0],[1,0,0],[0,1,0]]);mesh.TriangleIndices.AddRange([0,1,2]);project.Scene.Objects.Add(mesh);project.LfsPreparationSettings.ObjectLodRoles[mesh.Id]=LfsLodRole.VisualLod1;project.LfsPreparationSettings.SkinId="ABC123";project.LfsPreparationSettings.CompatibilityProfile=LfsCompatibilityProfile.WipTest;project.LfsPreparationSettings.OrientationConfirmed=true;project.LfsPreparationSettings.SourceUnitsToMetres=.01f;ProjectStore.Save(file,project);
            var loaded=ProjectStore.Load(file);Assert.Equal(LfsLodRole.VisualLod1,loaded.LfsPreparationSettings.ObjectLodRoles[mesh.Id]);Assert.Equal("ABC123",loaded.LfsPreparationSettings.SkinId);Assert.Equal(LfsCompatibilityProfile.WipTest,loaded.LfsPreparationSettings.CompatibilityProfile);Assert.True(loaded.LfsPreparationSettings.OrientationConfirmed);Assert.Equal(.01f,loaded.LfsPreparationSettings.SourceUnitsToMetres);
            var old=Path.Combine(dir,"old.lfsproject");using(var input=ZipFile.OpenRead(file))using(var output=ZipFile.Open(old,ZipArchiveMode.Create)){foreach(var entry in input.Entries){var created=output.CreateEntry(entry.FullName);using var src=entry.Open();using var dst=created.Open();if(entry.FullName=="project.json"){var json=JsonNode.Parse(src)!.AsObject();json.Remove("LfsPreparationSettings");System.Text.Json.JsonSerializer.Serialize(dst,json);}else src.CopyTo(dst);}}
            Assert.Empty(ProjectStore.Load(old).LfsPreparationSettings.ObjectLodRoles);
        }
        finally{Directory.Delete(dir,true);}
    }
}
