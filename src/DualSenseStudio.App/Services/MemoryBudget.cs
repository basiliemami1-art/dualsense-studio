using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DualSenseStudio.App.Services;

internal static class MemoryBudget
{
    // A soft working-set request. Leave existing hard limits and the OS minimum untouched.
    private const uint MaxHardEnabled = 4, MaxHardDisabled = 8;
    private const int PreferredBytes = 100 * 1024 * 1024;
    [DllImport("kernel32.dll")]
    private static extern bool GetProcessWorkingSetSizeEx(nint process, out nuint low, out nuint high, out uint flags);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSizeEx(nint process, nuint low, nuint high, uint flags);

    internal static bool CanSettle(EngineFrame frame) =>
        frame.Status is { Native:false, Keyboard:false, Game:"", Second:false, FeedbackCount:0 } &&
        frame.Pad.IsNeutral && frame.Raw.IsNeutral && frame.Audio?.Streaming != true;

    internal static void ReleaseStartupData()
    {
        GC.Collect(2, GCCollectionMode.Aggressive, blocking:true, compacting:true);
        using var process = Process.GetCurrentProcess();
        if (process.WorkingSet64 <= PreferredBytes ||
            !GetProcessWorkingSetSizeEx(process.Handle, out var low, out _, out var flags) ||
            low >= PreferredBytes || (flags & MaxHardEnabled) != 0) return;
        if (!SetProcessWorkingSetSizeEx(process.Handle, low, PreferredBytes, MaxHardDisabled))
            AppLog.Warn($"Working set preference unavailable ({Marshal.GetLastWin32Error()}).");
    }
}
