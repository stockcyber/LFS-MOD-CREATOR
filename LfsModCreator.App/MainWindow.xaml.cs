using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Input;
using System.Globalization;
using System.Windows.Threading;
using LfsModCreator.Core;
using LfsModCreator.Importers;
using Microsoft.Win32;

namespace LfsModCreator.App;

public partial class MainWindow : Window
{
    private readonly ObjImporter _importer = new();
    private readonly FbxImporter _fbxImporter = new();
    private CancellationTokenSource? _importCancellation;
    private SceneModel? _scene;
    private SceneMaterial? _selectedMaterial;
    private SceneObject? _selectedObject;
    private readonly Dictionary<TreeViewItem, SceneObject> _treeObjects = [];
    private readonly Dictionary<TreeViewItem, SceneNode> _treeNodes = [];
    private SceneOrganization.VisibilitySnapshot? _isolationSnapshot;
    private readonly Dictionary<ModelVisual3D, SceneObject> _visualObjects = [];
    private GeometryOptimizerWindow? _optimizerWindow;
    private LodGeneratorWindow? _lodGeneratorWindow;
    private LfsCompatibilityWindow? _lfsCompatibilityWindow;
    private sealed record MeshState(SceneObject Object,float[][] Positions,float[]?[] Uv,float[]?[] Normals,float[]?[] Tangents,float[]?[][] AdditionalUvs,int[] Indices)
    {
        public static MeshState Capture(SceneObject o)=>new(o,o.Positions.Select(p=>(float[])p.Clone()).ToArray(),o.TextureCoordinates.Select(v=>v is null?null:(float[])v.Clone()).ToArray(),o.Normals.Select(v=>v is null?null:(float[])v.Clone()).ToArray(),o.Tangents.Select(v=>v is null?null:(float[])v.Clone()).ToArray(),o.AdditionalUvChannels.Select(c=>c.Select(v=>v is null?null:(float[])v.Clone()).ToArray()).ToArray(),o.TriangleIndices.ToArray());
        public void Restore(){Object.Positions.Clear();Object.Positions.AddRange(Positions.Select(p=>(float[])p.Clone()));Object.TextureCoordinates.Clear();Object.TextureCoordinates.AddRange(Uv.Select(v=>v is null?null:(float[])v.Clone()));Object.Normals.Clear();Object.Normals.AddRange(Normals.Select(v=>v is null?null:(float[])v.Clone()));Object.Tangents.Clear();Object.Tangents.AddRange(Tangents.Select(v=>v is null?null:(float[])v.Clone()));while(Object.AdditionalUvChannels.Count<AdditionalUvs.Length)Object.AdditionalUvChannels.Add([]);while(Object.AdditionalUvChannels.Count>AdditionalUvs.Length)Object.AdditionalUvChannels.RemoveAt(Object.AdditionalUvChannels.Count-1);for(var i=0;i<AdditionalUvs.Length;i++){Object.AdditionalUvChannels[i].Clear();Object.AdditionalUvChannels[i].AddRange(AdditionalUvs[i].Select(v=>v is null?null:(float[])v.Clone()));}Object.TriangleIndices.Clear();Object.TriangleIndices.AddRange(Indices);}
    }
    private sealed record MaterialSnapshot(SceneMaterial Material,string Name,string? DiffuseTexture,string? ResolvedTexturePath,string? NormalTexture,string? SpecularTexture,float[] Diffuse,float[] Ambient,float[] Specular,float Shininess,float Opacity,float ScaleU,float ScaleV,float OffsetU,float OffsetV,float Rotation)
    {
        public static MaterialSnapshot Capture(SceneMaterial m)=>new(m,m.Name,m.DiffuseTexture,m.ResolvedTexturePath,m.NormalTexture,m.SpecularTexture,[..m.DiffuseColor],[..m.AmbientColor],[..m.SpecularColor],m.Shininess,m.Opacity,m.UvScaleU,m.UvScaleV,m.UvOffsetU,m.UvOffsetV,m.UvRotationDegrees);
        public void Restore(){Material.Name=Name;Material.DiffuseTexture=DiffuseTexture;Material.ResolvedTexturePath=ResolvedTexturePath;Material.NormalTexture=NormalTexture;Material.SpecularTexture=SpecularTexture;Material.DiffuseColor=[..Diffuse];Material.AmbientColor=[..Ambient];Material.SpecularColor=[..Specular];Material.Shininess=Shininess;Material.Opacity=Opacity;Material.UvScaleU=ScaleU;Material.UvScaleV=ScaleV;Material.UvOffsetU=OffsetU;Material.UvOffsetV=OffsetV;Material.UvRotationDegrees=Rotation;}
    }
    private sealed record ObjectSnapshot(SceneObject Object, string Name, bool IsVisible, float[] Position, float[] Rotation, float[] Scale, float[]? Pivot, float[][]? Geometry, float[]?[]? Normals)
    {
        public static ObjectSnapshot Capture(SceneObject obj, bool geometry = false) => new(obj,obj.Name,obj.IsVisible,[..obj.Position],[..obj.RotationDegrees],[..obj.Scale],obj.Pivot is null?null:[..obj.Pivot],geometry?obj.Positions.Select(p=>(float[])p.Clone()).ToArray():null,geometry?obj.Normals.Select(n=>n is null?null:(float[])n.Clone()).ToArray():null);
        public void Restore() { Object.Name=Name;Object.IsVisible=IsVisible;Object.Position=[..Position];Object.RotationDegrees=[..Rotation];Object.Scale=[..Scale];Object.Pivot=Pivot is null?null:[..Pivot];if(Geometry is not null){Object.Positions.Clear();Object.Positions.AddRange(Geometry.Select(p=>(float[])p.Clone()));Object.Normals.Clear();Object.Normals.AddRange(Normals!.Select(n=>n is null?null:(float[])n.Clone()));} }
    }
    private readonly UndoRedoHistory _history=new();
    private LfsProjectDocument? _project;
    private bool _dirty;
    private readonly ProjectBackupManager _backups=new();
    private readonly AutoBackupSettingsStore _backupSettingsStore=new();
    private readonly RecentProjectsStore _recentProjects=new();
    private readonly ApplicationSettingsStore _applicationSettingsStore=new();
    private ApplicationSettings _applicationSettings;
    private AutoBackupSettings _backupSettings;
    private bool _backupBusy;
    private Task? _backupTask;
    private bool _closePromptInProgress;
    private bool _shuttingDown;
    private readonly DispatcherTimer _backupTimer=new(){Interval=TimeSpan.FromMinutes(5)};
    private readonly SceneSelection _selection = new();
    private UvInspectorWindow? _uvInspector;
    private TextureManagerWindow? _textureManager;
    private MaterialLibraryWindow? _materialLibrary;
    private VehicleValidationWindow? _validationWindow;
    private GeometryAnalyzerWindow? _geometryAnalyzer;
    private Point3D _cameraTarget = new(0,0,0);
    private double _cameraYaw = 0, _cameraPitch = 12, _cameraDistance = 8;
    private Point _lastViewportPoint;
    private readonly OrthographicCamera _orthoCamera=new();
    private bool _isOrthographic;
    private double _sceneToViewportScale=1;
    private readonly Dictionary<int,Vector> _gizmoDirections=[];
    private readonly Dictionary<int,Vector3D> _gizmoWorldAxes=[];
    private Point _gizmoCenter;
    private int? _gizmoDragAxis;
    private Point _gizmoDragStart;
    private ObjectSnapshot[] _gizmoBefore=[];

    public MainWindow(LfsProjectDocument? initialProject=null) { InitializeComponent();_backupSettings=_backupSettingsStore.Load();_applicationSettings=_applicationSettingsStore.Load();ConsoleText.Visibility=_applicationSettings.ShowConsole?Visibility.Visible:Visibility.Collapsed;_backupTimer.Interval=TimeSpan.FromMinutes(_backupSettings.IntervalMinutes);_history.Changed+=(_,_)=>{if(_project is not null){_dirty=true;UpdateTitle();_lfsCompatibilityWindow?.MarkOutdated();}};_backupTimer.Tick+=async(_,_)=>await RunAutoBackupAsync();if(_backupSettings.Enabled)_backupTimer.Start();Loaded+=(_,_)=>FitToWorkArea();if(initialProject is not null)Loaded+=(_,_)=>SetProject(initialProject,false); }
    private void FitToWorkArea(){var area=SystemParameters.WorkArea;MinWidth=Math.Min(MinWidth,area.Width);MinHeight=Math.Min(MinHeight,area.Height);Width=Math.Max(MinWidth,Math.Min(Width,area.Width));Height=Math.Max(MinHeight,Math.Min(Height,area.Height));Left=area.Left+(area.Width-Width)/2;Top=area.Top+(area.Height-Height)/2;}
    private async Task RunAutoBackupAsync(){if(!_backupSettings.Enabled||_project is null||_backupBusy||_shuttingDown)return;_backupBusy=true;var project=_project;var settings=_backupSettings.Clone();try{_backupTask=Task.Run(()=>{_backups.SaveRecovery(project);if(!string.IsNullOrWhiteSpace(project.ProjectPath))_backups.CreateBackup(project,settings.MaximumBackupFiles);});await _backupTask;AppLog.Write("INFO","Automatic backup",$"Completed for {project.Name}");}catch(Exception ex){AppLog.Write("ERROR","Automatic backup","Automatic backup failed.",ex);if(!_shuttingDown)ConsoleText.Text="WARN  Auto backup failed: "+ex.Message;}finally{_backupBusy=false;_backupTask=null;}}
    private void CancelImport_Click(object sender, RoutedEventArgs e) => _importCancellation?.Cancel();

    private void ExportModel_Click(object sender,RoutedEventArgs e)
    {
        if(_scene is null){MessageBox.Show(this,"No model is loaded. Import an OBJ or FBX model before exporting.","Export model",MessageBoxButton.OK,MessageBoxImage.Information);return;}
        var projectDirectory=_project?.ProjectPath is {Length:>0} path?Path.GetDirectoryName(path):null;
        var dialog=new ObjExportWindow(_scene,_selection.Items,projectDirectory){Owner=this};
        dialog.ShowDialog();
    }

    private void PreparationForLfs_Click(object sender,RoutedEventArgs e)
    {
        new PreparationWorkflowWindow(OpenLfsPreparation) { Owner=this }.ShowDialog();
    }

    private void LfsPreparation_Click(object sender,RoutedEventArgs e)
    {
        OpenLfsPreparation();
    }

    private void LfsCompatibility_Click(object sender,RoutedEventArgs e)=>OpenLfsCompatibility();
    private void LfsArchiveVerification_Click(object sender,RoutedEventArgs e)=>new LfsArchiveVerificationWindow(_applicationSettings,_applicationSettingsStore){Owner=this}.ShowDialog();
    private void OpenLfsCompatibility()
    {
        if(_project is null){MessageBox.Show(this,"Open or create a project first.","LFS Compatibility",MessageBoxButton.OK,MessageBoxImage.Information);return;}
        if(_lfsCompatibilityWindow is { IsVisible:true } existing){existing.Activate();return;}
        _lfsCompatibilityWindow=new LfsCompatibilityWindow(_project,id=>{var obj=_scene?.Objects.FirstOrDefault(o=>o.Id==id);if(obj is null)return false;SelectObject(obj);return true;},tool=>{if(tool is not null)OpenValidationTool(tool);}){Owner=this};_lfsCompatibilityWindow.SettingsChanged+=(_,_)=>{_dirty=true;UpdateTitle();};_lfsCompatibilityWindow.Show();
    }

