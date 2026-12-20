using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Microsoft.Win32;

namespace DualSenseStudio.App.Services;

public sealed record HapticOptions(string ExtraGames = "", bool ManageLevels = false, int HapticLevel = 100, int SpeakerLevel = 100);

public sealed record HapticReport(AudioEndpointInfo? Endpoint = null, string Game = "", bool GameFromAudio = false,
    bool MonoAudio = false, string[]? Conflicts = null, bool Steam = false, float PeakLeft = 0, float PeakRight = 0,
    string Error = "");

/// <summary>
/// Watches what native DualSense haptics depend on, on its own MTA thread: the controller's USB
/// audio channels, games that drive them, Windows settings and tools that hide or virtualize the
/// controller. It only reads devices, except the opt-in channel levels.
/// </summary>
public sealed class HapticMonitor : IDisposable
{
    // PC titles with native DualSense support (Data/games.json plus the user's own file). Unlisted games
    // are still found through their haptic audio stream (USB); users can add executables for Bluetooth play.
    public static string[] KnownGames => GameCatalog.Current.NativeGames;
    // Apps that play sound or go full screen without being games (browsers, players, launchers, tools).
    internal static readonly HashSet<string> NotGames = new(GameCatalog.Current.NotGames, StringComparer.OrdinalIgnoreCase);
    private static string[] Tools => GameCatalog.Current.Tools;

    private readonly ConcurrentQueue<string> _messages = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private volatile bool _stop;
    private HapticOptions _options = new();
    private HapticReport _report = new();
    private HashSet<string> _games = Games("");
    private string _gamesSource = "";
    private (string Id, int Haptic, int Speaker) _appliedLevels;
    private int _gamePid;
    private string _game = "";
    private bool _gameFromAudio;
    private int _levelsChanged;

    public HapticReport Current => Volatile.Read(ref _report);
    public bool TryReadMessage(out string? message) => _messages.TryDequeue(out message);

    public HapticMonitor()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "DualSense haptic monitor" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public void Configure(HapticOptions options)
    {
        var previous = Interlocked.Exchange(ref _options, options);
        if (previous.ManageLevels != options.ManageLevels || previous.HapticLevel != options.HapticLevel || previous.SpeakerLevel != options.SpeakerLevel)
        { Volatile.Write(ref _levelsChanged, 1); _wake.Set(); }
    }

