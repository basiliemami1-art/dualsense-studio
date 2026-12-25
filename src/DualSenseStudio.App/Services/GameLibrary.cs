using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace DualSenseStudio.App.Services;

/// <summary>
/// One game the app has seen. Mode: 0 = automatic, 1 = always native DualSense, 2 = always the virtual
/// Xbox pad. Profile: the profile slot (0-3) to switch to while it runs, -1 = leave the profile alone.
/// Learned: 0 = not known yet, 1 = the game drove the DualSense itself, 2 = it ignored the DualSense.
/// NoSmart: smart haptics stays out of this one, until the player says otherwise. Fit: what it learned about it.
/// </summary>
public sealed record GameEntry(string Exe, int Mode = 0, int Profile = -1, int Learned = 0, DateTime LastPlayed = default, string Evidence = "", string CoverPath = "", bool NoSmart = false,
    Models.SmartCalibration? Fit = null);

/// <summary>%AppData%\DualSenseStudio\games.json: what was learned and chosen per game. Thread-safe.</summary>
public sealed class GameLibrary : IDisposable
{
    public static string DefaultPath { get; } = Path.Combine(AppPaths.DataDir, "games.json");
    private readonly string _path;
    private readonly object _lock = new();
    private readonly Dictionary<string, GameEntry> _games = new(StringComparer.OrdinalIgnoreCase);
    private readonly bool _background;
    private bool _dirty, _writing;
    private Task _pending = Task.CompletedTask;
    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true };
    public string BackupPath => Path.ChangeExtension(_path, ".bak.json");
    public string LoadNote { get; private set; } = "";
    public string LastError { get; private set; } = "";
    public event Action? Changed;
    public event Action<string>? SaveFailed;

    public GameLibrary(string? path = null, bool background = false)
    {
        _path = Path.GetFullPath(path ?? DefaultPath);
        _background = background;
        var games = Read(_path, true);
        if (games == null && File.Exists(BackupPath))
        {
            games = Read(BackupPath, false);
            if (games != null) LoadNote = "کتابخانهٔ بازی‌ها از پشتیبان بازیابی شد.";
        }
        foreach (var game in games ?? []) _games[game.Exe] = game;
    }

    private GameEntry[]? Read(string path, bool preserve)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var entries = JsonSerializer.Deserialize<GameEntry[]>(File.ReadAllBytes(path));
            if (entries == null || entries.Any(g => g == null || string.IsNullOrWhiteSpace(g.Exe))) throw new JsonException();
            return entries;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            LoadNote = "خواندن کتابخانهٔ بازی‌ها ممکن نشد.";
            if (preserve && ex is JsonException)
            {
                try { File.Move(path, Path.ChangeExtension(path, $".corrupt-{Guid.NewGuid():N}.json")); }
                catch (Exception io) when (io is IOException or UnauthorizedAccessException) { LastError = io.Message; }
            }
            return null;
        }
    }

    public GameEntry? Get(string exe) { lock (_lock) return _games.GetValueOrDefault(exe); }
    public bool Contains(string exe) { lock (_lock) return _games.ContainsKey(exe); }
    public GameEntry[] All
    {
        get
        {
            GameEntry[] copy;
            lock (_lock) copy = [.. _games.Values];
            return [.. copy.OrderByDescending(g => g.LastPlayed)];
        }
    }

    public GameEntry Update(string exe, Func<GameEntry, GameEntry> change)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(exe);
        GameEntry updated;
        lock (_lock)
        {
            var current = _games.GetValueOrDefault(exe) ?? new GameEntry(exe);
            updated = change(current) with { Exe = current.Exe };
            if (updated == current && _games.ContainsKey(exe) && !_dirty) return current;
            _games[exe] = updated;
            _dirty = true;
        }
        Schedule();
        return updated;
    }

    public void Forget(string exe)
    {
        lock (_lock) { if (!_games.Remove(exe)) return; _dirty = true; }
        Schedule();
    }

    // Only the writer touches disk. Mutations arriving during a write become the next snapshot.
    private void Schedule()
    {
        lock (_lock)
        {
            if (_writing || !_dirty) return;
            _writing = true;
            if (_background) { _pending = Task.Run(Drain); return; }
        }
        Drain();
    }

    private void Drain()
    {
        while (true)
        {
            GameEntry[] entries;
            lock (_lock)
            {
                if (!_dirty) { _writing = false; return; }
                entries = [.. _games.Values];
                _dirty = false;
            }
            var temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(entries, Format));
                if (File.Exists(_path))
                {
                    // Never rotate a broken or inaccessible file over a known good backup.
                    if (Read(_path, true) != null) File.Replace(temp, _path, BackupPath);
                    else if (!File.Exists(_path)) File.Move(temp, _path);
                    else throw new IOException("Library could not be backed up.");
                }
                else File.Move(temp, _path);
                LastError = "";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                lock (_lock) { LastError = ex.Message; _dirty = true; _writing = false; }
                SaveFailed?.Invoke(ex.Message);
                return;
            }
            Changed?.Invoke();
        }
    }

    public bool Flush(int timeoutMs = 3000)
    {
        Schedule();
        Task task;
        lock (_lock) task = _pending;
        if (!task.Wait(timeoutMs)) return false;
        lock (_lock) return !_dirty && !_writing;
    }

    public void Dispose() { if (!Flush()) AppLog.Warn("Game library still unsaved: " + LastError); }
}

