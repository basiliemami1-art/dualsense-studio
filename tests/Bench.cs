using System.Diagnostics;
using System.Windows;
using System.Text.Json;
using System.IO;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;

namespace DualSenseStudio.App;
public partial class MainWindow
{
    [STAThread]
    public static int Benchmark(string[] args)
    {
        var clock = Stopwatch.StartNew();
        var app = new App();
        app.InitializeComponent();
        var settings = new AppSettings(Language:"en", AutoNativeForGames:false, BluetoothBridge:false,
            CheckForUpdates:false, PadMicrophone:false, HeadphoneAuto:false, MuteButtonMic:false);
        var window = new MainWindow(settings) { Width=1200, Height=760, ShowActivated=false, ShowInTaskbar=false,
            Topmost=true }; // covered by another window it would rightly draw nothing, and nothing would be measured
        window.ContentRendered += async (_,_) =>
        {
            if (window._engine != null) return;
            var startup = clock.Elapsed.TotalMilliseconds;
            using var process = Process.GetCurrentProcess();
            window._engine = new ControllerEngine(settings);
            window._frameTimer.Start();
            _ = window.SettleAfterStartupAsync();
            var rows = new List<object>();
            foreach (var mode in new[] {"controls", "3d-preview", "studio"})
            {
                window.Navigation.SelectedIndex = mode=="studio" ? 4 : 0;
                window.ShowModel(mode!="controls");
                window._previewTestUntil = mode=="3d-preview"? DateTime.UtcNow.AddMinutes(1):default;
                await Task.Delay(4000);
                var cpu = process.TotalProcessorTime;
                var allocated = GC.GetTotalAllocatedBytes();
                var collections = GC.CollectionCount(0);
                var pictures = Controls.Pad.PadStudio.Pictures;
                var timer = Stopwatch.StartNew();
                var rss = new List<double>();
                var priv = new List<double>();
                for (int i=0;i<50;i++)
                {
                    await Task.Delay(200);
                    process.Refresh();
                    rss.Add(process.WorkingSet64 / 1048576d);
                    priv.Add(PrivateWorkingSet() / 1048576d);
                }
                var gc = GC.GetGCMemoryInfo();
                var status = window._engine.Frame.Status;
                rows.Add(new { mode, seconds=timer.Elapsed.TotalSeconds, samples=rss.Count,
                    picturesPerSecond=(Controls.Pad.PadStudio.Pictures-pictures)/timer.Elapsed.TotalSeconds,
                    meanMiB=rss.Average(), maxMiB=rss.Max(),
                    // Task Manager's "Memory" column: pages only this process uses (DLL code shared with others excluded).
                    privateMeanMiB=priv.Average(), privateMaxMiB=priv.Max(),
                    gcHeapMiB=gc.HeapSizeBytes/1048576d, gcCommittedMiB=gc.TotalCommittedBytes/1048576d,
                    allocKiBPerSecond=(GC.GetTotalAllocatedBytes()-allocated)/1024d/timer.Elapsed.TotalSeconds, gen0PerMinute=(GC.CollectionCount(0)-collections)*60/timer.Elapsed.TotalSeconds,
                    cpuPct=100*(process.TotalProcessorTime-cpu).TotalSeconds/timer.Elapsed.TotalSeconds/Environment.ProcessorCount,
                    status.Connected,status.Transport,status.VirtualConnected,status.Reports,status.PollHz,status.Timing });
            }
            File.WriteAllText(args[0], JsonSerializer.Serialize(new { startupMs=startup, rows }, new JsonSerializerOptions { WriteIndented=true }));
            window.Close();
        };
        return app.Run(window);
    }
}

public partial class MainWindow
{
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MemoryCounters
    {
        public uint cb, PageFaultCount;
        public nuint PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage,
            QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage,
            PrivateUsage, PrivateWorkingSetSize, SharedCommitUsage;
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint="K32GetProcessMemoryInfo")]
    private static extern bool GetProcessMemoryInfo(nint process, out MemoryCounters counters, uint size);
    private static double PrivateWorkingSet()
    {
        var size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MemoryCounters>();
        return GetProcessMemoryInfo(Process.GetCurrentProcess().Handle, out var c, size) ? c.PrivateWorkingSetSize : double.NaN;
    }
}

internal static class Bench
{
    [STAThread] public static int Main(string[] args) => MainWindow.Benchmark(args);
}
