using System.Windows;
using DualSenseStudio.App.Services;
using Velopack;

namespace DualSenseStudio.App;

public partial class App : Application
{
    private Mutex? _instance;

    /// <summary>Started for the first time after the installer put it there.</summary>
    public static bool FirstRun { get; private set; }

    // Velopack runs first: install, update and uninstall hooks finish and exit here, and an update that
    // was downloaded earlier is applied before the window opens.
    [STAThread]
    public static void Main(string[] args)
    {
        VelopackApp.Build().OnFirstRun(_ => FirstRun = true).Run();
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        // Creation is the single-instance guard. No thread needs to own or release the mutex.
        _instance = new Mutex(false, @"Local\GenericPad.DualSenseStudio", out var created);
        if (!created)
        {
            Loc.Init(new SettingsStore().Load().Language);
            MessageBox.Show(Loc.T("DualSense Studio در حال اجراست. پنجرهٔ باز برنامه را استفاده کنید."), "DualSense Studio");
            _instance.Dispose(); _instance = null;
            Shutdown(); return;
        }
        // Nothing unexpected is lost silently: it goes to %AppData%\DualSenseStudio\logs\app.log.
        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Error("UI thread", args.Exception);
            args.Handled = true;
            MessageBox.Show(Loc.T("خطای پیش‌بینی‌نشده‌ای رخ داد و در فایل گزارش ثبت شد:") + $"\n{args.Exception.Message}\n\n{AppLog.FilePath}", "DualSense Studio");
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => { if (args.ExceptionObject is Exception ex) AppLog.Error("Unhandled", ex); };
        TaskScheduler.UnobservedTaskException += (_, args) => { AppLog.Error("Background task", args.Exception); args.SetObserved(); };
        AppLog.Info($"DualSense Studio {Services.UpdateService.Version} started.");
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _instance?.Dispose();
        base.OnExit(e);
    }
}