    private void OpenLfsPreparation()
    {
        if(_scene is null||_scene.Objects.Count==0){MessageBox.Show(this,UiLocalization.Text("Import a model first."),UiLocalization.Text("Prepare vehicle for LFS"),MessageBoxButton.OK,MessageBoxImage.Information);return;}
        var window=new LfsPreparationWindow(_scene,_project,_applicationSettings,_applicationSettingsStore){Owner=this};
        window.ProjectChanged+=(_,_)=>{if(_project is not null){_dirty=true;UpdateTitle();_lfsCompatibilityWindow?.MarkOutdated();}};
        window.ShowDialog();
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        if(!await ConfirmDiscardOrSaveAsync())return;
        var dialog = new OpenFileDialog { Title = "Import vehicle model", Filter = "3D models (*.obj;*.fbx)|*.obj;*.fbx|Wavefront OBJ (*.obj)|*.obj|Autodesk FBX (*.fbx)|*.fbx|All files (*.*)|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        _importCancellation?.Cancel(); _importCancellation?.Dispose(); _importCancellation = new CancellationTokenSource();
        try
        {
            StatusText.Text = "Importing model…";
            ConsoleText.Text = "INFO  Reading OBJ, MTL and referenced textures";
            SceneModel scene;
            if (Path.GetExtension(dialog.FileName).Equals(".fbx", StringComparison.OrdinalIgnoreCase))
            {
                var optionsWindow = new FbxImportOptionsWindow { Owner = this };
                if (optionsWindow.ShowDialog() != true) return;
                var progress = new Progress<ImportProgress>(p => StatusText.Text = $"{p.Stage}: {p.Completed}/{p.Total}");
                scene = await _fbxImporter.ImportAsync(dialog.FileName, optionsWindow.Options, progress, _importCancellation.Token);
            }
            else scene = await _importer.ImportAsync(dialog.FileName, _importCancellation.Token);
            var importedProject=ProjectStore.Create(Path.GetFileNameWithoutExtension(scene.SourcePath));importedProject.Scene=scene;importedProject.ValidationSettings.Units=_applicationSettings.DefaultUnits;SetProject(importedProject,true);_dirty=true;UpdateTitle();OpenLfsCompatibility();
            Frame_Click(this, new RoutedEventArgs());
            SceneInfo.Text = $"{Path.GetFileName(scene.SourcePath)}\nObjects: {scene.Objects.Count}\nVertices: {scene.VertexCount:N0}\nTriangles: {scene.TriangleCount:N0}";
            StatusText.Text = $"Imported {scene.Objects.Count} objects";
            ConsoleText.Text = $"INFO  Import complete · {scene.TriangleCount:N0} triangles · {scene.Materials.Values.Count(m => m.ResolvedTexturePath is not null)} textures resolved";
            AppLog.Write("INFO","Model import",$"Imported {Path.GetFileName(scene.SourcePath)} · {scene.Objects.Count} objects · {scene.TriangleCount} triangles");
        }
        catch (OperationCanceledException) { if(_shuttingDown)AppLog.Write("INFO","Shutdown / model import","Import cancellation completed during application shutdown.");else{StatusText.Text = "Import cancelled"; ConsoleText.Text = "INFO  Import cancelled; current scene was kept";} }
        catch (Exception ex) { AppLog.Write("ERROR",_shuttingDown?"Shutdown / model import":"Model import",ex.Message,ex);if(!_shuttingDown){StatusText.Text = "Import failed"; ConsoleText.Text = "ERROR  " + ex.Message; MessageBox.Show(this, ex.Message, "Import failed", MessageBoxButton.OK, MessageBoxImage.Error);} }
        finally { _importCancellation?.Dispose(); _importCancellation = null; }
    }

    private void PopulateScene(SceneModel scene)
    {
        SceneTree.Items.Clear(); _treeObjects.Clear();_treeNodes.Clear();var state=SceneOrganization.Evaluate(scene);
        var root = new TreeViewItem { Header = Path.GetFileNameWithoutExtension(scene.SourcePath), IsExpanded = true,ContextMenu=BuildRootContextMenu() };
        if (scene.RootNodes.Count > 0)
        {
            void AddNode(TreeViewItem parent, SceneNode node)
            {
                var nodeItem = new TreeViewItem { Header = NodeLabel(node,state), IsExpanded = true }; parent.Items.Add(nodeItem);if(node.IsGroup)_treeNodes[nodeItem]=node;if(node.IsGroup)nodeItem.ContextMenu=BuildGroupContextMenu(node);
                foreach (var obj in node.Objects) { var item = new TreeViewItem { Header = ObjectLabel(obj,state), IsExpanded = true,ContextMenu=BuildObjectContextMenu(obj,state) }; nodeItem.Items.Add(item); _treeObjects[item] = obj; }
                foreach (var child in node.Children) AddNode(nodeItem, child);
            }
            var attached=scene.RootNodes.SelectMany(Flatten).SelectMany(n=>n.Objects).ToHashSet();var loose=scene.Objects.Where(o=>!attached.Contains(o)).ToArray();
            if(loose.Length>0){var lodGroup=new TreeViewItem{Header="Generated LODs",IsExpanded=true};foreach(var obj in loose){var item=new TreeViewItem{Header=ObjectLabel(obj,state),IsExpanded=true,ContextMenu=BuildObjectContextMenu(obj,state)};lodGroup.Items.Add(item);_treeObjects[item]=obj;}root.Items.Add(lodGroup);}
            static IEnumerable<SceneNode> Flatten(SceneNode node){yield return node;foreach(var child in node.Children)foreach(var nested in Flatten(child))yield return nested;}
        }
        else foreach (var obj in scene.Objects) { var item = new TreeViewItem { Header = ObjectLabel(obj,state), IsExpanded = true,ContextMenu=BuildObjectContextMenu(obj,state) }; root.Items.Add(item); _treeObjects[item] = obj; }
        SceneTree.Items.Add(root);
    }

    private ContextMenu BuildRootContextMenu(){var menu=new ContextMenu();menu.Items.Add(Menu("Create Group",()=>CreateGroup(null)));menu.Items.Add(Menu("Create Collection",CreateCollection));menu.Items.Add(Menu("Manage Collections…",ManageCollections));menu.Items.Add(new Separator());menu.Items.Add(Menu("Invert Selection",()=>InvertSelection_Click(this,new RoutedEventArgs())));menu.Items.Add(Menu("Select Visible",()=>SelectVisible_Click(this,new RoutedEventArgs())));menu.Items.Add(Menu("Select Unlocked",()=>SelectUnlocked_Click(this,new RoutedEventArgs())));menu.Items.Add(Menu("Show All",()=>ShowAll_Click(this,new RoutedEventArgs())));menu.Items.Add(Menu("Hide Others",()=>HideOthers_Click(this,new RoutedEventArgs())));menu.Items.Add(Menu("Isolate Selected",()=>IsolateSelected_Click(this,new RoutedEventArgs())));menu.Items.Add(Menu("Restore Isolation",()=>RestoreIsolation_Click(this,new RoutedEventArgs())));menu.Items.Add(new Separator());menu.Items.Add(Menu("Expand All",()=>SetAllExpanded(true)));menu.Items.Add(Menu("Collapse All",()=>SetAllExpanded(false)));return menu;}
    private ContextMenu BuildGroupContextMenu(SceneNode group){var menu=new ContextMenu();menu.Items.Add(Menu("Create Nested Group",()=>CreateGroup(group)));menu.Items.Add(Menu("Rename Group…",()=>RenameGroup(group)));menu.Items.Add(Menu("Delete Group",()=>DeleteGroup(group)));menu.Items.Add(new Separator());menu.Items.Add(Menu("Add Selected Objects",()=>MoveSelectionToGroup(group)));var nest=new MenuItem{Header="Nest Group Under"};nest.SubmenuOpened+=(_,_)=>{nest.Items.Clear();var descendants=SceneOrganization.Flatten([group]).ToHashSet();foreach(var target in SceneOrganization.Flatten(_scene!.RootNodes).Where(n=>n.IsGroup&&!descendants.Contains(n)))nest.Items.Add(Menu(target.Name,()=>SceneOrganization.MoveGroup(_scene,_history,group,target,RefreshAfterHistory)));};menu.Items.Add(nest);menu.Items.Add(Menu("Move Group to Root",()=>SceneOrganization.MoveGroup(_scene!,_history,group,null,RefreshAfterHistory)));menu.Items.Add(Menu("Select Group Objects",()=>SelectGroup(group)));menu.Items.Add(Menu(group.IsLocked?"Unlock Group":"Lock Group",()=>SceneOrganization.SetGroupLocked(_scene!,_history,group,!group.IsLocked,RefreshAfterHistory)));menu.Items.Add(Menu(group.IsVisible?"Hide Group":"Show Group",()=>SceneOrganization.SetGroupVisibility(_scene!,_history,group,!group.IsVisible,RefreshAfterHistory)));menu.Items.Add(Menu("Expand Group",()=>SetExpanded(group,true)));menu.Items.Add(Menu("Collapse Group",()=>SetExpanded(group,false)));return menu;}
    private ContextMenu BuildObjectContextMenu(SceneObject obj,SceneOrganization.SceneStateFlags state)
    {
        var menu=new ContextMenu();menu.Opened+=(_,_)=>SelectForContext(obj);menu.Items.Add(Menu("Rename",()=>RenameObject(obj)));menu.Items.Add(Menu("Duplicate",()=>Duplicate_Click(this,new RoutedEventArgs())));menu.Items.Add(Menu("Delete",()=>Delete_Click(this,new RoutedEventArgs())));var objectVisible=state.ObjectVisible.GetValueOrDefault(obj);menu.Items.Add(Menu(objectVisible?"Hide":"Show",()=>SetVisibility([obj],!SceneOrganization.IsVisible(_scene!,obj))));
        if(state.LockingGroup.TryGetValue(obj,out var lockedParent)&&lockedParent is not null)menu.Items.Add(Menu("Unlock Group: "+lockedParent.Name,()=>SceneOrganization.SetGroupLocked(_scene!,_history,lockedParent,false,RefreshAfterHistory)));else menu.Items.Add(Menu(obj.IsLocked?"Unlock Object":"Lock Object",()=>SceneOrganization.SetLocked(_scene!,_history,[obj],!obj.IsLocked,RefreshAfterHistory)));
        menu.Items.Add(new Separator());menu.Items.Add(Menu("Create Group from Selection",CreateGroupFromSelection));var move=new MenuItem{Header="Move Selection to Group"};move.SubmenuOpened+=(_,_)=>{move.Items.Clear();foreach(var group in SceneOrganization.Flatten(_scene!.RootNodes).Where(n=>n.IsGroup))move.Items.Add(Menu(group.Name,()=>MoveSelectionToGroup(group)));};menu.Items.Add(move);menu.Items.Add(Menu("Remove from Group",()=>SceneOrganization.RemoveObjectsFromGroup(_scene!,_history,CurrentSelection(obj),RefreshAfterHistory)));
        var add=new MenuItem{Header="Add to Collection"};add.SubmenuOpened+=(_,_)=>{add.Items.Clear();foreach(var collection in _scene!.Collections)add.Items.Add(Menu(collection.Name,()=>SceneOrganization.AddToCollection(_scene,_history,collection,CurrentSelection(obj),RefreshAfterHistory)));};menu.Items.Add(add);menu.Items.Add(Menu("Manage Collections…",ManageCollections));menu.Items.Add(Menu("Select Children",()=>SelectChildren(obj)));menu.Items.Add(Menu("Select Parent",()=>SelectParent(obj)));return menu;
    }
    private static MenuItem Menu(string label,Action action){var item=new MenuItem{Header=label};item.Click+=(_,_)=>action();return item;}
    private static string NodeLabel(SceneNode n,SceneOrganization.SceneStateFlags state)=>$"{(n.IsGroup?"▣ ":"▸ ")}{n.Name}{(state.NodeLocked.GetValueOrDefault(n)?"  🔒":"")}{(state.NodeVisible.GetValueOrDefault(n)?"":"  (hidden)")}";
    private static string ObjectLabel(SceneObject obj,SceneOrganization.SceneStateFlags state)=>$"Mesh · {(state.ObjectLocked.GetValueOrDefault(obj)?"🔒 ":"")}{obj.Name}{(state.ObjectVisible.GetValueOrDefault(obj)?"":"  (hidden)")}";
    private IReadOnlyList<SceneObject> CurrentSelection(SceneObject fallback)=>_selection.Items.Count>0?_selection.Items.ToArray():[fallback];
    private void SelectForContext(SceneObject obj){if(!_selection.Contains(obj)){_selection.Select(obj);_selectedObject=obj;DisplaySelectedObject(obj);}}
    private void CreateGroup(SceneNode? parent){if(_scene is null)return;var name=PromptName("Create Group","Group name:");if(name is null)return;SceneOrganization.CreateGroup(_scene,_history,name,parent,RefreshAfterHistory);}
    private void CreateGroupFromSelection(){if(_scene is null||_selectedObject is null)return;var selected=CurrentSelection(_selectedObject);var name=PromptName("Create Group","Group name:");if(name is not null)SceneOrganization.CreateGroupWithObjects(_scene,_history,name,selected,null,RefreshAfterHistory);}
    private void RenameGroup(SceneNode group){var name=PromptName("Rename Group","Group name:",group.Name);if(name is not null)SceneOrganization.RenameGroup(_scene!,_history,group,name,RefreshAfterHistory);}
    private void RenameObject(SceneObject obj){SelectForContext(obj);var name=PromptName("Rename Object","Object name:",obj.Name);if(string.IsNullOrWhiteSpace(name)||name==obj.Name)return;var before=CaptureObjects([obj]);obj.Name=name;RecordObjectChange(before,CaptureObjects([obj]));RefreshAfterHistory();}
    private void DeleteGroup(SceneNode group){if(group.IsLocked&&MessageBox.Show(this,"This group is locked. Delete it anyway?","Delete Group",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;if(MessageBox.Show(this,$"Delete group '{group.Name}'? Its objects and child groups will be moved to the parent.","Delete Group",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)SceneOrganization.DeleteGroup(_scene!,_history,group,RefreshAfterHistory);}
    private void MoveSelectionToGroup(SceneNode group){if(_scene is null)return;var selected=_selection.Items.ToArray();if(selected.Length>0)SceneOrganization.MoveObjectsToGroup(_scene,_history,selected,group,RefreshAfterHistory);}
    private void SelectGroup(SceneNode group){var members=SceneOrganization.Flatten([group]).SelectMany(n=>n.Objects).Distinct().ToArray();SetSelection(members);}
    private void CreateCollection(){if(_scene is null)return;var name=PromptName("Create Collection","Collection name:");if(name is null)return;if(_selection.Items.Count>0)SceneOrganization.CreateCollectionWithObjects(_scene,_history,name,_selection.Items,RefreshAfterHistory);else SceneOrganization.CreateCollection(_scene,_history,name,RefreshAfterHistory);}
    private void ManageCollections(){if(_scene is null)return;var window=new SceneCollectionsWindow(_scene,_history,()=>_selection.Items.ToArray(),RefreshAfterHistory){Owner=this};window.SetSelectionCallback(c=>SetSelection(_scene.Objects.Where(o=>c.ObjectIds.Contains(o.Id))));window.ShowDialog();}
    private static string? PromptName(string title,string prompt,string initial=""){var dialog=new Window{Title=title,Width=340,Height=145,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=new SolidColorBrush(Color.FromRgb(32,35,40)),Foreground=Brushes.White};var panel=new StackPanel{Margin=new Thickness(12)};panel.Children.Add(new TextBlock{Text=prompt});var input=new TextBox{Text=initial,Margin=new Thickness(0,6,0,8)};panel.Children.Add(input);var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};var ok=new Button{Content="OK",Padding=new Thickness(12,4,12,4),IsDefault=true};var cancel=new Button{Content="Cancel",Padding=new Thickness(12,4,12,4),Margin=new Thickness(6,0,0,0),IsCancel=true};ok.Click+=(_,_)=>dialog.DialogResult=true;buttons.Children.Add(ok);buttons.Children.Add(cancel);panel.Children.Add(buttons);dialog.Content=panel;return dialog.ShowDialog()==true?input.Text.Trim():null;}
    private void SetSelection(IEnumerable<SceneObject> objects){_selection.SelectAll(objects.Where(o=>_scene?.Objects.Contains(o)==true));_selectedObject=_selection.Items.FirstOrDefault();if(_selectedObject is not null)DisplaySelectedObject(_selectedObject);else{ObjectInfo.Text=UiLocalization.Text("No object selected");UpdateTreeSelection();RenderScene(_scene!);}}
    private void SetVisibility(IEnumerable<SceneObject> objects,bool visible){if(_scene is not null)SceneOrganization.SetObjectVisibility(_scene,_history,objects,visible,RefreshAfterHistory);}
    private void SelectChildren(SceneObject obj){var node=SceneOrganization.FindNode(_scene!,obj.NodeId);if(node is null)return;var child=SceneOrganization.Flatten(node.Children).SelectMany(n=>n.Objects);SetSelection(child);}
    private void SelectParent(SceneObject obj){var node=SceneOrganization.FindNode(_scene!,obj.NodeId);if(node is null)return;var parent=SceneOrganization.ParentOf(_scene!,node);if(parent is not null)SetSelection(SceneOrganization.Flatten([parent]).SelectMany(n=>n.Objects));}
    private void SetExpanded(SceneNode node,bool expanded){var item=_treeNodes.FirstOrDefault(p=>ReferenceEquals(p.Value,node)).Key;if(item is not null)item.IsExpanded=expanded;}
    private static void ExpandRecursive(ItemsControl root,bool expanded){foreach(var item in root.Items.OfType<TreeViewItem>()){item.IsExpanded=expanded;ExpandRecursive(item,expanded);}}
    private void SetAllExpanded(bool expanded)=>ExpandRecursive(SceneTree,expanded);
    private void SelectVisible_Click(object sender,RoutedEventArgs e){if(_scene is not null)SetSelection(_scene.Objects.Where(o=>SceneOrganization.IsVisible(_scene,o)));}
    private void SelectUnlocked_Click(object sender,RoutedEventArgs e){if(_scene is not null)SetSelection(_scene.Objects.Where(o=>!SceneOrganization.IsLocked(_scene,o)));}
    private void ShowAll_Click(object sender,RoutedEventArgs e){if(_scene is not null)SceneOrganization.ShowAll(_scene,_history,RefreshAfterHistory);}
    private void HideOthers_Click(object sender,RoutedEventArgs e){if(_scene is not null&&_selection.Items.Count>0){_isolationSnapshot??=SceneOrganization.CaptureVisibility(_scene);SceneOrganization.HideOthers(_scene,_history,_selection.Items,RefreshAfterHistory);}}
    private void IsolateSelected_Click(object sender,RoutedEventArgs e)=>HideOthers_Click(sender,e);
    private void RestoreIsolation_Click(object sender,RoutedEventArgs e){if(_scene is not null&&_isolationSnapshot is{} state){SceneOrganization.RestoreVisibility(_scene,_history,state,RefreshAfterHistory);_isolationSnapshot=null;}}

    private void RenderScene(SceneModel scene)
    {
        var sceneState=SceneOrganization.Evaluate(scene);
        Viewport.Children.Clear();
        _visualObjects.Clear();
        var lights = new Model3DGroup(); lights.Children.Add(new AmbientLight(Color.FromRgb(125, 125, 125))); lights.Children.Add(new DirectionalLight(Colors.White, new Vector3D(-1, -2, -3)));
        Viewport.Children.Add(new ModelVisual3D { Content = lights });
        AddReferenceGrid();
        var transformed = scene.Objects.ToDictionary(o => o, SceneTransforms.GetTransformedPositions);
        var all = scene.Objects.Where(o => sceneState.ObjectVisible.GetValueOrDefault(o)).SelectMany(o => transformed[o]).ToArray();
        if (all.Length == 0) return;
        var min = new[] { all.Min(v => v[0]), all.Min(v => v[1]), all.Min(v => v[2]) };
        var max = new[] { all.Max(v => v[0]), all.Max(v => v[1]), all.Max(v => v[2]) };
        var center = new[] { (min[0]+max[0])/2, (min[1]+max[1])/2, (min[2]+max[2])/2 };
        var span = Math.Max(Math.Max(max[0]-min[0], max[1]-min[1]), max[2]-min[2]);
        var scale = span > 0 ? 4.0 / span : 1.0;
        _sceneToViewportScale=scale;
        foreach (var obj in scene.Objects)
        {
            if (!sceneState.ObjectVisible.GetValueOrDefault(obj)) continue;
            var mesh = new MeshGeometry3D();
            var objPoints = transformed[obj];
            for (var vertex = 0; vertex < objPoints.Length; vertex++)
            {
                var p = objPoints[vertex]; mesh.Positions.Add(new Point3D((p[0]-center[0])*scale, (p[1]-center[1])*scale, (p[2]-center[2])*scale));
                var uv = vertex < obj.TextureCoordinates.Count ? obj.TextureCoordinates[vertex] : null;
                var mat = obj.MaterialName is not null && scene.Materials.TryGetValue(obj.MaterialName, out var found) ? found : null;
                mesh.TextureCoordinates.Add(uv is null ? new Point(0, 0) : new Point(uv[0] * (mat?.UvScaleU ?? 1) + (mat?.UvOffsetU ?? 0), 1 - (uv[1] * (mat?.UvScaleV ?? 1) + (mat?.UvOffsetV ?? 0))));
                var n = vertex < obj.Normals.Count ? obj.Normals[vertex] : null;
                mesh.Normals.Add(n is null ? new Vector3D(0, 1, 0) : TransformNormal(n, obj));
            }
            foreach (var i in obj.TriangleIndices) mesh.TriangleIndices.Add(i);
            var hasCompleteUv = obj.TextureCoordinates.Count == obj.Positions.Count && obj.TextureCoordinates.All(uv => uv is not null);
            Material material = MakeMaterial(scene, obj.MaterialName, hasCompleteUv);
            if (_selection.Contains(obj))
            {
                var group = new MaterialGroup(); group.Children.Add(material); group.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(38, 40, 125, 255)))); material = group;
            }
            var visual = new ModelVisual3D { Content = new GeometryModel3D(mesh, material) { BackMaterial = material } };
            Viewport.Children.Add(visual); _visualObjects[visual] = obj;
        }
        DrawGizmo();
    }