/// <summary>What to do for a game, from what the user chose, what is known and what was learned.</summary>
public static class GamePolicy
{
    /// <summary>Foreground time a probe gives a game to drive the virtual DualSense.</summary>
    public const int ProbeMs = 30000;
    /// <summary>A probe whose virtual DualSense never came up gives up after this long.</summary>
    public const int ProbeStartMs = 20000;

    /// <summary>Mode 0 = the global setting, 1 = native, 2 = compatibility; Probe = native for a trial.</summary>
    public readonly record struct Decision(int Mode, string Note, bool Probe = false)
    {
        private readonly string? _note = Note;
        /// <summary>Never null, also for default(Decision), which means "no game, nothing decided".</summary>
        public string Note { get => _note ?? ""; init => _note = value; }
    }

    public static Decision Decide(GameEntry entry, bool knownDualSenseGame, bool learn, bool canProbe) => entry switch
    {
        { Mode: 1 } => new(1, "بومی · انتخاب شما"),
        { Mode: 2 } => new(2, "سازگاری · انتخاب شما"),
        _ when knownDualSenseGame => new(1, "بومی · پشتیبانی شناخته‌شدهٔ DualSense"),
        _ when !learn => new(0, ""),
        { Learned: 1 } => new(1, "بومی · آموخته"),
        { Learned: 2 } => new(2, "سازگاری · آموخته"),
        _ when canProbe => new(1, "در حال آزمایش پشتیبانی DualSense", Probe: true),
        _ => new(0, ""),
    };

    /// <summary>The game sent the virtual DualSense an output report or haptics since <paramref name="from"/>.</summary>
    public static bool Drove(GameDrive from, GameDrive now) =>
        from.Session == now.Session && (now.Commands > from.Commands || now.HapticMs > from.HapticMs);

    /// <summary>
    /// How a game used the virtual DualSense since <paramref name="from"/>: 0 not at all, 1 only plain rumble
    /// or lights (what a pad taken over by Steam Input or an Xbox-style game gets), 2 its DualSense
    /// features (haptics, trigger effects or the speaker).
    /// </summary>
    public static int Use(GameDrive from, GameDrive now)
    {
        if (from.Session != now.Session) return 0;
        if (now.HapticMs > from.HapticMs || now.TriggerEffects > from.TriggerEffects || now.SpeakerMs > from.SpeakerMs) return 2;
        return now.Commands > from.Commands ? 1 : 0;
    }

    public static string Describe(GameEntry entry) => entry.Learned switch
    {
        1 => $"از DualSense استفاده می‌کند{(entry.Evidence.Length > 0 ? $" ({Loc.T(entry.Evidence)})" : "")}",
        2 => "از DualSense استفاده نکرد",
        _ => "هنوز آزموده نشده",
    };
}

/// <summary>
/// Which game is in front, polled once a second on its own thread: the foreground window's process when it
/// is a known game, one already in the library, or a full-screen window that is not a browser, player or
/// Windows component. A game stays tracked (Foreground = false) while it runs in the background.
/// </summary>
public sealed class GameTracker : IDisposable
{
    public sealed record Tracked(string Exe = "", int Pid = 0, bool Foreground = false);

