using System.IO;
using System.Windows;
using System.Windows.Controls;
using LfsModCreator.Core;
using Microsoft.Win32;

namespace LfsModCreator.App;

public sealed class ProjectAssetsWindow : Window
{
    private readonly LfsProjectDocument _project;
    private readonly Action _changed;
    private readonly DataGrid _grid=new(){AutoGenerateColumns=false,IsReadOnly=true,CanUserAddRows=false,HeadersVisibility=DataGridHeadersVisibility.Column,Background=System.Windows.Media.Brushes.DimGray,Foreground=System.Windows.Media.Brushes.White};
    public ProjectAssetsWindow(LfsProjectDocument project,Action changed)
    {
        _project=project;_changed=changed;Title="Project Assets Manager";Width=850;Height=420;Background=System.Windows.Media.Brushes.Black;Foreground=System.Windows.Media.Brushes.White;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        foreach(var (header,path) in new[]{("Name","Name"),("Type","Type"),("Path","Path"),("Used by","UsedBy"),("Status","Status")})_grid.Columns.Add(new DataGridTextColumn{Header=header,Binding=new System.Windows.Data.Binding(path),Width=new DataGridLength(1,DataGridLengthUnitType.Star)});
        var relink=new Button{Content="Relink selected…",Margin=new Thickness(0,8,8,0),Padding=new Thickness(12,5,12,5)};relink.Click+=Relink_Click;var refresh=new Button{Content="Refresh",Margin=new Thickness(0,8,0,0),Padding=new Thickness(12,5,12,5)};refresh.Click+=(_,_)=>RefreshRows();var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};buttons.Children.Add(relink);buttons.Children.Add(refresh);var layout=new DockPanel{Margin=new Thickness(12)};DockPanel.SetDock(buttons,Dock.Bottom);layout.Children.Add(buttons);layout.Children.Add(_grid);Content=layout;RefreshRows();
    }
    private void RefreshRows()=>_grid.ItemsSource=ProjectAssets.List(_project).Select(a=>new Row(Path.GetFileName(a.Path),a.Type,a.Path,a.UsedBy,a.Found?"Found":"Missing",a.Path)).ToArray();
    private void Relink_Click(object sender,RoutedEventArgs e){if(_grid.SelectedItem is not Row row)return;var dialog=new OpenFileDialog{Title="Locate replacement asset",FileName=row.Name};if(dialog.ShowDialog(this)!=true)return;try{if(ProjectAssets.Relink(_project,row.Path,dialog.FileName)==0)throw new InvalidOperationException("No references were updated.");_changed();RefreshRows();}catch(Exception ex){MessageBox.Show(this,ex.Message,"Relink asset failed",MessageBoxButton.OK,MessageBoxImage.Error);}}
    private sealed record Row(string Name,string Type,string Path,string UsedBy,string Status,string OriginalPath);
}
