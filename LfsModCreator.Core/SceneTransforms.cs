namespace LfsModCreator.Core;

public static class SceneTransforms
{
    public static void ApplySelection(IEnumerable<SceneObject> objects,float[] translationDelta,float[] rotationDelta,float[] scaleRatio,SelectionPivotMode pivotMode=SelectionPivotMode.MedianPoint,float[]? customPivot=null)
    {
        var selection=objects.Where(o=>!o.IsLocked).Distinct().ToArray();if(selection.Length==0)return;
        var centers=selection.ToDictionary(o=>o,o=>Center(GetTransformedPositions(o)));
        float[]? pivot=pivotMode switch{SelectionPivotMode.CustomCursor when customPivot is {Length:3}=>[..customPivot],SelectionPivotMode.IndividualOrigins=>null,_=>new[]{centers.Values.Average(p=>p[0]),centers.Values.Average(p=>p[1]),centers.Values.Average(p=>p[2])}};
        foreach(var obj in selection)
        {
            for(var axis=0;axis<3;axis++){obj.RotationDegrees[axis]+=rotationDelta[axis];obj.Scale[axis]*=scaleRatio[axis];obj.Position[axis]+=translationDelta[axis];}
            var centerPivot=pivot??centers[obj];var offset=Enumerable.Range(0,3).Select(axis=>(centers[obj][axis]-centerPivot[axis])*scaleRatio[axis]).ToArray();var rotated=Rotate(offset,rotationDelta);
            var desired=Enumerable.Range(0,3).Select(axis=>centerPivot[axis]+rotated[axis]+translationDelta[axis]).ToArray();var actual=Center(GetTransformedPositions(obj));
            for(var axis=0;axis<3;axis++)obj.Position[axis]+=desired[axis]-actual[axis];
        }
    }

    private static float[] Center(float[][] points)=>points.Length==0?[0,0,0]:[(points.Min(p=>p[0])+points.Max(p=>p[0]))/2,(points.Min(p=>p[1])+points.Max(p=>p[1]))/2,(points.Min(p=>p[2])+points.Max(p=>p[2]))/2];
    private static float[] Rotate(float[] p,float[] d)
    {
        var rx=d[0]*MathF.PI/180;var ry=d[1]*MathF.PI/180;var rz=d[2]*MathF.PI/180;var y1=p[1]*MathF.Cos(rx)-p[2]*MathF.Sin(rx);var z1=p[1]*MathF.Sin(rx)+p[2]*MathF.Cos(rx);var x2=p[0]*MathF.Cos(ry)+z1*MathF.Sin(ry);var z2=-p[0]*MathF.Sin(ry)+z1*MathF.Cos(ry);
        return [x2*MathF.Cos(rz)-y1*MathF.Sin(rz),x2*MathF.Sin(rz)+y1*MathF.Cos(rz),z2];
    }
    public static float[][] GetTransformedPositions(SceneObject obj)
    {
        if (obj.Positions.Count == 0) return [];
        var center = GetPivot(obj);
        var rx = obj.RotationDegrees[0] * MathF.PI / 180; var ry = obj.RotationDegrees[1] * MathF.PI / 180; var rz = obj.RotationDegrees[2] * MathF.PI / 180;
        var cx = MathF.Cos(rx); var sx = MathF.Sin(rx); var cy = MathF.Cos(ry); var sy = MathF.Sin(ry); var cz = MathF.Cos(rz); var sz = MathF.Sin(rz);
        return obj.Positions.Select(p =>
        {
            var x = (p[0] - center[0]) * obj.Scale[0]; var y = (p[1] - center[1]) * obj.Scale[1]; var z = (p[2] - center[2]) * obj.Scale[2];
            var y1 = y * cx - z * sx; var z1 = y * sx + z * cx;
            var x2 = x * cy + z1 * sy; var z2 = -x * sy + z1 * cy;
            var x3 = x2 * cz - y1 * sz; var y3 = x2 * sz + y1 * cz;
            return new[] { x3 + center[0] + obj.Position[0], y3 + center[1] + obj.Position[1], z2 + center[2] + obj.Position[2] };
        }).ToArray();
    }

