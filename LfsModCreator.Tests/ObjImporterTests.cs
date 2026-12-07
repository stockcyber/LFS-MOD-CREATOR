using LfsModCreator.Importers;

namespace LfsModCreator.Tests;

public sealed class ObjImporterTests
{
    [Fact]
    public async Task ImportsQuadWithIndependentUvAndNormalIndicesAndNegativeIndices()
    {
        var root = Path.Combine(Path.GetTempPath(), "LfsModCreatorTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "textures"));
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "car.obj"), """
                mtllib car.mtl
                o Body
                v 0 0 0
                v 1 0 0
                v 1 1 0
                v 0 1 0
                vt 0 0
                vt 1 0
                vt 1 1
                vt 0 1
                vn 0 0 1
                usemtl Paint
                f -4/-4/-1 -3/-3/-1 -2/-2/-1 -1/-1/-1
                """);
            await File.WriteAllTextAsync(Path.Combine(root, "car.mtl"), """
                newmtl Paint
                Ka 0.1 0.2 0.3
                Kd 0.8 0.7 0.6
                Ks 0.4 0.4 0.4
                Ns 32
                Tr 0.25
                illum 2
                map_Kd textures/paint.png
                """);
            var texture = Path.Combine(root, "textures", "paint.png");
            await File.WriteAllBytesAsync(texture, []);

            var scene = await new ObjImporter().ImportAsync(Path.Combine(root, "car.obj"));

            var obj = Assert.Single(scene.Objects);
            Assert.Equal(6, obj.TriangleIndices.Count);
            Assert.Equal(4, obj.Positions.Count);
            Assert.Equal(4, obj.TextureCoordinates.Count);
            Assert.All(obj.TextureCoordinates, uv => Assert.NotNull(uv));
            Assert.All(obj.Normals, normal => Assert.Equal(new[] { 0f, 0f, 1f }, normal));
            var material = scene.Materials["Paint"];
            Assert.Equal(0.75f, material.Opacity);
            Assert.Equal(32f, material.Shininess);
            Assert.Equal(2, material.IlluminationModel);
            Assert.Equal(Path.GetFullPath(texture), material.ResolvedTexturePath);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task PreservesMissingUvAsNullRatherThanInventingCoordinates()
    {
        var root = Path.Combine(Path.GetTempPath(), "LfsModCreatorTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "plain.obj"), "v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n");
            var scene = await new ObjImporter().ImportAsync(Path.Combine(root, "plain.obj"));
            var obj = Assert.Single(scene.Objects);
            Assert.Equal(3, obj.TextureCoordinates.Count);
            Assert.All(obj.TextureCoordinates, Assert.Null);
        }
        finally { Directory.Delete(root, true); }
    }
}

public sealed class SceneTransformTests
{
    private static LfsModCreator.Core.SceneObject Triangle() {
        var obj = new LfsModCreator.Core.SceneObject { Name = "triangle" };
        obj.Positions.AddRange([[0,0,0],[2,0,0],[0,2,0]]); return obj;
    }

    [Fact]
    public void AppliesScaleAroundObjectCenterAndTranslation()
    {
        var obj=Triangle(); obj.Scale=[2,2,2]; obj.Position=[3,0,0];
        var points=LfsModCreator.Core.SceneTransforms.GetTransformedPositions(obj);
        Assert.Equal(new[]{2f,-1f,0f},points[0]);
        Assert.Equal(new[]{6f,-1f,0f},points[1]);
    }

    [Fact]
    public void AppliesRotationInDegrees()
    {
        var obj=Triangle(); obj.RotationDegrees=[0,0,90];
        var points=LfsModCreator.Core.SceneTransforms.GetTransformedPositions(obj);
        Assert.Equal(2f,points[0][0],3); Assert.Equal(0f,points[0][1],3);
    }

    [Fact]
    public void TransformCommandCanUndoAndRedo()
    {
        var obj=Triangle(); var history=new LfsModCreator.Core.CommandHistory();
        history.Execute(new LfsModCreator.Core.TransformCommand(obj,[4,5,6],[0,0,90],[2,2,2]));
        Assert.Equal(new[]{4f,5f,6f},obj.Position);
        Assert.True(history.Undo()); Assert.Equal(new[]{0f,0f,0f},obj.Position); Assert.Equal(new[]{1f,1f,1f},obj.Scale);
        Assert.True(history.Redo()); Assert.Equal(new[]{4f,5f,6f},obj.Position); Assert.Equal(new[]{0f,0f,90f},obj.RotationDegrees);
    }

