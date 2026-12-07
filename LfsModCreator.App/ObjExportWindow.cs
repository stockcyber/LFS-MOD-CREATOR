using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LfsModCreator.Core;
using LfsModCreator.Importers;
using Microsoft.Win32;

namespace LfsModCreator.App;

internal sealed class ObjExportWindow : Window
{
    private readonly SceneModel _scene;
    private readonly string? _projectDirectory;
    private readonly string[] _selectedIds;
    private readonly TextBox _name = new() { Text = "model.obj", MinWidth = 280 };
    private readonly TextBox _folder = new() { MinWidth = 360 };
    private readonly CheckBox _selected = new() { Content = "Export selected objects only", Margin = new Thickness(0, 5, 0, 0) };
    private readonly CheckBox _visible = new() { Content = "Export visible objects only", IsChecked = true, Margin = new Thickness(0, 5, 0, 0) };
    private readonly CheckBox _materials = new() { Content = "Include materials and MTL file", IsChecked = true, Margin = new Thickness(0, 5, 0, 0) };
    private readonly CheckBox _textures = new() { Content = "Copy referenced textures into an export folder", IsChecked = true, Margin = new Thickness(0, 5, 0, 0) };
    private readonly CheckBox _transforms = new() { Content = "Apply object transforms to exported geometry", IsChecked = true, Margin = new Thickness(0, 5, 0, 0) };
    private readonly ProgressBar _progress = new() { Height = 14, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 12, 0, 5) };
    private readonly TextBlock _status = new() { Text = "Ready to export.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
    private readonly Button _export = new() { Content = "Export OBJ", MinWidth = 110 };
    private CancellationTokenSource _cancellation = new();
    private string? _lastFolder;
    private bool _busy;
    private bool _closing;

    public ObjExportWindow(SceneModel scene, IEnumerable<SceneObject> selected, string? projectDirectory)
    {
        _scene = scene; _selectedIds = selected.Select(o => o.Id).Distinct(StringComparer.Ordinal).ToArray(); _projectDirectory = projectDirectory;
        Title = "Export model · OBJ"; Width = 620; Height = 620; MinWidth = 540; MinHeight = 540; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(32, 35, 40)); Foreground = Brushes.White;
        var root = new StackPanel { Margin = new Thickness(18) };
        root.Children.Add(new TextBlock { Text = "Export intermediate model", FontSize = 20, FontWeight = FontWeights.SemiBold });
        root.Children.Add(new TextBlock { Text = "OBJ is a portable interchange file. It does not create a publishable LFS vehicle.", Foreground = new SolidColorBrush(Color.FromRgb(174, 181, 191)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 14) });
        root.Children.Add(Label("Format"));
        var format = new ComboBox { IsReadOnly = true, SelectedIndex = 0, Margin = new Thickness(0, 0, 0, 8) };
        format.Items.Add("Wavefront OBJ + MTL"); root.Children.Add(format);
        root.Children.Add(new TextBlock { Text = "FBX export is unavailable: the current application has an FBX importer, but no verified FBX export pipeline.", TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(229, 169, 61)), Margin = new Thickness(0, 0, 0, 10) });
        root.Children.Add(Label("File name")); _name.Text = "model.obj"; root.Children.Add(_name);
        root.Children.Add(Label("Destination folder"));
        var folderRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var browse = new Button { Content = "Browse…", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 5, 10, 5) }; DockPanel.SetDock(browse, Dock.Right); folderRow.Children.Add(browse); folderRow.Children.Add(_folder); root.Children.Add(folderRow);
        var initial = _projectDirectory is { Length: > 0 } && Directory.Exists(_projectDirectory) ? _projectDirectory : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        _folder.Text = initial;
        browse.Click += (_, _) => { var dialog = new OpenFolderDialog { Title = "Choose export destination", InitialDirectory = Directory.Exists(_folder.Text) ? _folder.Text : initial }; if (dialog.ShowDialog(this) == true) _folder.Text = dialog.FolderName; };
        root.Children.Add(_selected); _selected.IsEnabled = _selectedIds.Length > 0; _selected.ToolTip = _selected.IsEnabled ? "Only export meshes selected in the Scene Explorer or viewport." : "Select one or more meshes in the editor first.";
        root.Children.Add(_visible); _visible.ToolTip = "Exclude objects hidden directly, through a parent group, or through a collection.";
        root.Children.Add(_materials); _materials.ToolTip = "Writes an MTL beside the OBJ with basic diffuse, ambient, specular, opacity and shininess values.";
        root.Children.Add(_textures); _textures.ToolTip = "Copies available texture files; original project assets are not moved or edited.";
        root.Children.Add(_transforms); _transforms.ToolTip = "Bakes each object's position, rotation and scale into exported vertex coordinates.";
        var triangulate = new CheckBox { Content = "Triangulate faces (the editor scene is already triangle based)", IsChecked = true, IsEnabled = false, Margin = new Thickness(0, 5, 0, 0), ToolTip = "The current scene model stores triangles; no polygon triangulation step is needed." }; root.Children.Add(triangulate);
        root.Children.Add(new TextBlock { Text = "OBJ keeps the scene's current coordinate axes. UV mapping, vertex normals, triangle faces, mesh names and material assignments are exported. LFS-specific settings and unsupported material features are not included.", TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(174, 181, 191)), Margin = new Thickness(0, 10, 0, 4) });
        root.Children.Add(_progress); root.Children.Add(_status);
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Cancel export", Margin = new Thickness(0, 0, 8, 0) }; cancel.Click += (_, _) => { if (_busy) _cancellation.Cancel(); else Close(); };
        _export.Click += async (_, _) => await ExportAsync(); buttons.Children.Add(_export); buttons.Children.Add(cancel);
        var openFolder = new Button { Content = "Open export folder", Margin = new Thickness(8, 0, 0, 0), IsEnabled = false }; openFolder.Click += (_, _) => OpenFolder(_lastFolder); buttons.Children.Add(openFolder);
        root.Children.Add(buttons); Content = root;
        Closed += (_, _) => { _closing = true; if (!_cancellation.IsCancellationRequested) _cancellation.Cancel(); _cancellation.Dispose(); };
        _openFolderButton = openFolder;
    }

    private readonly Button _openFolderButton;
    private static TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 5, 0, 3) };

    private async Task ExportAsync()
    {
        if (_busy) return;
        if (_cancellation.IsCancellationRequested) { _cancellation.Dispose(); _cancellation = new CancellationTokenSource(); }
        if (string.IsNullOrWhiteSpace(_name.Text) || string.IsNullOrWhiteSpace(_folder.Text)) { MessageBox.Show(this, "Enter a file name and destination folder.", "Export model", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var name = Path.GetFileName(_name.Text.Trim()); if (!name.EndsWith(".obj", StringComparison.OrdinalIgnoreCase)) name += ".obj";
        var directory = Path.GetFullPath(_folder.Text.Trim());
        if (!Directory.Exists(directory)) { MessageBox.Show(this, "The destination folder does not exist. Choose an existing folder.", "Export model", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var output = Path.Combine(directory, name); var mtl = Path.ChangeExtension(output, ".mtl");
        var overwrite = File.Exists(output) || (_materials.IsChecked == true && File.Exists(mtl));
        if (overwrite && MessageBox.Show(this, "The OBJ or MTL output already exists. Replace those export files?", "Confirm overwrite", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        _busy = true; _export.IsEnabled = false; _openFolderButton.IsEnabled = false; _progress.Value = 0; _status.Text = "Preparing export…";
        var selected = _selected.IsChecked == true ? _selectedIds : null;
        var options = new ObjExportOptions { OutputPath = output, SelectedObjectIds = selected, VisibleOnly = _visible.IsChecked == true, IncludeMaterials = _materials.IsChecked == true, CopyTextures = _textures.IsChecked == true, ApplyTransforms = _transforms.IsChecked == true, OverwriteExisting = overwrite, ProjectDirectory = _projectDirectory };
        var progress = new Progress<ObjExportProgress>(p => { _progress.Maximum = Math.Max(1, p.Total); _progress.Value = p.Completed; _status.Text = $"{p.Stage}: {p.Completed}/{p.Total}"; });
        try
        {
            var result = await Task.Run(() => ObjExporter.Export(_scene, options, progress, _cancellation.Token));
            _lastFolder = Path.GetDirectoryName(result.ObjPath); _openFolderButton.IsEnabled = true;
            _status.Text = $"Export complete: {result.ObjectCount} objects, {result.TriangleCount:N0} triangles."+
                (result.MissingTextures.Count > 0 ? $" {result.MissingTextures.Count} texture reference(s) could not be resolved and were omitted from MTL." : string.Empty)+$"\n{result.ObjPath}";
            AppLog.Write("INFO", "OBJ export", $"Exported {result.ObjectCount} objects and {result.TriangleCount} triangles to {result.ObjPath}");
        }
        catch (OperationCanceledException) { if(!_closing)_status.Text = "Export cancelled. The current project was not changed."; AppLog.Write("INFO", "OBJ export", "Export cancelled by user."); }
        catch (Exception ex) { AppLog.Write("ERROR", "OBJ export", ex.Message, ex); if(!_closing){_status.Text = "Export failed: " + ex.Message; MessageBox.Show(this, ex.Message, "OBJ export failed", MessageBoxButton.OK, MessageBoxImage.Error);} }
        finally { _busy = false; if(!_closing)_export.IsEnabled = true; }
    }

    private static void OpenFolder(string? folder)
    {
        if (folder is null || !Directory.Exists(folder)) return;
        try { Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true }); }
        catch (Exception ex) { AppLog.Write("ERROR", "Open export folder", ex.Message, ex); MessageBox.Show("Could not open the destination folder. See the local application log.", "Export model", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
}
