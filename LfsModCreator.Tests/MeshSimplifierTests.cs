using LfsModCreator.Core;

namespace LfsModCreator.Tests;

public sealed class MeshSimplifierTests
{
    [Fact]
    public void Simplify_ClosedMeshReducesFacesAndKeepsSourceUvAndMaterial()
    {
        var source=Octahedron();source.MaterialName="Paint";
        var result=MeshSimplifier.Simplify(source,new SimplificationOptions(0.4,PreserveBorders:false,PreserveNormals:false));
        Assert.True(result.After<result.Before);Assert.Equal("Paint",result.Mesh.MaterialName);Assert.Equal(24,source.TriangleIndices.Count);Assert.Equal(source.Positions.Count,source.TextureCoordinates.Count);
        Assert.All(result.Mesh.TriangleIndices,i=>Assert.InRange(i,0,result.Mesh.Positions.Count-1));
        Assert.Equal(result.Mesh.Positions.Count,result.Mesh.TextureCoordinates.Count);
    }

    [Fact]
    public void ProtectedObject_IsReturnedUnchanged()
    {
        var source=Octahedron();source.OptimizationMode=GeometryOptimizationMode.ProtectGeometry;
        var result=MeshSimplifier.Simplify(source,new SimplificationOptions(0.5,PreserveBorders:false,PreserveNormals:false));
        Assert.Equal(result.Before,result.After);Assert.Equal("ProtectGeometry",result.Status);
    }

    [Fact]
    public void PreserveUvSeams_PreventsCollapsingAcrossSplitVertices()
    {
        var mesh=new SceneObject{Name="seam"};mesh.Positions.AddRange([[0,0,0],[1,0,0],[0,1,0],[0,0,0],[1,0,0],[1,1,0]]);mesh.TextureCoordinates.AddRange([[0f,0f],[1f,0f],[0f,1f],[0.5f,0f],[0.6f,0f],[1f,1f]]);mesh.TriangleIndices.AddRange([0,1,2,3,4,5]);
        var result=MeshSimplifier.Simplify(mesh,new SimplificationOptions(0.9,PreserveBorders:false,PreserveUvSeams:true,PreserveNormals:false));
        Assert.Equal(2,result.After);Assert.Equal(mesh.TextureCoordinates[0],result.Mesh.TextureCoordinates[result.Mesh.Positions.FindIndex(p=>p.SequenceEqual(mesh.Positions[0]))]);
    }

    [Fact]
    public void EmptyMesh_ReturnsSafely()
    {
        var result=MeshSimplifier.Simplify(new SceneObject{Name="empty"});Assert.Equal(0,result.After);
    }

    [Fact]
    public async Task LodGenerator_CreatesSeparateLevelsAndLeavesSource()
    {
        var source=Octahedron();var levels=await LodGenerator.GenerateAsync([source],[0.25,0.5]);
        Assert.Equal(2,levels.Count);Assert.Equal("LOD1 | mesh",levels[0].Objects[0].Name);Assert.False(levels[0].Objects[0].IsVisible);Assert.Equal(24,source.TriangleIndices.Count);
        Assert.All(levels.SelectMany(l=>l.Objects),obj=>Assert.NotSame(source,obj));
    }

    [Fact]
    public void CancelledSimplification_ThrowsBeforeChangingSource()
    {
        var source=Octahedron();using var cts=new CancellationTokenSource();cts.Cancel();
        Assert.Throws<OperationCanceledException>(()=>MeshSimplifier.Simplify(source,new SimplificationOptions(0.5,PreserveBorders:false,PreserveNormals:false),token:cts.Token));Assert.Equal(24,source.TriangleIndices.Count);
    }

    [Fact]
    public void MeshEditHistory_UndoRedoRestoresGeometryIndicesUvsAndNormals()
    {
        var source=Octahedron();var optimized=MeshSimplifier.Simplify(source,new SimplificationOptions(0.25,PreserveBorders:false,PreserveNormals:false)).Mesh;var originalIndices=source.TriangleIndices.ToArray();var history=new UndoRedoHistory();
        MeshEditHistory.Apply(source,optimized,history);
        Assert.Equal(optimized.TriangleIndices,source.TriangleIndices);Assert.True(history.Undo());Assert.Equal(originalIndices,source.TriangleIndices);Assert.Equal(6,source.Positions.Count);Assert.Equal(6,source.TextureCoordinates.Count);Assert.True(history.Redo());Assert.Equal(optimized.TriangleIndices,source.TriangleIndices);
    }

    [Fact]
    public void Repair_RecalculatesNormalsAndRemovesDegenerateTrianglesWithoutTouchingSource()
    {
        var source=Octahedron();source.Normals.AddRange(Enumerable.Repeat<float[]?>(null,source.Positions.Count));source.TriangleIndices.AddRange([0,0,1]);
        var report=MeshRepair.Analyze(source);Assert.Equal(1,report.DegenerateTriangles);Assert.True(report.InvalidNormals>0);
        var fixedNormals=MeshRepair.RecalculateNormals(source);Assert.Equal(fixedNormals.Positions.Count,fixedNormals.Normals.Count);Assert.All(fixedNormals.Normals.Where(n=>n is not null),n=>Assert.True(float.IsFinite(n![0])));
        var cleaned=MeshRepair.RemoveDegenerateFaces(source);Assert.Equal(24,cleaned.TriangleIndices.Count);Assert.Equal(27,source.TriangleIndices.Count);
    }

    private static SceneObject Octahedron()
    {
        var obj=new SceneObject{Name="mesh"};obj.Positions.AddRange([[1,0,0],[-1,0,0],[0,1,0],[0,-1,0],[0,0,1],[0,0,-1]]);
        obj.TextureCoordinates.AddRange([[1f,0f],[0f,0f],[0.5f,1f],[0.5f,-1f],[0.5f,0.5f],[0.5f,-0.5f]]);
        obj.TriangleIndices.AddRange([0,2,4,2,1,4,1,3,4,3,0,4,2,0,5,1,2,5,3,1,5,0,3,5]);return obj;
    }
}
