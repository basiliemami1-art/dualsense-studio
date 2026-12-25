using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Text.Json;
using System.IO;
using DualSenseStudio.App.Controls;
using DualSenseStudio.App.Controls.Pad;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;

namespace DualSenseStudio.App;

/// <summary>
/// One run of the benchmark: the same window through the same phases, each after a fixed warm-up. Times between pictures
/// are taken where the window gets them, on its own thread; what the screen does after that is not in them.
/// </summary>
public partial class MainWindow
{
    [STAThread]
    public static int Benchmark(string[] args)
    {
        var clock = Stopwatch.StartNew();
        var app = new App();
        app.InitializeComponent();
        var settings = new AppSettings(Language:"en", AutoNativeForGames:false, BluetoothBridge:false,
            CheckForUpdates:false, PadMicrophone:false, HeadphoneAuto:false, MuteButtonMic:false,
            // Its one-time request for a smaller working set would flatter every number after it.
            MemorySaver:args.Contains("saver"));
        var window = new MainWindow(settings) { Width=1200, Height=760, Left=20, Top=20, WindowStartupLocation=WindowStartupLocation.Manual,
            ShowActivated=false, ShowInTaskbar=false,
            Topmost=true }; // covered by another window it would rightly draw nothing, and nothing would be measured
        window.ContentRendered += async (_,_) =>
        {
            if (window._engine != null) return;
            var startup = clock.Elapsed.TotalMilliseconds;
            try { await window.Measure(settings, startup, args[0], args.Skip(1).FirstOrDefault(a => a != "saver") ?? ""); }
            catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
            window.Close();
        };
        app.Run(window);
        return Environment.ExitCode;
    }

