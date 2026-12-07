using System.Text.Json;

namespace LfsModCreator.Core;

/// <summary>Machine-local preferences. Project validation and backup settings remain in their existing stores.</summary>
public sealed class ApplicationSettings
{
    public string Theme { get; set; }="Dark";
    public string Language { get; set; }="pt-BR";
    public string DefaultProjectDirectory { get; set; }=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"LfsModCreator");
    public double ViewportZoomFactor { get; set; }=0.88;
    public bool ShowConsole { get; set; }=true;
    public bool ShowStartPageOnLaunch { get; set; }=true;
    public string DefaultUnits { get; set; }="unspecified";
    public string LfsEditorDirectory { get; set; }=string.Empty;
    public string LfsPreparationDirectory { get; set; }=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"LFS_Preparation");
    public long MaximumLfsUploadBytes { get; set; }=20_000_000;
    public void Validate(){if(Theme!="Dark")throw new ArgumentException("Only the current Dark theme is available.");if(!UiLanguages.IsSupported(Language))throw new ArgumentException("Choose Portuguese, English, Japanese or Simplified Chinese.",nameof(Language));if(string.IsNullOrWhiteSpace(DefaultProjectDirectory))throw new ArgumentException("Default project folder is required.");if(!double.IsFinite(ViewportZoomFactor)||ViewportZoomFactor is <0.5 or >0.98)throw new ArgumentOutOfRangeException(nameof(ViewportZoomFactor),"Viewport zoom factor must be between 0.5 and 0.98.");if(string.IsNullOrWhiteSpace(DefaultUnits))throw new ArgumentException("Default units are required.");if(string.IsNullOrWhiteSpace(LfsPreparationDirectory))throw new ArgumentException("Preparation folder is required.");if(MaximumLfsUploadBytes<=0)throw new ArgumentOutOfRangeException(nameof(MaximumLfsUploadBytes));}
    public ApplicationSettings Clone()=>new(){Theme=Theme,Language=Language,DefaultProjectDirectory=DefaultProjectDirectory,ViewportZoomFactor=ViewportZoomFactor,ShowConsole=ShowConsole,ShowStartPageOnLaunch=ShowStartPageOnLaunch,DefaultUnits=DefaultUnits,LfsEditorDirectory=LfsEditorDirectory,LfsPreparationDirectory=LfsPreparationDirectory,MaximumLfsUploadBytes=MaximumLfsUploadBytes};
}

public sealed class ApplicationSettingsStore
{
    public string FilePath{get;}
    public ApplicationSettingsStore(string? filePath=null)=>FilePath=filePath??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LfsModCreator","application-settings.json");
    public ApplicationSettings Load(){try{if(!File.Exists(FilePath))return new();var settings=JsonSerializer.Deserialize<ApplicationSettings>(File.ReadAllText(FilePath))??new();settings.Validate();return settings;}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException){return new();}}
    public void Save(ApplicationSettings settings){settings.Validate();var path=Path.GetFullPath(FilePath);Directory.CreateDirectory(Path.GetDirectoryName(path)!);var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";try{File.WriteAllText(temp,JsonSerializer.Serialize(settings,new JsonSerializerOptions{WriteIndented=true}));File.Move(temp,path,true);}finally{if(File.Exists(temp))File.Delete(temp);}}
}

/// <summary>Small rolling local log. User profile roots and absolute paths are redacted from messages.</summary>
public static class AppLog
{
    public static string DirectoryPath{get;}=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LfsModCreator","Logs");
    private static readonly RollingFileLogger Logger=new(DirectoryPath);
    public static void Write(string level,string operation,string message,Exception? exception=null)=>Logger.Write(level,operation,message,exception);
}

public sealed class RollingFileLogger
{
    private readonly object _gate=new();private readonly string _directory;private readonly long _maxBytes;private readonly int _retainedFiles;
    public RollingFileLogger(string directory,long maxBytes=2*1024*1024,int retainedFiles=5){if(maxBytes<256)throw new ArgumentOutOfRangeException(nameof(maxBytes));if(retainedFiles<1)throw new ArgumentOutOfRangeException(nameof(retainedFiles));_directory=Path.GetFullPath(directory);_maxBytes=maxBytes;_retainedFiles=retainedFiles;}
    public void Write(string level,string operation,string message,Exception? exception=null)
    {
        try{lock(_gate){Directory.CreateDirectory(_directory);var path=Path.Combine(_directory,"lfs-mod-creator.log");if(File.Exists(path)&&new FileInfo(path).Length>_maxBytes)Rotate();var detail=exception is null?"":$" | {Safe(exception.ToString())}";var line=$"{DateTimeOffset.UtcNow:O} [{Safe(level)}] {Safe(operation)} · {Safe(message)}{Safe(detail)}{Environment.NewLine}";File.AppendAllText(path,line);}}catch(Exception logFailure){System.Diagnostics.Trace.WriteLine($"Local application log write failed: {logFailure}");}
    }
    private static string Safe(string value){var user=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);if(!string.IsNullOrEmpty(user))value=value.Replace(user,"%USERPROFILE%",StringComparison.OrdinalIgnoreCase);return System.Text.RegularExpressions.Regex.Replace(value,@"(?i)[A-Z]:\\(?:[^\\\r\n]+\\)*[^\\\r\n]*","[path]");}
    private void Rotate(){for(var index=_retainedFiles-1;index>=1;index--){var source=Path.Combine(_directory,$"lfs-mod-creator.{index}.log");var target=Path.Combine(_directory,$"lfs-mod-creator.{index+1}.log");if(File.Exists(target))File.Delete(target);if(File.Exists(source))File.Move(source,target);}var current=Path.Combine(_directory,"lfs-mod-creator.log");var first=Path.Combine(_directory,"lfs-mod-creator.1.log");if(File.Exists(first))File.Delete(first);File.Move(current,first);}
}