    private readonly Func<string, bool> _isGame;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _stop = new();
    private readonly string _windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private Tracked _current = new();

    public Tracked Current => Volatile.Read(ref _current);

    /// <param name="isGame">Executable name (no ".exe") that counts as a game even when windowed.</param>
    public GameTracker(Func<string, bool> isGame)
    {
        _isGame = isGame;
        _thread = new Thread(Run) { IsBackground = true, Name = "Game tracker", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    private void Run()
    {
        while (!_stop.Wait(300))
        {
            try { Volatile.Write(ref _current, Poll(Current)); }
            catch { /* a process that vanished mid-query is picked up next second */ }
        }
    }

    private Tracked Poll(Tracked previous)
    {
        var window = GetForegroundWindow();
        GetWindowThreadProcessId(window, out var pid);
        return Next(previous, (int)pid, pid == 0 ? null : ImagePath((int)pid), () => IsFullScreen(window), IsRunning);
    }

    /// <summary>What is tracked after one more look: the game in front, else the last one for as long as it is open.</summary>
    internal Tracked Next(Tracked previous, int pid, string? path, Func<bool> fullScreen, Func<int, string, bool> running)
    {
        if (pid != 0 && pid != Environment.ProcessId && path != null)
        {
            var exe = Path.GetFileNameWithoutExtension(path);
            if (!HapticMonitor.NotGames.Contains(exe) && !path.StartsWith(_windows, StringComparison.OrdinalIgnoreCase)
                && (_isGame(exe) || fullScreen()))
                return new(exe, pid, true);
        }
        return previous.Pid != 0 && running(previous.Pid, previous.Exe) ? previous with { Foreground = false } : new();
    }

    private static bool IsFullScreen(IntPtr window)
    {
        if (!GetWindowRect(window, out var rect)) return false;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(window, 2), ref info)) return false;
        var m = info.Monitor;
        return rect.Left <= m.Left && rect.Top <= m.Top && rect.Right >= m.Right && rect.Bottom >= m.Bottom;
    }

    internal static string? ImagePath(int pid)
    {
        var process = OpenProcess(0x1000, false, (uint)pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (process == IntPtr.Zero) return null;
        try
        {
            var buffer = new StringBuilder(1024);
            var size = buffer.Capacity;
            return QueryFullProcessImageName(process, 0, buffer, ref size) ? buffer.ToString(0, size) : null;
        }
        finally { CloseHandle(process); }
    }

    /// <summary>Whether one of the processes that started this one (up to six levels up) has this executable name.</summary>
    internal static bool StartedBy(int pid, string exe)
    {
        var snapshot = CreateToolhelp32Snapshot(2, 0); // TH32CS_SNAPPROCESS
        if (snapshot == new IntPtr(-1)) return false;
        try
        {
            var processes = new Dictionary<uint, (uint Parent, string Name)>();
            var entry = new ProcessEntry { Size = Marshal.SizeOf<ProcessEntry>() };
            for (var ok = Process32First(snapshot, ref entry); ok; ok = Process32Next(snapshot, ref entry))
                processes[entry.ProcessId] = (entry.ParentProcessId, entry.ExeFile);
            var current = (uint)pid;
            for (var depth = 0; depth <= 6 && processes.TryGetValue(current, out var process); depth++)
            {
                if (depth > 0 && Path.GetFileNameWithoutExtension(process.Name).Equals(exe, StringComparison.OrdinalIgnoreCase)) return true;
                current = process.Parent;
            }
            return false;
        }
        finally { CloseHandle(snapshot); }
    }

    private static bool IsRunning(int pid, string exe)
    {
        try { using var process = Process.GetProcessById(pid); return !process.HasExited && process.ProcessName.Equals(exe, StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    public void Dispose()
    {
        _stop.Set();
        if (_thread.Join(1500)) _stop.Dispose();
        else AppLog.Warn("Game tracker shutdown timed out.");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public int Size; public uint Usage, ProcessId; public nint DefaultHeapId; public uint ModuleId, Threads, ParentProcessId;
        public int PriorityClassBase; public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExeFile;
    }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32FirstW")] private static extern bool Process32First(IntPtr snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32NextW")] private static extern bool Process32Next(IntPtr snapshot, ref ProcessEntry entry);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "QueryFullProcessImageNameW")]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
