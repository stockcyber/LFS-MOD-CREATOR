namespace LfsModCreator.Core;

/// <summary>Creates preparation copies only; generated levels are not an LFS publication format.</summary>
public static class LodGenerator
{
    public static async Task<IReadOnlyList<LodLevel>> GenerateAsync(IEnumerable<SceneObject> source,IReadOnlyList<double> reductions,IProgress<SimplificationProgress>? progress=null,CancellationToken token=default,LodGeneratorSettings? settings=null)
    {
        settings??=new();settings.Validate();
        var objects=source.Where(o=>o.OptimizationMode==GeometryOptimizationMode.AllowOptimization).Distinct().ToArray();
        var levels=new List<LodLevel>();
        for(var level=0;level<reductions.Count;level++)
        {
            token.ThrowIfCancellationRequested();var reduction=reductions[level];if(!double.IsFinite(reduction)||reduction<0||reduction>=1)throw new ArgumentOutOfRangeException(nameof(reductions),"Each LOD reduction must be between 0 and 100 percent.");
            var results=new List<SimplificationResult>();var failures=new List<string>();
            foreach(var obj in objects)
            {
                token.ThrowIfCancellationRequested();try{var options=new SimplificationOptions(reduction,level<settings.TargetTriangles.Length?settings.TargetTriangles[level]:null,settings.PreserveBorders,settings.PreserveUvSeams,settings.PreserveNormals,settings.NormalAngleDegrees,settings.MaximumError);var result=await Task.Run(()=>MeshSimplifier.Simplify(obj,options,progress,token),token);results.Add(result);}catch(OperationCanceledException){throw;}catch(Exception ex){failures.Add($"{obj.Name}: {ex.Message}");}
            }
            token.ThrowIfCancellationRequested();var copies=results.Select(r=>{var o=r.Mesh.Duplicate($"LOD{level+1} | {r.Source.Name}");o.IsVisible=false;return o;}).ToArray();
            levels.Add(new($"LOD{level+1}",reduction*100,copies,results.Sum(r=>r.Before),results.Sum(r=>r.After)){Failures=failures});
        }
        return levels;
    }
}
