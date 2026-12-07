using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using LfsModCreator.Core;

namespace LfsModCreator.App;

internal sealed class MeshComparisonWindow : Window
{
    private readonly Viewport3D _left=new();private readonly Viewport3D _right=new();
    public MeshComparisonWindow(IEnumerable<SceneObject> original,IEnumerable<SceneObject> optimized,string caption)
    {
        Title="Geometry Preview";Width=1050;Height=650;Background=new SolidColorBrush(Color.FromRgb(32,35,40));
        var originals=original.ToArray();var changed=optimized.ToArray();var grid=new Grid();grid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});grid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        var left=new DockPanel();var right=new DockPanel();var a=new TextBlock{Text=$"Original · {originals.Sum(o=>o.TriangleIndices.Count/3):N0} triangles",Foreground=Brushes.White,Margin=new Thickness(8)};var b=new TextBlock{Text=$"Optimized · {changed.Sum(o=>o.TriangleIndices.Count/3):N0} triangles",Foreground=Brushes.White,Margin=new Thickness(8)};DockPanel.SetDock(a,Dock.Top);DockPanel.SetDock(b,Dock.Top);left.Children.Add(a);left.Children.Add(_left);right.Children.Add(b);right.Children.Add(_right);Grid.SetColumn(right,1);grid.Children.Add(left);grid.Children.Add(right);Content=grid;Loaded+=(_,_)=>{Build(_left,originals);Build(_right,changed);};
    }
    private static void Build(Viewport3D viewport,SceneObject[] objects)
    {
        var group=new Model3DGroup();group.Children.Add(new AmbientLight(Color.FromRgb(155,155,155)));group.Children.Add(new DirectionalLight(Colors.White,new Vector3D(-1,-2,-3)));
        var pts=new List<Point3D>();foreach(var obj in objects)foreach(var p in SceneTransforms.GetTransformedPositions(obj))pts.Add(new(p[0],p[1],p[2]));if(pts.Count==0)return;
        foreach(var obj in objects){var mesh=new MeshGeometry3D();foreach(var p in SceneTransforms.GetTransformedPositions(obj))mesh.Positions.Add(new(p[0],p[1],p[2]));foreach(var i in obj.TriangleIndices)if(i>=0&&i<mesh.Positions.Count)mesh.TriangleIndices.Add(i);var material=new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(170,185,205)));group.Children.Add(new GeometryModel3D(mesh,material){BackMaterial=material});}
        viewport.Children.Add(new ModelVisual3D{Content=group});var min=new Point3D(pts.Min(p=>p.X),pts.Min(p=>p.Y),pts.Min(p=>p.Z));var max=new Point3D(pts.Max(p=>p.X),pts.Max(p=>p.Y),pts.Max(p=>p.Z));var center=new Point3D((min.X+max.X)/2,(min.Y+max.Y)/2,(min.Z+max.Z)/2);var span=Math.Max(Math.Max(max.X-min.X,max.Y-min.Y),Math.Max(max.Z-min.Z,0.1));viewport.Camera=new PerspectiveCamera(new Point3D(center.X,center.Y,center.Z+span*2.5),new Vector3D(0,0,-span*2.5),new Vector3D(0,1,0),45);
    }
}