    private async Task Measure(AppSettings settings, double startup, string file, string quality)
    {
        using var process = Process.GetCurrentProcess();
        var handle = new WindowInteropHelper(this).Handle;
        var before = Win.GetForegroundWindow();
        var load = await SystemLoad();
        BenchQuality(quality);
        _engine = new ControllerEngine(settings);
        _frameTimer.Start();
        if (settings.MemorySaver) _ = SettleAfterStartupAsync();

        // Written by the drawing thread and by the window; read when nothing is recorded any more.
        var shown = new List<long>(8192); var costs = new List<double>(8192); var recording = false; var first = 0L;
        PadStudio.Presented = () => { var now = Stopwatch.GetTimestamp(); if (first == 0) first = now; if (recording) shown.Add(now); };
        PadStudio.Cost = ms => { if (Volatile.Read(ref recording)) lock (costs) costs.Add(ms); };
        var rows = new List<object>(); string adapter = "";

        async Task Phase(string mode, double warm, double seconds, int rate, Func<double, Task>? during = null)
        {
            await Task.Delay(TimeSpan.FromSeconds(warm));
            var front = Win.GetForegroundWindow() == handle;
            shown.Clear(); lock (costs) costs.Clear();
            process.Refresh();
            var cpu = process.TotalProcessorTime; var allocated = GC.GetTotalAllocatedBytes(); var collections = GC.CollectionCount(0);
            var pictures = PadStudio.Pictures; var canvases = PadStudio.Canvases;
            var rss = new List<double>(); var own = new List<double>(); var commit = new List<double>();
            var timer = Stopwatch.StartNew(); Volatile.Write(ref recording, true);
            while (timer.Elapsed.TotalSeconds < seconds)
            {
                if (during != null) await during(timer.Elapsed.TotalSeconds); else await Task.Delay(100);
                process.Refresh();
                var (all, mine, committed) = Memory();
                rss.Add(all); own.Add(mine); commit.Add(committed);
                front &= Win.GetForegroundWindow() == handle;
            }
            Volatile.Write(ref recording, false);
            var took = timer.Elapsed.TotalSeconds; process.Refresh();
            if (PadStudio.Adapter.Length > 0) adapter = PadStudio.Adapter;
            var gaps = shown.Zip(shown.Skip(1), (a, b) => (b - a) * 1000d / Stopwatch.Frequency).ToList();
            double[] spent; lock (costs) spent = [.. costs];
            var gc = GC.GetGCMemoryInfo(); var status = _engine!.Frame.Status;
            const double MiB = 1048576;
            rows.Add(new
            {
                mode, seconds = took, samples = rss.Count, inFront = front, targetRate = rate,
                pixels = Model.IsVisible ? Model.PixelsNow : 0,
                picturesPerSecond = (PadStudio.Pictures - pictures) / took, picturesDrawn = PadStudio.Pictures - pictures, canvasesMade = PadStudio.Canvases - canvases,
                frameMs = Spread(gaps), drawMs = Spread(spent),
                // A picture that comes more than half an interval late leaves a gap on the screen.
                lateFrames = rate > 0 ? gaps.Count(g => g > 1500d / rate) : 0, latePct = rate > 0 && gaps.Count > 0 ? 100d * gaps.Count(g => g > 1500d / rate) / gaps.Count : 0,
                cpuPct = 100 * (process.TotalProcessorTime - cpu).TotalSeconds / took / Environment.ProcessorCount,
                allocKiBPerSecond = (GC.GetTotalAllocatedBytes() - allocated) / 1024d / took, gen0PerMinute = (GC.CollectionCount(0) - collections) * 60 / took,
                // Resident: every page in memory, also code shared with other programs. Private: only this program's, as in Task Manager.
                meanMiB = rss.Average() / MiB, maxMiB = rss.Max() / MiB, privateMeanMiB = own.Average() / MiB, privateMaxMiB = own.Max() / MiB, commitMaxMiB = commit.Max() / MiB,
                residentUnder150MB = Under(rss, 150e6), residentUnder150MiB = Under(rss, 150 * MiB), privateUnder150MB = Under(own, 150e6), privateUnder150MiB = Under(own, 150 * MiB),
                gcHeapMiB = gc.HeapSizeBytes / MiB, gcCommittedMiB = gc.TotalCommittedBytes / MiB,
                status.Connected, status.Transport, status.VirtualConnected, status.Reports, status.PollHz, status.Timing,
            });
        }
        async Task<double> UntilShown(Action act, double wait = 5)
        {
            first = 0; var from = Stopwatch.GetTimestamp(); act();
            while (first == 0 && Stopwatch.GetElapsedTime(from).TotalSeconds < wait) await Task.Delay(1);
            return first == 0 ? -1 : (first - from) * 1000d / Stopwatch.Frequency;
        }
        void Move(bool on) => _previewTestUntil = on ? DateTime.UtcNow.AddMinutes(2) : default;

        Navigation.SelectedIndex = 0; ShowModel(false);
        await Phase("controls", 4, 6, 0);
        ShowModel(true); Move(true);
        await Phase("3d-preview", 3, 8, 30);

        // The same in the foreground, which Windows does not give to everyone who asks. inFront says whether it did.
        ComeForward(handle);
        await Phase("3d-front", 2, 8, 60);
        // As many pixels as on a screen without scaling.
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        TiltView.Sharper = 1 / scale; Model.Finish();
        await Phase("3d-front-100pct", 1.5, 5, 60);
        TiltView.Sharper = 1; Model.Finish();
        // Its edge is dragged back and forth.
        await Phase("3d-resize", 1, 5, 60, async t => { Width = 1200 - 200 * Math.Abs(Math.IEEERemainder(t, 2)); await Task.Delay(30); });
        Width = 1200;
        if (before != 0) Win.SetForegroundWindow(before);

        // Nobody sees it.
        Topmost = false;
        var cover = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Topmost = true, ShowActivated = false, ShowInTaskbar = false,
            Left = 0, Top = 0, Width = SystemParameters.PrimaryScreenWidth, Height = SystemParameters.PrimaryScreenHeight, Background = System.Windows.Media.Brushes.Black,
            WindowStartupLocation = WindowStartupLocation.Manual };
        cover.Show();
        await Phase("3d-covered", 2, 4, 0);
        double uncovered = await UntilShown(() => { cover.Close(); Topmost = true; });
        WindowState = WindowState.Minimized;
        await Phase("3d-minimized", 2, 4, 0);
        double restored = await UntilShown(() => WindowState = WindowState.Normal);

        // At rest for longer than the graphics driver keeps its memory, and back.
        Move(false);
        await Phase("3d-at-rest", 11, 3, 0);
        var released = PadStudio.Adapter.Length == 0;
        Navigation.SelectedIndex = 4;
        await Phase("studio", 2, 5, 0);
        Navigation.SelectedIndex = 0;
        await Task.Delay(500);
        double woken = await UntilShown(() => Move(true));
        Move(false);