    /// <summary>Executable names without path or ".exe": built-in titles plus one entry per line, comma or semicolon.</summary>
    public static HashSet<string> Games(string extra)
    {
        var set = new HashSet<string>(KnownGames, StringComparer.OrdinalIgnoreCase);
        foreach (var item in extra.Split(['\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var name = item.Trim('"', ' ');
            name = name[(Math.Max(name.LastIndexOf('\\'), name.LastIndexOf('/')) + 1)..];
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
            if (name.Length > 0) set.Add(name);
        }
        return set;
    }

    private void Run()
    {
        using var audio = new HapticAudio();
        var nextProbe = 0L;
        var error = "";
        while (!_stop)
        {
            var now = Environment.TickCount64;
            try
            {
                if (now >= nextProbe || Interlocked.Exchange(ref _levelsChanged, 0) != 0)
                {
                    Probe(audio);
                    nextProbe = now + 1000;
                    error = "";
                }
                var (left, right) = Current.Endpoint?.HasHapticChannels == true ? audio.HapticPeaks() : (0f, 0f);
                var report = Current;
                if (Math.Abs(report.PeakLeft - left) > .004 || Math.Abs(report.PeakRight - right) > .004)
                    Volatile.Write(ref _report, report with { PeakLeft = left, PeakRight = right });
            }
            catch (Exception ex)
            {
                // A device unplugged mid-call invalidates every interface; start over on the next probe.
                audio.Dispose();
                _appliedLevels = default;
                if (ex.Message != error) { error = ex.Message; _messages.Enqueue($"بررسی صدای هپتیک DualSense ناموفق بود: {ex.Message}"); }
                Volatile.Write(ref _report, Current with { Endpoint = null, PeakLeft = 0, PeakRight = 0, Error = ex.Message });
                nextProbe = now + 3000;
            }
            _wake.WaitOne(Current.Endpoint?.HasHapticChannels == true ? 50 : 1000);
        }
    }

    private void Probe(HapticAudio audio)
    {
        var options = Volatile.Read(ref _options);
        if (!ReferenceEquals(options.ExtraGames, _gamesSource)) { _games = Games(options.ExtraGames); _gamesSource = options.ExtraGames; }
        var processes = Snapshot(_processes);
        var endpoint = audio.Probe();
        if (endpoint?.HasHapticChannels == true && options.ManageLevels)
        {
            var wanted = (endpoint.Id, options.HapticLevel, options.SpeakerLevel);
            if (wanted != _appliedLevels)
            {
                _appliedLevels = wanted;
                if (!audio.SetLevels(options.SpeakerLevel / 100f, options.HapticLevel / 100f, out var perChannel))
                    _messages.Enqueue("تنظیم شدت هپتیک DualSense در ویندوز پذیرفته نشد.");
                else if (!perChannel)
                    _messages.Enqueue("ویندوز کانال‌های دسته را جداگانه تنظیم نکرد؛ حجم کل دسته روی شدت هپتیک تنظیم شد.");
                endpoint = audio.Probe();
            }
        }
        else _appliedLevels = default;

        DetectGame(audio, endpoint, processes);
        var names = new HashSet<string>(processes.Values, StringComparer.OrdinalIgnoreCase);
        var conflicts = Tools.Where(names.Contains).ToList();
        if (HidHideHidesSony()) conflicts.Add("HidHide");
        Volatile.Write(ref _report, Current with
        {
            Endpoint = endpoint, Game = _game, GameFromAudio = _gameFromAudio, MonoAudio = MonoAudio(),
            Conflicts = Current.Conflicts is { } previous && conflicts.SequenceEqual(previous) ? previous : conflicts.ToArray(),
            Steam = names.Contains("steam"), Error = "",
            PeakLeft = endpoint?.HasHapticChannels == true ? Current.PeakLeft : 0,
            PeakRight = endpoint?.HasHapticChannels == true ? Current.PeakRight : 0,
        });
    }

    // A detected game stays detected until its process exits, even while it streams silence or is paused.
    private void DetectGame(HapticAudio audio, AudioEndpointInfo? endpoint, Dictionary<int, string> processes)
    {
        if (_gamePid != 0 && (!processes.TryGetValue(_gamePid, out var name) || !name.Equals(_game, StringComparison.OrdinalIgnoreCase)))
        { _gamePid = 0; _game = ""; _gameFromAudio = false; }
        if (_gamePid != 0) return;
        foreach (var (pid, process) in processes)
            if (_games.Contains(process)) { _gamePid = pid; _game = process; _gameFromAudio = false; return; }
        // With the controller as default output every app plays there, so a stream proves nothing.
        if (endpoint is not { HasHapticChannels: true, IsDefault: false }) return;
        foreach (var pid in audio.ActiveSessionProcesses())
            if (pid != Environment.ProcessId && processes.TryGetValue((int)pid, out var process) && !NotGames.Contains(process))
            { _gamePid = (int)pid; _game = process; _gameFromAudio = true; return; }
    }

    // Toolhelp reads just process names. Process.GetProcesses also materialises every thread.
    private readonly Dictionary<int,string> _processes = new();

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public uint Size, Usage, Pid;
        public nuint Heap;
        public uint Module, Threads, Parent;
        public int Priority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
    }
    [DllImport("kernel32.dll")]
    private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", ExactSpelling=true)]
    private static extern bool Process32FirstW(SafeFileHandle handle, ref ProcessEntry entry);
    [DllImport("kernel32.dll", ExactSpelling=true)]
    private static extern bool Process32NextW(SafeFileHandle handle, ref ProcessEntry entry);

    internal static Dictionary<int,string> Snapshot(Dictionary<int,string> result)
    {
        result.Clear();
        using var handle = CreateToolhelp32Snapshot(2, 0);
        var item = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>(), Name = "" };
        if (!handle.IsInvalid && Process32FirstW(handle, ref item))
        {
            do
            {
                string name = item.Name;
                result[(int)item.Pid] = name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
            } while (Process32NextW(handle, ref item));
            return result;
        }
        // Fallback for environments that disallow a Toolhelp snapshot.
        foreach (var process in Process.GetProcesses())
        {
            try { result[process.Id] = process.ProcessName; }
            catch (InvalidOperationException) { }
            finally { process.Dispose(); }
        }
        return result;
    }

    private static bool MonoAudio()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Multimedia\Audio");
            return key?.GetValue("AccessibilityMonoMixState") is int value && value != 0;
        }
        catch { return false; }
    }

    // Installed alone is harmless; warn only when an active HidHide list names a Sony (VID 054C) device.
    private static bool HidHideHidesSony()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\HidHide\Parameters");
            if (key == null || key.GetValue("Active") is int active && active == 0) return false;
            return key.GetValueNames().Any(name => key.GetValue(name) is string[] items
                && items.Any(item => item.Contains("054C", StringComparison.OrdinalIgnoreCase)));
        }
        catch { return false; }
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        if (_thread.Join(2500)) _wake.Dispose();
        else AppLog.Warn("Haptic monitor shutdown timed out.");
    }
}
