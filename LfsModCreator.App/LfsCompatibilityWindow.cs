using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LfsModCreator.Core;

namespace LfsModCreator.App;

internal sealed class LfsCompatibilityWindow : Window
{
    public event EventHandler? SettingsChanged;
    private readonly LfsProjectDocument _project;
    private readonly Func<string?,bool> _selectObject;
    private readonly Action<string?> _openTool;
    private readonly ComboBox _profile=new(){Width=230};
    private readonly TextBlock _state=new(){FontSize=22,FontWeight=FontWeights.Bold,Margin=new Thickness(0,4,0,8)};
    private readonly TextBlock _summary=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)};
    private readonly TextBlock _freshness=new(){Text="Analysis not run",Foreground=Brushes.Khaki,Margin=new Thickness(0,0,0,8)};
    private readonly ListView _findings=new();
    private readonly Button _analyze=new(){Content="Analyze again",Padding=new Thickness(12,6,12,6)};
    private readonly Button _related=new(){Content="Open related tool",Padding=new Thickness(12,6,12,6),Margin=new Thickness(8,0,0,0),IsEnabled=false};
    private LfsCompatibilityFinding? _selectedFinding;
    private CancellationTokenSource? _cancel;
    public LfsCompatibilityReport? Report {get;private set;}

    public LfsCompatibilityWindow(LfsProjectDocument project,Func<string?,bool> selectObject,Action<string?> openTool)
    {
        _project=project;_selectObject=selectObject;_openTool=openTool;Title="LFS Compatibility Analysis";Width=900;Height=660;MinWidth=700;MinHeight=480;WindowStartupLocation=WindowStartupLocation.CenterOwner;Background=new SolidColorBrush(Color.FromRgb(32,35,40));Foreground=Brushes.White;
        _profile.Items.Add(new KeyValuePair<LfsCompatibilityProfile,string>(LfsCompatibilityProfile.WipTest,"WIP / Test"));_profile.Items.Add(new KeyValuePair<LfsCompatibilityProfile,string>(LfsCompatibilityProfile.CompleteMod,"Complete Mod"));_profile.DisplayMemberPath="Value";_profile.SelectedValuePath="Key";_profile.SelectedValue=project.LfsPreparationSettings.CompatibilityProfile;_profile.SelectionChanged+=(_,_)=>{if(_profile.SelectedValue is LfsCompatibilityProfile p){_project.LfsPreparationSettings.CompatibilityProfile=p;SettingsChanged?.Invoke(this,EventArgs.Empty);MarkOutdated();}};
        var root=new DockPanel{Margin=new Thickness(14)};var top=new StackPanel();top.Children.Add(new TextBlock{Text="Compatibility with Live for Speed",FontSize=20,FontWeight=FontWeights.SemiBold});top.Children.Add(new TextBlock{Text="Checks reuse VehicleValidator and distinguish technical checks, documented requirements, heuristics, and steps that still require LFS Editor review.",TextWrapping=TextWrapping.Wrap,Foreground=Brushes.LightGray,Margin=new Thickness(0,5,0,10)});
        var row=new WrapPanel();row.Children.Add(new TextBlock{Text="Profile",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)});row.Children.Add(_profile);_analyze.Margin=new Thickness(10,0,0,0);_analyze.Click+=async(_,_)=>await AnalyzeAsync();row.Children.Add(_analyze);_related.Click+=(_,_)=>_openTool(_selectedFinding?.Tool);row.Children.Add(_related);top.Children.Add(row);top.Children.Add(_state);top.Children.Add(_summary);top.Children.Add(_freshness);top.Children.Add(new TextBlock{Text="This report does not claim approval by LFS or readiness to publish. OBJ import and material/texture mapping must be checked manually in the official editor.",TextWrapping=TextWrapping.Wrap,Foreground=Brushes.LightGray,Margin=new Thickness(0,0,0,8)});DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
        _findings.View=new GridView();var view=(GridView)_findings.View;view.Columns.Add(new GridViewColumn{Header="Severity",DisplayMemberBinding=new System.Windows.Data.Binding(nameof(LfsCompatibilityFinding.Severity)),Width=80});view.Columns.Add(new GridViewColumn{Header="Finding",DisplayMemberBinding=new System.Windows.Data.Binding(nameof(LfsCompatibilityFinding.Title)),Width=180});view.Columns.Add(new GridViewColumn{Header="Explanation",DisplayMemberBinding=new System.Windows.Data.Binding(nameof(LfsCompatibilityFinding.Explanation)),Width=300});view.Columns.Add(new GridViewColumn{Header="Recommendation",DisplayMemberBinding=new System.Windows.Data.Binding(nameof(LfsCompatibilityFinding.Recommendation)),Width=300});view.Columns.Add(new GridViewColumn{Header="Evidence / rule basis",DisplayMemberBinding=new System.Windows.Data.Binding(nameof(LfsCompatibilityFinding.BasisDetail)),Width=300});_findings.SelectionChanged+=(_,_)=>{_selectedFinding=_findings.SelectedItem as LfsCompatibilityFinding;_related.IsEnabled=_selectedFinding?.Tool is not null;if(_selectedFinding?.ObjectId is not null)_selectObject(_selectedFinding.ObjectId);};root.Children.Add(_findings);Content=root;Loaded+=async(_,_)=>await AnalyzeAsync();
    }
    public void MarkOutdated(){_freshness.Text="Scene or preparation settings changed. This report is outdated; analyze again.";_freshness.Foreground=Brushes.Khaki;}
    private async Task AnalyzeAsync()
    {
        if(_cancel is not null)return;_cancel=new CancellationTokenSource();_analyze.IsEnabled=false;_freshness.Text="Analyzing in background…";
        try{var report=await LfsCompatibilityService.AnalyzeAsync(_project,_project.ValidationSettings,_project.LfsPreparationSettings,token:_cancel.Token);Report=report;_findings.ItemsSource=report.Findings;_summary.Text=$"{report.Summary}\nFindings: {report.Errors} errors · {report.Warnings} warnings · {report.Information} information · {report.Passed} checks passed.";_state.Text=report.State switch{LfsCompatibilityState.Green=>"GREEN · no blockers detected",LfsCompatibilityState.Yellow=>"YELLOW · review warnings",LfsCompatibilityState.Red=>"RED · blockers detected",_=>"GRAY · insufficient scene data"};_state.Foreground=report.State switch{LfsCompatibilityState.Green=>Brushes.LightGreen,LfsCompatibilityState.Yellow=>Brushes.Khaki,LfsCompatibilityState.Red=>Brushes.IndianRed,_=>Brushes.LightGray};_freshness.Text=$"Analyzed {report.AnalyzedAt.LocalDateTime:g} · {report.Profile}";_freshness.Foreground=Brushes.LightGray;}
        catch(OperationCanceledException){_freshness.Text="Analysis cancelled.";}catch(Exception ex){_freshness.Text="Analysis failed: "+ex.Message;_freshness.Foreground=Brushes.IndianRed;}finally{_cancel.Dispose();_cancel=null;_analyze.IsEnabled=true;}
    }
    protected override void OnClosed(EventArgs e){_cancel?.Cancel();_cancel?.Dispose();base.OnClosed(e);}
}
