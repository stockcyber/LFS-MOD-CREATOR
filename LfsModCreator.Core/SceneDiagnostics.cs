namespace LfsModCreator.Core;

public sealed class SceneSelection
{
    private readonly HashSet<SceneObject> _items = [];
    public IReadOnlyCollection<SceneObject> Items => _items;
    public void Select(SceneObject item) { _items.Clear(); _items.Add(item); }
    public bool Toggle(SceneObject item) { if(_items.Remove(item)) return false; _items.Add(item); return true; }
    public void Add(SceneObject item) => _items.Add(item);
    public void Clear() => _items.Clear();
    public void SelectAll(IEnumerable<SceneObject> items) { _items.Clear(); _items.UnionWith(items); }
    public bool Contains(SceneObject item) => _items.Contains(item);
}

public sealed record UvDiagnostic(string Code, string Message, int FaceA, int? FaceB = null);

/// <summary>Read-only UV diagnostics. Overlaps are warnings because mirrored/shared UVs may be intentional.</summary>
public static class UvOverlapAnalyzer
{
    public static IReadOnlyList<UvDiagnostic> Analyze(SceneObject obj,CancellationToken cancellationToken=default)
    {
        var result = new List<UvDiagnostic>();
        var triangles = new List<(int Face, Point2[] Uv)>();
        for (var i=0;i+2<obj.TriangleIndices.Count;i+=3)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var face=i/3; var ids=new[]{obj.TriangleIndices[i],obj.TriangleIndices[i+1],obj.TriangleIndices[i+2]};
            if(ids.Any(index=>index<0||index>=obj.TextureCoordinates.Count||obj.TextureCoordinates[index] is null)) { result.Add(new("UV_MISSING","Triangle has missing UV coordinates.",face)); continue; }
            var uv=ids.Select(index=>obj.TextureCoordinates[index]!).Select(v=>new Point2(v[0],v[1])).ToArray();
            if(uv.Any(p=>!double.IsFinite(p.X)||!double.IsFinite(p.Y))) { result.Add(new("UV_INVALID","Triangle contains a non-finite UV coordinate.",face)); continue; }
            if(uv.Any(p=>p.X<0||p.X>1||p.Y<0||p.Y>1)) result.Add(new("UV_OUT_OF_RANGE","Triangle has UV coordinates outside 0–1.",face));
            var area=Math.Abs(SignedArea(uv));
            if(area<1e-10) { result.Add(new("UV_DEGENERATE","Triangle has zero or near-zero UV area.",face)); continue; }
            triangles.Add((face,uv));
        }
        var sorted=triangles.OrderBy(t=>t.Uv.Min(p=>p.X)).ToArray();
        for(var a=0;a<sorted.Length;a++) { cancellationToken.ThrowIfCancellationRequested(); for(var b=a+1;b<sorted.Length&&sorted[b].Uv.Min(p=>p.X)<=sorted[a].Uv.Max(p=>p.X);b++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var first=sorted[a]; var second=sorted[b];
            if(!BoundsOverlap(first.Uv,second.Uv)) continue;
            var area=IntersectionArea(first.Uv,second.Uv);
            var minArea=Math.Min(Math.Abs(SignedArea(first.Uv)),Math.Abs(SignedArea(second.Uv)));
            if(area>Math.Max(1e-8,minArea*1e-5)) result.Add(new("UV_OVERLAP",$"Possible UV overlap ({area/minArea:P0} of the smaller triangle); may be intentional.",first.Face,second.Face));
        }}
        return result;
    }

    private readonly record struct Point2(double X,double Y);
    private static double SignedArea(Point2[] p) { double a=0; for(int i=0;i<p.Length;i++){var q=p[(i+1)%p.Length];a+=p[i].X*q.Y-q.X*p[i].Y;}return a/2; }
    private static bool BoundsOverlap(Point2[] a,Point2[] b) => a.Max(p=>p.X)>=b.Min(p=>p.X)&&b.Max(p=>p.X)>=a.Min(p=>p.X)&&a.Max(p=>p.Y)>=b.Min(p=>p.Y)&&b.Max(p=>p.Y)>=a.Min(p=>p.Y);
    private static double IntersectionArea(Point2[] subject,Point2[] clip)
    {
        var output=subject.ToList(); var orientation=Math.Sign(SignedArea(clip));
        for(var e=0;e<clip.Length;e++)
        {
            var start=clip[e];var end=clip[(e+1)%clip.Length];var input=output;output=[];if(input.Count==0)break;
            var previous=input[^1];var prevInside=Inside(previous,start,end,orientation);
            foreach(var current in input){var inside=Inside(current,start,end,orientation);if(inside){if(!prevInside)output.Add(Intersect(previous,current,start,end));output.Add(current);}else if(prevInside)output.Add(Intersect(previous,current,start,end));previous=current;prevInside=inside;}
        }
        return output.Count<3?0:Math.Abs(SignedArea(output.ToArray()));
    }
    private static bool Inside(Point2 p,Point2 a,Point2 b,int orientation)=>orientation*((b.X-a.X)*(p.Y-a.Y)-(b.Y-a.Y)*(p.X-a.X))>=-1e-12;
    private static Point2 Intersect(Point2 p,Point2 q,Point2 a,Point2 b)
    {
        var dx=q.X-p.X;var dy=q.Y-p.Y;var ex=b.X-a.X;var ey=b.Y-a.Y;var den=dx*ey-dy*ex;
        if(Math.Abs(den)<1e-15)return p;var t=((a.X-p.X)*ey-(a.Y-p.Y)*ex)/den;return new(p.X+t*dx,p.Y+t*dy);
    }
}

