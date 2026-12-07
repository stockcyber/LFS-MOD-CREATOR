using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LfsModCreator.Core;
using LfsModCreator.Importers;
using Microsoft.Win32;

namespace LfsModCreator.App;

internal sealed class LfsPreparationWindow : Window
{
    public event EventHandler? ProjectChanged;
    private readonly SceneModel _scene;
    private readonly LfsProjectDocument? _project;
    private readonly ApplicationSettingsStore _settingsStore;
    private ApplicationSettings _settings;
    private readonly ObservableCollection<MeshRow> _rows = [];
    private readonly List<string> _extraTextures = [];
    private readonly TextBox _editorPath = new();
    private readonly TextBox _outputPath = new();
    private readonly TextBox _skinId = new();
    private readonly TextBlock _version = new();
    private readonly TextBlock _dataFolder = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 6) };
    private readonly StackPanel _contentPanel = new();
    private readonly WrapPanel _actionsPanel = new();
    private Button? _cancelPreparationButton;
    private readonly ComboBox _forward = new() { Width = 150 };
    private readonly ComboBox _up = new() { Width = 150 };
    private readonly ComboBox _units = new() { Width = 130 };
    private readonly CheckBox _orientationConfirmed = new() { Content = "I confirmed source orientation and units", Margin = new Thickness(8,4,8,4) };
    private readonly Slider _jpegQuality = new() { Minimum=50,Maximum=100,Value=95,Width=130,TickFrequency=5,IsSnapToTickEnabled=true };
    private readonly TextBlock _jpegQualityValue = new() { Text="95%",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4,0,4,0) };
    private readonly CheckBox _includeMtl = new() { Content = "Include MTL references (required for portable package)", IsChecked = true, IsEnabled = false, Margin = new Thickness(8,4,8,4) };
    private readonly CheckBox _copyTextureFiles = new() { Content = "Include referenced textures (required for portable package)", IsChecked = true, IsEnabled = false, Margin = new Thickness(8,4,8,4) };
    private string? _skinSource;
    private IReadOnlyList<string> _lastExported = [];
    private CancellationTokenSource? _preparationCancellation;

    public LfsPreparationWindow(SceneModel scene, LfsProjectDocument? project, ApplicationSettings settings, ApplicationSettingsStore settingsStore)
    {
        _scene = scene; _project = project; _settings = settings.Clone(); _settingsStore = settingsStore;
        Title = "LFS Preparation"; Width = 940; Height = 780; MinWidth = 760; MinHeight = 560; WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = new SolidColorBrush(Color.FromRgb(32,35,40)); Foreground = Brushes.White;
        _editorPath.Text = _settings.LfsEditorDirectory; _outputPath.Text = _settings.LfsPreparationDirectory; _skinId.Text = project?.LfsPreparationSettings.SkinId ?? "";
        foreach (var axis in Enum.GetValues<LfsAxisDirection>()) { _forward.Items.Add(axis); _up.Items.Add(axis); }
        _forward.SelectedItem = Enum.TryParse<LfsAxisDirection>(project?.LfsPreparationSettings.SourceForwardAxis,out var savedForward)?savedForward:LfsAxisDirection.NegativeZ; _up.SelectedItem = Enum.TryParse<LfsAxisDirection>(project?.LfsPreparationSettings.SourceUpAxis,out var savedUp)?savedUp:LfsAxisDirection.PositiveY;
        foreach (var unit in new[] { ("Metres",1f),("Centimetres",0.01f),("Millimetres",0.001f),("Inches",0.0254f),("Feet",0.3048f) }) _units.Items.Add(unit);
        _units.DisplayMemberPath = "Item1"; _units.SelectedIndex = 0;_orientationConfirmed.IsChecked=project?.LfsPreparationSettings.OrientationConfirmed==true;var savedScale=project?.LfsPreparationSettings.SourceUnitsToMetres??1f;for(var i=0;i<_units.Items.Count;i++)if(Math.Abs(((ValueTuple<string,float>)_units.Items[i]).Item2-savedScale)<0.000001f){_units.SelectedIndex=i;break;}
        var root = new DockPanel { Margin = new Thickness(16) };
        _actionsPanel.Margin = new Thickness(0,10,0,0);
        _actionsPanel.Children.Add(Button("Analyze model", Analyze)); _actionsPanel.Children.Add(Button("EXPORT MODEL", async (_,_) => await PrepareAsync())); _actionsPanel.Children.Add(Button("Export preparation ZIP", async (_,_) => await ExportZipAsync())); _actionsPanel.Children.Add(Button("Choose skin PNG", ChooseSkin)); _actionsPanel.Children.Add(Button("Convert skin to JPG", async (_,_) => await ConvertSkinAsync()));
        _actionsPanel.Children.Add(Button("Add textures", AddTextures));
        _cancelPreparationButton=Button("Cancel preparation", CancelPreparation);_actionsPanel.Children.Add(_cancelPreparationButton);
        _actionsPanel.Children.Add(Button("Copy OBJ to editor data\\obj", CopyToEditor)); _actionsPanel.Children.Add(Button("Open LFS Editor", OpenEditor)); _actionsPanel.Children.Add(Button("Open preparation folder", OpenOutput));
        DockPanel.SetDock(_actionsPanel, Dock.Bottom); root.Children.Add(_actionsPanel);
        var content = _contentPanel;
        content.Children.Add(new TextBlock { Text = "Prepare geometry and resources for manual import in the official LFS Editor. This package is an intermediate; it is not a publication archive.", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightGray, Margin = new Thickness(0,0,0,8) });
        content.Children.Add(PathRow("LFS Editor folder", _editorPath, BrowseEditor)); content.Children.Add(_version); content.Children.Add(_dataFolder);
        content.Children.Add(PathRow("Preparation folder", _outputPath, BrowseOutput));
        var conventions = new WrapPanel { Margin = new Thickness(0,5,0,7) };
        conventions.Children.Add(new TextBlock { Text = "Source forward", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,6,0) }); conventions.Children.Add(_forward);
        conventions.Children.Add(new TextBlock { Text = "Source up", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12,0,6,0) }); conventions.Children.Add(_up);
        conventions.Children.Add(new TextBlock { Text = "Source unit", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12,0,6,0) }); conventions.Children.Add(_units);
        conventions.Children.Add(_includeMtl);conventions.Children.Add(_copyTextureFiles);conventions.Children.Add(_orientationConfirmed);
        content.Children.Add(conventions);
        content.Children.Add(new TextBlock { Text = "Assign scene meshes to documented LFS roles", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0,8,0,5) });
        var grid = new DataGrid { ItemsSource = _rows, AutoGenerateColumns = false, CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column, Height = 275, Background = new SolidColorBrush(Color.FromRgb(24,26,29)), Foreground = Brushes.White };
        grid.Columns.Add(new DataGridCheckBoxColumn { Header = "Include", Binding = new System.Windows.Data.Binding(nameof(MeshRow.Included)) { Mode = System.Windows.Data.BindingMode.TwoWay } });
        grid.Columns.Add(new DataGridTextColumn { Header = "Scene mesh", Binding = new System.Windows.Data.Binding(nameof(MeshRow.Name)), IsReadOnly = true, Width = new DataGridLength(1,DataGridLengthUnitType.Star) });
        var roleOptions=new[]{new LodRoleOption(LfsLodRole.VisualLod1,UiLocalization.Text("Main visual LOD (LOD1)")),new LodRoleOption(LfsLodRole.ShadowDistanceLod2,UiLocalization.Text("Shadow and distance LOD (LOD2)")),new LodRoleOption(LfsLodRole.PhysicsCollisionLod3,UiLocalization.Text("Physics and collision LOD (LOD3)"))};
        grid.Columns.Add(new DataGridComboBoxColumn { Header = "LFS function", ItemsSource = roleOptions, DisplayMemberPath=nameof(LodRoleOption.Label), SelectedValuePath=nameof(LodRoleOption.Role), SelectedValueBinding = new System.Windows.Data.Binding(nameof(MeshRow.Role)) { Mode = System.Windows.Data.BindingMode.TwoWay }, Width = 250 });
        content.Children.Add(grid);
        var skinRow = new WrapPanel { Margin = new Thickness(0,8,0,4) }; skinRow.Children.Add(new TextBlock { Text = "Skin ID", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,6,0) }); _skinId.Width = 100; skinRow.Children.Add(_skinId); content.Children.Add(skinRow);
        content.Children.Add(new TextBlock { Text = "Skin PNG: 1024×1024 or 2048×2048. Alpha is inspected; JPG conversion composites onto white only after confirmation. Configure official LFS mappings manually.", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightGray });
        var qualityRow=new WrapPanel{Margin=new Thickness(0,4,0,4)};qualityRow.Children.Add(new TextBlock{Text="JPG quality",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,6,0)});qualityRow.Children.Add(_jpegQuality);qualityRow.Children.Add(_jpegQualityValue);_jpegQuality.ValueChanged+=(_,_)=>_jpegQualityValue.Text=$"{_jpegQuality.Value:0}%";content.Children.Add(qualityRow);
        content.Children.Add(_status);
        root.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }); Content = root;
        foreach (var item in _scene.Objects)
        {
            var role = _project?.LfsPreparationSettings.ObjectLodRoles.GetValueOrDefault(item.Id);
            _rows.Add(new MeshRow(item.Id,item.Name,role));
        }
        Loaded += (_,_) => { RefreshEditorVersion(); UiLocalization.Apply(this); };
    }

    private static Button Button(string text, RoutedEventHandler click) { var button = new Button { Content = text, Padding = new Thickness(9,6,9,6), Margin = new Thickness(0,0,5,4) }; button.Click += click; return button; }
    private UIElement PathRow(string label, TextBox box, RoutedEventHandler browse) { var row = new DockPanel { Margin = new Thickness(0,3,0,3) }; var button = Button("Browse…",browse); DockPanel.SetDock(button,Dock.Right); row.Children.Add(button); var title = new TextBlock { Text = label, Width = 150, VerticalAlignment = VerticalAlignment.Center }; DockPanel.SetDock(title,Dock.Left); row.Children.Add(title); row.Children.Add(box); return row; }
    private void BrowseEditor(object sender,RoutedEventArgs e) { var dialog = new OpenFileDialog { Filter="LFS Editor executable (LFS_EDITOR.exe)|LFS_EDITOR.exe|Executable (*.exe)|*.exe",InitialDirectory=Directory.Exists(_editorPath.Text)?_editorPath.Text:null }; if(dialog.ShowDialog(this)==true){_editorPath.Text=Path.GetDirectoryName(dialog.FileName)!;RefreshEditorVersion();} }
    private void BrowseOutput(object sender,RoutedEventArgs e) { var dialog=new OpenFolderDialog { InitialDirectory=Directory.Exists(_outputPath.Text)?_outputPath.Text:null }; if(dialog.ShowDialog(this)==true)_outputPath.Text=dialog.FolderName; }
    private void RefreshEditorVersion() { if(string.IsNullOrWhiteSpace(_editorPath.Text)){_version.Text="Optional integration: LFS Editor not configured";_dataFolder.Text="The creator works without the LFS Editor.";return;}var readme=Path.Combine(_editorPath.Text,"README.txt"); var version=File.Exists(readme)?File.ReadLines(readme).FirstOrDefault()??"Unknown":"Not identified"; _version.Text=$"Detected version: {version}"; _dataFolder.Text=$"Editor data folder: {Path.Combine(_editorPath.Text,"data")}"; }
    private void Analyze(object sender,RoutedEventArgs e) { var issues=LfsPreparationValidation.AnalyzeGeometry(_rows.Where(r=>r.Included).Select(r=>_scene.Objects.First(o=>o.Id==r.Id))); _status.Text=issues.Count==0?"No basic mesh or UV issues detected. This is not an official LFS Editor validation.":string.Join(Environment.NewLine,issues.Take(80).Select(i=>$"{i.Severity}: {i.Code} — {i.Message}")); }
    private async Task PrepareAsync()
    {
        if(_preparationCancellation is not null)return;
        _preparationCancellation=new CancellationTokenSource();var token=_preparationCancellation.Token;
        try
        {
            var roles=_rows.Where(r=>r.Included).ToArray(); if(roles.Length==0)throw new InvalidOperationException("Select at least one mesh.");
            var root=Path.Combine(Path.GetFullPath(_outputPath.Text),"LFS_Preparation");
            var overwrite=Directory.Exists(root)&&Directory.GetFiles(root,"*",SearchOption.AllDirectories).Length>0;
            if(overwrite&&MessageBox.Show(this,"The preparation folder already contains files. Replace matching exports?","Confirm overwrite",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
            _settings.LfsEditorDirectory=_editorPath.Text;_settings.LfsPreparationDirectory=_outputPath.Text;_settingsStore.Save(_settings);
            if(_project is not null){_project.LfsPreparationSettings.ObjectLodRoles=roles.ToDictionary(r=>r.Id,r=>r.Role,StringComparer.Ordinal);_project.LfsPreparationSettings.SkinId=string.IsNullOrWhiteSpace(_skinId.Text)?null:_skinId.Text.Trim().ToUpperInvariant();_project.LfsPreparationSettings.SourceForwardAxis=_forward.SelectedItem?.ToString()??"NegativeZ";_project.LfsPreparationSettings.SourceUpAxis=_up.SelectedItem?.ToString()??"PositiveY";_project.LfsPreparationSettings.SourceUnitsToMetres=((ValueTuple<string,float>)_units.SelectedItem!).Item2;_project.LfsPreparationSettings.OrientationConfirmed=_orientationConfirmed.IsChecked==true;ProjectChanged?.Invoke(this,EventArgs.Empty);}
            var lodExports=Enum.GetValues<LfsLodRole>().Select(role=>new LfsLodExport(RoleFolder(role),role,roles.Where(r=>r.Role==role).Select(r=>r.Id).ToArray())).Where(l=>l.ObjectIds.Count>0).ToArray();
            var axisForward=(LfsAxisDirection)_forward.SelectedItem!;var axisUp=(LfsAxisDirection)_up.SelectedItem!;var scale=((ValueTuple<string,float>)_units.SelectedItem!).Item2;
            _contentPanel.IsEnabled=false;foreach(UIElement action in _actionsPanel.Children)action.IsEnabled=ReferenceEquals(action,_cancelPreparationButton);
            _status.Text="Preparing package…";
            var result=await Task.Run(()=>LfsPreparationExporter.Export(_scene,lodExports,new(root,scale,axisForward,axisUp,overwrite,true,true,_extraTextures.ToArray()),_project?.ProjectPath is{} p?Path.GetDirectoryName(p):null,token),token);
            var hasUv=_scene.Objects.Any(o=>o.TextureCoordinates.Any(uv=>uv is{Length:>=2}));
            var skinFile=Path.Combine(root,"SKINS",(_skinId.Text.Trim().ToUpperInvariant())+"_DEFAULT.jpg");
            LfsPreparationPackage.CreateLayout(root,lodExports.Select(l=>RoleFolder(l.Role)),result.CopiedTextures.Count>0,File.Exists(skinFile),true,hasUv||_skinSource is not null,result.MtlFiles.Count>0);
            if(_skinSource is not null){var master=Path.Combine(root,"REFERENCES","skin_master.png");File.Copy(_skinSource,master,true);}
            var textureReport=result.CopiedTextures.Select(f=>$"Copied: {Path.GetRelativePath(root,f).Replace('\\','/')}").Concat(result.Issues.Where(i=>i.Code=="TEXTURE_MISSING").Select(i=>$"Missing: {i.Message}")).ToArray();if(textureReport.Length==0)textureReport=["No referenced image maps were found on exported objects."];
            var warnings=result.Issues.Select(i=>$"{i.Severity}: {i.Code}: {i.Message}").ToList();
            foreach(var role in Enum.GetValues<LfsLodRole>().Where(r=>roles.All(row=>row.Role!=r)))warnings.Add($"No mesh was assigned to {RoleFolder(role)} ({role}); this LOD role still requires manual work.");
            warnings.AddRange(textureReport.Where(line=>line.Contains("Missing",StringComparison.OrdinalIgnoreCase)||line.Contains("not verified",StringComparison.OrdinalIgnoreCase)));
            var reportPath=Path.Combine(root,"VALIDATION","validation.txt");await File.WriteAllLinesAsync(reportPath,warnings.Count==0?["No basic geometry or UV issues found. Official LFS compatibility was not tested."]:warnings);
            await File.WriteAllLinesAsync(Path.Combine(root,"VALIDATION","texture_report.txt"),textureReport);
            await File.WriteAllLinesAsync(Path.Combine(root,"VALIDATION","uv_report.txt"),_scene.Objects.Select(o=>$"{o.Name}: primary UVs {(o.TextureCoordinates.Count>0&&o.TextureCoordinates.All(uv=>uv is{Length:>=2})?"present":"missing or partial")}; additional channels {o.AdditionalUvChannels.Count}; primary entries {o.TextureCoordinates.Count}.").ToArray());
            var uvReference=Path.Combine(root,"REFERENCES","UV_reference.png");if(_scene.Objects.Any(o=>o.TextureCoordinates.Any(uv=>uv is{Length:>=2}))){await Task.Run(()=>LfsPreparationImageService.ExportUvReference(_scene,uvReference));warnings.Add("UV_reference.png is only a geometric reference; it is not an official LFS paint template.");}
            _lastExported=result.ObjFiles;LfsPreparationPackage.WriteImportGuide(root);
            var manifest=new LfsPreparationManifest { ApplicationVersion=typeof(LfsPreparationWindow).Assembly.GetName().Version?.ToString()??"unknown",Objects=result.Objects.ToList(),SkinId=string.IsNullOrWhiteSpace(_skinId.Text)?null:_skinId.Text.Trim().ToUpperInvariant(),Warnings=warnings,LodAssignments=lodExports.ToDictionary(l=>RoleFolder(l.Role),l=>roles.Where(r=>r.Role==l.Role).Select(r=>r.Name).ToArray()),Files=Directory.GetFiles(root,"*",SearchOption.AllDirectories).Where(f=>Path.GetFileName(f)!="manifest.json").Select(f=>new LfsPreparationFile(Path.GetRelativePath(root,f).Replace('\\','/'),Path.GetExtension(f).TrimStart('.'),new FileInfo(f).Length,CompatibilityFor(f))).ToList() };
            LfsPreparationPackage.WriteManifest(root,manifest);
            var missingCount=result.Issues.Count(i=>i.Code=="TEXTURE_MISSING");var outcome=missingCount>0?$"Export finished with {missingCount} missing texture reference(s). Review VALIDATION/validation.txt; the package is incomplete.":"Export package complete; all referenced texture files found for exported objects.";
            _status.Text=$"{outcome} {result.ObjFiles.Count} OBJ, {result.MtlFiles.Count} MTL and {result.CopiedTextures.Count} copied texture file(s). Folder: {root}";
            MessageBox.Show(this,$"{outcome}\nOBJ: {result.ObjFiles.Count}\nMTL: {result.MtlFiles.Count}\nTextures copied: {result.CopiedTextures.Count}\n\nDestination:\n{root}\n\nMaterials and mappings still require manual setup in the LFS Editor. This is an intermediate package, not a publication archive.","LFS preparation export",MessageBoxButton.OK,missingCount>0?MessageBoxImage.Warning:MessageBoxImage.Information);
        }
        catch(OperationCanceledException){_status.Text="Preparation cancelled. Any completed intermediate files remain in the preparation folder; no manifest is written.";}
        catch(Exception ex){_status.Text="Preparation failed: "+ex.Message;}
        finally{_preparationCancellation.Dispose();_preparationCancellation=null;_contentPanel.IsEnabled=true;foreach(UIElement action in _actionsPanel.Children)action.IsEnabled=true;}
    }
    private void CancelPreparation(object sender,RoutedEventArgs e)=>_preparationCancellation?.Cancel();
    private async Task ExportZipAsync()
    {
        var root=Path.Combine(Path.GetFullPath(_outputPath.Text),"LFS_Preparation");if(!File.Exists(Path.Combine(root,"manifest.json"))){MessageBox.Show(this,"Export the preparation package first.","Preparation ZIP",MessageBoxButton.OK,MessageBoxImage.Information);return;}
        var dialog=new SaveFileDialog{Title="Save preparation package ZIP",Filter="ZIP archive (*.zip)|*.zip",FileName="LFS_Preparation.zip",InitialDirectory=Directory.Exists(_outputPath.Text)?_outputPath.Text:null};if(dialog.ShowDialog(this)!=true)return;
        try{var archive=await Task.Run(()=>LfsPreparationPackage.CreateZip(root,dialog.FileName));_status.Text=$"Preparation ZIP created: {archive}";MessageBox.Show(this,$"Preparation ZIP created. This is not an official LFS publication archive.\n\n{archive}","Preparation ZIP",MessageBoxButton.OK,MessageBoxImage.Information);}catch(Exception ex){_status.Text="ZIP creation failed: "+ex.Message;MessageBox.Show(this,ex.Message,"ZIP creation failed",MessageBoxButton.OK,MessageBoxImage.Error);}
    }
    private void ChooseSkin(object sender,RoutedEventArgs e){var dialog=new OpenFileDialog{Filter="PNG images (*.png)|*.png"};if(dialog.ShowDialog(this)==true){_skinSource=dialog.FileName;try{var info=LfsPreparationImageService.InspectPng(_skinSource);_status.Text=$"Skin PNG: {info.Width}×{info.Height}; alpha: {(info.HasAlpha?"yes":"no")}; pixel format: {info.PixelFormat}."+(LfsPreparationValidation.IsSupportedSkinSize(info.Width,info.Height)?"":" Size is not one of the documented square sizes.");new TexturePreviewWindow(_skinSource){Owner=this}.Show();}catch(Exception ex){_status.Text=ex.Message;_skinSource=null;}}}
    private void AddTextures(object sender,RoutedEventArgs e){var dialog=new OpenFileDialog{Filter="Images and DDS (*.png;*.jpg;*.jpeg;*.dds)|*.png;*.jpg;*.jpeg;*.dds|All files (*.*)|*.*",Multiselect=true};if(dialog.ShowDialog(this)==true){_extraTextures.AddRange(dialog.FileNames.Where(f=>!_extraTextures.Contains(f,StringComparer.OrdinalIgnoreCase)));_status.Text=$"Added {_extraTextures.Count} additional texture reference(s) for packaging.";}}
    private async Task ConvertSkinAsync()
    {
      try
      {
        if(_skinSource is null)throw new InvalidOperationException("Choose a master PNG first.");var id=_skinId.Text.Trim().ToUpperInvariant();if(id.Length!=6||id.Any(c=>!char.IsAsciiLetterOrDigit(c)))throw new InvalidDataException("Enter the Skin ID issued by the official submission process.");
        var info=LfsPreparationImageService.InspectPng(_skinSource);if(!LfsPreparationValidation.IsSupportedSkinSize(info.Width,info.Height))throw new InvalidDataException("Skin must be a square 1024 or 2048 PNG.");
        var name=$"{id}_DEFAULT.jpg";if(!LfsPreparationValidation.IsSkinFileNameValid(name))throw new InvalidDataException("Skin filename does not match ABC123_NAME.jpg.");
        if(info.HasAlpha&&MessageBox.Show(this,"Converting to JPG requires flattening transparency onto white. Continue?","Alpha channel",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        var folder=Path.Combine(Path.GetFullPath(_outputPath.Text),"LFS_Preparation","SKINS");Directory.CreateDirectory(folder);var target=Path.Combine(folder,name);if(File.Exists(target)&&MessageBox.Show(this,"The JPG already exists. Replace it?","Overwrite skin",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        await Task.Run(()=>LfsPreparationImageService.ConvertPngToJpeg(_skinSource,target,Colors.White,(int)_jpegQuality.Value));if(_project is not null){_project.LfsPreparationSettings.SkinId=id;ProjectChanged?.Invoke(this,EventArgs.Empty);}_status.Text=$"Created {target} at {(int)_jpegQuality.Value}% quality; PNG master preserved. Verify the Skin ID and mappings in the official workflow.";new TexturePreviewWindow(target){Owner=this}.Show();
      }
      catch(Exception ex){_status.Text="Skin conversion failed: "+ex.Message;}
    }
    private void CopyToEditor(object sender,RoutedEventArgs e)
    {
        if(string.IsNullOrWhiteSpace(_editorPath.Text)){MessageBox.Show(this,"LFS Editor integration is optional. Configure its folder first if you want to copy the preparation files into its data folder.","Optional LFS Editor integration");return;}if(_lastExported.Count==0){MessageBox.Show(this,"Prepare geometry first.","Copy preparation files");return;}var folder=Path.Combine(_editorPath.Text,"data","obj");if(!Directory.Exists(folder)){MessageBox.Show(this,"Editor data\\obj folder was not found.","Copy preparation files");return;}
        var packageRoot=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(_lastExported[0])!,"..",".."));var sourceFiles=new[]{"GEOMETRY","MATERIALS","TEXTURES"}.SelectMany(name=>Directory.Exists(Path.Combine(packageRoot,name))?Directory.GetFiles(Path.Combine(packageRoot,name),"*",SearchOption.AllDirectories):[]).ToArray();if(MessageBox.Show(this,$"Copy {sourceFiles.Length} preparation file(s), preserving GEOMETRY/MATERIALS/TEXTURES paths, into {folder}?","Confirm copy",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        var copies=sourceFiles.Select(file=>(Source:file,Target:Path.Combine(folder,Path.GetRelativePath(packageRoot,file)))).ToArray();var conflicts=copies.Where(pair=>File.Exists(pair.Target)).ToArray();if(conflicts.Length>0&&MessageBox.Show(this,$"{conflicts.Length} destination file(s) exist. Authorize replacing them?","Confirm overwrite",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
        foreach(var (source,target) in copies){Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(source,target,conflicts.Length>0);} _status.Text=$"Copied {copies.Length} preparation file(s). Load the desired OBJ manually in the LFS Editor; materials and mappings still require manual setup.";
    }
    private void OpenEditor(object sender,RoutedEventArgs e){if(string.IsNullOrWhiteSpace(_editorPath.Text)){MessageBox.Show(this,"LFS Editor is optional. Configure its folder to use this action.","Optional LFS Editor integration");return;}var exe=Path.Combine(_editorPath.Text,"LFS_EDITOR.exe");if(!File.Exists(exe)){MessageBox.Show(this,"LFS_EDITOR.exe was not found in the selected folder.","Open LFS Editor");return;}Process.Start(new ProcessStartInfo(exe){UseShellExecute=true});}
    private void OpenOutput(object sender,RoutedEventArgs e){var path=Path.Combine(Path.GetFullPath(_outputPath.Text),"LFS_Preparation");Directory.CreateDirectory(path);Process.Start(new ProcessStartInfo(path){UseShellExecute=true});}
    private static string RoleFolder(LfsLodRole role)=>role switch{LfsLodRole.VisualLod1=>"LOD1",LfsLodRole.ShadowDistanceLod2=>"LOD2",_=>"LOD3"};
    private static string CompatibilityFor(string path)=>Path.GetExtension(path).Equals(".obj",StringComparison.OrdinalIgnoreCase)?"Documented intermediate format; official editor import not tested":Path.GetExtension(path).Equals(".jpg",StringComparison.OrdinalIgnoreCase)?"Documented skin image format; official editor import not tested":"Copied resource; format-specific compatibility not verified";
    private sealed record LodRoleOption(LfsLodRole Role,string Label);
    private sealed class MeshRow(string id,string name,LfsLodRole? role)
    {
        public string Id { get; }=id;public string Name { get; }=name;public bool Included { get; set; }=role is not null;public LfsLodRole Role { get; set; }=role??LfsLodRole.VisualLod1;
    }
}
