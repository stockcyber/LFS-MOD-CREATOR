namespace LfsModCreator.Core;

public sealed record ProjectAsset(string Path,string Type,string UsedBy,bool Found);

/// <summary>Finds, relinks and collects external files without moving or modifying their sources.</summary>
public static class ProjectAssets
{
    public static IReadOnlyList<ProjectAsset> List(LfsProjectDocument project)
    {
        var scene=project.Scene;var refs=new Dictionary<string,(string Type,HashSet<string> Users)>(StringComparer.OrdinalIgnoreCase);
        void Add(string? path,string type,string user){if(string.IsNullOrWhiteSpace(path))return;if(!refs.TryGetValue(path,out var v))v=(type,[]);v.Users.Add(user);refs[path]=v;}
        foreach(var path in scene.SourceFiles)Add(path,Path.GetExtension(path).TrimStart('.').ToUpperInvariant(),"Scene source");
        foreach(var material in scene.Materials.Values){Add(material.DiffuseTexture,"Texture",material.Name);Add(material.ResolvedTexturePath,"Texture",material.Name);Add(material.NormalTexture,"Texture",material.Name);Add(material.SpecularTexture,"Texture",material.Name);}
        return refs.Select(p=>new ProjectAsset(p.Key,p.Value.Type,string.Join(", ",p.Value.Users),File.Exists(p.Key))).ToArray();
    }

    public static int Relink(LfsProjectDocument project,string oldPath,string newPath)
    {
        var source=Path.GetFullPath(oldPath);var replacement=Path.GetFullPath(newPath);if(!File.Exists(replacement))throw new FileNotFoundException("Replacement asset was not found.",replacement);var changed=0;
        for(var i=0;i<project.Scene.SourceFiles.Count;i++)if(Path.GetFullPath(project.Scene.SourceFiles[i]).Equals(source,StringComparison.OrdinalIgnoreCase)){project.Scene.SourceFiles[i]=replacement;changed++;}
        foreach(var m in project.Scene.Materials.Values){if(Match(m.DiffuseTexture)){m.DiffuseTexture=replacement;changed++;}if(Match(m.ResolvedTexturePath)){m.ResolvedTexturePath=replacement;changed++;}if(Match(m.NormalTexture)){m.NormalTexture=replacement;changed++;}if(Match(m.SpecularTexture)){m.SpecularTexture=replacement;changed++;}}
        return changed;
        bool Match(string? p)=>!string.IsNullOrWhiteSpace(p)&&Path.GetFullPath(p).Equals(source,StringComparison.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<string> Collect(LfsProjectDocument project,string projectDirectory)
    {
        var assets=List(project).Where(a=>a.Found).ToArray();var root=Path.GetFullPath(Path.Combine(projectDirectory,"Assets"));var staged=new List<(string Source,string Temp,string Target)>();var map=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach(var asset in assets){var category=asset.Type is "OBJ" or "FBX"?"Models":asset.Type is "MTL"?"Materials":"Textures";var dir=Path.Combine(root,category);Directory.CreateDirectory(dir);var stem=Path.GetFileNameWithoutExtension(asset.Path);var ext=Path.GetExtension(asset.Path);var target=Path.Combine(dir,Path.GetFileName(asset.Path));var n=1;while(File.Exists(target)||staged.Any(s=>s.Target.Equals(target,StringComparison.OrdinalIgnoreCase)))target=Path.Combine(dir,$"{stem}_{n++}{ext}");var temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";File.Copy(asset.Path,temp,false);staged.Add((asset.Path,temp,target));map[asset.Path]=target;}
            foreach(var item in staged)File.Move(item.Temp,item.Target);
            foreach(var item in map)Relink(project,item.Key,item.Value);
            return map.Values.ToArray();
        }
        catch{foreach(var item in staged){try{if(File.Exists(item.Temp))File.Delete(item.Temp);}catch{}try{if(File.Exists(item.Target))File.Delete(item.Target);}catch{}}throw;}
    }
}

/// <summary>Creates bounded full project snapshots and crash recovery copies.</summary>
public sealed class ProjectBackupManager
{
    public string RecoveryDirectory { get; }
    public ProjectBackupManager(string? recoveryDirectory=null)=>RecoveryDirectory=recoveryDirectory??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LfsModCreator","Recovery");
    public string CreateBackup(LfsProjectDocument project,int maximum=10)
    {
        if(string.IsNullOrWhiteSpace(project.ProjectPath))throw new InvalidOperationException("Save the project before creating a backup.");var original=Path.GetFullPath(project.ProjectPath);lock(ProjectOperationLocks.Gate){var dir=Path.Combine(Path.GetDirectoryName(original)!,"Backups");Directory.CreateDirectory(dir);var stamp=DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmssfff");var path=Path.Combine(dir,$"{Path.GetFileNameWithoutExtension(original)}_{stamp}.lfsproject");ProjectStore.Save(path,CloneForSnapshot(project,path),false);Prune(dir,Math.Max(1,maximum));return path;}
    }
    public string SaveRecovery(LfsProjectDocument project)
    {
        var sourceKey=project.ProjectPath??project.Name;lock(ProjectOperationLocks.Gate){Directory.CreateDirectory(RecoveryDirectory);var key=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(sourceKey)))[..16];var path=Path.Combine(RecoveryDirectory,key+".lfsproject");ProjectStore.Save(path,CloneForSnapshot(project,path),false);File.WriteAllText(Path.ChangeExtension(path,".json"),System.Text.Json.JsonSerializer.Serialize(new{project.Name,OriginalPath=project.ProjectPath,UpdatedAt=DateTimeOffset.UtcNow}));return path;}
    }
    public IReadOnlyList<string> FindRecoveries()=>Directory.Exists(RecoveryDirectory)?Directory.GetFiles(RecoveryDirectory,"*.lfsproject"):[];
    public void DiscardRecovery(string path){if(File.Exists(path))File.Delete(path);var manifest=Path.ChangeExtension(path,".json");if(File.Exists(manifest))File.Delete(manifest);}
    public void ClearRecovery(LfsProjectDocument project){var key=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(project.ProjectPath??project.Name)))[..16];DiscardRecovery(Path.Combine(RecoveryDirectory,key+".lfsproject"));}
    private static LfsProjectDocument CloneForSnapshot(LfsProjectDocument p,string path)=>new(){Name=p.Name,CreatedAt=p.CreatedAt,UpdatedAt=DateTimeOffset.UtcNow,ProjectPath=path,Scene=p.Scene,LodSettings=p.LodSettings,ValidationSettings=p.ValidationSettings,LfsPreparationSettings=p.LfsPreparationSettings.Clone(),UnknownProperties=p.UnknownProperties};
    private static void Prune(string dir,int max){foreach(var old in Directory.GetFiles(dir,"*.lfsproject").OrderByDescending(File.GetLastWriteTimeUtc).Skip(max))File.Delete(old);}
}
