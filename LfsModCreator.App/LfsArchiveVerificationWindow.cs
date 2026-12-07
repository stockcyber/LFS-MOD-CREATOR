using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LfsModCreator.Core;
using Microsoft.Win32;

namespace LfsModCreator.App;

internal sealed class LfsArchiveVerificationWindow : Window
{
    private readonly ApplicationSettings _settings;private readonly ApplicationSettingsStore _store;
    private readonly TextBox _path=new(){MinWidth=380};private readonly TextBox _name=new(){Width=220};private readonly TextBox _limit=new(){Width=150};
    private readonly CheckBox _origin=new(){Content="I confirm this archive was produced by the LFS Vehicle Editor"};
    private readonly TextBlock _summary=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)};private readonly ListBox _checks=new();private readonly Button _run=new(){Content="Check archive",Padding=new Thickness(12,6,12,6)};
    private CancellationTokenSource? _cancel;
    public LfsArchiveVerificationWindow(ApplicationSettings settings,ApplicationSettingsStore store)
    {
        _settings=settings;_store=store;Title="Verify file for LFS submission";Width=760;Height=560;MinWidth=620;MinHeight=440;WindowStartupLocation=WindowStartupLocation.CenterOwner;Background=new SolidColorBrush(Color.FromRgb(32,35,40));Foreground=Brushes.White;
        _limit.Text=settings.MaximumLfsUploadBytes.ToString(System.Globalization.CultureInfo.InvariantCulture);var root=new DockPanel{Margin=new Thickness(14)};var panel=new StackPanel();panel.Children.Add(new TextBlock{Text="Read-only archive checks",FontSize=20,FontWeight=FontWeights.SemiBold});panel.Children.Add(new TextBlock{Text="This tool does not create, extract, or modify archives. Passing checks does not guarantee website acceptance.",TextWrapping=TextWrapping.Wrap,Foreground=Brushes.LightGray,Margin=new Thickness(0,5,0,10)});
        var pathrow=new DockPanel{Margin=new Thickness(0,3,0,6)};var browse=new Button{Content="Browse…",Padding=new Thickness(8,4,8,4)};browse.Click+=(_,_)=>{var d=new OpenFileDialog{Filter="7-Zip archive (*.7z)|*.7z|All files (*.*)|*.*"};if(d.ShowDialog(this)==true)_path.Text=d.FileName;};DockPanel.SetDock(browse,Dock.Right);pathrow.Children.Add(browse);pathrow.Children.Add(_path);panel.Children.Add(pathrow);
        var fields=new WrapPanel();fields.Children.Add(new TextBlock{Text="Exact mod name",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,6,0)});fields.Children.Add(_name);fields.Children.Add(new TextBlock{Text="Maximum bytes",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(12,0,6,0)});fields.Children.Add(_limit);panel.Children.Add(fields);panel.Children.Add(_origin);panel.Children.Add(new TextBlock{Text="Integrity testing is unavailable: no independent 7z checker is bundled. This tool checks the 7z signature only.",TextWrapping=TextWrapping.Wrap,Foreground=Brushes.Khaki,Margin=new Thickness(0,5,0,5)});
        var actions=new WrapPanel{Margin=new Thickness(0,8,0,6)};_run.Click+=async(_,_)=>await RunAsync();actions.Children.Add(_run);var cancel=new Button{Content="Cancel",Padding=new Thickness(10,5,10,5),Margin=new Thickness(6,0,0,0)};cancel.Click+=(_,_)=>_cancel?.Cancel();actions.Children.Add(cancel);panel.Children.Add(actions);panel.Children.Add(_summary);DockPanel.SetDock(panel,Dock.Top);root.Children.Add(panel);root.Children.Add(_checks);Content=root;
    }
    private async Task RunAsync()
    {
        if(!long.TryParse(_limit.Text,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out var bytes)||bytes<=0){MessageBox.Show(this,"Maximum bytes must be a positive whole number.","Invalid size limit",MessageBoxButton.OK,MessageBoxImage.Warning);return;}
        _settings.MaximumLfsUploadBytes=bytes;try{_store.Save(_settings);}catch(Exception ex){MessageBox.Show(this,"Could not save the size limit: "+ex.Message,"Settings",MessageBoxButton.OK,MessageBoxImage.Warning);return;}
        _cancel=new CancellationTokenSource();_run.IsEnabled=false;_summary.Text="Checking file properties…";
        try{var result=await new LfsArchiveValidator().ValidateAsync(_path.Text,_name.Text,bytes,null,_origin.IsChecked==true,true,_cancel.Token);_summary.Text=result.Summary;_checks.ItemsSource=result.Checks.Select(c=>$"{c.State}: {c.Name} — {c.Detail}\nBasis: {c.Basis}").ToArray();}
        catch(OperationCanceledException){_summary.Text="Archive check cancelled.";}catch(Exception ex){_summary.Text="Archive check failed: "+ex.Message;}finally{_cancel.Dispose();_cancel=null;_run.IsEnabled=true;}
    }
    protected override void OnClosed(EventArgs e){_cancel?.Cancel();_cancel?.Dispose();base.OnClosed(e);}
}
