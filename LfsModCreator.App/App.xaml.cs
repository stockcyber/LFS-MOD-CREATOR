using System.Configuration;
using System.Data;
using System.Windows;
using System.Threading.Tasks;
using LfsModCreator.Core;

namespace LfsModCreator.App;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        EventManager.RegisterClassHandler(typeof(Window),FrameworkElement.LoadedEvent,new RoutedEventHandler((sender,_)=>{if(sender is Window window)UiLocalization.Apply(window);}));
        // The Start Page is modal and can become Application.MainWindow. Keep the
        // process alive while it closes and the editing window is created.
        ShutdownMode=ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException+=(_,args)=>{AppLog.Write("ERROR","UI dispatcher",args.Exception.Message,args.Exception);MessageBox.Show("An unexpected operation failed. Details were written to the local application log.","LFS Mod Creator",MessageBoxButton.OK,MessageBoxImage.Error);args.Handled=true;};
        AppDomain.CurrentDomain.UnhandledException+=(_,args)=>AppLog.Write("FATAL","AppDomain",args.ExceptionObject?.ToString()??"Unhandled exception");
        TaskScheduler.UnobservedTaskException+=(_,args)=>{AppLog.Write("ERROR","Unobserved task",args.Exception.Message,args.Exception);args.SetObserved();};
        try
        {
            var appSettings=new ApplicationSettingsStore().Load();UiLocalization.SetLanguage(appSettings.Language);LfsProjectDocument? project=null;
            if(appSettings.ShowStartPageOnLaunch){var start=new StartPageWindow(appSettings);if(start.ShowDialog()!=true||start.SelectedProject is null){Shutdown();return;}project=start.SelectedProject;}
            MainWindow=new MainWindow(project);MainWindow.Show();ShutdownMode=ShutdownMode.OnMainWindowClose;
        }
        catch(Exception ex){AppLog.Write("FATAL","Application startup",ex.Message,ex);MessageBox.Show("The application could not start. Check the local application log for details.","LFS Mod Creator",MessageBoxButton.OK,MessageBoxImage.Error);Shutdown(-1);}
    }
}

