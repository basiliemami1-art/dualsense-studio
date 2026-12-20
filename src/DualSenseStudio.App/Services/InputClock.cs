using System.Runtime.InteropServices;

namespace DualSenseStudio.App.Services;

// Per-process high-resolution wait; no busy spinning or system-wide timer changes.
internal sealed class InputClock : IDisposable
{
    private readonly nint _timer = CreateWaitableTimerEx(0, null, 2, 0x1F0003);
    public void Wait(double milliseconds)
    {
        if (milliseconds <= 0) return;
        if (_timer != 0)
        {
            var due = -(long)Math.Max(1, milliseconds * 10000);
            if (SetWaitableTimer(_timer, ref due, 0, 0, 0, false))
            { WaitForSingleObject(_timer, 100); return; }
        }
        Thread.Sleep(Math.Max(1, (int)Math.Ceiling(milliseconds)));
    }
    public void Dispose() { if (_timer != 0) CloseHandle(_timer); }

    /// <summary>Registers the calling thread with MMCSS ("Games", "Pro Audio") so the scheduler favours it under load.</summary>
    public static nint Prioritize(string task) => AvSetMmThreadCharacteristics(task, out _);
    public static void Restore(nint handle) { if (handle != 0) AvRevertMmThreadCharacteristics(handle); }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWaitableTimerEx(nint attributes, string? name, uint flags, uint access);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWaitableTimer(nint timer, ref long due, int period, nint routine, nint arg, [MarshalAs(UnmanagedType.Bool)] bool resume);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(nint handle, uint milliseconds);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseHandle(nint handle);
    [DllImport("avrt.dll", EntryPoint = "AvSetMmThreadCharacteristicsW", CharSet = CharSet.Unicode)] private static extern nint AvSetMmThreadCharacteristics(string task, out uint index);
    [DllImport("avrt.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool AvRevertMmThreadCharacteristics(nint handle);
}