    [Fact]
    public void ChangingPivotPreservesTransformedGeometry()
    {
        var obj=Triangle();obj.Position=[3,-1,2];obj.RotationDegrees=[30,45,0];obj.Scale=[2,1.5f,0.8f];
        var before=LfsModCreator.Core.SceneTransforms.GetTransformedPositions(obj);
        LfsModCreator.Core.SceneTransforms.SetPivotPreservingGeometry(obj,[5,2,-3]);
        var after=LfsModCreator.Core.SceneTransforms.GetTransformedPositions(obj);
        for(var i=0;i<before.Length;i++)for(var axis=0;axis<3;axis++)Assert.Equal(before[i][axis],after[i][axis],4);
    }

    [Fact]
    public void AppliesGroupRotationAndTranslationToMultipleObjects()
    {
        var a=Triangle();var b=Triangle();a.Position=[-2,0,0];b.Position=[2,0,0];
        LfsModCreator.Core.SceneTransforms.ApplySelection([a,b],[1,2,0],[0,0,90],[1,1,1]);
        var ac=LfsModCreator.Core.SceneTransforms.GetTransformedPositions(a);var bc=LfsModCreator.Core.SceneTransforms.GetTransformedPositions(b);
        var ax=(ac.Min(p=>p[0])+ac.Max(p=>p[0]))/2;var ay=(ac.Min(p=>p[1])+ac.Max(p=>p[1]))/2;var bx=(bc.Min(p=>p[0])+bc.Max(p=>p[0]))/2;var by=(bc.Min(p=>p[1])+bc.Max(p=>p[1]))/2;
        Assert.Equal(2f,(ax+bx)/2,3);Assert.Equal(3f,(ay+by)/2,3);Assert.Equal(ax,bx,3);Assert.Equal(4f,Math.Abs(by-ay),3);
    }
}

public sealed class SceneDiagnosticsTests
{
    private static LfsModCreator.Core.SceneObject Mesh(params float[][] uvs)
    {
        var obj=new LfsModCreator.Core.SceneObject{Name="test"};
        obj.Positions.AddRange(Enumerable.Range(0,uvs.Length).Select(i=>new[]{(float)i,0f,0f}));
        obj.TextureCoordinates.AddRange(uvs.Select(uv=>(float[]?)uv));
        return obj;
    }

    [Fact]
    public void SelectionSupportsToggleAndSelectAll()
    {
        var a=new LfsModCreator.Core.SceneObject{Name="a"};var b=new LfsModCreator.Core.SceneObject{Name="b"};var s=new LfsModCreator.Core.SceneSelection();
        s.Select(a);Assert.True(s.Toggle(b));Assert.Equal(2,s.Items.Count);Assert.False(s.Toggle(b));Assert.Single(s.Items);s.SelectAll([a,b]);Assert.Equal(2,s.Items.Count);s.Clear();Assert.Empty(s.Items);
    }

    [Fact]
    public void UvAnalyzerFindsOverlappingFacesAndOutOfRangeUv()
    {
        var obj=Mesh([0,0],[1,0],[0,1],[0.1f,0.1f],[0.9f,0.1f],[0.1f,0.9f],[1.2f,0],[2,0],[1.2f,1]);
        obj.TriangleIndices.AddRange([0,1,2,3,4,5,6,7,8]);
        var issues=LfsModCreator.Core.UvOverlapAnalyzer.Analyze(obj);
        Assert.Contains(issues,i=>i.Code=="UV_OVERLAP");Assert.Contains(issues,i=>i.Code=="UV_OUT_OF_RANGE");
    }

