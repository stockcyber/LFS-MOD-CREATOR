using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LfsModCreator.App;

public sealed class TexturePreviewWindow : Window
{
    private readonly Image _image=new(){Stretch=Stretch.None}; private readonly ScaleTransform _scale=new(1,1); private Point _last; private bool _drag;
    public TexturePreviewWindow(string path)
    {
        Title="Texture Preview · "+System.IO.Path.GetFileName(path);Width=850;Height=650;Background=new SolidColorBrush(Color.FromRgb(32,35,40));
        var transform=new TransformGroup();transform.Children.Add(_scale);_image.RenderTransform=transform;_image.RenderTransformOrigin=new Point(0,0);
        var checker=new DrawingBrush(new DrawingGroup{Children={new GeometryDrawing(new SolidColorBrush(Color.FromRgb(70,70,70)),null,new RectangleGeometry(new Rect(0,0,20,20))),new GeometryDrawing(new SolidColorBrush(Color.FromRgb(105,105,105)),null,new RectangleGeometry(new Rect(0,0,10,10))),new GeometryDrawing(new SolidColorBrush(Color.FromRgb(105,105,105)),null,new RectangleGeometry(new Rect(10,10,10,10)))}}){TileMode=TileMode.Tile,Viewport=new Rect(0,0,20,20),ViewportUnits=BrushMappingMode.Absolute};
        var host=new Border{Background=checker,ClipToBounds=true,Child=_image};var scroll=new ScrollViewer{HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=host};
        var toolbar=new WrapPanel();foreach(var (title,factor) in new[]{("−",0.8),("+",1.25),("100%",-1d),("Fit",-2d)}){var b=new Button{Content=title,Margin=new Thickness(4),Padding=new Thickness(8,4,8,4)};b.Click+=(_,_)=>{if(factor<0)_scale.ScaleX=_scale.ScaleY=factor==-1?1:FitScale();else _scale.ScaleX=_scale.ScaleY=Math.Clamp(_scale.ScaleX*factor,.05,16);};toolbar.Children.Add(b);}
        var info=new TextBlock{Foreground=Brushes.White,Margin=new Thickness(8)};var root=new DockPanel();DockPanel.SetDock(toolbar,Dock.Top);DockPanel.SetDock(info,Dock.Bottom);root.Children.Add(toolbar);root.Children.Add(info);root.Children.Add(scroll);Content=root;
        Loaded+=async(_,_)=>{try{var image=await Task.Run(()=>{var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.UriSource=new Uri(path);bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.EndInit();bitmap.Freeze();return bitmap;});_image.Source=image;info.Text=$"{image.PixelWidth} × {image.PixelHeight} · {new System.IO.FileInfo(path).Length/1024d:0.0} KB · zoom with wheel / drag to pan";}catch(Exception ex){info.Text="Preview unavailable: "+ex.Message;}};
        host.MouseWheel+=(_,e)=>{var f=e.Delta>0?1.15:1/1.15;_scale.ScaleX=_scale.ScaleY=Math.Clamp(_scale.ScaleX*f,.05,16);};host.MouseLeftButtonDown+=(_,e)=>{_drag=true;_last=e.GetPosition(this);host.CaptureMouse();};host.MouseLeftButtonUp+=(_,_)=>{_drag=false;host.ReleaseMouseCapture();};host.MouseMove+=(_,e)=>{if(!_drag)return;var p=e.GetPosition(this);scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset+_last.X-p.X);scroll.ScrollToVerticalOffset(scroll.VerticalOffset+_last.Y-p.Y);_last=p;};
        double FitScale()=>_image.Source is BitmapSource bitmap?Math.Min((ActualWidth-60)/bitmap.PixelWidth,(ActualHeight-140)/bitmap.PixelHeight):1;
    }
}
