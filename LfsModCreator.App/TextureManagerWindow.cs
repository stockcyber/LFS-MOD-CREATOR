using System.Diagnostics;
using System.IO;
using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LfsModCreator.Core;
using Microsoft.Win32;

namespace LfsModCreator.App;

public sealed class TextureManagerWindow : Window
{
    private static readonly ConcurrentDictionary<string,ImageSource> ThumbnailCache=new(StringComparer.OrdinalIgnoreCase);
    private sealed record TextureEntry(string Path,string Resolution,string Format,string Size,string Materials,string Status,ImageSource? Thumbnail,long Bytes=0);
    private readonly SceneModel _scene;
    private readonly Action<Action> _performEdit;
    private readonly ListBox _files=new(){Width=410,Background=new SolidColorBrush(Color.FromRgb(24,26,29)),Foreground=Brushes.White,BorderThickness=new Thickness(0)};
    private readonly Image _preview=new(){Width=320,Height=260,Stretch=Stretch.Uniform,Margin=new Thickness(8)};
    private readonly ComboBox _material=new(){Width=300,DisplayMemberPath="Name",Margin=new Thickness(4)};
    private readonly TextBlock _info=new(){Foreground=Brushes.LightGray,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(8)};
    private readonly List<string> _extraFiles=[];
    private readonly TextBox _search=new(){Width=170,Margin=new Thickness(4),ToolTip="Search path, material or object"};
    private readonly ComboBox _formatFilter=new(){Width=100,Margin=new Thickness(4)};
    private readonly ComboBox _statusFilter=new(){Width=115,Margin=new Thickness(4),ItemsSource=new[]{"All status","Found","Missing","Unreadable"},SelectedIndex=0};
    private readonly ComboBox _sort=new(){Width=105,Margin=new Thickness(4),ItemsSource=new[]{"Name","Size"},SelectedIndex=0};
    private TextureEntry[] _allEntries=[];

