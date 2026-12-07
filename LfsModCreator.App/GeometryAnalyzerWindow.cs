using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LfsModCreator.Core;

namespace LfsModCreator.App;

public sealed class GeometryAnalyzerWindow : Window
{
    private readonly SceneModel _scene;private readonly Action<SceneObject> _select;
    private readonly ListBox _rows=new(){Background=new SolidColorBrush(Color.FromRgb(24,26,29)),Foreground=Brushes.White};
    private readonly TextBlock _summary=new(){Margin=new Thickness(8),Foreground=Brushes.White,TextWrapping=TextWrapping.Wrap};
    public GeometryAnalyzerWindow(SceneModel scene,Action<SceneObject> select)
    {
        _scene=scene;_select=select;Title="Geometry Analyzer";Width=900;Height=620;MinWidth=650;MinHeight=420;Background=new SolidColorBrush(Color.FromRgb(32,35,40));
        var scan=new Button{Content="SCAN MODEL",Padding=new Thickness(12,6,12,6),Margin=new Thickness(8)};scan.Click+=async(_,_)=>await ScanAsync();
        _rows.SelectionChanged+=(_,_)=>{if(_rows.SelectedItem is GeometryObjectReport report)_select(report.Object);};
        var root=new DockPanel();DockPanel.SetDock(scan,Dock.Top);DockPanel.SetDock(_summary,Dock.Top);root.Children.Add(scan);root.Children.Add(_summary);root.Children.Add(_rows);Content=root;Loaded+=async(_,_)=>await ScanAsync();
    }
    private async Task ScanAsync()
    {
        _summary.Text="Analyzing mesh data…";_rows.ItemsSource=null;
        var reports=await Task.Run(()=>GeometryAnalyzer.Analyze(_scene));
        var triangles=reports.Sum(r=>r.Triangles);var vertices=reports.Sum(r=>r.Vertices);var faces=triangles;var edges=reports.Sum(r=>r.Edges);var unused=_scene.Materials.Values.Where(m=>!_scene.Objects.Any(o=>string.Equals(o.MaterialName,m.Name,StringComparison.OrdinalIgnoreCase))).Select(m=>m.Name).ToArray();
        _summary.Text=$"Objects: {reports.Count} · Vertices (render corners): {vertices:N0} · Edges (unique per object): {edges:N0} · Faces/Triangles: {faces:N0}\nEmpty objects: {reports.Count(r=>r.Empty)} · Duplicate vertices: {reports.Sum(r=>r.DuplicateVertices):N0} · Degenerate triangles: {reports.Sum(r=>r.DegenerateTriangles):N0} · Missing/invalid normals: {reports.Sum(r=>r.MissingNormals):N0}\nUnused materials: {(unused.Length==0?"none":string.Join(", ",unused))}. Counts are geometric diagnostics and do not imply LFS compatibility.";
        _rows.ItemsSource=reports;
    }
}