    public static float[] GetPivot(SceneObject obj) => obj.Pivot is not null ? [..obj.Pivot] : obj.Positions.Count==0 ? [0,0,0] : [(obj.Positions.Min(p=>p[0])+obj.Positions.Max(p=>p[0]))/2,(obj.Positions.Min(p=>p[1])+obj.Positions.Max(p=>p[1]))/2,(obj.Positions.Min(p=>p[2])+obj.Positions.Max(p=>p[2]))/2];

    /// <summary>Moves an object's pivot while preserving every transformed vertex's visible world position.</summary>
    public static void SetPivotPreservingGeometry(SceneObject obj,float[] newPivot)
    {
        var old=GetPivot(obj);var delta=new[]{old[0]-newPivot[0],old[1]-newPivot[1],old[2]-newPivot[2]};var mapped=ApplyLinear(delta,obj);
        for(var i=0;i<3;i++)obj.Position[i]+=delta[i]-mapped[i];obj.Pivot=[..newPivot];
    }

    private static float[] ApplyLinear(float[] p,SceneObject obj)
    {
        var x=p[0]*obj.Scale[0];var y=p[1]*obj.Scale[1];var z=p[2]*obj.Scale[2];
        var rx=obj.RotationDegrees[0]*MathF.PI/180;var ry=obj.RotationDegrees[1]*MathF.PI/180;var rz=obj.RotationDegrees[2]*MathF.PI/180;
        var y1=y*MathF.Cos(rx)-z*MathF.Sin(rx);var z1=y*MathF.Sin(rx)+z*MathF.Cos(rx);var x2=x*MathF.Cos(ry)+z1*MathF.Sin(ry);var z2=-x*MathF.Sin(ry)+z1*MathF.Cos(ry);
        return [x2*MathF.Cos(rz)-y1*MathF.Sin(rz),x2*MathF.Sin(rz)+y1*MathF.Cos(rz),z2];
    }
}

public enum SelectionPivotMode { MedianPoint,IndividualOrigins,CustomCursor }

public sealed class TransformCommand
{
    private readonly SceneObject _object;
    private readonly float[] _beforePosition, _beforeRotation, _beforeScale;
    private readonly float[] _afterPosition, _afterRotation, _afterScale;

    public TransformCommand(SceneObject obj, float[] position, float[] rotation, float[] scale)
    {
        _object=obj; _beforePosition=[..obj.Position]; _beforeRotation=[..obj.RotationDegrees]; _beforeScale=[..obj.Scale];
        _afterPosition=[..position]; _afterRotation=[..rotation]; _afterScale=[..scale];
    }
    public void Execute() => Set(_afterPosition, _afterRotation, _afterScale);
    public void Undo() => Set(_beforePosition, _beforeRotation, _beforeScale);
    public void Redo() => Execute();
    private void Set(float[] p, float[] r, float[] s) { _object.Position=[..p]; _object.RotationDegrees=[..r]; _object.Scale=[..s]; }
}

public sealed class CommandHistory
{
    private readonly Stack<TransformCommand> _undo=[];
    private readonly Stack<TransformCommand> _redo=[];
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public void Execute(TransformCommand command) { command.Execute(); _undo.Push(command); _redo.Clear(); }
    public bool Undo() { if (_undo.Count==0) return false; var command=_undo.Pop(); command.Undo(); _redo.Push(command); return true; }
    public bool Redo() { if (_redo.Count==0) return false; var command=_redo.Pop(); command.Redo(); _undo.Push(command); return true; }
    public void Clear() { _undo.Clear(); _redo.Clear(); }
}

