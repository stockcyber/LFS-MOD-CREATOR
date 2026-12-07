using LfsModCreator.Core;

namespace LfsModCreator.Tests;

public sealed class ApplicationSettingsTests
{
    [Theory]
    [InlineData("pt-BR", "Analisar")]
    [InlineData("en", "Analyze")]
    [InlineData("ja-JP", "分析")]
    [InlineData("zh-CN", "分析")]
    public void Ui_languages_have_supported_labels(string language,string expected)=>Assert.Equal(expected,UiLanguages.Translate(language,"Analyze"));

    [Fact]
    public void Ui_language_can_change_from_an_existing_translation()=>Assert.Equal("分析",UiLanguages.Translate("ja-JP",UiLanguages.Translate("pt-BR","Analyze")));

    [Theory]
    [InlineData("pt-BR","Prepare and export vehicle","Preparar e exportar veículo")]
    [InlineData("pt-BR","File","Arquivo")]
    [InlineData("ja-JP","Preparation Guide","準備ガイド")]
    [InlineData("zh-CN","EXPORT MODEL","导出模型")]
    public void Lfs_preparation_navigation_is_localized(string language,string source,string expected)=>Assert.Equal(expected,UiLanguages.Translate(language,source));

    [Fact]
    public void GeneralPreferencesPersistAndRejectInvalidViewportValues()
    {
        var dir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try{var store=new ApplicationSettingsStore(Path.Combine(dir,"app.json"));var value=new ApplicationSettings{Language="ja-JP",DefaultProjectDirectory=dir,DefaultUnits="cm",ViewportZoomFactor=.75,ShowConsole=false,ShowStartPageOnLaunch=false,LfsEditorDirectory=dir,LfsPreparationDirectory=Path.Combine(dir,"prepared"),MaximumLfsUploadBytes=15_000_000};store.Save(value);var loaded=store.Load();Assert.Equal("ja-JP",loaded.Language);Assert.Equal(dir,loaded.DefaultProjectDirectory);Assert.Equal("cm",loaded.DefaultUnits);Assert.Equal(.75,loaded.ViewportZoomFactor);Assert.False(loaded.ShowConsole);Assert.False(loaded.ShowStartPageOnLaunch);Assert.Equal(dir,loaded.LfsEditorDirectory);Assert.Equal(Path.Combine(dir,"prepared"),loaded.LfsPreparationDirectory);Assert.Equal(15_000_000,loaded.MaximumLfsUploadBytes);Assert.Throws<ArgumentOutOfRangeException>(()=>store.Save(new ApplicationSettings{ViewportZoomFactor=1}));Assert.Throws<ArgumentOutOfRangeException>(()=>store.Save(new ApplicationSettings{MaximumLfsUploadBytes=0}));}
        finally{Directory.Delete(dir,true);}
    }

    [Fact]
    public void LfsEditorIntegrationIsOptional()
    {
        var settings=new ApplicationSettings{LfsEditorDirectory=""};settings.Validate();Assert.Equal(string.Empty,settings.Clone().LfsEditorDirectory);
    }

    [Fact]
    public void RollingLoggerBoundsFilesAndRedactsAbsolutePaths()
    {
        var dir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        try{var logger=new RollingFileLogger(dir,256,2);for(var i=0;i<10;i++)logger.Write("ERROR","operation",new string('x',100)+$" C:\\Users\\private\\project{i}.lfsproject");Assert.True(File.Exists(Path.Combine(dir,"lfs-mod-creator.log")));Assert.True(File.Exists(Path.Combine(dir,"lfs-mod-creator.1.log")));Assert.True(File.Exists(Path.Combine(dir,"lfs-mod-creator.2.log")));Assert.DoesNotContain("C:\\Users\\private",File.ReadAllText(Path.Combine(dir,"lfs-mod-creator.log")));Assert.DoesNotContain("lfs-mod-creator.3.log",Directory.GetFiles(dir).Select(Path.GetFileName));}
        finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
    }
}