    [Fact]
    public void UvAnalyzerFlagsMissingAndDegenerateCoordinates()
    {
        var obj=Mesh([0,0],[0.5f,0.5f],[1,1],[0,0]);obj.TextureCoordinates[3]=null;obj.TriangleIndices.AddRange([0,1,2,0,3,1]);
        var issues=LfsModCreator.Core.UvOverlapAnalyzer.Analyze(obj);
        Assert.Contains(issues,i=>i.Code=="UV_DEGENERATE");Assert.Contains(issues,i=>i.Code=="UV_MISSING");
    }

    [Fact]
    public void TextureAssignmentSuggestsButDoesNotApplyAssociation()
    {
        var material=new LfsModCreator.Core.SceneMaterial{Name="body_paint"};
        var result=LfsModCreator.Core.TextureAssignment.Suggest([material],["C:/textures/body_diffuse.png"]);
        var suggestion=Assert.Single(result);Assert.Equal("Low",suggestion.Level);Assert.Null(material.ResolvedTexturePath);
    }

    [Fact]
    public void TextureAssignmentRecognizesExactMapSuffixWithHighConfidence()
    {
        var material=new LfsModCreator.Core.SceneMaterial{Name="body"};var suggestion=Assert.Single(LfsModCreator.Core.TextureAssignment.Suggest([material],["body_diffuse.png"]));
        Assert.Equal("High",suggestion.Level);Assert.Equal(100,suggestion.Confidence);Assert.Null(material.ResolvedTexturePath);
    }

    [Fact]
    public void GlobalHistoryUndoesAndRedoesRenameDuplicateDeleteAndMaterialEdits()
    {
        var history=new LfsModCreator.Core.UndoRedoHistory();var obj=new LfsModCreator.Core.SceneObject{Name="Body"};
        var oldName=obj.Name;obj.Name="Chassis";history.Record("Rename",()=>obj.Name=oldName,()=>obj.Name="Chassis");
        Assert.True(history.Undo());Assert.Equal("Body",obj.Name);Assert.True(history.Redo());Assert.Equal("Chassis",obj.Name);
        var scene=new LfsModCreator.Core.SceneModel{SourcePath="sample.obj"};scene.Objects.Add(obj);var before=scene.Objects.ToArray();var duplicate=obj.Duplicate();scene.Objects.Add(duplicate);var after=scene.Objects.ToArray();
        history.Record("Duplicate",()=>{scene.Objects.Clear();scene.Objects.AddRange(before);},()=>{scene.Objects.Clear();scene.Objects.AddRange(after);});
        Assert.True(history.Undo());Assert.Single(scene.Objects);Assert.True(history.Redo());Assert.Equal(2,scene.Objects.Count);
        var removed=scene.Objects.ToArray();scene.Objects.Remove(duplicate);var remaining=scene.Objects.ToArray();
        history.Record("Delete",()=>{scene.Objects.Clear();scene.Objects.AddRange(removed);},()=>{scene.Objects.Clear();scene.Objects.AddRange(remaining);});
        Assert.True(history.Undo());Assert.Equal(2,scene.Objects.Count);Assert.True(history.Redo());Assert.Single(scene.Objects);
        var mat=new LfsModCreator.Core.SceneMaterial{Name="Paint"};mat.DiffuseColor=[0.2f,0.3f,0.4f];var old=(float[])mat.DiffuseColor.Clone();mat.DiffuseColor=[1,0,0];var changed=(float[])mat.DiffuseColor.Clone();
        history.Record("Material",()=>mat.DiffuseColor=old,()=>mat.DiffuseColor=changed);Assert.True(history.Undo());Assert.Equal(old,mat.DiffuseColor);Assert.True(history.Redo());Assert.Equal(changed,mat.DiffuseColor);
    }

    [Fact]
    public void GeometryAnalyzerReportsDegenerateGeometryAndMissingNormals()
    {
        var obj=new LfsModCreator.Core.SceneObject{Name="broken"};obj.Positions.AddRange([[0,0,0],[0,0,0],[0,1,0]]);obj.TriangleIndices.AddRange([0,1,2]);
        var report=LfsModCreator.Core.GeometryAnalyzer.Analyze(obj);
        Assert.Equal(1,report.DegenerateTriangles);Assert.Equal(3,report.MissingNormals);Assert.Equal(1,report.DuplicateVertices);Assert.Equal(2,report.Edges);
    }
}