    private static float[][] TransformPositions(SceneObject obj) => SceneTransforms.GetTransformedPositions(obj);
    private static Vector3D TransformNormal(float[] normal, SceneObject obj)
    {
        var x=normal[0]/SafeScale(obj.Scale[0]); var y=normal[1]/SafeScale(obj.Scale[1]); var z=normal[2]/SafeScale(obj.Scale[2]);
        var rx=obj.RotationDegrees[0]*MathF.PI/180; var ry=obj.RotationDegrees[1]*MathF.PI/180; var rz=obj.RotationDegrees[2]*MathF.PI/180;
        var y1=y*MathF.Cos(rx)-z*MathF.Sin(rx); var z1=y*MathF.Sin(rx)+z*MathF.Cos(rx);
        var x2=x*MathF.Cos(ry)+z1*MathF.Sin(ry); var z2=-x*MathF.Sin(ry)+z1*MathF.Cos(ry);
        var v=new Vector3D(x2*MathF.Cos(rz)-y1*MathF.Sin(rz),x2*MathF.Sin(rz)+y1*MathF.Cos(rz),z2); if(v.LengthSquared>0)v.Normalize(); return v;
    }
    private static float SafeScale(float value) => Math.Abs(value) < 1e-8f ? 1e-8f : value;

    private void AddReferenceGrid()
    {
        var group=new Model3DGroup();var gridColor=Color.FromRgb(66,70,78);
        for(var i=-5;i<=5;i++){AddLine(group,new Point3D(i*0.5,-2.05,-2.5),new Point3D(i*0.5,-2.05,2.5),0.003,gridColor);AddLine(group,new Point3D(-2.5,-2.05,i*0.5),new Point3D(2.5,-2.05,i*0.5),0.003,gridColor);}
        AddLine(group,new Point3D(-2.5,0,0),new Point3D(2.5,0,0),0.012,Colors.IndianRed);
        AddLine(group,new Point3D(0,-2.2,0),new Point3D(0,2.2,0),0.012,Colors.LightGreen);
        AddLine(group,new Point3D(0,0,-2.5),new Point3D(0,0,2.5),0.012,Colors.CornflowerBlue);
        Viewport.Children.Add(new ModelVisual3D{Content=group});
    }
    private static void AddLine(Model3DGroup group,Point3D a,Point3D b,double width,Color color)
    {
        var direction=b-a;if(direction.LengthSquared<1e-12)return;direction.Normalize();var side=Vector3D.CrossProduct(direction,new Vector3D(0,1,0));if(side.LengthSquared<1e-8)side=Vector3D.CrossProduct(direction,new Vector3D(1,0,0));side.Normalize();side*=width/2;
        var mesh=new MeshGeometry3D();mesh.Positions.Add(a+side);mesh.Positions.Add(a-side);mesh.Positions.Add(b-side);mesh.Positions.Add(b+side);mesh.TriangleIndices.Add(0);mesh.TriangleIndices.Add(1);mesh.TriangleIndices.Add(2);mesh.TriangleIndices.Add(0);mesh.TriangleIndices.Add(2);mesh.TriangleIndices.Add(3);
        var mat=new DiffuseMaterial(new SolidColorBrush(color));group.Children.Add(new GeometryModel3D(mesh,mat){BackMaterial=mat});
    }

