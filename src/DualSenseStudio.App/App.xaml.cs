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

    /// <summary>Set before the window closes: the app starts once more when it has let go of everything.</summary>
    internal static bool StartAgain { get; set; }

    /// <summary>Started for the first time after the installer put it there.</summary>
    public static bool FirstRun { get; private set; }

    // Velopack runs first: install, update and uninstall hooks finish and exit here, and an update that
    // was downloaded earlier is applied before the window opens.
    [STAThread]
    public static void Main(string[] args)
    {
        VelopackApp.Build().OnAfterInstallFastCallback(_ => RefreshIcons()).OnAfterUpdateFastCallback(_ => RefreshIcons())
            .OnFirstRun(_ => { FirstRun = true; RefreshIcons(); }).Run();
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

    /// <summary>Windows keeps a picture of every icon, so a shortcut would show the old one long after an update.</summary>
    private static void RefreshIcons() => SHChangeNotify(0x08000000 /* associations changed */, 0x3000 /* send now, do not wait */, 0, 0);
    [System.Runtime.InteropServices.DllImport("shell32.dll")] private static extern void SHChangeNotify(int change, uint flags, nint first, nint second);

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
        // Only now: while the guard above exists, the new one would show this window and leave.
        if (!StartAgain || Environment.ProcessPath is not { } exe) return;
        try { System.Diagnostics.Process.Start(Again(exe))?.Dispose(); }
        catch (Exception ex) { AppLog.Error("Starting again", ex); }
    }

    internal static System.Diagnostics.ProcessStartInfo Again(string exe)
    {
        var start = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = System.IO.Path.GetDirectoryName(exe) ?? "" };
        // Velopack marks a start right after installing or updating this way; the next one is an ordinary start.
        start.Environment.Remove("VELOPACK_FIRSTRUN");
        start.Environment.Remove("VELOPACK_RESTART");
        return start;
    }
}
