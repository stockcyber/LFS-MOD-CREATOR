using System.Text.Json;

namespace LfsModCreator.Core;

public static class ProjectOperationLocks { public static object Gate { get; }=new(); }

public sealed class AutoBackupSettings
{
    public bool Enabled { get; set; }=true;
    public int IntervalMinutes { get; set; }=5;
    public int MaximumBackupFiles { get; set; }=10;
    public bool BackupBeforeSave { get; set; }=true;
    public AutoBackupSettings Clone()=>new(){Enabled=Enabled,IntervalMinutes=IntervalMinutes,MaximumBackupFiles=MaximumBackupFiles,BackupBeforeSave=BackupBeforeSave};
    public void Validate(){if(IntervalMinutes is <1 or >1440)throw new ArgumentOutOfRangeException(nameof(IntervalMinutes),"Backup interval must be between 1 and 1440 minutes.");if(MaximumBackupFiles is <1 or >1000)throw new ArgumentOutOfRangeException(nameof(MaximumBackupFiles),"Maximum backups must be between 1 and 1000 files.");}
}

public sealed class AutoBackupSettingsStore
{
    public string FilePath { get; }
    public AutoBackupSettingsStore(string? filePath=null)=>FilePath=filePath??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LfsModCreator","settings.json");
    public AutoBackupSettings Load(){if(!File.Exists(FilePath))return new();try{var value=JsonSerializer.Deserialize<AutoBackupSettings>(File.ReadAllText(FilePath))??new();value.Validate();return value;}catch(JsonException){return new();}catch(ArgumentException){return new();}}
    public void Save(AutoBackupSettings settings){settings.Validate();Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FilePath))!);var temp=FilePath+"."+Guid.NewGuid().ToString("N")+".tmp";try{File.WriteAllText(temp,JsonSerializer.Serialize(settings));File.Move(temp,FilePath,true);}finally{if(File.Exists(temp))File.Delete(temp);}}
}

public sealed class RecentProjectEntry
{
    public string Name { get; set; }="";public string Path { get; set; }="";public DateTimeOffset LastOpened { get; set; }
    public bool Exists=>File.Exists(Path);
}
public sealed class RecentProjectsStore
{
    private readonly int _maximum;
    public string FilePath { get; }
    public RecentProjectsStore(string? filePath=null,int maximum=20){if(maximum<1)throw new ArgumentOutOfRangeException(nameof(maximum));_maximum=maximum;FilePath=filePath??System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LfsModCreator","recent-projects.json");}
    public IReadOnlyList<RecentProjectEntry> Load(){if(!File.Exists(FilePath))return [];try{return JsonSerializer.Deserialize<List<RecentProjectEntry>>(File.ReadAllText(FilePath))??[];}catch(JsonException){return [];}}
    public void Record(string path,string name){var full=System.IO.Path.GetFullPath(path);var entries=Load().Where(e=>!System.IO.Path.GetFullPath(e.Path).Equals(full,StringComparison.OrdinalIgnoreCase)).ToList();entries.Insert(0,new(){Name=name,Path=full,LastOpened=DateTimeOffset.UtcNow});Save(entries.Take(_maximum).ToList());}
    public void Remove(string path){var full=System.IO.Path.GetFullPath(path);Save(Load().Where(e=>!System.IO.Path.GetFullPath(e.Path).Equals(full,StringComparison.OrdinalIgnoreCase)).ToList());}
    private void Save(List<RecentProjectEntry> entries){Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(FilePath))!);var temp=FilePath+"."+Guid.NewGuid().ToString("N")+".tmp";try{File.WriteAllText(temp,JsonSerializer.Serialize(entries));File.Move(temp,FilePath,true);}finally{if(File.Exists(temp))File.Delete(temp);}}
}

public sealed class LodGeneratorSettings
{
    public double[] ReductionPercent { get; set; }=[50,75,90];
    public int?[] TargetTriangles { get; set; }=[null,null,null];
    public bool PreserveBorders { get; set; }=true;public bool PreserveUvSeams { get; set; }=true;public bool PreserveNormals { get; set; }=true;
    public float NormalAngleDegrees { get; set; }=45;public double MaximumError { get; set; }=double.MaxValue;
    public LodGeneratorSettings Clone()=>new(){ReductionPercent=[..ReductionPercent],TargetTriangles=[..TargetTriangles],PreserveBorders=PreserveBorders,PreserveUvSeams=PreserveUvSeams,PreserveNormals=PreserveNormals,NormalAngleDegrees=NormalAngleDegrees,MaximumError=MaximumError};
    public void Validate(){if(ReductionPercent.Length!=3||ReductionPercent.Any(v=>!double.IsFinite(v)||v<=0||v>=100))throw new ArgumentException("LOD1–LOD3 reductions must be between 0 and 100 percent.");if(TargetTriangles.Length!=3||TargetTriangles.Any(v=>v is <=0))throw new ArgumentException("Triangle targets must be positive integers when provided.");if(!float.IsFinite(NormalAngleDegrees)||NormalAngleDegrees<0||NormalAngleDegrees>180)throw new ArgumentException("Normal angle must be between 0 and 180 degrees.");if(MaximumError<0||double.IsNaN(MaximumError))throw new ArgumentException("Maximum error must be non-negative.");}
}
