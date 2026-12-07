using LfsModCreator.Core;
using LfsModCreator.Importers;

namespace LfsModCreator.Tests;

public sealed class ObjExporterTests
{
    [Fact]
    public async Task Export_reimports_triangles_uvs_normals_and_materials()
    {
        var directory = NewDirectory();
        try
        {
            var scene = TriangleScene();
            var output = Path.Combine(directory, "vehicle.obj");
            var result = ObjExporter.Export(scene, new ObjExportOptions { OutputPath = output });
            var imported = await new ObjImporter().ImportAsync(output);
            Assert.Equal(1, result.ObjectCount);
            Assert.Equal(1, result.TriangleCount);
            Assert.Equal(1, imported.TriangleCount);
            Assert.Equal("Body", imported.Objects[0].Name);
            Assert.Equal("Paint", imported.Objects[0].MaterialName);
            Assert.Equal(3, imported.Objects[0].TextureCoordinates.Count);
            Assert.All(imported.Objects[0].TextureCoordinates, uv => Assert.NotNull(uv));
            Assert.Equal(3, imported.Objects[0].Normals.Count);
            Assert.All(imported.Objects[0].Normals, n => Assert.NotNull(n));
            Assert.Equal([0.25f, 0.5f], imported.Objects[0].TextureCoordinates[1]);
            Assert.Equal([0.2f, 0.4f, 0.8f], imported.Materials["Paint"].DiffuseColor);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void Export_honors_selection_visibility_transform_and_overwrite_protection()
    {
        var directory = NewDirectory();
        try
        {
            var scene = TriangleScene();
            scene.Objects[0].Position = [2, 0, 0];
            scene.Objects.Add(scene.Objects[0].Duplicate("Hidden"));
            scene.Objects[1].IsVisible = false;
            var output = Path.Combine(directory, "selected.obj");
            var options = new ObjExportOptions { OutputPath = output, SelectedObjectIds = [scene.Objects[0].Id], VisibleOnly = true };
            Assert.Equal(1, ObjExporter.Export(scene, options).ObjectCount);
            Assert.Contains("v 2 ", File.ReadAllText(output));
            Assert.Throws<IOException>(() => ObjExporter.Export(scene, options));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void Export_cancellation_does_not_leave_a_partial_obj()
    {
        var directory = NewDirectory();
        try
        {
            using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
            var output = Path.Combine(directory, "cancelled.obj");
            Assert.Throws<OperationCanceledException>(() => ObjExporter.Export(TriangleScene(), new ObjExportOptions { OutputPath = output }, cancellationToken: cancellation.Token));
            Assert.False(File.Exists(output));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task Export_copies_texture_to_relative_path_without_changing_original()
    {
        var directory = NewDirectory();
        try
        {
            var sourceTexture = Path.Combine(directory, "original.png");
            await File.WriteAllBytesAsync(sourceTexture, [1, 3, 3, 7]);
            var scene = TriangleScene();
            scene.Materials["Paint"].DiffuseTexture = sourceTexture;
            scene.Materials["Paint"].ResolvedTexturePath = sourceTexture;
            scene.Materials["Paint"].NormalTexture = sourceTexture;
            scene.Materials["Paint"].SpecularTexture = sourceTexture;
            var output = Path.Combine(directory, "export", "vehicle.obj"); Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            ObjExporter.Export(scene, new ObjExportOptions { OutputPath = output, ProjectDirectory = directory });
            var mtl = await File.ReadAllTextAsync(Path.ChangeExtension(output, ".mtl"));
            Assert.Contains("map_Kd vehicle_textures/", mtl);
            Assert.Contains("map_Bump vehicle_textures/", mtl);
            Assert.Contains("map_Ks vehicle_textures/", mtl);
            Assert.True(File.Exists(sourceTexture));
            var imported = await new ObjImporter().ImportAsync(output);
            Assert.True(File.Exists(imported.Materials["Paint"].ResolvedTexturePath));
            Assert.True(File.Exists(imported.Materials["Paint"].NormalTexture));
            Assert.True(File.Exists(imported.Materials["Paint"].SpecularTexture));
        }
        finally { Directory.Delete(directory, true); }
    }

    private static SceneModel TriangleScene()
    {
        var scene = new SceneModel { SourcePath = string.Empty };
        var obj = new SceneObject { Name = "Body", MaterialName = "Paint" };
        obj.Positions.AddRange([[0, 0, 0], [1, 0, 0], [0, 1, 0]]);
        obj.TextureCoordinates.AddRange([[0, 0], [0.25f, 0.5f], [1, 1]]);
        obj.Normals.AddRange([[0, 0, 1], [0, 0, 1], [0, 0, 1]]);
        obj.TriangleIndices.AddRange([0, 1, 2]); scene.Objects.Add(obj);
        scene.Materials.Add("Paint", new SceneMaterial { Name = "Paint", DiffuseColor = [0.2f, 0.4f, 0.8f] });
        return scene;
    }
    private static string NewDirectory() { var path = Path.Combine(Path.GetTempPath(), "LfsObjExport_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(path); return path; }
}
