using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LfsModCreator.App;

internal sealed class PreparationWorkflowWindow : Window
{
    private readonly Action _openExportTool;
    public PreparationWorkflowWindow(Action openExportTool)
    {
        _openExportTool=openExportTool;Title = "Preparation Guide"; Width = 680; Height = 700; MinWidth = 520; MinHeight = 480; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(32, 35, 40)); Foreground = Brushes.White;
        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(new TextBlock { Text = "Preparation Guide", FontSize = 21, FontWeight = FontWeights.SemiBold });
        root.Children.Add(new TextBlock { Text = "A practical sequence for preparing an intermediate model. This application does not create a finished or publishable LFS vehicle.", TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(174, 181, 191)), Margin = new Thickness(0, 5, 0, 12) });
        var steps = new (string Title, string Detail)[]
        {
            ("Import the model", "Import an OBJ or FBX file. Review the import options and check the scene after loading."),
            ("Organize the scene", "Rename meshes, arrange groups and collections, and remove only items you intend to discard."),
            ("Check transforms and orientation", "Review scale, position and axes. Apply or bake transforms only when appropriate."),
            ("Review materials and textures", "Check material assignments and missing external texture references."),
            ("Review UV mapping", "Use the UV Inspector to check missing, out-of-range or overlapping coordinates."),
            ("Repair geometry", "Use geometry diagnostics and preview repair or optimization changes before applying them."),
            ("Validate the model", "Run Vehicle Validation Center. Its profiles are general checks, not official LFS specifications."),
            ("Save the project", "Save a .lfsproject file so the editor scene and supported project data can be reopened."),
            ("Export an intermediate model", "Export OBJ with optional MTL and copied textures. Export does not create LFS-specific data."),
            ("Continue in the official LFS Editor", "Open the exported model there and complete any configuration and publication steps supported by that editor.")
        };
        var list = new StackPanel();
        for (var i = 0; i < steps.Length; i++)
        {
            var row = new StackPanel { Margin = new Thickness(0, 5, 0, 5) };
            row.Children.Add(new TextBlock { Text = $"{i + 1}. {steps[i].Title}", FontWeight = FontWeights.SemiBold });
            row.Children.Add(new TextBlock { Text = steps[i].Detail, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(174, 181, 191)), Margin = new Thickness(18, 2, 0, 0) });
            list.Children.Add(row);
        }
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        root.Children.Add(new TextBlock { Text = "OBJ/FBX interchange is not equivalent to a native LFS vehicle format. This application does not implement proprietary format writing or mod publishing.", TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(229, 169, 61)), Margin = new Thickness(0, 10, 0, 10) });
        var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)};
        var export=new Button{Content="Open export tool",MinWidth=190,Padding=new Thickness(10,7,10,7),Margin=new Thickness(0,0,8,0),Background=new SolidColorBrush(Color.FromRgb(40,120,200)),Foreground=Brushes.White};export.Click+=(_,_)=>_openExportTool();actions.Children.Add(export);
        var close = new Button { Content = "Close", IsDefault = true, MinWidth = 90, Padding=new Thickness(10,7,10,7) }; close.Click += (_, _) => Close(); actions.Children.Add(close);root.Children.Add(actions);
        Content = root;
        Loaded+=(_,_)=>UiLocalization.Apply(this);
    }
}
