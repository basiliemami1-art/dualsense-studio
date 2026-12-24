using System.Windows;
using DualSenseStudio.App.Services;
using Velopack;

namespace DualSenseStudio.App;

public partial class App : Application
{
    private Mutex? _instance;
    // Set by a second launch: the running window comes to the front, out of the tray if it is hidden there.
    private const string ShowEvent = @"Local\GenericPad.DualSenseStudio.Show";
    private EventWaitHandle? _show;
    private RegisteredWaitHandle? _showWait;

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
        if (!created && ShowRunning(ShowEvent))
        {
            _instance.Dispose(); _instance = null;
            Shutdown(); return;
        }
        if (!created)
        {
            Loc.Init(new SettingsStore().Load().Language);
            MessageBox.Show(Loc.T("DualSense Studio در حال اجراست. پنجرهٔ باز برنامه را استفاده کنید."), "DualSense Studio");
            _instance.Dispose(); _instance = null;
            Shutdown(); return;
        }
        // Nothing unexpected is lost silently: it goes to %AppData%\DualSenseStudio\logs\app.log.
        var shown = ""; var shownAt = 0L; var open = false;
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            // A timer fails again and again, also behind the message about it; once a minute is enough.
            var what = args.Exception.GetType().Name + args.Exception.Message;
            if (what == shown && Environment.TickCount64 - shownAt < 60_000) return;
            shown = what; shownAt = Environment.TickCount64;
            AppLog.Error("UI thread", args.Exception);
            if (open) return;
            open = true;
            try { MessageBox.Show(Loc.T("خطای پیش‌بینی‌نشده‌ای رخ داد و در فایل گزارش ثبت شد:") + $"\n{args.Exception.Message}\n\n{AppLog.FilePath}", "DualSense Studio"); }
            finally { open = false; shownAt = Environment.TickCount64; }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => { if (args.ExceptionObject is Exception ex) AppLog.Error("Unhandled", ex); };
        TaskScheduler.UnobservedTaskException += (_, args) => { AppLog.Error("Background task", args.Exception); args.SetObserved(); };
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEvent);
        _showWait = ThreadPool.RegisterWaitForSingleObject(_show,
            (_, _) => Dispatcher.InvokeAsync(() => (MainWindow as MainWindow)?.BringForward()), null, Timeout.Infinite, false);
        AppLog.Info($"DualSense Studio {Services.UpdateService.Version} started.");
        base.OnStartup(e);
    }

    /// <summary>Asks the running app to show its window. False when it cannot be asked (it runs as administrator, or is still starting).</summary>
    internal static bool ShowRunning(string name)
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(name, out var show)) return false;
            // This process was just started by the user, so it may hand its right to take the foreground over.
            using (show) { AllowSetForegroundWindow(-1); return show.Set(); }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.IO.IOException) { return false; }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int process);

    protected override void OnExit(ExitEventArgs e)
    {
        _showWait?.Unregister(null);
        _show?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }
}
