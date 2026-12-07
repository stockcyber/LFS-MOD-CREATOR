using LfsModCreator.Core;

namespace LfsModCreator.Tests;

public sealed class SceneOrganizationTests
{
    private static SceneModel Scene(params SceneObject[] objects){var s=new SceneModel{SourcePath=""};s.Objects.AddRange(objects);return s;}
    private static SceneObject Obj(string name)=>new(){Name=name};

    [Fact]
    public void GroupsCanNestMoveDeleteAndUndoWithoutCopyingMeshes()
    {
        var a=Obj("A");var b=Obj("B");var scene=Scene(a,b);var history=new UndoRedoHistory();var group=SceneOrganization.CreateGroup(scene,history,"Body");SceneOrganization.MoveObjectsToGroup(scene,history,[a,b],group);var nested=SceneOrganization.CreateGroup(scene,history,"Doors",group);SceneOrganization.MoveObjectsToGroup(scene,history,[b],nested);Assert.Same(b,Assert.Single(nested.Objects));Assert.Equal(nested.Id,b.NodeId);Assert.Same(a,Assert.Single(group.Objects));Assert.Same(a,scene.Objects[0]);
        SceneOrganization.DeleteGroup(scene,history,nested);Assert.Empty(group.Children);Assert.Contains(b,group.Objects);Assert.True(history.Undo());Assert.Same(nested,Assert.Single(group.Children));Assert.Same(b,Assert.Single(nested.Objects));
        SceneOrganization.RenameGroup(scene,history,group,"Exterior");Assert.Equal("Exterior",group.Name);Assert.True(history.Undo());Assert.Equal("Body",group.Name);
    }

    [Fact]
    public void CollectionsAreIndependentAndLocksDoNotChangeVisibility()
    {
        var obj=Obj("Wheel");var scene=Scene(obj);var history=new UndoRedoHistory();var collection=SceneOrganization.CreateCollection(scene,history,"Wheels");SceneOrganization.AddToCollection(scene,history,collection,[obj]);SceneOrganization.SetLocked(scene,history,[obj],true);Assert.True(SceneOrganization.IsLocked(scene,obj));Assert.True(SceneOrganization.IsVisible(scene,obj));SceneOrganization.SetCollectionVisibility(scene,history,collection,false);Assert.False(SceneOrganization.IsVisible(scene,obj));Assert.True(obj.IsVisible);Assert.True(SceneOrganization.IsLocked(scene,obj));Assert.True(history.Undo());Assert.True(SceneOrganization.IsVisible(scene,obj));SceneOrganization.RemoveFromCollection(scene,history,collection,[obj]);Assert.Empty(collection.ObjectIds);
    }

    [Fact]
    public void GroupLocksAndVisibilityFlowToDescendantsAndUndo()
    {
        var obj=Obj("Door");var scene=Scene(obj);var history=new UndoRedoHistory();var group=SceneOrganization.CreateGroup(scene,history,"Body");SceneOrganization.MoveObjectsToGroup(scene,history,[obj],group);SceneOrganization.SetGroupLocked(scene,history,group,true);SceneOrganization.SetGroupVisibility(scene,history,group,false);Assert.True(SceneOrganization.IsLocked(scene,obj));Assert.False(SceneOrganization.IsVisible(scene,obj));Assert.True(obj.IsVisible);Assert.True(history.Undo());Assert.True(SceneOrganization.IsVisible(scene,obj));Assert.True(SceneOrganization.IsLocked(scene,obj));Assert.True(history.Undo());Assert.False(SceneOrganization.IsLocked(scene,obj));
    }

    [Fact]
    public void GroupAndCollectionMetadataRoundTripInExistingProjectFormat()
    {
        var dir=Path.Combine(Path.GetTempPath(),"lfs-organization-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);var path=Path.Combine(dir,"scene.lfsproject");try{var obj=Obj("Glass");obj.IsLocked=true;obj.IsVisible=false;var scene=Scene(obj);var group=new SceneNode{Name="Vehicle",IsGroup=true,IsLocked=true,IsVisible=false};group.Objects.Add(obj);obj.NodeId=group.Id;scene.RootNodes.Add(group);var c=new SceneCollection{Name="Protected"};c.ObjectIds.Add(obj.Id);c.IsVisible=false;scene.Collections.Add(c);ProjectStore.Save(path,new LfsProjectDocument{Name="Scene",Scene=scene});var loaded=ProjectStore.Load(path);var read=Assert.Single(loaded.Scene.Objects);var readGroup=Assert.Single(loaded.Scene.RootNodes);var readCollection=Assert.Single(loaded.Scene.Collections);Assert.True(read.IsLocked);Assert.False(read.IsVisible);Assert.True(readGroup.IsGroup);Assert.True(readGroup.IsLocked);Assert.False(readGroup.IsVisible);Assert.Contains(read.Id,readCollection.ObjectIds);Assert.False(readCollection.IsVisible);}
        finally{Directory.Delete(dir,true);}
    }

    [Fact]
    public void SelectionTransformSupportsMedianIndividualAndCustomOriginsAndSkipsLockedObjects()
    {
        var a=Obj("A");var b=Obj("B");a.Positions.Add([0,0,0]);b.Positions.Add([10,0,0]);SceneTransforms.ApplySelection([a,b],[0,0,0],[0,0,90],[1,1,1],SelectionPivotMode.IndividualOrigins);var individual=SceneTransforms.GetTransformedPositions(b)[0];Assert.InRange(Math.Abs(individual[0]-10),0,0.001);Assert.InRange(Math.Abs(individual[1]),0,0.001);
        b.Position=[0,0,0];b.RotationDegrees=[0,0,0];SceneTransforms.ApplySelection([a,b],[0,0,0],[0,0,90],[1,1,1],SelectionPivotMode.CustomCursor,[0,0,0]);var custom=SceneTransforms.GetTransformedPositions(b)[0];Assert.InRange(Math.Abs(custom[0]),0,0.001);Assert.InRange(Math.Abs(custom[1]-10),0,0.001);
        var locked=Obj("Locked");locked.IsLocked=true;locked.Positions.Add([20,0,0]);SceneTransforms.ApplySelection([locked],[4,0,0],[0,0,0],[1,1,1]);Assert.Equal(new[]{0f,0f,0f},locked.Position);
    }

    [Fact]
    public void IsolationVisibilityCanBeRestoredAndUndone()
    {
        var a=Obj("A");var b=Obj("B");var scene=Scene(a,b);var history=new UndoRedoHistory();var group=SceneOrganization.CreateGroup(scene,history,"A Group");SceneOrganization.MoveObjectsToGroup(scene,history,[a],group);var col=SceneOrganization.CreateCollection(scene,history,"A Collection");SceneOrganization.AddToCollection(scene,history,col,[a]);SceneOrganization.SetGroupVisibility(scene,history,group,false);var saved=SceneOrganization.CaptureVisibility(scene);SceneOrganization.HideOthers(scene,history,[b]);Assert.True(SceneOrganization.IsVisible(scene,b));Assert.False(SceneOrganization.IsVisible(scene,a));SceneOrganization.RestoreVisibility(scene,history,saved);Assert.False(SceneOrganization.IsVisible(scene,a));Assert.True(SceneOrganization.IsVisible(scene,b));Assert.True(history.Undo());Assert.False(SceneOrganization.IsVisible(scene,a));
    }
}