    private static Material MakeMaterial(SceneModel scene, string? name, bool hasCompleteUv)
    {
        if (name is not null && scene.Materials.TryGetValue(name, out var mat))
        {
            Brush diffuseBrush=new SolidColorBrush(Color.FromArgb(ToByte(mat.Opacity),ToByte(mat.DiffuseColor[0]),ToByte(mat.DiffuseColor[1]),ToByte(mat.DiffuseColor[2])));
            if (hasCompleteUv && mat.ResolvedTexturePath is { } path)
            {
                try { var image = new BitmapImage(); image.BeginInit(); image.UriSource = new Uri(path); image.CacheOption = BitmapCacheOption.OnLoad; image.EndInit(); image.Freeze(); diffuseBrush=new ImageBrush(image) { Stretch = Stretch.Fill, TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 1, 1), ViewportUnits = BrushMappingMode.Absolute, Opacity = mat.Opacity }; } catch { }
            }
            var group=new MaterialGroup();group.Children.Add(new DiffuseMaterial(diffuseBrush));
            if(mat.SpecularColor.Any(v=>v>0)&&mat.Shininess>0)group.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromRgb(ToByte(mat.SpecularColor[0]),ToByte(mat.SpecularColor[1]),ToByte(mat.SpecularColor[2]))),Math.Clamp(mat.Shininess,1,128)));
            return group;
        }
        return new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(155, 163, 174)));
    }
    private static byte ToByte(float value) => (byte)Math.Clamp((int)(value * 255), 0, 255);
    private void MaterialsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedMaterial = MaterialsList.SelectedItem as SceneMaterial;
        if (_selectedMaterial is not { } m) return;
        TexturePathBox.Text = m.ResolvedTexturePath ?? m.DiffuseTexture ?? "";
        NormalTextureBox.Text=m.NormalTexture??"";SpecularTextureBox.Text=m.SpecularTexture??"";UvRotation.Text=m.UvRotationDegrees.ToString(CultureInfo.InvariantCulture);
        ColorR.Text = m.DiffuseColor[0].ToString(CultureInfo.InvariantCulture); ColorG.Text = m.DiffuseColor[1].ToString(CultureInfo.InvariantCulture); ColorB.Text = m.DiffuseColor[2].ToString(CultureInfo.InvariantCulture);
        AmbientR.Text=m.AmbientColor[0].ToString(CultureInfo.InvariantCulture);AmbientG.Text=m.AmbientColor[1].ToString(CultureInfo.InvariantCulture);AmbientB.Text=m.AmbientColor[2].ToString(CultureInfo.InvariantCulture);
        SpecularR.Text=m.SpecularColor[0].ToString(CultureInfo.InvariantCulture);SpecularG.Text=m.SpecularColor[1].ToString(CultureInfo.InvariantCulture);SpecularB.Text=m.SpecularColor[2].ToString(CultureInfo.InvariantCulture);ShininessBox.Text=m.Shininess.ToString(CultureInfo.InvariantCulture);
        OpacityBox.Text = m.Opacity.ToString(CultureInfo.InvariantCulture); UvScaleU.Text = m.UvScaleU.ToString(CultureInfo.InvariantCulture); UvScaleV.Text = m.UvScaleV.ToString(CultureInfo.InvariantCulture); UvOffsetU.Text = m.UvOffsetU.ToString(CultureInfo.InvariantCulture); UvOffsetV.Text = m.UvOffsetV.ToString(CultureInfo.InvariantCulture);
    }
    private void BrowseTexture_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Image files|*.png;*.jpg;*.jpeg;*.bmp;*.tga;*.dds|All files|*.*" };
        if (dialog.ShowDialog(this) == true) TexturePathBox.Text = dialog.FileName;
    }
    private void ApplyMaterial_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedMaterial is not { } m || _scene is null) return;
        try
        {
            var before=MaterialSnapshot.Capture(m);
            m.DiffuseColor = [Read(ColorR.Text), Read(ColorG.Text), Read(ColorB.Text)]; m.Opacity = Math.Clamp(Read(OpacityBox.Text), 0, 1);
            m.AmbientColor=[Read(AmbientR.Text),Read(AmbientG.Text),Read(AmbientB.Text)];m.SpecularColor=[Read(SpecularR.Text),Read(SpecularG.Text),Read(SpecularB.Text)];m.Shininess=Math.Max(0,Read(ShininessBox.Text));
            m.UvScaleU = Read(UvScaleU.Text); m.UvScaleV = Read(UvScaleV.Text); m.UvOffsetU = Read(UvOffsetU.Text); m.UvOffsetV = Read(UvOffsetV.Text);
            m.UvRotationDegrees=Read(UvRotation.Text);m.NormalTexture=string.IsNullOrWhiteSpace(NormalTextureBox.Text)?null:NormalTextureBox.Text.Trim();m.SpecularTexture=string.IsNullOrWhiteSpace(SpecularTextureBox.Text)?null:SpecularTextureBox.Text.Trim();
            var texture = TexturePathBox.Text.Trim(); m.ResolvedTexturePath = File.Exists(texture) ? Path.GetFullPath(texture) : null; m.DiffuseTexture = texture;
            RecordMaterialChange([before],[MaterialSnapshot.Capture(m)]);
            RenderScene(_scene);if(_textureManager is not null)_= _textureManager.RefreshNow();ConsoleText.Text = $"INFO  Material '{m.Name}' applied";
        }
        catch (FormatException) { MessageBox.Show(this, "Enter valid numeric values. Use a period for decimals.", "Invalid material values", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
    private static float Read(string text) => float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
    private static float[] Center(float[][] points)=>points.Length==0?[0,0,0]:[(points.Min(p=>p[0])+points.Max(p=>p[0]))/2,(points.Min(p=>p[1])+points.Max(p=>p[1]))/2,(points.Min(p=>p[2])+points.Max(p=>p[2]))/2];
    private static float[] RotateVector(float[] p,float[] degrees)
    {
        var x=p[0];var y=p[1];var z=p[2];var rx=degrees[0]*MathF.PI/180;var ry=degrees[1]*MathF.PI/180;var rz=degrees[2]*MathF.PI/180;
        var y1=y*MathF.Cos(rx)-z*MathF.Sin(rx);var z1=y*MathF.Sin(rx)+z*MathF.Cos(rx);var x2=x*MathF.Cos(ry)+z1*MathF.Sin(ry);var z2=-x*MathF.Sin(ry)+z1*MathF.Cos(ry);
        return [x2*MathF.Cos(rz)-y1*MathF.Sin(rz),x2*MathF.Sin(rz)+y1*MathF.Cos(rz),z2];
    }
    private void SceneTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is not TreeViewItem item)return;if(_treeObjects.TryGetValue(item,out var obj)){if(!SceneOrganization.IsLocked(_scene!,obj))SelectObject(obj);return;}if(_treeNodes.TryGetValue(item,out var group))SelectGroup(group);
    }
    private void SelectObject(SceneObject obj)
    {
        _selection.Select(obj); DisplaySelectedObject(obj);
    }
    private void DisplaySelectedObject(SceneObject obj)
    {
        _selectedObject = obj; UpdateObjectProperties(obj);
        UpdateTreeSelection();
        RenderScene(_scene!); _uvInspector?.SelectObject(obj);
    }
    private void UpdateTreeSelection(){foreach(var pair in _treeObjects){var selected=_selection.Contains(pair.Value);pair.Key.FontWeight=selected?FontWeights.Bold:FontWeights.Normal;pair.Key.Foreground=selected?new SolidColorBrush(Color.FromRgb(95,170,255)):Brushes.White;}}
    private void UpdateObjectProperties(SceneObject obj)
    {
        RenameBox.Text = obj.Name;
        var bounds=obj.Positions.Count==0?"0 x 0 x 0":$"{obj.Positions.Max(p=>p[0])-obj.Positions.Min(p=>p[0]):0.###} x {obj.Positions.Max(p=>p[1])-obj.Positions.Min(p=>p[1]):0.###} x {obj.Positions.Max(p=>p[2])-obj.Positions.Min(p=>p[2]):0.###}";var collections=_scene?.Collections.Where(c=>c.ObjectIds.Contains(obj.Id)).Select(c=>c.Name).ToArray()??[];var group=SceneOrganization.FindNode(_scene!,obj.NodeId);var textures="(none)";if(obj.MaterialName is{} materialName&&_scene!.Materials.TryGetValue(materialName,out var material)){var paths=new[]{("Diffuse",material.DiffuseTexture),("Normal",material.NormalTexture),("Specular",material.SpecularTexture)}.Where(t=>!string.IsNullOrWhiteSpace(t.Item2)).Select(t=>$"{t.Item1}: {t.Item2}").ToArray();if(paths.Length>0)textures=string.Join("; ",paths);}
        string T(string value)=>UiLocalization.Text(value);ObjectInfo.Text=$"{T("Name")}: {obj.Name}\n{T("ID")}: {obj.Id}\n{T("Type")}: {T("Mesh")}\n{T("Vertices")}: {obj.Positions.Count:N0}\n{T("Triangles / faces")}: {obj.TriangleIndices.Count/3:N0}\n{T("Material")}: {obj.MaterialName??T("(none)")}\n{T("Textures")}: {textures}\n{T("Dimensions")}: {bounds}\n{T("Position")}: {string.Join(", ",obj.Position.Select(Fmt))}\n{T("Rotation")}: {string.Join(", ",obj.RotationDegrees.Select(Fmt))}\n{T("Scale")}: {string.Join(", ",obj.Scale.Select(Fmt))}\n{T("Visibility")}: {(SceneOrganization.IsVisible(_scene!,obj)?T("Visible"):T("Hidden"))}\n{T("Lock")}: {(SceneOrganization.IsLocked(_scene!,obj)?T("Locked"):T("Unlocked"))}\n{T("Group")}: {(group?.IsGroup==true?group.Name:T("(none)"))}\n{T("Collections")}: {(collections.Length==0?T("(none)"):string.Join(", ",collections))}\nUV: {(obj.TextureCoordinates.Any(u=>u is null)?T("missing / partial"):T("present"))}";
        PosX.Text = Fmt(obj.Position[0]); PosY.Text = Fmt(obj.Position[1]); PosZ.Text = Fmt(obj.Position[2]);
        RotX.Text = Fmt(obj.RotationDegrees[0]); RotY.Text = Fmt(obj.RotationDegrees[1]); RotZ.Text = Fmt(obj.RotationDegrees[2]);
        ScaleX.Text = Fmt(obj.Scale[0]); ScaleY.Text = Fmt(obj.Scale[1]); ScaleZ.Text = Fmt(obj.Scale[2]);
        var pivot=SceneTransforms.GetPivot(obj);PivotX.Text=Fmt(pivot[0]);PivotY.Text=Fmt(pivot[1]);PivotZ.Text=Fmt(pivot[2]);
    }
    private static string Fmt(float n) => n.ToString("0.###", CultureInfo.InvariantCulture);
    private SelectionPivotMode CurrentPivotMode()=>TransformPivotMode.SelectedIndex switch{1=>SelectionPivotMode.IndividualOrigins,2=>SelectionPivotMode.CustomCursor,_=>SelectionPivotMode.MedianPoint};
    private float[]? CurrentCustomPivot()=>_selectedObject is null?null:Center(TransformPositions(_selectedObject));
    private void Frame_Click(object sender, RoutedEventArgs e)
    {
        if (_scene is null) return;
        var points = _scene.Objects.Where(o => o.IsVisible).SelectMany(TransformPositions).ToArray(); FocusPoints(ToViewportSpace(points));
    }
    private void FrameSelected_Click(object sender, RoutedEventArgs e) { if (_selectedObject is { } obj) FocusPoints(ToViewportSpace(TransformPositions(obj))); }
    private float[][] ToViewportSpace(float[][] points)
    {
        if (_scene is null || points.Length==0) return points;
        var scenePoints=_scene.Objects.Where(o=>o.IsVisible).SelectMany(TransformPositions).ToArray(); if(scenePoints.Length==0)return points;
        var min=new[]{scenePoints.Min(p=>p[0]),scenePoints.Min(p=>p[1]),scenePoints.Min(p=>p[2])};
        var max=new[]{scenePoints.Max(p=>p[0]),scenePoints.Max(p=>p[1]),scenePoints.Max(p=>p[2])};
        var center=new[]{(min[0]+max[0])/2,(min[1]+max[1])/2,(min[2]+max[2])/2};
        var span=Math.Max(Math.Max(max[0]-min[0],max[1]-min[1]),max[2]-min[2]); var scale=span>0?4d/span:1d;
        return points.Select(p=>new[]{(float)((p[0]-center[0])*scale),(float)((p[1]-center[1])*scale),(float)((p[2]-center[2])*scale)}).ToArray();
    }
    private void FocusPoints(float[][] points)
    {
        if (points.Length == 0) return;
        var center = new Point3D(points.Average(p => p[0]), points.Average(p => p[1]), points.Average(p => p[2]));
        var span = Math.Max(points.Max(p => p[0])-points.Min(p => p[0]), Math.Max(points.Max(p => p[1])-points.Min(p => p[1]), points.Max(p => p[2])-points.Min(p => p[2])));
        _cameraTarget=center; _cameraDistance=Math.Max(span*1.8,2); UpdateCamera();
    }
    private void UpdateCamera()
    {
        var yaw=_cameraYaw*Math.PI/180; var pitch=_cameraPitch*Math.PI/180;
        var offset=new Vector3D(Math.Sin(yaw)*Math.Cos(pitch),Math.Sin(pitch),Math.Cos(yaw)*Math.Cos(pitch))*_cameraDistance;
        Camera.Position=_cameraTarget+offset; Camera.LookDirection=-offset; Camera.UpDirection=new Vector3D(0,1,0);
        _orthoCamera.Position=Camera.Position;_orthoCamera.LookDirection=Camera.LookDirection;_orthoCamera.UpDirection=Camera.UpDirection;_orthoCamera.Width=Math.Max(0.1,_cameraDistance*1.2);Viewport.Camera=_isOrthographic?_orthoCamera:Camera;
        DrawGizmo();
    }
    private bool ProjectPoint(Point3D point,out Point pixel)
    {
        pixel=new Point();var width=Viewport.ActualWidth;var height=Viewport.ActualHeight;if(width<1||height<1)return false;
        var forward=Camera.LookDirection;forward.Normalize();var right=Vector3D.CrossProduct(forward,Camera.UpDirection);right.Normalize();var up=Vector3D.CrossProduct(right,forward);up.Normalize();var relative=point-Camera.Position;var depth=Vector3D.DotProduct(relative,forward);if(depth<=0.001)return false;
        var x=Vector3D.DotProduct(relative,right);var y=Vector3D.DotProduct(relative,up);double nx,ny;
        if(_isOrthographic){nx=x/(_orthoCamera.Width/2);ny=y/(_orthoCamera.Width/(2*width/height));}
        else{var tangent=Math.Tan(Camera.FieldOfView*Math.PI/360);nx=x/(depth*tangent*width/height);ny=y/(depth*tangent);}
        pixel=new Point((nx+1)*width/2,(1-ny)*height/2);return double.IsFinite(pixel.X)&&double.IsFinite(pixel.Y);
    }
    private void DrawGizmo()
    {
        if(GizmoCanvas is null)return;GizmoCanvas.Children.Clear();_gizmoDirections.Clear();_gizmoWorldAxes.Clear();
        if(_selectedObject is not {IsVisible:true} obj||Viewport.ActualWidth<1||Viewport.ActualHeight<1)return;
        var center=Center(SceneTransforms.GetTransformedPositions(obj));var mapped=ToViewportSpace([center]);if(mapped.Length==0)return;var worldCenter=new Point3D(mapped[0][0],mapped[0][1],mapped[0][2]);if(!ProjectPoint(worldCenter,out _gizmoCenter))return;
        var local=GizmoSpace.SelectedIndex==1;var colors=new[]{Colors.OrangeRed,Colors.LimeGreen,Colors.CornflowerBlue};var labels=new[]{"X","Y","Z"};var endpoints=new Point[3];
        for(var axis=0;axis<3;axis++)
        {
            var basis=axis switch{0=>new float[]{1,0,0},1=>new float[]{0,1,0},_=>new float[]{0,0,1}};var direction=local?RotateVector(basis,obj.RotationDegrees):basis;
            _gizmoWorldAxes[axis]=new Vector3D(direction[0],direction[1],direction[2]);var end=worldCenter+_gizmoWorldAxes[axis]*0.9;
            if(!ProjectPoint(end,out endpoints[axis]))continue;var screen=endpoints[axis]-_gizmoCenter;if(screen.Length<1)continue;screen.Normalize();_gizmoDirections[axis]=screen;
            var line=new System.Windows.Shapes.Line{X1=_gizmoCenter.X,Y1=_gizmoCenter.Y,X2=endpoints[axis].X,Y2=endpoints[axis].Y,Stroke=new SolidColorBrush(colors[axis]),StrokeThickness=5,StrokeEndLineCap=PenLineCap.Triangle,Tag=axis,Cursor=Cursors.Hand};
            GizmoCanvas.Children.Add(line);var label=new TextBlock{Text=labels[axis],Foreground=new SolidColorBrush(colors[axis]),FontWeight=FontWeights.Bold,IsHitTestVisible=false};Canvas.SetLeft(label,endpoints[axis].X+3);Canvas.SetTop(label,endpoints[axis].Y+3);GizmoCanvas.Children.Add(label);
        }
    }
    private void GizmoOptions_Changed(object sender,SelectionChangedEventArgs e)=>DrawGizmo();
    private void Viewport_SizeChanged(object sender,SizeChangedEventArgs e)=>DrawGizmo();
    private void Gizmo_MouseDown(object sender,MouseButtonEventArgs e)
    {
        if(e.OriginalSource is not FrameworkElement element||element.Tag is not int axis||_selectedObject is null||_scene is null)return;
        var selected=_selection.Items.Where(o=>!SceneOrganization.IsLocked(_scene,o)).Where(o=>!ReferenceEquals(o,_selectedObject)).Prepend(_selectedObject).Where(o=>!SceneOrganization.IsLocked(_scene,o)).ToArray();if(selected.Length==0)return;_gizmoBefore=CaptureObjects(selected);_gizmoDragAxis=axis;_gizmoDragStart=e.GetPosition(GizmoCanvas);GizmoCanvas.CaptureMouse();e.Handled=true;
    }
    private void Gizmo_MouseMove(object sender,MouseEventArgs e)
    {
        if(_gizmoDragAxis is not int axis||_gizmoBefore.Length==0||_selectedObject is null||!_gizmoDirections.TryGetValue(axis,out var direction))return;
        var current=e.GetPosition(GizmoCanvas);var delta=current-_gizmoDragStart;var amount=Vector.Multiply(delta,direction);var mode=GizmoMode.SelectedIndex;var primary=_gizmoBefore[0].Object;
        RestoreObjects(_gizmoBefore);
        if(mode==0)
        {
            var worldPerPixel=_isOrthographic?_orthoCamera.Width/Math.Max(1,Viewport.ActualWidth):2*_cameraDistance*Math.Tan(Camera.FieldOfView*Math.PI/360)/Math.Max(1,Viewport.ActualHeight);var raw=amount*worldPerPixel/Math.Max(1e-9,_sceneToViewportScale);var axisVector=_gizmoWorldAxes[axis];
            var components=new[]{axisVector.X,axisVector.Y,axisVector.Z};foreach(var state in _gizmoBefore)for(var i=0;i<3;i++)state.Object.Position[i]+=(float)(components[i]*raw);
            StatusText.Text=$"Move {"XYZ"[axis]}  {raw:0.###}";
        }
        else if(mode==1)
        {
            var degrees=amount*0.5;var rotation=new float[3];rotation[axis]=(float)degrees;SceneTransforms.ApplySelection(_gizmoBefore.Select(s=>s.Object),[0,0,0],rotation,[1,1,1],CurrentPivotMode(),CurrentCustomPivot());StatusText.Text=$"Rotate {"XYZ"[axis]}  {degrees:0.0}°";
        }
        else
        {
            var factor=Math.Max(0.01,1+amount*0.01);var ratio=new[]{1f,1f,1f};ratio[axis]=(float)factor;SceneTransforms.ApplySelection(_gizmoBefore.Select(s=>s.Object),[0,0,0],[0,0,0],ratio,CurrentPivotMode(),CurrentCustomPivot());StatusText.Text=$"Scale {"XYZ"[axis]}  × {factor:0.###}";
        }
        UpdateObjectProperties(primary);RenderScene(_scene!);e.Handled=true;
    }
    private void Gizmo_MouseUp(object sender,MouseButtonEventArgs e)
    {
        if(_gizmoDragAxis is null)return;GizmoCanvas.ReleaseMouseCapture();var after=CaptureObjects(_gizmoBefore.Select(s=>s.Object));RecordObjectChange(_gizmoBefore,after);_gizmoDragAxis=null;_gizmoBefore=[];StatusText.Text="Transform committed";RenderScene(_scene!);e.Handled=true;
    }
    private void Viewport_MouseRightButtonDown(object sender,System.Windows.Input.MouseButtonEventArgs e) { _lastViewportPoint=e.GetPosition(Viewport); Viewport.CaptureMouse(); }
    private void Viewport_MouseRightButtonUp(object sender,System.Windows.Input.MouseButtonEventArgs e) { Viewport.ReleaseMouseCapture(); }
    private void Viewport_MouseMove(object sender,System.Windows.Input.MouseEventArgs e)
    {
        if(e.RightButton!=System.Windows.Input.MouseButtonState.Pressed)return;
        var p=e.GetPosition(Viewport);var dx=p.X-_lastViewportPoint.X;var dy=p.Y-_lastViewportPoint.Y;
        if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            var forward=Camera.LookDirection;forward.Normalize();var right=Vector3D.CrossProduct(forward,Camera.UpDirection);right.Normalize();var up=Camera.UpDirection;var worldPerPixel=_isOrthographic?_orthoCamera.Width/Math.Max(1,Viewport.ActualWidth):2*_cameraDistance*Math.Tan(Camera.FieldOfView*Math.PI/360)/Math.Max(1,Viewport.ActualHeight);
            _cameraTarget-=(right*dx-up*dy)*worldPerPixel;
        }
        else{_cameraYaw+=dx*0.45;_cameraPitch=Math.Clamp(_cameraPitch-dy*0.4,-89,89);}
        _lastViewportPoint=p;UpdateCamera();
    }
    private void Viewport_MouseWheel(object sender,System.Windows.Input.MouseWheelEventArgs e) { var factor=_applicationSettings.ViewportZoomFactor;_cameraDistance=Math.Clamp(_cameraDistance*(e.Delta>0?factor:1/factor),0.1,100000); UpdateCamera(); }
    private void FrontView_Click(object sender,RoutedEventArgs e){_cameraYaw=0;_cameraPitch=0;Frame_Click(sender,e);}
    private void BackView_Click(object sender,RoutedEventArgs e){_cameraYaw=180;_cameraPitch=0;Frame_Click(sender,e);}
    private void LeftView_Click(object sender,RoutedEventArgs e){_cameraYaw=-90;_cameraPitch=0;Frame_Click(sender,e);}
    private void RightView_Click(object sender,RoutedEventArgs e){_cameraYaw=90;_cameraPitch=0;Frame_Click(sender,e);}
    private void TopView_Click(object sender,RoutedEventArgs e){_cameraYaw=0;_cameraPitch=89;Frame_Click(sender,e);}
    private void BottomView_Click(object sender,RoutedEventArgs e){_cameraYaw=0;_cameraPitch=-89;Frame_Click(sender,e);}
    private void ToggleProjection_Click(object sender,RoutedEventArgs e){_isOrthographic=!_isOrthographic;UpdateCamera();}
    private void ResetCamera_Click(object sender,RoutedEventArgs e){_cameraYaw=0;_cameraPitch=12;_isOrthographic=false;Frame_Click(sender,e);}
    private static ObjectSnapshot[] CaptureObjects(IEnumerable<SceneObject> objects,bool geometry=false)=>objects.Distinct().Select(o=>ObjectSnapshot.Capture(o,geometry)).ToArray();
    private void RecordObjectChange(ObjectSnapshot[] before,ObjectSnapshot[] after)
    {
        _history.Record("Object edit",()=>{RestoreObjects(before);RefreshAfterHistory();},()=>{RestoreObjects(after);RefreshAfterHistory();});
    }
    private void RecordMaterialChange(MaterialSnapshot[] before,MaterialSnapshot[] after)
    {
        _history.Record("Material edit",()=>{foreach(var state in before)state.Restore();RefreshAfterHistory();},()=>{foreach(var state in after)state.Restore();RefreshAfterHistory();});
    }
    private void PerformMaterialEdit(Action edit)
    {
        if(_scene is null)return;var before=_scene.Materials.Values.Select(MaterialSnapshot.Capture).ToArray();edit();var after=_scene.Materials.Values.Select(MaterialSnapshot.Capture).ToArray();RecordMaterialChange(before,after);RenderScene(_scene);
    }
    private static void RestoreObjects(IEnumerable<ObjectSnapshot> states){foreach(var state in states)state.Restore();}
    private void RecordMembership(SceneObject[] before,SceneObject[] after)
    {
        void Set(SceneObject[] objects){_scene!.Objects.Clear();_scene.Objects.AddRange(objects);var retained=_selection.Items.Where(objects.Contains).ToArray();if(retained.Length==0&&objects.Length>0)retained=[objects[0]];_selection.SelectAll(retained);_selectedObject=_selection.Items.FirstOrDefault();RefreshAfterHistory();}
        _history.Record("Scene membership",()=>Set(before),()=>Set(after));
    }
    private void RefreshAfterHistory(){if(_scene is null)return;var materialName=_selectedMaterial?.Name;PopulateScene(_scene);RenderScene(_scene);MaterialsList.ItemsSource=_scene.Materials.Values.ToArray();if(materialName is not null&&_scene.Materials.TryGetValue(materialName,out var currentMaterial)){_selectedMaterial=currentMaterial;MaterialsList.SelectedItem=currentMaterial;}if(_selectedObject is not null&&_scene.Objects.Contains(_selectedObject))DisplaySelectedObject(_selectedObject);else ObjectInfo.Text=UiLocalization.Text("No object selected");if(_textureManager is not null)_=_textureManager.RefreshNow();}
    private void ApplyTransform_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedObject is not { } o) return;
        try
        {
            var selected=(_selection.Items.Count>0?_selection.Items.ToArray():[o]).Where(item=>!SceneOrganization.IsLocked(_scene!,item)).ToArray();if(selected.Length==0)return; var nextPosition=new[]{Read(PosX.Text),Read(PosY.Text),Read(PosZ.Text)}; var nextRotation=new[]{Read(RotX.Text),Read(RotY.Text),Read(RotZ.Text)}; var nextScale=new[]{Read(ScaleX.Text),Read(ScaleY.Text),Read(ScaleZ.Text)};
            var deltaP=Enumerable.Range(0,3).Select(i=>nextPosition[i]-o.Position[i]).ToArray(); var deltaR=Enumerable.Range(0,3).Select(i=>nextRotation[i]-o.RotationDegrees[i]).ToArray(); var ratio=Enumerable.Range(0,3).Select(i=>Math.Abs(o.Scale[i])<1e-7?1:nextScale[i]/o.Scale[i]).ToArray();
            var before=CaptureObjects(selected);SceneTransforms.ApplySelection(selected,deltaP,deltaR,ratio,CurrentPivotMode(),CurrentCustomPivot());
            RecordObjectChange(before,CaptureObjects(selected));UpdateObjectProperties(o);RenderScene(_scene!); ConsoleText.Text = $"INFO  Transform updated for {selected.Length} object(s)";
        }
        catch (FormatException) { MessageBox.Show(this, "Transform values must be numeric (use a period for decimals).", "Invalid transform", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
    private void ResetTransform_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedObject is not { } o||_scene is null)return;var selection=_selection.Items.Where(item=>!SceneOrganization.IsLocked(_scene,item)).ToArray();var before=CaptureObjects(selection);foreach(var item in selection){item.Position = [0,0,0]; item.RotationDegrees = [0,0,0]; item.Scale = [1,1,1];}if(selection.Length>0)RecordObjectChange(before,CaptureObjects(selection));DisplaySelectedObject(o);
    }
    private void PivotGeometry_Click(object sender,RoutedEventArgs e)
    {
        if(_scene is null||_selection.Items.Count==0)return;var items=_selection.Items.Where(o=>!SceneOrganization.IsLocked(_scene,o)).ToArray();var before=CaptureObjects(items);foreach(var obj in items)SceneTransforms.SetPivotPreservingGeometry(obj,obj.Positions.Count==0?[0,0,0]:[(obj.Positions.Min(p=>p[0])+obj.Positions.Max(p=>p[0]))/2,(obj.Positions.Min(p=>p[1])+obj.Positions.Max(p=>p[1]))/2,(obj.Positions.Min(p=>p[2])+obj.Positions.Max(p=>p[2]))/2]);if(items.Length>0)RecordObjectChange(before,CaptureObjects(items));if(_selectedObject is not null)DisplaySelectedObject(_selectedObject);
    }
    private void PivotWorld_Click(object sender,RoutedEventArgs e)
    {
        if(_scene is null||_selection.Items.Count==0)return;var items=_selection.Items.Where(o=>!SceneOrganization.IsLocked(_scene,o)).ToArray();var before=CaptureObjects(items);foreach(var obj in items)SceneTransforms.SetPivotPreservingGeometry(obj,[0,0,0]);if(items.Length>0)RecordObjectChange(before,CaptureObjects(items));if(_selectedObject is not null)DisplaySelectedObject(_selectedObject);
    }
    private void SetPivot_Click(object sender,RoutedEventArgs e)
    {
        if(_scene is null||_selection.Items.Count==0)return;try{var pivot=new[]{Read(PivotX.Text),Read(PivotY.Text),Read(PivotZ.Text)};var items=_selection.Items.Where(o=>!SceneOrganization.IsLocked(_scene,o)).ToArray();var before=CaptureObjects(items);foreach(var obj in items)SceneTransforms.SetPivotPreservingGeometry(obj,pivot);if(items.Length>0)RecordObjectChange(before,CaptureObjects(items));if(_selectedObject is not null)DisplaySelectedObject(_selectedObject);}catch(FormatException){MessageBox.Show(this,"Pivot coordinates must be numeric.","Invalid pivot",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
    private void BakeTransform_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedObject is not { } o||_scene is null||SceneOrganization.IsLocked(_scene,o)) return;var before=CaptureObjects([o],geometry:true);
        float[]? pivotBefore=o.Pivot is null?null:[..o.Pivot];
        var changed = TransformPositions(o); o.Positions.Clear(); o.Positions.AddRange(changed);
        for (var i=0;i<o.Normals.Count;i++) if (o.Normals[i] is { } n) { var v=TransformNormal(n,o); o.Normals[i]=[(float)v.X,(float)v.Y,(float)v.Z]; }
        if(pivotBefore is not null)for(var i=0;i<3;i++)pivotBefore[i]+=o.Position[i];o.Pivot=pivotBefore;
        o.Position=[0,0,0]; o.RotationDegrees=[0,0,0]; o.Scale=[1,1,1];RecordObjectChange(before,CaptureObjects([o],geometry:true));DisplaySelectedObject(o);
    }
    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        _history.Undo();
    }
    private void Redo_Click(object sender, RoutedEventArgs e)
    {
        _history.Redo();
    }
    private void Viewport_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var result = VisualTreeHelper.HitTest(Viewport, e.GetPosition(Viewport));
        if (result is RayMeshGeometry3DHitTestResult hit && hit.VisualHit is ModelVisual3D visual && _visualObjects.TryGetValue(visual, out var obj)&&!SceneOrganization.IsLocked(_scene!,obj))
        {
            if(Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) ToggleSelection(obj);
            else { var item = _treeObjects.FirstOrDefault(kv => ReferenceEquals(kv.Value,obj)).Key; if(item is not null)item.IsSelected=true; else SelectObject(obj); }
        }
    }
    private void SceneTree_PreviewMouseLeftButtonDown(object sender,MouseButtonEventArgs e)
    {
        if(!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))return;
        DependencyObject? node=e.OriginalSource as DependencyObject;
        while(node is not null && node is not TreeViewItem)node=VisualTreeHelper.GetParent(node);
        if(node is TreeViewItem item && _treeObjects.TryGetValue(item,out var obj)){ToggleSelection(obj);e.Handled=true;}
    }
    private void ToggleSelection(SceneObject obj)
    {
        var added=_selection.Toggle(obj);
        if(added) _selectedObject=obj;
        else if(ReferenceEquals(_selectedObject,obj)) _selectedObject=_selection.Items.FirstOrDefault();
        if(_selectedObject is not null)DisplaySelectedObject(_selectedObject);else{ObjectInfo.Text=UiLocalization.Text("No object selected");UpdateTreeSelection();if(_scene is not null)RenderScene(_scene);}
    }
    private void SelectAll_Click(object sender,RoutedEventArgs e)
    {
        if(_scene is null)return;_selection.SelectAll(_scene.Objects);_selectedObject=_selection.Items.FirstOrDefault();if(_selectedObject is not null)DisplaySelectedObject(_selectedObject);
    }
    private void InvertSelection_Click(object sender,RoutedEventArgs e){if(_scene is not null)SetSelection(_scene.Objects.Except(_selection.Items));}
    private void ExpandAll_Click(object sender,RoutedEventArgs e)=>SetAllExpanded(true);
    private void CollapseAll_Click(object sender,RoutedEventArgs e)=>SetAllExpanded(false);
    private void CreateGroupToolbar_Click(object sender,RoutedEventArgs e)=>CreateGroupFromSelection();
    private void ManageCollectionsToolbar_Click(object sender,RoutedEventArgs e)=>ManageCollections();
    private void ClearSelection_Click(object sender,RoutedEventArgs e)
    {
        _selection.Clear();_selectedObject=null;ObjectInfo.Text=UiLocalization.Text("No object selected");UpdateTreeSelection();if(_scene is not null)RenderScene(_scene);
    }
    private void SceneSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        var query = SceneSearch.Text.Trim(); foreach (var pair in _treeObjects) pair.Key.Visibility = pair.Value.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;
    }
    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedObject is not { } obj || string.IsNullOrWhiteSpace(RenameBox.Text)) return;
        var before=CaptureObjects([obj]);obj.Name = RenameBox.Text.Trim();RecordObjectChange(before,CaptureObjects([obj]));RefreshAfterHistory(); ConsoleText.Text = "INFO  Object renamed";
    }
    private void Duplicate_Click(object sender, RoutedEventArgs e)
    {
        if (_scene is null || _selectedObject is not { } obj) return;
        var before=_scene.Objects.ToHashSet();var sources=CurrentSelection(obj).Where(o=>!SceneOrganization.IsLocked(_scene,o)).ToArray();if(sources.Length==0)return;SceneOrganization.DuplicateObjects(_scene,_history,sources,RefreshAfterHistory);var copies=_scene.Objects.Where(o=>!before.Contains(o)).ToArray();if(copies.Length>0){_selection.SelectAll(copies);_selectedObject=copies[0];RefreshAfterHistory();ConsoleText.Text=$"INFO  Duplicated {copies.Length} object(s)";}
    }
    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_scene is null || _selectedObject is not { } obj) return;
        var removed=CurrentSelection(obj).ToArray();var locked=removed.Where(o=>SceneOrganization.IsLocked(_scene,o)).ToArray();if(locked.Length>0&&MessageBox.Show(this,$"{locked.Length} selected object(s) are locked. Delete them anyway?","Delete Locked Objects",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;_selection.Clear();_selectedObject=null;SceneOrganization.DeleteObjects(_scene,_history,removed,RefreshAfterHistory);ConsoleText.Text=$"INFO  Deleted {removed.Length} object(s)";
    }
    private void ToggleVisibility_Click(object sender, RoutedEventArgs e)
    {
        if (_scene is null||_selectedObject is not { } obj)return;var selected=CurrentSelection(obj);var hide=selected.Any(o=>SceneOrganization.IsVisible(_scene,o));SetVisibility(selected,!hide);
    }
    private void SelectTreeObject(SceneObject obj)
    {
        var item=_treeObjects.FirstOrDefault(kv=>ReferenceEquals(kv.Value,obj)).Key; if(item is not null) item.IsSelected=true;
    }
    private void OpenUvInspector_Click(object sender, RoutedEventArgs e)
    {
        if (_scene is null) { MessageBox.Show(this,"Import a model first.","UV Inspector"); return; }
        if(_uvInspector is null){_uvInspector=new UvInspectorWindow(_scene, SelectObject){Owner=this};_uvInspector.Closed+=(_,_)=>_uvInspector=null;}
        if(!_uvInspector.IsVisible)_uvInspector.Show();_uvInspector.Activate();
    }
    private void OpenTextureManager_Click(object sender,RoutedEventArgs e)
    {
        if(_scene is null){MessageBox.Show(this,"Import a model first.","Texture Manager");return;}
        if(_textureManager is null){_textureManager=new TextureManagerWindow(_scene,PerformMaterialEdit);_textureManager.Closed+=(_,_)=>_textureManager=null;}
        if(!_textureManager.IsVisible)_textureManager.Show();_textureManager.Activate();
    }
    private void OpenMaterialLibrary_Click(object sender,RoutedEventArgs e)
    {
        if(_scene is null)return;if(_materialLibrary is null){_materialLibrary=new MaterialLibraryWindow(_scene,_history,()=>_selection.Items.ToArray(),RefreshAfterHistory){Owner=this};_materialLibrary.Closed+=(_,_)=>_materialLibrary=null;}_materialLibrary.Show();_materialLibrary.Activate();
    }
    private void OpenVehicleValidation_Click(object sender,RoutedEventArgs e)
    {
        if(_project is null||_scene is null)return;if(_validationWindow is null){_validationWindow=new VehicleValidationWindow(_project,_project.ValidationSettings,id=>{var obj=_scene.Objects.FirstOrDefault(o=>o.Id==id);if(obj is not null)SelectObject(obj);},OpenValidationTool,ApplyGuidedFix,()=>{_dirty=true;UpdateTitle();}){Owner=this};_validationWindow.Closed+=(_,_)=>_validationWindow=null;}_validationWindow.Show();_validationWindow.Activate();
    }
    private void OpenValidationTool(string category){switch(category){case "Geometry":OpenGeometryAnalyzer_Click(this,new RoutedEventArgs());break;case "Normals":case "Transforms":OpenGeometryAnalyzer_Click(this,new RoutedEventArgs());break;case "UvMapping":case "UV Mapping":OpenUvInspector_Click(this,new RoutedEventArgs());break;case "Materials":OpenMaterialLibrary_Click(this,new RoutedEventArgs());break;case "Textures":case "ProjectAssets":OpenTextureManager_Click(this,new RoutedEventArgs());break;case "Lod":OpenLodGenerator_Click(this,new RoutedEventArgs());break;case "LFS Preparation":OpenLfsPreparation();break;default:MessageBox.Show(this,"Review the selected report item in the Scene Explorer.","Validation report");break;}}
    private void ApplyGuidedFix(ValidationIssue issue,string fix)
    {
        if(_project is null||_scene is null)return;var obj=issue.ObjectId is null?null:_scene.Objects.FirstOrDefault(o=>o.Id==issue.ObjectId);if(obj is not null)SelectObject(obj);
        if(fix is "optimizer" or "uv" or "textures"){if(fix=="optimizer")OpenGeometryOptimizer_Click(this,new RoutedEventArgs());else if(fix=="uv")OpenUvInspector_Click(this,new RoutedEventArgs());else OpenTextureManager_Click(this,new RoutedEventArgs());return;}
        if(fix=="texture"){OpenTextureManager_Click(this,new RoutedEventArgs());return;}
        if(fix=="material"){var material=issue.Path is{} name?_scene.Materials.GetValueOrDefault(name):null;if(material is null){OpenMaterialLibrary_Click(this,new RoutedEventArgs());return;}var newName=PromptName("Rename Material","New material name:",material.Name);if(string.IsNullOrWhiteSpace(newName)||newName==material.Name)return;try{MaterialLibrary.Rename(_scene,_history,material,newName,RefreshAfterHistory);_dirty=true;UpdateTitle();}catch(Exception ex){MessageBox.Show(this,ex.Message,"Rename material",MessageBoxButton.OK,MessageBoxImage.Warning);}return;}
        if(obj is null||fix is not ("normals" or "degenerate"))return;var label=fix=="normals"?"Recalculate vertex normals":"Remove degenerate faces";if(MessageBox.Show(this,$"Preview and apply: {label} for '{obj.Name}'? This is undoable and does not modify source files.","Guided Geometry Fix",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        var before=MeshState.Capture(obj);var replacement=fix=="normals"?MeshRepair.RecalculateNormals(obj):MeshRepair.RemoveDegenerateFaces(obj);CopyMesh(MeshState.Capture(replacement),obj);var after=MeshState.Capture(obj);_history.Record(label,()=>{before.Restore();RefreshAfterHistory();},()=>{after.Restore();RefreshAfterHistory();});RefreshAfterHistory();
    }
    private void OpenGeometryAnalyzer_Click(object sender,RoutedEventArgs e)
    {
        if(_scene is null){MessageBox.Show(this,"Import a model first.","Geometry Analyzer");return;}
        if(_geometryAnalyzer is null){_geometryAnalyzer=new GeometryAnalyzerWindow(_scene,SelectObject){Owner=this};_geometryAnalyzer.Closed+=(_,_)=>_geometryAnalyzer=null;}
        if(!_geometryAnalyzer.IsVisible)_geometryAnalyzer.Show();_geometryAnalyzer.Activate();
    }
    private void OpenGeometryOptimizer_Click(object sender,RoutedEventArgs e)
    {
        if(_scene is null){MessageBox.Show(this,"Import a model first.","Geometry Optimizer");return;}
        if(_optimizerWindow is null){_optimizerWindow=new GeometryOptimizerWindow(_scene,_selection.Items,ApplyOptimization,()=>{_dirty=true;UpdateTitle();}){Owner=this};_optimizerWindow.Closed+=(_,_)=>_optimizerWindow=null;}
        if(!_optimizerWindow.IsVisible)_optimizerWindow.Show();_optimizerWindow.Activate();
    }
    private void OpenLodGenerator_Click(object sender,RoutedEventArgs e)
    {
        if(_scene is null){MessageBox.Show(this,"Import a model first.","LOD Generator");return;}
        if(_lodGeneratorWindow is null){var sources=(_selection.Items.Count>0?_selection.Items.ToArray():_scene.Objects.Where(o=>!o.Name.StartsWith("LOD",StringComparison.OrdinalIgnoreCase)).ToArray()).Where(o=>!SceneOrganization.IsLocked(_scene,o)).ToArray();_lodGeneratorWindow=new LodGeneratorWindow(sources,AddLods,_project?.LodSettings??new(),settings=>{if(_project is not null){_project.LodSettings=settings;_dirty=true;UpdateTitle();}}){Owner=this};_lodGeneratorWindow.Closed+=(_,_)=>_lodGeneratorWindow=null;}
        if(!_lodGeneratorWindow.IsVisible)_lodGeneratorWindow.Show();_lodGeneratorWindow.Activate();
    }
    private void ApplyOptimization(IReadOnlyDictionary<SceneObject,SceneObject> optimized)
    {
        if(_scene is null)return;var before=optimized.Keys.Select(MeshState.Capture).ToArray();foreach(var (source,result) in optimized)CopyMesh(MeshState.Capture(result),source);var after=optimized.Keys.Select(MeshState.Capture).ToArray();
        _history.Record("Geometry optimization",()=>{foreach(var state in before)state.Restore();RefreshAfterHistory();},()=>{foreach(var state in after)state.Restore();RefreshAfterHistory();});RefreshAfterHistory();ConsoleText.Text=$"INFO  Geometry optimized · {_scene.TriangleCount:N0} triangles remain";
    }
    private static void CopyMesh(MeshState state,SceneObject target)=>(state with{Object=target}).Restore();
    private void AddLods(IReadOnlyList<SceneObject> lods)
    {
        if(_scene is null||lods.Count==0)return;var before=_scene.Objects.ToArray();_scene.Objects.AddRange(lods);_selection.SelectAll(lods);_selectedObject=lods[0];var after=_scene.Objects.ToArray();RecordMembership(before,after);RefreshAfterHistory();ConsoleText.Text=$"INFO  Added {lods.Count} hidden internal LOD meshes";
    }
    private void AutoOrientation_Click(object sender, RoutedEventArgs e)
    {
        if (_scene is null || _scene.Objects.Count == 0) return;
        var editable=_scene.Objects.Where(o=>!SceneOrganization.IsLocked(_scene,o)).ToArray();if(editable.Length==0)return;var orientationBefore=CaptureObjects(editable);
        var originals=editable.ToDictionary(o=>o,o=>(Position:(float[])o.Position.Clone(),Rotation:(float[])o.RotationDegrees.Clone(),Scale:(float[])o.Scale.Clone()));
        var dialog=new Window { Title="Auto Orientation · preview", Owner=this, Width=330, Height=210, WindowStartupLocation=WindowStartupLocation.CenterOwner, Background=new SolidColorBrush(Color.FromRgb(32,35,40)), Foreground=Brushes.White, ResizeMode=ResizeMode.NoResize };
        var axis=new ComboBox { ItemsSource=new[]{"X","Y","Z"}, SelectedIndex=0, Margin=new Thickness(0,4,0,8) };
        var angle=new ComboBox { ItemsSource=new[]{"90","180","-90"}, SelectedIndex=0, Margin=new Thickness(0,4,0,8) };
        var actions=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right };
        var preview=new Button { Content="Preview", Margin=new Thickness(3), Padding=new Thickness(8,4,8,4) };
        var confirm=new Button { Content="Confirm", Margin=new Thickness(3), Padding=new Thickness(8,4,8,4) };
        var cancel=new Button { Content="Cancel", Margin=new Thickness(3), Padding=new Thickness(8,4,8,4) };
        actions.Children.Add(preview); actions.Children.Add(confirm); actions.Children.Add(cancel);
        var content=new StackPanel { Margin=new Thickness(14) }; content.Children.Add(new TextBlock { Text="Preview rotation for the entire imported scene. Original geometry remains intact until you confirm." }); content.Children.Add(new TextBlock { Text="Rotation axis" }); content.Children.Add(axis); content.Children.Add(new TextBlock { Text="Angle" }); content.Children.Add(angle); content.Children.Add(actions); dialog.Content=content;
        void PreviewRotation() { foreach(var pair in originals) { pair.Key.Position=[..pair.Value.Position]; pair.Key.RotationDegrees=[..pair.Value.Rotation]; pair.Key.Scale=[..pair.Value.Scale]; }var rotation=new float[3];rotation[axis.SelectedIndex]=float.Parse((string)angle.SelectedItem!,CultureInfo.InvariantCulture);SceneTransforms.ApplySelection(originals.Keys,[0,0,0],rotation,[1,1,1],CurrentPivotMode(),CurrentCustomPivot());RenderScene(_scene); }
        preview.Click+=(_,_)=>PreviewRotation(); confirm.Click+=(_,_)=>{ PreviewRotation(); dialog.DialogResult=true; }; cancel.Click+=(_,_)=>dialog.DialogResult=false;
        var accepted=dialog.ShowDialog()==true;
        if(!accepted) foreach(var pair in originals) { pair.Key.Position=[..pair.Value.Position]; pair.Key.RotationDegrees=[..pair.Value.Rotation]; pair.Key.Scale=[..pair.Value.Scale]; }
        else RecordObjectChange(orientationBefore,CaptureObjects(editable));
        RenderScene(_scene); if(_selectedObject is not null) SelectObject(_selectedObject);
    }
    private async void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if(e.Key==Key.Escape&&_gizmoDragAxis is not null){RestoreObjects(_gizmoBefore);_gizmoDragAxis=null;_gizmoBefore=[];GizmoCanvas.ReleaseMouseCapture();RenderScene(_scene!);StatusText.Text="Transform cancelled";e.Handled=true;return;}
        if((Keyboard.Modifiers&ModifierKeys.Control)!=0&&e.Key==Key.S){await SaveProjectAsync((Keyboard.Modifiers&ModifierKeys.Shift)!=0);e.Handled=true;return;}
        if((Keyboard.Modifiers&ModifierKeys.Control)!=0&&e.Key==Key.O){OpenProject_Click(sender,new RoutedEventArgs());e.Handled=true;return;}
        if((Keyboard.Modifiers&ModifierKeys.Control)!=0&&e.Key==Key.N){NewProject_Click(sender,new RoutedEventArgs());e.Handled=true;return;}
        if(Keyboard.FocusedElement is TextBox) return;
        if(Keyboard.Modifiers==System.Windows.Input.ModifierKeys.Control && e.Key==System.Windows.Input.Key.Z) { Undo_Click(sender,e); e.Handled=true; }
        else if(Keyboard.Modifiers==System.Windows.Input.ModifierKeys.Control && e.Key==System.Windows.Input.Key.Y) { Redo_Click(sender,e); e.Handled=true; }
        else if(e.Key==System.Windows.Input.Key.G) PosX.Focus(); else if(e.Key==System.Windows.Input.Key.R) RotX.Focus(); else if(e.Key==System.Windows.Input.Key.S) ScaleX.Focus();
    }
    private void ShowHistory_Click(object sender,RoutedEventArgs e)
    {
        var recent=_history.RecentOperations;if(recent.Count==0){MessageBox.Show(this,"No recorded scene edits yet.","Recent Operations");return;}
        MessageBox.Show(this,string.Join(Environment.NewLine,recent.Reverse()),"Recent Operations");
    }
    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private void UpdateTitle()=>Title=$"LFS Mod Creator{(_project is null?"":$" — {_project.Name}{(_dirty?" *":"")}")}";
    private async Task<bool> ConfirmDiscardOrSaveAsync(){if(!_dirty)return true;var answer=MessageBox.Show(this,"Save changes to the current project?","Unsaved project",MessageBoxButton.YesNoCancel,MessageBoxImage.Warning);if(answer==MessageBoxResult.Cancel)return false;if(answer==MessageBoxResult.No)return true;return await SaveProjectAsync(false);}
    private async void NewProject_Click(object sender,RoutedEventArgs e){if(!await ConfirmDiscardOrSaveAsync())return;Directory.CreateDirectory(_applicationSettings.DefaultProjectDirectory);var dialog=new SaveFileDialog{Title="Create project",Filter="LFS Creator Project (*.lfsproject)|*.lfsproject",FileName="Untitled.lfsproject",InitialDirectory=_applicationSettings.DefaultProjectDirectory};if(dialog.ShowDialog(this)!=true)return;var project=ProjectStore.Create(Path.GetFileNameWithoutExtension(dialog.FileName),dialog.FileName);project.ValidationSettings.Units=_applicationSettings.DefaultUnits;try{await Task.Run(()=>ProjectStore.Save(dialog.FileName,project));SetProject(project,false);AppLog.Write("INFO","Create project",project.Name);}catch(Exception ex){AppLog.Write("ERROR","Create project",ex.Message,ex);MessageBox.Show(this,ex.Message,"Create project failed",MessageBoxButton.OK,MessageBoxImage.Error);}}
    private async void OpenProject_Click(object sender,RoutedEventArgs e){if(!await ConfirmDiscardOrSaveAsync())return;var dialog=new OpenFileDialog{Title="Open project",Filter="LFS Creator Project (*.lfsproject)|*.lfsproject",InitialDirectory=Directory.Exists(_applicationSettings.DefaultProjectDirectory)?_applicationSettings.DefaultProjectDirectory:null};if(dialog.ShowDialog(this)!=true)return;try{var result=await Task.Run(()=>ProjectStore.LoadWithBackupFallback(dialog.FileName));SetProject(result.Project,false);if(result.UsedBackup)MessageBox.Show(this,$"The primary project file was invalid; a validated backup has been opened. Save As is recommended.\n\n{result.PrimaryFailure}","Recovered from backup",MessageBoxButton.OK,MessageBoxImage.Warning);AppLog.Write("INFO","Open project",$"Opened {result.Project.Name}; backup used: {result.UsedBackup}");}catch(Exception ex){AppLog.Write("ERROR","Open project",ex.Message,ex);MessageBox.Show(this,ex.Message,"Open project failed",MessageBoxButton.OK,MessageBoxImage.Error);}}
    private async void SaveProject_Click(object sender,RoutedEventArgs e)=>await SaveProjectAsync(false);
    private async void SaveProjectAs_Click(object sender,RoutedEventArgs e)=>await SaveProjectAsync(true);
    private async Task<bool> SaveProjectAsync(bool saveAs)
    {
        if(_project is null){MessageBox.Show(this,"Create or open a project first.","Save project");return false;}var path=_project.ProjectPath;
        if(saveAs||string.IsNullOrWhiteSpace(path)){Directory.CreateDirectory(_applicationSettings.DefaultProjectDirectory);var dialog=new SaveFileDialog{Title="Save project",Filter="LFS Creator Project (*.lfsproject)|*.lfsproject",FileName=_project.Name+".lfsproject",InitialDirectory=Directory.Exists(_applicationSettings.DefaultProjectDirectory)?_applicationSettings.DefaultProjectDirectory:null};if(dialog.ShowDialog(this)!=true)return false;path=dialog.FileName;}
        try{if(_scene is not null)_project.Scene=_scene;_project.Name=Path.GetFileNameWithoutExtension(path);var target=path!;var project=_project;var settings=_backupSettings.Clone();IsEnabled=false;await Task.Run(()=>{if(settings.BackupBeforeSave&&File.Exists(target)&&string.Equals(target,project.ProjectPath,StringComparison.OrdinalIgnoreCase))_backups.CreateBackup(project,settings.MaximumBackupFiles);ProjectStore.Save(target,project);});_recentProjects.Record(target,project.Name);_dirty=false;UpdateTitle();_backups.ClearRecovery(project);if(project.RecoverySourcePath is{} recovery){_backups.DiscardRecovery(recovery);project.RecoverySourcePath=null;}ConsoleText.Text="INFO  Project saved";AppLog.Write("INFO","Save project",project.Name);return true;}catch(Exception ex){AppLog.Write("ERROR","Save project",ex.Message,ex);MessageBox.Show(this,ex.Message,"Save project failed",MessageBoxButton.OK,MessageBoxImage.Error);return false;}finally{IsEnabled=true;}
    }
    private void SetProject(LfsProjectDocument project,bool dirty){_lfsCompatibilityWindow?.Close();_lfsCompatibilityWindow=null;_uvInspector?.Close();_textureManager?.Close();_materialLibrary?.Close();_validationWindow?.Close();_geometryAnalyzer?.Close();_optimizerWindow?.Close();_lodGeneratorWindow?.Close();_project=project;_scene=project.Scene;_selectedObject=null;_selectedMaterial=null;_selection.Clear();_history.Clear();_dirty=dirty;if(!string.IsNullOrWhiteSpace(project.ProjectPath))_recentProjects.Record(project.ProjectPath,project.Name);MaterialsList.ItemsSource=_scene.Materials.Values.ToArray();MaterialsList.DisplayMemberPath="Name";PopulateScene(_scene);RenderScene(_scene);SceneInfo.Text=$"{project.Name}\n{UiLocalization.Text("Objects")}: {_scene.Objects.Count}\n{UiLocalization.Text("Vertices")}: {_scene.VertexCount:N0}\n{UiLocalization.Text("Triangles")}: {_scene.TriangleCount:N0}";UpdateTitle();}
    private void ProjectSettings_Click(object sender,RoutedEventArgs e){var folder=_project?.ProjectPath is string path?Path.Combine(Path.GetDirectoryName(path)!,"Backups"):null;if(new AutoBackupSettingsWindow(_backupSettingsStore,folder,_applicationSettingsStore,_applicationSettings,_project?.ValidationSettings,()=>{_applicationSettings=_applicationSettingsStore.Load();if(_project is not null){_project.ValidationSettings.Units=_applicationSettings.DefaultUnits;_dirty=true;UpdateTitle();}ConsoleText.Visibility=_applicationSettings.ShowConsole?Visibility.Visible:Visibility.Collapsed;}){Owner=this}.ShowDialog()==true){_backupSettings=_backupSettingsStore.Load();_backupTimer.Interval=TimeSpan.FromMinutes(_backupSettings.IntervalMinutes);if(_backupSettings.Enabled&&!_backupTimer.IsEnabled)_backupTimer.Start();if(!_backupSettings.Enabled)_backupTimer.Stop();}}
    private async void CloseProject_Click(object sender,RoutedEventArgs e){if(!await ConfirmDiscardOrSaveAsync())return;SetProject(ProjectStore.Create("No Project"),false);_project=null;_scene=null;SceneTree.Items.Clear();MaterialsList.ItemsSource=null;Viewport.Children.Clear();Title="LFS Mod Creator";}
    private async void CollectAssets_Click(object sender,RoutedEventArgs e){if(_project?.ProjectPath is not { } path){MessageBox.Show(this,"Save the project before collecting its assets.","Collect assets");return;}try{var project=_project;var copied=await Task.Run(()=>ProjectAssets.Collect(project,Path.GetDirectoryName(path)!));_dirty=true;await SaveProjectAsync(false);MessageBox.Show(this,$"Collected {copied.Count} asset file(s).","Collect assets");}catch(Exception ex){MessageBox.Show(this,ex.Message,"Collect assets failed",MessageBoxButton.OK,MessageBoxImage.Error);}}
    private void ProjectAssets_Click(object sender,RoutedEventArgs e){if(_project is null){MessageBox.Show(this,"Open or create a project first.");return;}new ProjectAssetsWindow(_project,()=>{_dirty=true;UpdateTitle();}){Owner=this}.ShowDialog();}
    private bool _allowClose;
    protected override async void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if(_allowClose){AppLog.Write("INFO","Shutdown","Close accepted; final window close.");base.OnClosing(e);return;}
        e.Cancel=true;
        if(_closePromptInProgress)return;
        _closePromptInProgress=true;
        AppLog.Write("INFO","Shutdown","Close requested; checking unsaved project changes.");
        try
        {
            if(!await ConfirmDiscardOrSaveAsync()){AppLog.Write("INFO","Shutdown","Close cancelled by user or save cancellation.");return;}
            _shuttingDown=true;AppLog.Write("INFO","Shutdown","Unsaved changes handled; stopping timers and requesting cancellation.");
            _backupTimer.Stop();
            try{_importCancellation?.Cancel();}catch(Exception ex){AppLog.Write("ERROR","Shutdown / import cancellation",ex.Message,ex);}
            _validationWindow?.CancelAnalysis();
            if(_backupTask is { IsCompleted:false } pendingBackup)
            {
                AppLog.Write("INFO","Shutdown / backup","Waiting up to two seconds for the current backup operation.");
                if(await Task.WhenAny(pendingBackup,Task.Delay(TimeSpan.FromSeconds(2)))!=pendingBackup)AppLog.Write("WARN","Shutdown / backup","Backup did not finish within the shutdown wait; exiting without blocking indefinitely.");
            }
            if(_project is not null&&!_dirty)_backups.ClearRecovery(_project);
            _allowClose=true;
            AppLog.Write("INFO","Shutdown","Queueing final window close after the current Closing event returns.");
            _=Dispatcher.BeginInvoke(new Action(Close),DispatcherPriority.Background);
        }
        catch(Exception ex){AppLog.Write("ERROR","Shutdown / closing sequence",ex.Message,ex);MessageBox.Show(this,"The application could not complete shutdown safely. Details were written to the local log.","Shutdown error",MessageBoxButton.OK,MessageBoxImage.Error);}
        finally{_closePromptInProgress=false;}
    }
    private void About_Click(object sender, RoutedEventArgs e) => MessageBox.Show(this, "LFS Mod Creator · fase inicial\nImportação OBJ/MTL e visualização 3D.", "About");
}
