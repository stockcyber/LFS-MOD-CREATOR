using System.Numerics;

namespace LfsModCreator.Core;

public sealed record MeshRepairReport(int DuplicateVertices,int DegenerateTriangles,int InvalidNormals,int InvertedNormals,int DisconnectedComponents,bool Empty);
public static class MeshRepair
{
    public static MeshRepairReport Analyze(SceneObject mesh,CancellationToken cancellationToken=default)
    {
        var keys=mesh.Positions.Select(p=>$"{p[0]:R}|{p[1]:R}|{p[2]:R}").ToArray();var duplicate=keys.Length-keys.Distinct().Count();var positionIds=keys.Distinct().Select((key,index)=>(key,index)).ToDictionary(x=>x.key,x=>x.index);var degenerate=0;var invalid=0;var inverted=0;var links=Enumerable.Range(0,positionIds.Count).Select(_=>new HashSet<int>()).ToArray();
        for(var i=0;i+2<mesh.TriangleIndices.Count;i+=3)
        {
            if((i&16383)==0)cancellationToken.ThrowIfCancellationRequested();
            var ids=mesh.TriangleIndices.Skip(i).Take(3).ToArray();if(ids.Any(x=>x<0||x>=mesh.Positions.Count)){degenerate++;continue;}
            var n=Vector3.Cross(V(mesh.Positions[ids[1]])-V(mesh.Positions[ids[0]]),V(mesh.Positions[ids[2]])-V(mesh.Positions[ids[0]]));if(n.LengthSquared()<1e-12f||ids.Distinct().Count()<3){degenerate++;continue;}n=Vector3.Normalize(n);
            for(var j=0;j<3;j++){var v=ids[j];var p=positionIds[keys[v]];links[p].Add(positionIds[keys[ids[(j+1)%3]]]);links[p].Add(positionIds[keys[ids[(j+2)%3]]]);if(v>=mesh.Normals.Count||mesh.Normals[v] is not{Length:>=3} normal||!normal.All(float.IsFinite)||V(normal).LengthSquared()<1e-12f)invalid++;else if(Vector3.Dot(n,Vector3.Normalize(V(normal)))<0)inverted++;}
        }
        var seen=new bool[links.Length];var components=0;for(var i=0;i<links.Length;i++)if(!seen[i]&&links[i].Count>0){components++;var stack=new Stack<int>();stack.Push(i);seen[i]=true;while(stack.Count>0)foreach(var v in links[stack.Pop()])if(!seen[v]){seen[v]=true;stack.Push(v);}}
        return new(duplicate,degenerate,invalid,inverted,components,mesh.TriangleIndices.Count==0);
    }
    public static SceneObject RecalculateNormals(SceneObject source)
    {
        var result=source.Duplicate(source.Name);result.Normals.Clear();for(var i=0;i<result.Positions.Count;i++)result.Normals.Add([0,0,0]);
        for(var i=0;i+2<result.TriangleIndices.Count;i+=3){var a=result.TriangleIndices[i];var b=result.TriangleIndices[i+1];var c=result.TriangleIndices[i+2];if(a<0||b<0||c<0||a>=result.Positions.Count||b>=result.Positions.Count||c>=result.Positions.Count)continue;var n=Vector3.Cross(V(result.Positions[b])-V(result.Positions[a]),V(result.Positions[c])-V(result.Positions[a]));foreach(var id in new[]{a,b,c}){var old=V(result.Normals[id]!);result.Normals[id]=[old.X+n.X,old.Y+n.Y,old.Z+n.Z];}}
        for(var i=0;i<result.Normals.Count;i++){var n=V(result.Normals[i]!);if(n.LengthSquared()>1e-12f)n=Vector3.Normalize(n);result.Normals[i]=[n.X,n.Y,n.Z];}return result;
    }
    public static SceneObject RemoveDegenerateFaces(SceneObject source)
    {
        var result=source.Duplicate(source.Name);var keep=new List<int>();for(var i=0;i+2<source.TriangleIndices.Count;i+=3){var ids=source.TriangleIndices.Skip(i).Take(3).ToArray();if(ids.Any(x=>x<0||x>=source.Positions.Count)||ids.Distinct().Count()<3)continue;var n=Vector3.Cross(V(source.Positions[ids[1]])-V(source.Positions[ids[0]]),V(source.Positions[ids[2]])-V(source.Positions[ids[0]]));if(n.LengthSquared()<1e-12f)continue;keep.AddRange(ids);}result.TriangleIndices.Clear();result.TriangleIndices.AddRange(keep);return result;
    }
    private static Vector3 V(float[] p)=>new(p[0],p[1],p[2]);
}