    public TextureManagerWindow(SceneModel scene,Action<Action> performEdit)
    {
        _scene=scene;_performEdit=performEdit;Title="Texture Manager";Width=1050;Height=700;MinWidth=800;MinHeight=520;Background=new SolidColorBrush(Color.FromRgb(32,35,40));Foreground=Brushes.White;
        _files.SelectionChanged+=(_,_)=>ShowSelected();_material.ItemsSource=scene.Materials.Values.ToArray();
        var buttons=new WrapPanel{Margin=new Thickness(8)};buttons.Children.Add(_search);_search.TextChanged+=(_,_)=>ApplyFilters();buttons.Children.Add(_formatFilter);_formatFilter.SelectionChanged+=(_,_)=>ApplyFilters();buttons.Children.Add(_statusFilter);_statusFilter.SelectionChanged+=(_,_)=>ApplyFilters();buttons.Children.Add(_sort);_sort.SelectionChanged+=(_,_)=>ApplyFilters();AddButton(buttons,"Open Preview",OpenPreview);AddButton(buttons,"Relink",Relink);AddButton(buttons,"Diagnose",Diagnose);
        AddButton(buttons,"Import Texture",Import);AddButton(buttons,"Assign to Material",Assign);AddButton(buttons,"Replace Texture",Replace);AddButton(buttons,"Remove Reference",RemoveReference);AddButton(buttons,"Rename Reference",RenameReference);AddButton(buttons,"Open File Location",OpenLocation);AddButton(buttons,"Refresh",async()=>await RefreshAsync());AddButton(buttons,"Auto Assign",AutoAssign);
        var right=new DockPanel();DockPanel.SetDock(_material,Dock.Top);right.Children.Add(_material);DockPanel.SetDock(_info,Dock.Bottom);right.Children.Add(_info);right.Children.Add(_preview);
        var split=new Grid();split.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(410)});split.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});Grid.SetColumn(right,1);split.Children.Add(_files);split.Children.Add(right);
        var root=new DockPanel();DockPanel.SetDock(buttons,Dock.Top);root.Children.Add(buttons);root.Children.Add(split);Content=root;
        Loaded+=async(_,_)=>await RefreshAsync();
    }
    private static void AddButton(Panel panel,string label,Func<Task> action){var b=new Button{Content=label,Padding=new Thickness(8,5,8,5),Margin=new Thickness(3)};b.Click+=async(_,_)=>await action();panel.Children.Add(b);}
    private static void AddButton(Panel panel,string label,Action action){var b=new Button{Content=label,Padding=new Thickness(8,5,8,5),Margin=new Thickness(3)};b.Click+=(_,_)=>action();panel.Children.Add(b);}

    private async Task RefreshAsync()
    {
        try
        {
            var baseDir=Path.GetDirectoryName(_scene.SourcePath)!;
            var paths=await Task.Run(()=>Directory.EnumerateFiles(baseDir,"*",SearchOption.AllDirectories).Concat(_extraFiles).Concat(_scene.Materials.Values.Select(m=>m.ResolvedTexturePath).OfType<string>()).Where(IsImage).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
            var entries=await Task.Run(()=>paths.Select(CreateEntry).ToArray());
            foreach(var mat in _scene.Materials.Values.Where(m=>!string.IsNullOrWhiteSpace(m.ResolvedTexturePath)&&!File.Exists(m.ResolvedTexturePath)))entries=entries.Append(new TextureEntry(mat.ResolvedTexturePath!,"—",Path.GetExtension(mat.ResolvedTexturePath!),"—",mat.Name,"Missing",null)).ToArray();
            foreach(var mat in _scene.Materials.Values.Where(m=>m.ResolvedTexturePath is null&&!string.IsNullOrWhiteSpace(m.DiffuseTexture)))if(!entries.Any(e=>string.Equals(e.Path,mat.DiffuseTexture,StringComparison.OrdinalIgnoreCase)))entries=entries.Append(new TextureEntry(mat.DiffuseTexture!,"—",Path.GetExtension(mat.DiffuseTexture!),"—",mat.Name,"Missing reference",null)).ToArray();
            _allEntries=entries;_formatFilter.ItemsSource=new[]{"All formats"}.Concat(entries.Select(e=>e.Format).Where(f=>!string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).Order()).ToArray();_formatFilter.SelectedIndex=0;_files.ItemTemplate=CreateTemplate();ApplyFilters();
        }
        catch(Exception ex){AppLog.Write("ERROR","Texture scan",ex.Message,ex);MessageBox.Show(this,ex.Message,"Texture scan failed",MessageBoxButton.OK,MessageBoxImage.Error);}
    }
    public Task RefreshNow()=>RefreshAsync();
    private static bool IsImage(string path)=>new[]{".png",".jpg",".jpeg",".bmp",".tga",".dds"}.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase);
    private TextureEntry CreateEntry(string path)
    {
        try
        {
            var info=new FileInfo(path);var width=0;var height=0;ImageSource? image=null;var cacheKey=$"{Path.GetFullPath(path)}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
            try{if(!ThumbnailCache.TryGetValue(cacheKey,out image)){var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.UriSource=new Uri(path);bitmap.DecodePixelWidth=88;bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.EndInit();bitmap.Freeze();image=bitmap;ThumbnailCache[cacheKey]=image;if(ThumbnailCache.Count>256)ThumbnailCache.Clear();}width=((BitmapSource)image).PixelWidth;height=((BitmapSource)image).PixelHeight;}catch{}
            // DecodePixelWidth changes PixelWidth, so dimensions are read separately where WIC supports it.
            try{var decoder=BitmapDecoder.Create(new Uri(path),BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad);width=decoder.Frames[0].PixelWidth;height=decoder.Frames[0].PixelHeight;}catch{}
            var owners=Associated(path);
            return new(path,$"{width} × {height}",info.Extension.TrimStart('.').ToUpperInvariant(),$"{info.Length/1024d:0.0} KB",owners,"Found",image,info.Length);
        }
        catch{return new(path,"—",Path.GetExtension(path),"—","","Unreadable",null);}
    }
    private static DataTemplate CreateTemplate()
    {
        var template=new DataTemplate(typeof(TextureEntry));var row=new FrameworkElementFactory(typeof(StackPanel));row.SetValue(StackPanel.OrientationProperty,Orientation.Horizontal);
        var image=new FrameworkElementFactory(typeof(Image));image.SetValue(Image.WidthProperty,64d);image.SetValue(Image.HeightProperty,64d);image.SetValue(Image.MarginProperty,new Thickness(4));image.SetValue(Image.StretchProperty,Stretch.Uniform);image.SetBinding(Image.SourceProperty,new System.Windows.Data.Binding(nameof(TextureEntry.Thumbnail)));row.AppendChild(image);
        var textPanel=new FrameworkElementFactory(typeof(StackPanel));textPanel.SetValue(StackPanel.MarginProperty,new Thickness(6));
        foreach(var field in new[]{nameof(TextureEntry.Path),nameof(TextureEntry.Resolution),nameof(TextureEntry.Format),nameof(TextureEntry.Size),nameof(TextureEntry.Materials),nameof(TextureEntry.Status)}){var text=new FrameworkElementFactory(typeof(TextBlock));text.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding(field));text.SetValue(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis);textPanel.AppendChild(text);}row.AppendChild(textPanel);template.VisualTree=row;return template;
    }
    private void ApplyFilters(){if(_allEntries.Length==0)return;var q=_search.Text.Trim();var format=_formatFilter.SelectedItem as string;var status=_statusFilter.SelectedItem as string;var values=_allEntries.Where(e=>(string.IsNullOrEmpty(q)||e.Path.Contains(q,StringComparison.OrdinalIgnoreCase)||e.Materials.Contains(q,StringComparison.OrdinalIgnoreCase))&&(format is null or "All formats"||e.Format.Equals(format,StringComparison.OrdinalIgnoreCase))&&(status is null or "All status"||e.Status.StartsWith(status,StringComparison.OrdinalIgnoreCase)));_files.ItemsSource=(_sort.SelectedItem as string)=="Size"?values.OrderByDescending(e=>e.Bytes).ToArray():values.OrderBy(e=>e.Path,StringComparer.OrdinalIgnoreCase).ToArray();}
    private void ShowSelected(){if(_files.SelectedItem is not TextureEntry entry)return;_preview.Source=entry.Thumbnail;var materials=_scene.Materials.Values.Where(m=>string.Equals(m.ResolvedTexturePath,entry.Path,StringComparison.OrdinalIgnoreCase)||string.Equals(m.DiffuseTexture,entry.Path,StringComparison.OrdinalIgnoreCase)).ToArray();var objects=_scene.Objects.Where(o=>materials.Any(m=>string.Equals(m.Name,o.MaterialName,StringComparison.OrdinalIgnoreCase))).Select(o=>o.Name);_info.Text=$"{entry.Path}\n{entry.Resolution} · {entry.Format} · {entry.Size}\nReferences: {materials.Length} material(s), {objects.Count()} object(s)\nMaterials: {string.Join(", ",materials.Select(m=>m.Name))} · {entry.Status}";}
    private void OpenPreview(){if(_files.SelectedItem is TextureEntry entry&&File.Exists(entry.Path)){var window=new TexturePreviewWindow(entry.Path){Owner=this};window.Show();}}
    private void Relink(){if(_files.SelectedItem is not TextureEntry entry||_material.SelectedItem is not SceneMaterial material)return;var dialog=new OpenFileDialog{Filter="All files|*.*",FileName=Path.GetFileName(entry.Path)};if(dialog.ShowDialog(this)!=true)return;var resolved=Path.GetFullPath(dialog.FileName);_performEdit(()=>{material.DiffuseTexture=resolved;material.ResolvedTexturePath=resolved;});_ = RefreshAsync();}
    private void Diagnose(){var issues=MaterialLibrary.DiagnoseTextures(_scene);AppLog.Write(issues.Count==0?"INFO":"WARN","Texture diagnostics",$"Found {issues.Count} finding(s)");MessageBox.Show(this,issues.Count==0?"No texture reference issues detected.":string.Join(Environment.NewLine,issues.Select(i=>$"{i.Code} · {i.Material??"(file)"} · {i.Path??""} · {i.Message}")),"Texture Diagnostics",MessageBoxButton.OK,issues.Count==0?MessageBoxImage.Information:MessageBoxImage.Warning);}
    private string Associated(string path)
    {
        var materials=_scene.Materials.Values.Where(m=>string.Equals(m.ResolvedTexturePath,path,StringComparison.OrdinalIgnoreCase)||(!string.IsNullOrWhiteSpace(m.DiffuseTexture)&&string.Equals(Path.GetFileName(m.DiffuseTexture),Path.GetFileName(path),StringComparison.OrdinalIgnoreCase))).ToArray();
        var names=materials.Select(m=>m.Name).Concat(_scene.Objects.Where(o=>materials.Any(m=>string.Equals(o.MaterialName,m.Name,StringComparison.OrdinalIgnoreCase))).Select(o=>o.Name));
        return string.Join(", ",names.Distinct(StringComparer.OrdinalIgnoreCase));
    }
    private void Import(){var dialog=new OpenFileDialog{Multiselect=true,Filter="Images|*.png;*.jpg;*.jpeg;*.bmp;*.tga;*.dds|All files|*.*"};if(dialog.ShowDialog(this)!=true)return;_extraFiles.AddRange(dialog.FileNames);_ = RefreshAsync();}
    private void Assign(){if(_files.SelectedItem is not TextureEntry entry||_material.SelectedItem is not SceneMaterial material)return;_performEdit(()=>{material.ResolvedTexturePath=entry.Path;material.DiffuseTexture=entry.Path;});_info.Text=$"Assigned {Path.GetFileName(entry.Path)} to material {material.Name}.";_ = RefreshAsync();}
    private void Replace(){if(_files.SelectedItem is not TextureEntry entry||_material.SelectedItem is not SceneMaterial material)return;var dialog=new OpenFileDialog{Filter="Images|*.png;*.jpg;*.jpeg;*.bmp;*.tga;*.dds|All files|*.*"};if(dialog.ShowDialog(this)!=true)return;var replacement=Path.GetFullPath(dialog.FileName);var all=MessageBox.Show(this,"Replace this reference in every material and texture slot that uses the selected file? Choose No to replace only the selected material's diffuse reference.","Replace Texture",MessageBoxButton.YesNoCancel,MessageBoxImage.Question);if(all==MessageBoxResult.Cancel)return;var replaceAll=all==MessageBoxResult.Yes;var preview=new TexturePreviewWindow(replacement){Owner=this};preview.Show();if(MessageBox.Show(this,$"Use {Path.GetFileName(replacement)} as the replacement?","Confirm Texture Replacement",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes){preview.Close();return;}var old=entry.Path;_performEdit(()=>{var targets=replaceAll?_scene.Materials.Values.ToArray():[material];foreach(var m in targets){var matchDiffuse=string.Equals(m.ResolvedTexturePath,old,StringComparison.OrdinalIgnoreCase)||string.Equals(m.DiffuseTexture,old,StringComparison.OrdinalIgnoreCase);if(matchDiffuse){m.ResolvedTexturePath=replacement;m.DiffuseTexture=replacement;}if(string.Equals(m.NormalTexture,old,StringComparison.OrdinalIgnoreCase))m.NormalTexture=replacement;if(string.Equals(m.SpecularTexture,old,StringComparison.OrdinalIgnoreCase))m.SpecularTexture=replacement;}});_ = RefreshAsync();}
    private void RemoveReference(){if(_files.SelectedItem is not TextureEntry entry)return;_performEdit(()=>{foreach(var m in _scene.Materials.Values){if(string.Equals(m.ResolvedTexturePath,entry.Path,StringComparison.OrdinalIgnoreCase)||string.Equals(m.DiffuseTexture,entry.Path,StringComparison.OrdinalIgnoreCase)){m.ResolvedTexturePath=null;m.DiffuseTexture=null;}if(string.Equals(m.NormalTexture,entry.Path,StringComparison.OrdinalIgnoreCase))m.NormalTexture=null;if(string.Equals(m.SpecularTexture,entry.Path,StringComparison.OrdinalIgnoreCase))m.SpecularTexture=null;}});_ = RefreshAsync();}
    private void RenameReference(){if(_files.SelectedItem is not TextureEntry entry)return;var material=_material.SelectedItem as SceneMaterial??_scene.Materials.Values.FirstOrDefault(m=>string.Equals(m.ResolvedTexturePath,entry.Path,StringComparison.OrdinalIgnoreCase));if(material is null)return;var input=Prompt("New texture reference name",Path.GetFileName(material.DiffuseTexture??entry.Path));if(input is null)return;_performEdit(()=>material.DiffuseTexture=input);_ = RefreshAsync();}
    private void OpenLocation(){if(_files.SelectedItem is not TextureEntry entry||!File.Exists(entry.Path))return;Process.Start(new ProcessStartInfo("explorer.exe",$"/select,\"{entry.Path}\""){UseShellExecute=true});}
    private async void AutoAssign(){try{var baseDir=Path.GetDirectoryName(_scene.SourcePath);var discovered=baseDir is not null&&Directory.Exists(baseDir)?await Task.Run(()=>Directory.EnumerateFiles(baseDir,"*",SearchOption.AllDirectories).Where(IsImage).ToArray()):[];var paths=discovered.Concat(_extraFiles).Distinct(StringComparer.OrdinalIgnoreCase);var suggestions=TextureAssignment.Suggest(_scene.Materials.Values,paths).ToArray();if(suggestions.Length==0){MessageBox.Show(this,"No plausible texture matches were found.","Auto Texture Assignment");return;}var lines=string.Join(Environment.NewLine,suggestions.Select(s=>$"{s.Material.Name} → {Path.GetFileName(s.TexturePath)} ({s.Confidence}% · {s.Level})"));if(MessageBox.Show(this,lines+Environment.NewLine+Environment.NewLine+"Apply High and Medium suggestions? Low confidence matches will not be assigned.","Review texture suggestions",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;_performEdit(()=>{foreach(var s in suggestions.Where(s=>s.Level!="Low")){s.Material.ResolvedTexturePath=s.TexturePath;s.Material.DiffuseTexture=s.TexturePath;}});await RefreshAsync();}catch(Exception ex){AppLog.Write("ERROR","Texture auto assignment",ex.Message,ex);MessageBox.Show(this,ex.Message,"Texture assignment failed",MessageBoxButton.OK,MessageBoxImage.Error);}}
    private string? Prompt(string title,string value){var dialog=new Window{Owner=this,Title=title,Width=420,Height=140,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Background,Foreground=Foreground};var box=new TextBox{Text=value,Margin=new Thickness(10)};var ok=new Button{Content="OK",IsDefault=true,Width=70,Margin=new Thickness(10)};var panel=new DockPanel();DockPanel.SetDock(ok,Dock.Bottom);panel.Children.Add(ok);panel.Children.Add(box);dialog.Content=panel;ok.Click+=(_,_)=>dialog.DialogResult=true;return dialog.ShowDialog()==true?box.Text:null;}
}
