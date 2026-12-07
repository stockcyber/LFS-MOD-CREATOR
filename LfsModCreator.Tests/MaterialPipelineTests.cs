using LfsModCreator.Core;

namespace LfsModCreator.Tests;

public sealed class MaterialPipelineTests
{
    [Fact]
    public void LibraryCreateDuplicateRenameApplyAndUndoPreserveIndependentIds()
    {
        var scene = new SceneModel { SourcePath = "scene.obj" }; var history = new UndoRedoHistory();
        var paint = MaterialLibrary.Create(scene, history, "Paint"); paint.DiffuseColor = [1, 0, 0]; paint.UvRotationDegrees = 30;
        var copy = MaterialLibrary.Duplicate(scene, history, paint, "Paint Copy");
        Assert.NotEqual(paint.Id, copy.Id); Assert.Equal(paint.DiffuseColor, copy.DiffuseColor); Assert.Equal(30, copy.UvRotationDegrees);
        var obj = new SceneObject { Name = "Body", MaterialName = "Paint" }; scene.Objects.Add(obj);
        MaterialLibrary.Apply(scene, history, copy, [obj]); Assert.Equal("Paint Copy", obj.MaterialName);
        MaterialLibrary.Rename(scene, history, copy, "Paint Variant"); Assert.Equal("Paint Variant", obj.MaterialName);
        Assert.True(history.Undo()); Assert.Equal("Paint Copy", obj.MaterialName);
        Assert.True(history.Redo()); Assert.Equal("Paint Variant", obj.MaterialName);
        Assert.Contains(MaterialLibrary.Search(scene, "variant"), m => m.Id == copy.Id);
        Assert.Throws<InvalidOperationException>(() => MaterialLibrary.RemoveUnused(scene, history, copy));
    }

    [Fact]
    public void UnusedMaterialRemovalUndoRestoresPropertiesAndId()
    {
        var scene = new SceneModel { SourcePath = "scene.obj" }; var history = new UndoRedoHistory();
        var material = MaterialLibrary.Create(scene, history, "Spare"); material.SpecularColor = [0.2f, 0.3f, 0.4f]; var id = material.Id;
        MaterialLibrary.RemoveUnused(scene, history, material);
        Assert.Empty(scene.Materials); Assert.True(history.Undo());
        Assert.Equal(id, scene.Materials["Spare"].Id); Assert.Equal(new[] { .2f,.3f,.4f }, scene.Materials["Spare"].SpecularColor);
    }

    [Fact]
    public void TextureDiagnosticsFindMissingReferenceAndSameContentWithoutRejectingUnknownFormat()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        try
        {
            var a = Path.Combine(dir, "a.custom"); var b = Path.Combine(dir, "b.custom"); File.WriteAllBytes(a, [1,2,3,4]); File.Copy(a,b);
            var scene = new SceneModel { SourcePath = Path.Combine(dir, "scene.obj") };
            scene.Materials.Add("A", new SceneMaterial { Name="A", DiffuseTexture=a, ResolvedTexturePath=a });
            scene.Materials.Add("B", new SceneMaterial { Name="B", DiffuseTexture=b, ResolvedTexturePath=b });
            scene.Materials.Add("Missing", new SceneMaterial { Name="Missing", DiffuseTexture=Path.Combine(dir,"gone.png") });
            scene.Materials.Add("No map", new SceneMaterial { Name="No map" });
            var issues = MaterialLibrary.DiagnoseTextures(scene);
            Assert.Equal(2, issues.Count(i => i.Code == "TEXTURE_DUPLICATE_CONTENT"));
            Assert.Contains(issues, i => i.Code == "TEXTURE_MISSING"); Assert.Contains(issues, i => i.Code == "MATERIAL_NO_DIFFUSE");
            Assert.DoesNotContain(issues, i => i.Code == "TEXTURE_INVALID" && i.Path == a);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void MaterialIdAndUvRotationRoundTripAndLegacyDefaultsRemainValid()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "car.lfsproject"); var p = ProjectStore.Create("Car", path);
            var material = new SceneMaterial { Name="Paint", UvRotationDegrees=22.5f, NormalTexture="normal.png", SpecularTexture="spec.png" };
            p.Scene.Materials.Add(material.Name, material); ProjectStore.Save(path,p); var loaded = ProjectStore.Load(path).Scene.Materials["Paint"];
            Assert.Equal(material.Id, loaded.Id); Assert.Equal(22.5f, loaded.UvRotationDegrees); Assert.Equal("normal.png", Path.GetFileName(loaded.NormalTexture));
        }
        finally { Directory.Delete(dir, true); }
    }
}
