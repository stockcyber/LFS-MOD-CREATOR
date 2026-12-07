using System.Numerics;

namespace LfsModCreator.Core;

public sealed record SimplificationOptions(double Reduction=0.5,int? TargetTriangles=null,bool PreserveBorders=true,bool PreserveUvSeams=true,bool PreserveNormals=true,float NormalAngleDegrees=45,double MaximumError=double.PositiveInfinity);
public sealed record SimplificationResult(SceneObject Source,SceneObject Mesh,int Before,int After,string Status)
{ public double ReductionPercent=>Before==0?0:100d*(Before-After)/Before; }
public sealed record SimplificationProgress(string ObjectName,int Triangles,int Target);

/// <summary>Constrained quadric-error edge-collapse simplifier. Keeps original surviving vertex attributes and never crosses object/material boundaries.</summary>
public static class MeshSimplifier
{
    private readonly record struct Edge(int A,int B){public static Edge Of(int a,int b)=>a<b?new(a,b):new(b,a);}
    private sealed record Collapse(Edge Edge,int Keep,int Remove,double Cost);
    public static SimplificationResult Simplify(SceneObject source,SimplificationOptions? options=null,IProgress<SimplificationProgress>? progress=null,CancellationToken token=default)
    {
        options??=new();if(options.Reduction is <0 or >=1||!double.IsFinite(options.Reduction))throw new ArgumentOutOfRangeException(nameof(options));if(options.MaximumError<0||double.IsNaN(options.MaximumError))throw new ArgumentOutOfRangeException(nameof(options.MaximumError));
        var mesh=source.Duplicate(source.Name);WeldCorners(mesh);var before=mesh.TriangleIndices.Count/3;
        if(before==0)return new(source,mesh,0,0,"Empty mesh");if(source.OptimizationMode!=GeometryOptimizationMode.AllowOptimization)return new(source,source.Duplicate(source.Name),before,before,source.OptimizationMode.ToString());
        var target=options.TargetTriangles is int desired?Math.Clamp(desired,1,before):(int)Math.Ceiling(before*(1-options.Reduction));
        var faces=new List<int[]>();for(var i=0;i+2<mesh.TriangleIndices.Count;i+=3){var f=new[]{mesh.TriangleIndices[i],mesh.TriangleIndices[i+1],mesh.TriangleIndices[i+2]};if(f.All(x=>x>=0&&x<mesh.Positions.Count)&&f.Distinct().Count()==3)faces.Add(f);}
        var seams=UvSeams(mesh);var collapses=0;
        while(faces.Count>target)
        {
            token.ThrowIfCancellationRequested();var quadrics=BuildQuadrics(mesh,faces);var uses=new Dictionary<Edge,int>();var neighbors=new HashSet<Edge>();
            foreach(var f in faces)for(var j=0;j<3;j++){var edge=Edge.Of(f[j],f[(j+1)%3]);uses[edge]=uses.GetValueOrDefault(edge)+1;neighbors.Add(edge);}
            var boundary=new bool[mesh.Positions.Count];if(options.PreserveBorders)foreach(var (edge,count) in uses)if(count==1){boundary[edge.A]=true;boundary[edge.B]=true;}
            var candidates=new List<Collapse>();var maxCos=Math.Cos(Math.Clamp(options.NormalAngleDegrees,0,180)*Math.PI/180);
            foreach(var edge in neighbors)
            {
                token.ThrowIfCancellationRequested();if(options.PreserveBorders&&(boundary[edge.A]||boundary[edge.B]))continue;if(options.PreserveUvSeams&&(seams[edge.A]||seams[edge.B]))continue;
                if(options.PreserveNormals&&NormalsConflict(mesh,edge.A,edge.B,maxCos))continue;
                var q=Add(quadrics[edge.A],quadrics[edge.B]);var ca=Cost(q,mesh.Positions[edge.A]);var cb=Cost(q,mesh.Positions[edge.B]);var error=Math.Sqrt(Math.Min(ca,cb));if(error>options.MaximumError)continue;candidates.Add(new(edge,ca<=cb?edge.A:edge.B,ca<=cb?edge.B:edge.A,Math.Min(ca,cb)));
            }
            candidates.Sort((a,b)=>a.Cost.CompareTo(b.Cost));var batch=new List<Collapse>();var reserved=new HashSet<int>();
            foreach(var candidate in candidates){token.ThrowIfCancellationRequested();if(reserved.Contains(candidate.Keep)||reserved.Contains(candidate.Remove)||!CanCollapse(mesh,faces,candidate.Keep,candidate.Remove))continue;batch.Add(candidate);reserved.Add(candidate.Keep);reserved.Add(candidate.Remove);}
            if(batch.Count==0)break;var replacements=batch.ToDictionary(c=>c.Remove,c=>c.Keep);var updated=new List<int[]>(faces.Count);
            foreach(var old in faces){var f=old.Select(v=>replacements.GetValueOrDefault(v,v)).ToArray();if(f.Distinct().Count()<3)continue;updated.Add(f);}if(updated.Count>=faces.Count)break;faces=updated;collapses+=batch.Count;
            progress?.Report(new(source.Name,faces.Count,target));
        }
        token.ThrowIfCancellationRequested();Rebuild(mesh,faces);progress?.Report(new(source.Name,faces.Count,target));return new(source,mesh,before,faces.Count,faces.Count<before?"Simplified":"Constraints prevented safe collapses");
    }

