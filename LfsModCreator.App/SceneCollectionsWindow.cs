using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LfsModCreator.Core;

namespace LfsModCreator.App;

internal sealed class SceneCollectionsWindow:Window
{
    private readonly SceneModel _scene;private readonly UndoRedoHistory _history;private readonly Func<IReadOnlyList<SceneObject>> _selection;private readonly Action _refresh;private readonly ListBox _items=new(){Background=new SolidColorBrush(Color.FromRgb(24,26,29)),Foreground=Brushes.White};private readonly TextBox _name=new(){Margin=new Thickness(4)};
    public SceneCollectionsWindow(SceneModel scene,UndoRedoHistory history,Func<IReadOnlyList<SceneObject>> selection,Action refresh){_scene=scene;_history=history;_selection=selection;_refresh=refresh;Title="Scene Collections";Width=440;Height=450;Background=new SolidColorBrush(Color.FromRgb(32,35,40));Foreground=Brushes.White;WindowStartupLocation=WindowStartupLocation.CenterOwner;var root=new DockPanel{Margin=new Thickness(12)};var top=new StackPanel();top.Children.Add(new TextBlock{Text="Collections are independent of the scene hierarchy; an object can belong to several.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4)});top.Children.Add(_name);var create=Button("Create Collection",()=>Run(()=>SceneOrganization.CreateCollection(_scene,_history,_name.Text,_refresh)));top.Children.Add(create);DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);var bottom=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,8,0,0)};foreach(var (label,action) in new (string,Action)[]{("Rename",Rename), ("Delete",Delete), ("Add Selected",Add), ("Remove Selected",Remove), ("Select Members",Select), ("Hide",()=>ToggleCollectionVisibility(false)), ("Show",()=>ToggleCollectionVisibility(true))})bottom.Children.Add(Button(label,action));DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);root.Children.Add(_items);Content=root;Refresh();}
    private Button Button(string label,Action action){var b=new Button{Content=label,Padding=new Thickness(8,5,8,5),Margin=new Thickness(3),Background=new SolidColorBrush(Color.FromRgb(48,52,59)),Foreground=Brushes.White,BorderThickness=new Thickness(0)};b.Click+=(_,_)=>action();return b;}
    private SceneCollection? Current()=>_items.SelectedItem as SceneCollection;
    private void Refresh(){var selected=Current();_items.ItemsSource=null;_items.ItemsSource=_scene.Collections;if(selected is not null&&_scene.Collections.Contains(selected))_items.SelectedItem=selected;}
    private void Run(Action action){try{action();Refresh();}catch(Exception ex){MessageBox.Show(this,ex.Message,"Collection operation failed",MessageBoxButton.OK,MessageBoxImage.Warning);}}
    private void Rename(){if(Current() is not{} c)return;Run(()=>SceneOrganization.RenameCollection(_scene,_history,c,_name.Text,_refresh));}
    private void Delete(){if(Current() is not{} c)return;Run(()=>SceneOrganization.DeleteCollection(_scene,_history,c,_refresh));}
    private void Add(){if(Current() is not{} c)return;Run(()=>SceneOrganization.AddToCollection(_scene,_history,c,_selection(),_refresh));}
    private void Remove(){if(Current() is not{} c)return;Run(()=>SceneOrganization.RemoveFromCollection(_scene,_history,c,_selection(),_refresh));}
    private void Select(){if(Current() is{} c){_selectionCallback?.Invoke(c);}}
    private Action<SceneCollection>? _selectionCallback;
    public void SetSelectionCallback(Action<SceneCollection> callback)=>_selectionCallback=callback;
    private void ToggleCollectionVisibility(bool visible){if(Current() is not{} c)return;Run(()=>SceneOrganization.SetCollectionVisibility(_scene,_history,c,visible,_refresh));}
}
