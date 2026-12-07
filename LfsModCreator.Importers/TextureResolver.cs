using LfsModCreator.Core;

namespace LfsModCreator.Importers;

/// <summary>Shared non-destructive resolver for external image references in imported scenes.</summary>
public static class TextureResolver
{
    private static readonly string[] ImageExtensions=[".png",".jpg",".jpeg",".bmp",".tga",".dds"];
    public static void Resolve(SceneModel scene,string searchDirectory,CancellationToken cancellationToken=default)
    {
        var files=Directory.EnumerateFiles(searchDirectory,"*",SearchOption.AllDirectories)
            .Where(file=>ImageExtensions.Contains(Path.GetExtension(file),StringComparer.OrdinalIgnoreCase)).ToArray();
        foreach(var material in scene.Materials.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            material.NormalTexture=ResolveDirect(material.NormalTexture,searchDirectory,files)??material.NormalTexture;
            material.SpecularTexture=ResolveDirect(material.SpecularTexture,searchDirectory,files)??material.SpecularTexture;
            foreach(var property in material.UnsupportedProperties.Where(p=>p.Key.StartsWith("map_",StringComparison.OrdinalIgnoreCase)).ToArray())
            {
                var mapPath=ObjExporter.ExtractMapPath(property.Value);var resolved=mapPath is null?null:ResolveDirect(mapPath,searchDirectory,files);if(resolved is not null)material.UnsupportedProperties[property.Key]=ObjExporter.ReplaceMapPath(property.Value,resolved);
            }
            if(!string.IsNullOrWhiteSpace(material.ResolvedTexturePath)&&File.Exists(material.ResolvedTexturePath))continue;
            if(!string.IsNullOrWhiteSpace(material.DiffuseTexture))
            {
                var requested=Path.GetFullPath(Path.Combine(searchDirectory,material.DiffuseTexture));
                if(File.Exists(requested)){material.ResolvedTexturePath=requested;continue;}
                var basename=Path.GetFileName(material.DiffuseTexture);
                material.ResolvedTexturePath=files.FirstOrDefault(file=>string.Equals(Path.GetFileName(file),basename,StringComparison.OrdinalIgnoreCase));
                if(material.ResolvedTexturePath is not null)continue;
            }
            var needle=Normalize(material.Name);
            var matches=files.Select(file=>(Path:file,Score:Score(needle,Normalize(Path.GetFileNameWithoutExtension(file)))))
                .Where(item=>item.Score>=0.72).OrderByDescending(item=>item.Score).ToArray();
            if(matches.Length>0&&(matches.Length==1||matches[0].Score>matches[1].Score))material.ResolvedTexturePath=matches[0].Path;
        }
    }
    private static string? ResolveDirect(string? reference,string searchDirectory,IReadOnlyList<string> files)
    {
        if(string.IsNullOrWhiteSpace(reference))return null;
        if(Path.IsPathRooted(reference))return File.Exists(reference)?Path.GetFullPath(reference):null;
        var requested=Path.GetFullPath(Path.Combine(searchDirectory,reference));if(File.Exists(requested))return requested;
        return files.FirstOrDefault(file=>string.Equals(Path.GetFileName(file),Path.GetFileName(reference),StringComparison.OrdinalIgnoreCase));
    }
    private static string Normalize(string value)=>new(value.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
    private static double Score(string a,string b)
    {
        if(a.Length==0||b.Length==0)return 0;if(a==b)return 1;if(a.Contains(b)||b.Contains(a))return (double)Math.Min(a.Length,b.Length)/Math.Max(a.Length,b.Length);
        var common=a.Intersect(b).Count();return 2d*common/(a.Length+b.Length);
    }
}
