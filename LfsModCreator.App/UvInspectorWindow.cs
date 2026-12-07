using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using LfsModCreator.Core;

namespace LfsModCreator.App;

/// <summary>Read-only UV map inspection; all displayed UV coordinates remain unchanged.</summary>
public sealed class UvInspectorWindow : Window
{
    private const double CanvasSize = 640;
    private readonly SceneModel _scene;
    private readonly Action<SceneObject> _selectionChanged;
    private readonly ComboBox _objects = new();
    private readonly Canvas _canvas = new() { Width = CanvasSize, Height = CanvasSize, ClipToBounds = true, Background = Brushes.DimGray };
    private readonly TextBlock _stats = new() { Foreground = Brushes.White, Margin = new Thickness(8) };
    private readonly ListBox _issues=new(){Height=120,Background=new SolidColorBrush(Color.FromRgb(24,26,29)),Foreground=Brushes.White};
    private readonly ScaleTransform _zoom = new(1, 1);
    private readonly TranslateTransform _pan = new();
    private bool _syncing;
    private bool _dragging;
    private Point _last;
    private CancellationTokenSource? _analysisCancellation;

    public UvInspectorWindow(SceneModel scene, Action<SceneObject> selectionChanged)
    {
        _scene = scene; _selectionChanged = selectionChanged;
        Title = "UV Inspector"; Width = 760; Height = 790; MinWidth = 600; MinHeight = 620; Background = new SolidColorBrush(Color.FromRgb(32,35,40));
        _objects.ItemsSource = scene.Objects; _objects.DisplayMemberPath = "Name"; _objects.SelectionChanged += ObjectSelected;
        var transforms = new TransformGroup(); transforms.Children.Add(_zoom); transforms.Children.Add(_pan); _canvas.RenderTransform = transforms;
        _canvas.MouseWheel += CanvasWheel; _canvas.MouseLeftButtonDown += CanvasDown; _canvas.MouseLeftButtonUp += CanvasUp; _canvas.MouseMove += CanvasMove;
        var header = new DockPanel { Margin = new Thickness(8) }; DockPanel.SetDock(_objects, Dock.Left); _objects.Width = 280; header.Children.Add(_objects); header.Children.Add(_stats);
        var root = new DockPanel(); DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
        DockPanel.SetDock(_issues,Dock.Bottom);root.Children.Add(_issues);
        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new Viewbox { Stretch = Stretch.None, Child = _canvas } };
        root.Children.Add(scroll); Content = root;
        if (scene.Objects.Count > 0) _objects.SelectedIndex = 0;
        Closed+=(_,_)=>_analysisCancellation?.Cancel();
    }

    public void SelectObject(SceneObject obj)
    {
        if (ReferenceEquals(_objects.SelectedItem, obj)) return;
        _syncing = true; _objects.SelectedItem = obj; _syncing = false; Draw(obj);
    }

    private void ObjectSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_objects.SelectedItem is not SceneObject obj) return;
        Draw(obj); if (!_syncing) _selectionChanged(obj);
    }

    private async void Draw(SceneObject obj)
    {
        _canvas.Children.Clear(); _canvas.Background = Brushes.DimGray;
        var material = obj.MaterialName is not null && _scene.Materials.TryGetValue(obj.MaterialName, out var found) ? found : null;
        var texturePath = material?.ResolvedTexturePath;
        if (texturePath is not null && File.Exists(texturePath))
        {
            try { var image = await Task.Run(()=>{var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.UriSource=new Uri(texturePath);bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.EndInit();bitmap.Freeze();return bitmap;});if(!ReferenceEquals(_objects.SelectedItem,obj))return;_canvas.Background = new ImageBrush(image) { Stretch = Stretch.Fill }; } catch { }
        }
        var missing = obj.TextureCoordinates.Count == 0 || obj.TextureCoordinates.Any(uv => uv is null);
        var outside = obj.TextureCoordinates.Where(uv => uv is not null).Count(uv => uv![0] < 0 || uv[0] > 1 || uv[1] < 0 || uv[1] > 1);
        var vertices = obj.Positions.Count;
        _stats.Text = $"{obj.Name} · {vertices:N0} render vertices · {(missing ? "UV missing/partial" : "UV present")} · {outside:N0} out-of-range coordinates · analyzing UV triangles…";
        _analysisCancellation?.Cancel();_analysisCancellation?.Dispose();_analysisCancellation=new CancellationTokenSource();var token=_analysisCancellation.Token;
        IReadOnlyList<UvDiagnostic> diagnostics;try{diagnostics=await Task.Run(()=>UvOverlapAnalyzer.Analyze(obj,token),token);}catch(OperationCanceledException){return;}
        if(token.IsCancellationRequested||!ReferenceEquals(_objects.SelectedItem,obj))return;
        _issues.ItemsSource=diagnostics.Select(d=>$"{d.Code}: triangle {d.FaceA}"+(d.FaceB is null?"":$" ↔ {d.FaceB}")+" · "+d.Message).ToArray();
        var badFaces=diagnostics.Where(d=>d.Code is "UV_OVERLAP" or "UV_DEGENERATE" or "UV_INVALID" or "UV_OUT_OF_RANGE").SelectMany(d=>d.FaceB is null?new[]{d.FaceA}:new[]{d.FaceA,d.FaceB.Value}).ToHashSet();
        _stats.Text = $"{obj.Name} · {vertices:N0} render vertices · {(missing ? "UV missing/partial" : "UV present")} · {outside:N0} out-of-range coordinates · {diagnostics.Count(d=>d.Code=="UV_OVERLAP")} possible overlaps · wheel zoom / drag pan";
        if (missing) return;
        var brush = new SolidColorBrush(Color.FromArgb(210, 50, 210, 255));
        for (var i = 0; i + 2 < obj.TriangleIndices.Count; i += 3)
        {
            var face=i/3;var color=badFaces.Contains(face)?Colors.OrangeRed:brush.Color;var polygon = new Polygon { Stroke = new SolidColorBrush(color), StrokeThickness = badFaces.Contains(face)?2.5:1, Fill = Brushes.Transparent, IsHitTestVisible = false };
            for (var c = 0; c < 3; c++)
            {
                var uv = obj.TextureCoordinates[obj.TriangleIndices[i + c]]!;var display=TransformUv(uv,material);
                polygon.Points.Add(new Point(display.U * CanvasSize, (1 - display.V) * CanvasSize));
            }
            _canvas.Children.Add(polygon);
        }
    }

    private static (double U,double V) TransformUv(float[] uv,SceneMaterial? material)
    {
        var u=uv[0]*(material?.UvScaleU??1)+(material?.UvOffsetU??0);var v=uv[1]*(material?.UvScaleV??1)+(material?.UvOffsetV??0);var radians=(material?.UvRotationDegrees??0)*Math.PI/180;var x=u-.5;var y=v-.5;return (x*Math.Cos(radians)-y*Math.Sin(radians)+.5,y*Math.Cos(radians)+x*Math.Sin(radians)+.5);
    }

    private void CanvasWheel(object sender, MouseWheelEventArgs e)
    {
        var factor = e.Delta > 0 ? 1.15 : 1 / 1.15; _zoom.ScaleX = Math.Clamp(_zoom.ScaleX * factor, 0.25, 8); _zoom.ScaleY = Math.Clamp(_zoom.ScaleY * factor, 0.25, 8);
    }
    private void CanvasDown(object sender, MouseButtonEventArgs e) { _dragging = true; _last = e.GetPosition(this); _canvas.CaptureMouse(); }
    private void CanvasUp(object sender, MouseButtonEventArgs e) { _dragging = false; _canvas.ReleaseMouseCapture(); }
    private void CanvasMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return; var current = e.GetPosition(this); _pan.X += current.X - _last.X; _pan.Y += current.Y - _last.Y; _last = current;
    }
}