public sealed record TextureSuggestion(SceneMaterial Material,string TexturePath,int Confidence,string Level);
public static class TextureAssignment
{
    private static readonly string[] Suffixes=["diffuse","albedo","basecolor","basecolour","color","colour","texture","tex","map"];
    public static IReadOnlyList<TextureSuggestion> Suggest(IEnumerable<SceneMaterial> materials,IEnumerable<string> paths)
    {
        var files=paths.ToArray();var suggestions=new List<TextureSuggestion>();
        foreach(var material in materials.Where(m=>string.IsNullOrWhiteSpace(m.ResolvedTexturePath)))
        {
            var target=Normalize(material.Name);var candidates=files.Select(path=>(Path:path,Score:Score(target,Normalize(Path.GetFileNameWithoutExtension(path))))).OrderByDescending(c=>c.Score).ToArray();
            if(candidates.Length==0||candidates[0].Score<0.25)continue;
            var pct=(int)Math.Round(candidates[0].Score*100);suggestions.Add(new(material,candidates[0].Path,pct,pct>=75?"High":pct>=50?"Medium":"Low"));
        }
        return suggestions;
    }
    private static string Normalize(string s){var tokens=new string(s.ToLowerInvariant().Select(c=>char.IsLetterOrDigit(c)?c:' ').ToArray()).Split(' ',StringSplitOptions.RemoveEmptyEntries);return string.Concat(tokens.SelectMany(t=>Suffixes.Contains(t)?Array.Empty<string>():new[]{t}));}
    private static double Score(string a,string b)
    {
        if(a.Length==0||b.Length==0)return 0;if(a==b)return 1;if(a.Contains(b)||b.Contains(a))return (double)Math.Min(a.Length,b.Length)/Math.Max(a.Length,b.Length);
        var aa=a.ToHashSet();var bb=b.ToHashSet();return 2d*aa.Intersect(bb).Count()/(aa.Count+bb.Count);
    }
}

public sealed record GeometryObjectReport(SceneObject Object,int Vertices,int Edges,int Triangles,int DuplicateVertices,int DegenerateTriangles,int MissingNormals,float[] Dimensions,bool Empty)
{
    public override string ToString()=>$"{Object.Name} · V {Vertices:N0} · E {Edges:N0} · T {Triangles:N0} · size {Dimensions[0]:0.###} × {Dimensions[1]:0.###} × {Dimensions[2]:0.###} · dup {DuplicateVertices} · degenerate {DegenerateTriangles} · invalid normals {MissingNormals}";
}
public static class GeometryAnalyzer
{
    private readonly record struct VertexKey(long X,long Y,long Z):IComparable<VertexKey>
    {
        public int CompareTo(VertexKey other){var c=X.CompareTo(other.X);if(c!=0)return c;c=Y.CompareTo(other.Y);return c!=0?c:Z.CompareTo(other.Z);}
    }
    public static IReadOnlyList<GeometryObjectReport> Analyze(SceneModel scene,CancellationToken cancellationToken=default){var reports=new List<GeometryObjectReport>(scene.Objects.Count);foreach(var obj in scene.Objects){cancellationToken.ThrowIfCancellationRequested();reports.Add(Analyze(obj,cancellationToken));}return reports;}
    public static GeometryObjectReport Analyze(SceneObject obj,CancellationToken cancellationToken=default)
    {
        if(obj.Positions.Count==0)return new(obj,0,0,0,0,0,0,[0,0,0],true);
        var keys=obj.Positions.Select(p=>new VertexKey((long)Math.Round(p[0]*1e6),(long)Math.Round(p[1]*1e6),(long)Math.Round(p[2]*1e6))).ToArray();var unique=keys.Distinct().Count();
        var edges=new HashSet<(VertexKey,VertexKey)>();var degenerate=0;var triangles=obj.TriangleIndices.Count/3;
        for(var i=0;i+2<obj.TriangleIndices.Count;i+=3)
        {
            if((i&16383)==0)cancellationToken.ThrowIfCancellationRequested();
            var ids=new[]{obj.TriangleIndices[i],obj.TriangleIndices[i+1],obj.TriangleIndices[i+2]};if(ids.Any(id=>id<0||id>=obj.Positions.Count)){degenerate++;continue;}
            for(var j=0;j<3;j++){var a=keys[ids[j]];var b=keys[ids[(j+1)%3]];edges.Add(a.CompareTo(b)<=0?(a,b):(b,a));}
            var p=obj.Positions[ids[0]];var q=obj.Positions[ids[1]];var r=obj.Positions[ids[2]];var ux=q[0]-p[0];var uy=q[1]-p[1];var uz=q[2]-p[2];var vx=r[0]-p[0];var vy=r[1]-p[1];var vz=r[2]-p[2];var cx=uy*vz-uz*vy;var cy=uz*vx-ux*vz;var cz=ux*vy-uy*vx;if(cx*cx+cy*cy+cz*cz<1e-16)degenerate++;
        }
        var invalidNormals=0;for(var i=0;i<obj.Positions.Count;i++)if(i>=obj.Normals.Count||obj.Normals[i] is not {Length:>=3} n||n.Any(v=>!float.IsFinite(v))||n[0]*n[0]+n[1]*n[1]+n[2]*n[2]<1e-12)invalidNormals++;
        return new(obj,obj.Positions.Count,edges.Count,triangles,obj.Positions.Count-unique,degenerate,invalidNormals,[obj.Positions.Max(p=>p[0])-obj.Positions.Min(p=>p[0]),obj.Positions.Max(p=>p[1])-obj.Positions.Min(p=>p[1]),obj.Positions.Max(p=>p[2])-obj.Positions.Min(p=>p[2])],false);
    }
}