        var screen = new Display { Size = (short)Marshal.SizeOf<Display>() }; Win.EnumDisplaySettings(null, -1, ref screen);
        File.WriteAllText(file, JsonSerializer.Serialize(new
        {
            startupMs = startup,
            conditions = new
            {
                when = DateTime.Now.ToString("s"), os = Environment.OSVersion.VersionString, processors = Environment.ProcessorCount, screen = $"{screen.Width}x{screen.Height}", refreshHz = screen.Hz,
                scalingPct = scale * 100, windowDip = $"{ActualWidth:0}x{ActualHeight:0}", adapter, software = adapter == "software", power = SystemParameters.PowerLineStatus.ToString(),
                systemLoadPctBefore = load, quality = quality.Length > 0 ? quality : "auto", reducedMotion = !Motion, memorySaver = settings.MemorySaver,
            },
            // Until the first picture after it was away, and whether the graphics device had really been given back.
            back = new { uncoveredMs = uncovered, restoredMs = restored, afterRestMs = woken, releasedAtRest = released },
            rows,
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    private void BenchQuality(string quality)
    {
        ModelQualityBox.SelectedIndex = quality switch { "low" => 1, "high" => 2, _ => 0 };
        PadStudio.Prefer((PadLevel)ModelQualityBox.SelectedIndex, 0);
    }

    private static object? Spread(IReadOnlyCollection<double> values)
    {
        if (values.Count == 0) return null;
        var sorted = values.Order().ToArray();
        double At(double p) => sorted[Math.Clamp((int)Math.Ceiling(p * sorted.Length) - 1, 0, sorted.Length - 1)];
        return new { count = sorted.Length, mean = sorted.Average(), p50 = At(.5), p95 = At(.95), p99 = At(.99), max = sorted[^1] };
    }
    private static double Under(List<double> samples, double limit) => 100d * samples.Count(s => s < limit) / samples.Count;

    private static async Task<double> SystemLoad()
    {
        Win.GetSystemTimes(out var idle, out var kernel, out var user); await Task.Delay(1000); Win.GetSystemTimes(out var idle2, out var kernel2, out var user2);
        double all = kernel2 - kernel + user2 - user; // the kernel's time has the idle time in it
        return all > 0 ? 100 * (1 - (idle2 - idle) / all) : double.NaN;
    }

    private static void ComeForward(nint window)
    {
        if (Win.SetForegroundWindow(window) && Win.GetForegroundWindow() == window) return;
        // Joined to the thread that has the input now, it may hand it over.
        uint mine = Win.GetCurrentThreadId(), theirs = Win.GetWindowThreadProcessId(Win.GetForegroundWindow(), 0);
        if (theirs == 0 || !Win.AttachThreadInput(mine, theirs, true)) return;
        Win.BringWindowToTop(window); Win.SetForegroundWindow(window);
        Win.AttachThreadInput(mine, theirs, false);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MemoryCounters
    {
        public uint cb, PageFaultCount;
        public nuint PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage,
            QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage,
            PrivateUsage, PrivateWorkingSetSize, SharedCommitUsage;
    }
    private static (double Resident, double Own, double Commit) Memory() =>
        Win.GetProcessMemoryInfo(-1, out var c, (uint)Marshal.SizeOf<MemoryCounters>()) ? (c.WorkingSetSize, c.PrivateWorkingSetSize, c.PrivateUsage) : (double.NaN, double.NaN, double.NaN);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct Display
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        public short Version, Driver, Size, Extra; public int Fields, X, Y, Turned, Fixed; public short Colour, Duplex, YResolution, TrueType, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form;
        public short Pixels; public int Bits, Width, Height, Flags, Hz, A, B, C, D, E, F, G, H;
    }
}

internal static class Win
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplaySettingsW")] internal static extern bool EnumDisplaySettings(string? device, int mode, ref MainWindow.Display about);
    [DllImport("kernel32.dll", EntryPoint = "K32GetProcessMemoryInfo")] internal static extern bool GetProcessMemoryInfo(nint process, out MainWindow.MemoryCounters counters, uint size);
    [DllImport("kernel32.dll")] internal static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32.dll")] internal static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] internal static extern bool BringWindowToTop(nint window);
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint window, nint process);
    [DllImport("user32.dll")] internal static extern bool AttachThreadInput(uint from, uint to, bool attach);
}

internal static class Bench
{
    [STAThread] public static int Main(string[] args) => MainWindow.Benchmark(args);
}
