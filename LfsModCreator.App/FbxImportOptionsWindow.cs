using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using LfsModCreator.Importers;

namespace LfsModCreator.App;

internal sealed class FbxImportOptionsWindow : Window
{
    private readonly CheckBox _materials = Check("Import materials", true);
    private readonly CheckBox _textures = Check("Import texture references", true);
    private readonly CheckBox _hierarchy = Check("Preserve hierarchy", true);
    private readonly CheckBox _normals = Check("Generate missing normals", false);
    private readonly CheckBox _zUp = Check("Convert Z-up source to Y-up", false);
    private readonly TextBox _scale = new() { Text = "1", Margin = new Thickness(4) };
    public FbxImportOptions? Options { get; private set; }
    private static CheckBox Check(string label,bool value)=>new(){Content=label,IsChecked=value,Margin=new Thickness(4)};
    public FbxImportOptionsWindow()
    {
        Title="FBX Import Options"; Width=360; Height=340; WindowStartupLocation=WindowStartupLocation.CenterOwner; ResizeMode=ResizeMode.NoResize;
        var panel=new StackPanel { Margin=new Thickness(14) }; panel.Children.Add(new TextBlock{Text="Review how this FBX is converted into the current scene."});
        foreach(var item in new[]{_materials,_textures,_hierarchy,_normals,_zUp})panel.Children.Add(item);
        panel.Children.Add(new TextBlock{Text="Import scale",Margin=new Thickness(4,10,4,0)});panel.Children.Add(_scale);
        panel.Children.Add(new TextBlock{Text="Camera/light import is unavailable. FBX geometry is triangulated for the viewport.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4,8,4,8)});
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};var cancel=new Button{Content="Cancel",Width=80,Margin=new Thickness(4)};cancel.Click+=(_,_)=>DialogResult=false;var ok=new Button{Content="Import",Width=80,Margin=new Thickness(4)};ok.Click+=(_,_)=>{if(!float.TryParse(_scale.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var scale)||!float.IsFinite(scale)||scale<=0){MessageBox.Show(this,"Scale must be a finite number greater than zero.");return;}Options=new(){ImportMaterials=_materials.IsChecked==true,ImportTextures=_textures.IsChecked==true,PreserveHierarchy=_hierarchy.IsChecked==true,GenerateMissingNormals=_normals.IsChecked==true,ConvertZUpToYUp=_zUp.IsChecked==true,Scale=scale};DialogResult=true;};buttons.Children.Add(cancel);buttons.Children.Add(ok);panel.Children.Add(buttons);Content=panel;
    }
}