/// <summary>Bounded global history for reversible scene edits without copying geometry unless an operation needs it.</summary>
public sealed class UndoRedoHistory
{
    private sealed record Entry(string Name,Action UndoAction,Action RedoAction);
    private readonly Stack<Entry> _undo=[];private readonly Stack<Entry> _redo=[];private readonly int _capacity;
    public UndoRedoHistory(int capacity=100)=>_capacity=Math.Max(1,capacity);
    public bool CanUndo=>_undo.Count>0;public bool CanRedo=>_redo.Count>0;
    public event EventHandler? Changed;
    public IReadOnlyList<string> RecentOperations=>_undo.Select(e=>e.Name).Reverse().ToArray();
    public void Record(string name,Action undo,Action redo){_undo.Push(new(name,undo,redo));_redo.Clear();if(_undo.Count>_capacity){var keep=_undo.Take(_capacity).Reverse().ToArray();_undo.Clear();foreach(var e in keep)_undo.Push(e);}Changed?.Invoke(this,EventArgs.Empty);}
    public bool Undo(){if(_undo.Count==0)return false;var entry=_undo.Pop();entry.UndoAction();_redo.Push(entry);Changed?.Invoke(this,EventArgs.Empty);return true;}
    public bool Redo(){if(_redo.Count==0)return false;var entry=_redo.Pop();entry.RedoAction();_undo.Push(entry);Changed?.Invoke(this,EventArgs.Empty);return true;}
    public void Clear(){_undo.Clear();_redo.Clear();Changed?.Invoke(this,EventArgs.Empty);}
}

/// <summary>Records a complete mesh replacement, including render attributes, in the global undo history.</summary>
public static class MeshEditHistory
{
    private sealed record State(float[][] Positions,float[]?[] Uvs,float[]?[] Normals,float[]?[] Tangents,float[]?[][] AdditionalUvs,int[] Indices)
    {
        public static State Capture(SceneObject o)=>new(o.Positions.Select(p=>(float[])p.Clone()).ToArray(),o.TextureCoordinates.Select(v=>v is null?null:(float[])v.Clone()).ToArray(),o.Normals.Select(v=>v is null?null:(float[])v.Clone()).ToArray(),o.Tangents.Select(v=>v is null?null:(float[])v.Clone()).ToArray(),o.AdditionalUvChannels.Select(c=>c.Select(v=>v is null?null:(float[])v.Clone()).ToArray()).ToArray(),o.TriangleIndices.ToArray());
        public void Restore(SceneObject o){o.Positions.Clear();o.Positions.AddRange(Positions.Select(p=>(float[])p.Clone()));o.TextureCoordinates.Clear();o.TextureCoordinates.AddRange(Uvs.Select(v=>v is null?null:(float[])v.Clone()));o.Normals.Clear();o.Normals.AddRange(Normals.Select(v=>v is null?null:(float[])v.Clone()));o.Tangents.Clear();o.Tangents.AddRange(Tangents.Select(v=>v is null?null:(float[])v.Clone()));while(o.AdditionalUvChannels.Count<AdditionalUvs.Length)o.AdditionalUvChannels.Add([]);while(o.AdditionalUvChannels.Count>AdditionalUvs.Length)o.AdditionalUvChannels.RemoveAt(o.AdditionalUvChannels.Count-1);for(var i=0;i<AdditionalUvs.Length;i++){o.AdditionalUvChannels[i].Clear();o.AdditionalUvChannels[i].AddRange(AdditionalUvs[i].Select(v=>v is null?null:(float[])v.Clone()));}o.TriangleIndices.Clear();o.TriangleIndices.AddRange(Indices);}
    }
    public static void Apply(SceneObject target,SceneObject replacement,UndoRedoHistory history,Action? refresh=null)
    {
        var before=State.Capture(target);var after=State.Capture(replacement);after.Restore(target);history.Record("Geometry edit",()=>{before.Restore(target);refresh?.Invoke();},()=>{after.Restore(target);refresh?.Invoke();});refresh?.Invoke();
    }
}
