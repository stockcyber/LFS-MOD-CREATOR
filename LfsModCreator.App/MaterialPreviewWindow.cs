using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using LfsModCreator.Core;

namespace LfsModCreator.App;

public sealed class MaterialPreviewWindow : Window
{
    private readonly SceneMaterial _material; private readonly Viewport3D _viewport=new(); private readonly TextBlock _status=new(){Foreground=Brushes.LightGray,Margin=new Thickness(8)};
    public MaterialPreviewWindow(SceneMaterial material)
    {
        _material=material;Title="Material Preview · "+material.Name;Width=720;Height=600;Background=new SolidColorBrush(Color.FromRgb(32,35,40));
        var buttons=new WrapPanel();foreach(var shape in new[]{"Sphere","Cube","Plane","Test Model"}){var b=new Button{Content=shape,Margin=new Thickness(4),Padding=new Thickness(10,5,10,5)};b.Click+=(_,_)=>ShowShape(shape);buttons.Children.Add(b);}
        var root=new DockPanel();DockPanel.SetDock(buttons,Dock.Top);DockPanel.SetDock(_status,Dock.Bottom);root.Children.Add(buttons);root.Children.Add(_status);root.Children.Add(_viewport);Content=root;ShowShape("Sphere");
    }
    private void ShowShape(string shape)
    {
        var group=new Model3DGroup();group.Children.Add(new AmbientLight(Color.FromRgb(80,80,80)));group.Children.Add(new DirectionalLight(Colors.White,new Vector3D(-1,-2,-3)));group.Children.Add(new DirectionalLight(Color.FromRgb(100,110,130),new Vector3D(2,1,1)));
        if(shape=="Sphere")group.Children.Add(CreateModel(Sphere()));
        else if(shape=="Cube")group.Children.Add(CreateModel(Cube()));
        else if(shape=="Plane")group.Children.Add(CreateModel(Plane()));
        else{var model=CreateModel(Sphere());model.Transform=new TranslateTransform3D(-.65,0,0);group.Children.Add(model);var cube=CreateModel(Cube());cube.Transform=new TranslateTransform3D(.7,-.25,0);group.Children.Add(cube);}
        _viewport.Children.Clear();_viewport.Children.Add(new ModelVisual3D{Content=group});_viewport.Camera=new PerspectiveCamera(new Point3D(0,0,3.5),new Vector3D(0,0,-1),new Vector3D(0,1,0),45);
        _status.Text="Rendered here: diffuse color/texture, opacity, specular color and shininess. Stored only: ambient color, normal/specular texture maps, UV scale/offset/rotation.";
    }
    private Material Material()
    {
        Brush brush=new SolidColorBrush(Color.FromArgb((byte)Math.Clamp((int)(_material.Opacity*255),0,255),B(_material.DiffuseColor[0]),B(_material.DiffuseColor[1]),B(_material.DiffuseColor[2])));
        if(_material.ResolvedTexturePath is{} path&&System.IO.File.Exists(path))try{var image=new BitmapImage();image.BeginInit();image.UriSource=new Uri(path);image.CacheOption=BitmapCacheOption.OnLoad;image.EndInit();image.Freeze();brush=new ImageBrush(image){Opacity=Math.Clamp(_material.Opacity,0,1)};}catch{}
        var group=new MaterialGroup();group.Children.Add(new DiffuseMaterial(brush));if(_material.Shininess>0)group.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromRgb(B(_material.SpecularColor[0]),B(_material.SpecularColor[1]),B(_material.SpecularColor[2]))),Math.Clamp(_material.Shininess,1,128)));return group;
    }
    private GeometryModel3D CreateModel(MeshGeometry3D mesh){var material=Material();return new GeometryModel3D(mesh,material){BackMaterial=material};}
    private static byte B(float x)=>(byte)Math.Clamp((int)(x*255),0,255);
    private static MeshGeometry3D Plane(){var m=new MeshGeometry3D();m.Positions.Add(new(-1,-1,0));m.Positions.Add(new(1,-1,0));m.Positions.Add(new(1,1,0));m.Positions.Add(new(-1,1,0));m.TextureCoordinates.Add(new(0,1));m.TextureCoordinates.Add(new(1,1));m.TextureCoordinates.Add(new(1,0));m.TextureCoordinates.Add(new(0,0));AddIndices(m,0,1,2,0,2,3);return m;}
    private static MeshGeometry3D Cube(){var m=new MeshGeometry3D();AddFace(m,new(-1,-1,1),new(1,-1,1),new(1,1,1),new(-1,1,1));AddFace(m,new(1,-1,-1),new(-1,-1,-1),new(-1,1,-1),new(1,1,-1));AddFace(m,new(-1,-1,-1),new(-1,-1,1),new(-1,1,1),new(-1,1,-1));AddFace(m,new(1,-1,1),new(1,-1,-1),new(1,1,-1),new(1,1,1));AddFace(m,new(-1,1,1),new(1,1,1),new(1,1,-1),new(-1,1,-1));AddFace(m,new(-1,-1,-1),new(1,-1,-1),new(1,-1,1),new(-1,-1,1));return m;}
    private static void AddFace(MeshGeometry3D m,Point3D a,Point3D b,Point3D c,Point3D d){var i=m.Positions.Count;m.Positions.Add(a);m.Positions.Add(b);m.Positions.Add(c);m.Positions.Add(d);m.TextureCoordinates.Add(new(0,1));m.TextureCoordinates.Add(new(1,1));m.TextureCoordinates.Add(new(1,0));m.TextureCoordinates.Add(new(0,0));AddIndices(m,i,i+1,i+2,i,i+2,i+3);}
    private static MeshGeometry3D Sphere(){var m=new MeshGeometry3D();const int rings=24,segments=36;for(var r=0;r<=rings;r++){var v=(double)r/rings;var phi=Math.PI*v;for(var s=0;s<=segments;s++){var u=(double)s/segments;var theta=2*Math.PI*u;m.Positions.Add(new(Math.Sin(phi)*Math.Cos(theta),Math.Cos(phi),Math.Sin(phi)*Math.Sin(theta)));m.TextureCoordinates.Add(new(u,v));}}for(var r=0;r<rings;r++)for(var s=0;s<segments;s++){var i=r*(segments+1)+s;AddIndices(m,i,i+segments+1,i+1,i+1,i+segments+1,i+segments+2);}return m;}
    private static void AddIndices(MeshGeometry3D mesh,params int[] indices){foreach(var index in indices)mesh.TriangleIndices.Add(index);}
}
