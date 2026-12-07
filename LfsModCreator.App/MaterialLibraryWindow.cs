using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LfsModCreator.Core;

namespace LfsModCreator.App;

public sealed class MaterialLibraryWindow : Window
{
    private readonly SceneModel _scene; private readonly UndoRedoHistory _history; private readonly Func<IReadOnlyList<SceneObject>> _selection; private readonly Action _refresh;
    private readonly TextBox _search = new(); private readonly ListBox _materials = new() { Width=260, DisplayMemberPath="Name" };
    private readonly TextBlock _details = new() { Margin=new Thickness(12), TextWrapping=TextWrapping.Wrap, Foreground=Brushes.White };
    public MaterialLibraryWindow(SceneModel scene, UndoRedoHistory history, Func<IReadOnlyList<SceneObject>> selection, Action refresh)
    {
        _scene=scene; _history=history; _selection=selection; _refresh=refresh; Title="Material Library"; Width=680; Height=480; Background=new SolidColorBrush(Color.FromRgb(32,35,40)); Foreground=Brushes.White;
        _search.Margin=new Thickness(8); _search.ToolTip="Search materials"; _search.TextChanged+=(_,_)=>Reload(); _materials.SelectionChanged+=(_,_)=>ShowDetails();
        var buttons=new WrapPanel(); foreach(var (label,action) in new (string,Action)[]{("Create",Create), ("Duplicate",Duplicate), ("Rename",Rename), ("Apply to Selection",Apply), ("Remove Unused",Remove), ("Preview",Preview)}) { var b=new Button{Content=label,Margin=new Thickness(4),Padding=new Thickness(8,5,8,5)}; b.Click+=(_,_)=>action(); buttons.Children.Add(b); }
        var left=new DockPanel(); DockPanel.SetDock(_search,Dock.Top); left.Children.Add(_search); DockPanel.SetDock(buttons,Dock.Bottom); left.Children.Add(buttons); left.Children.Add(_materials);
        var grid=new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(280)}); grid.ColumnDefinitions.Add(new ColumnDefinition()); Grid.SetColumn(_details,1); grid.Children.Add(left); grid.Children.Add(_details); Content=grid; Reload();
    }
    private void Reload(){var selected=_materials.SelectedItem as SceneMaterial;_materials.ItemsSource=MaterialLibrary.Search(_scene,_search.Text);if(selected is not null)_materials.SelectedItem=_scene.Materials.GetValueOrDefault(selected.Name);ShowDetails();}
    private void ShowDetails(){if(_materials.SelectedItem is not SceneMaterial m){_details.Text="Select a material to inspect its values.";return;}_details.Text=$"{m.Name}\nID: {m.Id}\nDiffuse: {m.DiffuseColor[0]:0.##}, {m.DiffuseColor[1]:0.##}, {m.DiffuseColor[2]:0.##}\nAmbient: {string.Join(", ",m.AmbientColor)}\nSpecular: {string.Join(", ",m.SpecularColor)}\nOpacity: {m.Opacity:0.##} · Shininess: {m.Shininess:0.##}\nDiffuse texture: {m.DiffuseTexture??"(none)"}\nNormal texture: {m.NormalTexture??"(none)"}\nSpecular texture: {m.SpecularTexture??"(none)"}\nUV scale: {m.UvScaleU:0.##}, {m.UvScaleV:0.##} · offset: {m.UvOffsetU:0.##}, {m.UvOffsetV:0.##} · rotation: {m.UvRotationDegrees:0.##}°\nRenderer: diffuse color/texture, opacity and specular color/shininess are rendered; ambient, normal maps, specular maps and UV transforms are stored but not rendered.";}
    private void Create(){var name=Prompt("Create material name");if(name is null)return;MaterialLibrary.Create(_scene,_history,name,_refresh);Reload();}
    private void Duplicate(){if(_materials.SelectedItem is not SceneMaterial m)return;var name=Prompt("New material name",m.Name+" Copy");if(name is null)return;MaterialLibrary.Duplicate(_scene,_history,m,name,_refresh);Reload();}
    private void Rename(){if(_materials.SelectedItem is not SceneMaterial m)return;var name=Prompt("Rename material",m.Name);if(name is null)return;MaterialLibrary.Rename(_scene,_history,m,name,_refresh);Reload();}
    private void Apply(){if(_materials.SelectedItem is SceneMaterial m){var selected=_selection();if(selected.Count==0){MessageBox.Show(this,"Select one or more scene objects first.");return;}MaterialLibrary.Apply(_scene,_history,m,selected,_refresh);}}
    private void Remove(){if(_materials.SelectedItem is not SceneMaterial m)return;try{MaterialLibrary.RemoveUnused(_scene,_history,m,_refresh);Reload();}catch(InvalidOperationException ex){MessageBox.Show(this,ex.Message,"Material still used",MessageBoxButton.OK,MessageBoxImage.Information);}}
    private void Preview(){if(_materials.SelectedItem is SceneMaterial m)new MaterialPreviewWindow(m){Owner=this}.Show();}
    private string? Prompt(string label,string value="New Material"){var dialog=new Window{Owner=this,Title=label,Width=360,Height=140,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Background,Foreground=Foreground};var box=new TextBox{Text=value,Margin=new Thickness(10)};var ok=new Button{Content="OK",IsDefault=true,Width=70,Margin=new Thickness(10)};var panel=new DockPanel();DockPanel.SetDock(ok,Dock.Bottom);panel.Children.Add(ok);panel.Children.Add(box);dialog.Content=panel;ok.Click+=(_,_)=>dialog.DialogResult=true;return dialog.ShowDialog()==true?box.Text:null;}
}