    private static double[][,] BuildQuadrics(SceneObject mesh,List<int[]> faces)
    {
        var q=Enumerable.Range(0,mesh.Positions.Count).Select(_=>new double[4,4]).ToArray();
        foreach(var face in faces){var a=Vec(mesh.Positions[face[0]]);var b=Vec(mesh.Positions[face[1]]);var c=Vec(mesh.Positions[face[2]]);var n=Vector3.Cross(b-a,c-a);if(n.LengthSquared()<1e-14f)continue;n=Vector3.Normalize(n);var p=new[]{(double)n.X,n.Y,n.Z,-Vector3.Dot(n,a)};foreach(var id in face)for(var r=0;r<4;r++)for(var col=0;col<4;col++)q[id][r,col]+=p[r]*p[col];}return q;
    }
    private static double[,] Add(double[,] a,double[,] b){var q=new double[4,4];for(var r=0;r<4;r++)for(var c=0;c<4;c++)q[r,c]=a[r,c]+b[r,c];return q;}
    private static double Cost(double[,] q,float[] p){var v=new[]{(double)p[0],p[1],p[2],1d};double cost=0;for(var r=0;r<4;r++)for(var c=0;c<4;c++)cost+=v[r]*q[r,c]*v[c];return Math.Max(0,cost);}
    private static Vector3 Vec(float[] p)=>new(p[0],p[1],p[2]);
    private static bool NormalsConflict(SceneObject mesh,int a,int b,double minDot){if(a>=mesh.Normals.Count||b>=mesh.Normals.Count||mesh.Normals[a] is not{Length:>=3} na||mesh.Normals[b] is not{Length:>=3} nb)return false;var x=Vec(na);var y=Vec(nb);if(x.LengthSquared()<1e-12f||y.LengthSquared()<1e-12f)return false;return Vector3.Dot(Vector3.Normalize(x),Vector3.Normalize(y))<minDot;}
    private static bool CanCollapse(SceneObject mesh,List<int[]> faces,int keep,int remove)
    {
        foreach(var f in faces){if(!f.Contains(remove)||f.Contains(keep))continue;var old=Vector3.Cross(Vec(mesh.Positions[f[1]])-Vec(mesh.Positions[f[0]]),Vec(mesh.Positions[f[2]])-Vec(mesh.Positions[f[0]]));var ids=f.Select(v=>v==remove?keep:v).ToArray();var next=Vector3.Cross(Vec(mesh.Positions[ids[1]])-Vec(mesh.Positions[ids[0]]),Vec(mesh.Positions[ids[2]])-Vec(mesh.Positions[ids[0]]));if(next.LengthSquared()<1e-12f||Vector3.Dot(old,next)<=0)return false;}return true;
    }
    private static bool[] UvSeams(SceneObject mesh){var groups=new Dictionary<string,List<(int Id,string Uv)>>();for(var i=0;i<mesh.Positions.Count;i++){var p=mesh.Positions[i];var key=$"{p[0]:R}|{p[1]:R}|{p[2]:R}";var uv=i<mesh.TextureCoordinates.Count?mesh.TextureCoordinates[i]:null;var u=uv is null?"-":$"{uv[0]:R}|{uv[1]:R}";if(!groups.TryGetValue(key,out var list))groups[key]=list=[];list.Add((i,u));}var seams=new bool[mesh.Positions.Count];foreach(var g in groups.Values)if(g.Select(x=>x.Uv).Distinct().Count()>1)foreach(var item in g)seams[item.Id]=true;return seams;}

    private static void WeldCorners(SceneObject mesh)
    {
        var map=new Dictionary<string,int>();var remap=new int[mesh.Positions.Count];var positions=new List<float[]>();var uv=new List<float[]?>();var normals=new List<float[]?>();var tangents=new List<float[]?>();var channels=mesh.AdditionalUvChannels.Select(_=>new List<float[]?>()).ToArray();
        static string Key(float[]? v)=>v is null?"~":string.Join(',',v.Select(x=>BitConverter.SingleToInt32Bits(x)));
        for(var i=0;i<mesh.Positions.Count;i++){var key=Key(mesh.Positions[i])+"/"+Key(i<mesh.TextureCoordinates.Count?mesh.TextureCoordinates[i]:null)+"/"+Key(i<mesh.Normals.Count?mesh.Normals[i]:null)+"/"+Key(i<mesh.Tangents.Count?mesh.Tangents[i]:null)+"/"+string.Join('/',mesh.AdditionalUvChannels.Select(ch=>Key(i<ch.Count?ch[i]:null)));
            if(!map.TryGetValue(key,out var id)){id=positions.Count;map[key]=id;positions.Add([..mesh.Positions[i]]);uv.Add(i<mesh.TextureCoordinates.Count&&mesh.TextureCoordinates[i] is{} u?[..u]:null);normals.Add(i<mesh.Normals.Count&&mesh.Normals[i] is{} n?[..n]:null);tangents.Add(i<mesh.Tangents.Count&&mesh.Tangents[i] is{} t?[..t]:null);for(var c=0;c<channels.Length;c++)channels[c].Add(i<mesh.AdditionalUvChannels[c].Count&&mesh.AdditionalUvChannels[c][i] is{} a?[..a]:null);}remap[i]=id;}
        for(var i=0;i<mesh.TriangleIndices.Count;i++)if(mesh.TriangleIndices[i]>=0&&mesh.TriangleIndices[i]<remap.Length)mesh.TriangleIndices[i]=remap[mesh.TriangleIndices[i]];
        mesh.Positions.Clear();mesh.Positions.AddRange(positions);mesh.TextureCoordinates.Clear();mesh.TextureCoordinates.AddRange(uv);mesh.Normals.Clear();mesh.Normals.AddRange(normals);mesh.Tangents.Clear();mesh.Tangents.AddRange(tangents);for(var c=0;c<channels.Length;c++){mesh.AdditionalUvChannels[c].Clear();mesh.AdditionalUvChannels[c].AddRange(channels[c]);}
    }
    private static void Rebuild(SceneObject mesh,List<int[]> faces)
    {
        var used=faces.SelectMany(f=>f).Distinct().ToArray();var old=mesh.Duplicate(mesh.Name);var remap=new int[old.Positions.Count];Array.Fill(remap,-1);mesh.Positions.Clear();mesh.TextureCoordinates.Clear();mesh.Normals.Clear();mesh.Tangents.Clear();foreach(var c in mesh.AdditionalUvChannels)c.Clear();
        foreach(var v in used){remap[v]=mesh.Positions.Count;mesh.Positions.Add([..old.Positions[v]]);mesh.TextureCoordinates.Add(v<old.TextureCoordinates.Count&&old.TextureCoordinates[v] is{} uv?[..uv]:null);mesh.Normals.Add(v<old.Normals.Count&&old.Normals[v] is{} n?[..n]:null);mesh.Tangents.Add(v<old.Tangents.Count&&old.Tangents[v] is{} t?[..t]:null);for(var c=0;c<mesh.AdditionalUvChannels.Count;c++)mesh.AdditionalUvChannels[c].Add(v<old.AdditionalUvChannels[c].Count&&old.AdditionalUvChannels[c][v] is{} a?[..a]:null);}
        mesh.TriangleIndices.Clear();foreach(var face in faces)foreach(var v in face)mesh.TriangleIndices.Add(remap[v]);
    }
}
