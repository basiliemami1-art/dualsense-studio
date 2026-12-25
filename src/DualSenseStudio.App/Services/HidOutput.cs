using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DualSenseStudio.App.Services;

/// <summary>A controller's way in: its output reports. Write: false with the Windows error when it did not get there.</summary>
internal interface IPadOutput : IDisposable
{
    bool Write(ReadOnlySpan<byte> report, int timeoutMs, out int error);
}

/// <summary>A controller's way out, with the feature reports it answers (null: no answer).</summary>
internal interface IPadInput : IPadReports
{
    string Path { get; }
    byte[]? GetFeature(byte id);
}

/// <summary>
/// A second, write-only handle to a Bluetooth DualSense's HID interface. SDL (or the bridge's reader)
/// keeps its own handle; HID allows both because each opens it shared. Writes are overlapped with a
/// timeout so a controller that walks away never stalls the caller, and serialized across threads.
/// </summary>
internal sealed class HidOutput : IPadOutput
{
    public const int BluetoothReportLength = Ds5Bluetooth.AudioLength;
    private readonly SafeFileHandle _handle;
    private readonly nint _buffer, _overlapped;
    private readonly byte[] _staging;
    private readonly ManualResetEvent _done = new(false);
    private readonly object _lock = new();
    private bool _disposed;

    public string Path { get; }
    public int ReportLength { get; }

    /// <param name="handle">Opened overlapped, for writing; owned from here on.</param>
    internal HidOutput(string path, SafeFileHandle handle, int length)
    {
        Path = path; _handle = handle; ReportLength = length;
        _staging = new byte[length];
        _buffer = Marshal.AllocHGlobal(length);
        _overlapped = Marshal.AllocHGlobal(Marshal.SizeOf<NativeOverlapped>());
    }

    /// <summary>The DualSense / Edge Bluetooth interface: the preferred path when it is one, otherwise the first found.</summary>
    public static HidOutput? OpenBluetoothDualSense(string? preferred, out string error)
    {
        var path = HidNative.FindBluetoothDualSense(preferred);
        if (path == null) { error = "DualSense بلوتوثی در فهرست HID ویندوز پیدا نشد."; return null; }
        var handle = HidNative.Open(path, HidNative.GenericWrite, overlapped: true);
        if (!handle.IsInvalid) { error = ""; return new HidOutput(path, handle, BluetoothReportLength); }
        error = $"باز کردن مسیر HID دسته ناموفق بود (خطای {Marshal.GetLastWin32Error()}); برنامه‌ای مثل HidHide یا DS4Windows ممکن است آن را انحصاری کرده باشد.";
        handle.Dispose();
        return null;
    }

    /// <summary>
    /// Sends one output report, zero-padded to the interface's report length (as hidapi does). Once closed it says so
    /// instead of throwing: the audio lane and the player's settings write from threads of their own.
    /// </summary>
    public bool Write(ReadOnlySpan<byte> report, int timeoutMs, out int error)
    {
        lock (_lock)
        {
            if (_disposed) { error = 6; return false; } // ERROR_INVALID_HANDLE
            error = 0;
            Array.Clear(_staging);
            report[..Math.Min(report.Length, ReportLength)].CopyTo(_staging);
            Marshal.Copy(_staging, 0, _buffer, ReportLength);
            _done.Reset();
            Marshal.StructureToPtr(new NativeOverlapped { EventHandle = _done.SafeWaitHandle.DangerousGetHandle() }, _overlapped, false);
            if (!HidNative.WriteFile(_handle, _buffer, ReportLength, 0, _overlapped))
            {
                error = Marshal.GetLastWin32Error();
                if (error != HidNative.IoPending) return false;
                error = 0;
            }
            if (!_done.WaitOne(timeoutMs))
            {
                HidNative.CancelIoEx(_handle, _overlapped);
                HidNative.GetOverlappedResult(_handle, _overlapped, out _, true);
                error = 1460; // ERROR_TIMEOUT
                return false;
            }
            if (!HidNative.GetOverlappedResult(_handle, _overlapped, out var sent, false)) { error = Marshal.GetLastWin32Error(); return false; }
            if (Whole(sent, report.Length)) return true;
            error = 29; // ERROR_WRITE_FAULT
            return false;
        }
    }

    /// <summary>
    /// A part of a report is nothing the pad can read. Drivers count differently, though: the whole buffer, only the
    /// report with this id (shorter than the buffer), that without its id byte, or nothing at all.
    /// </summary>
    internal static bool Whole(int sent, int report) => sent == 0 || sent + 1 >= report;

    public void Dispose()
    {
        // Write waits for completion (or cancels and drains on timeout) under this lock.
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _handle.Dispose();
            _done.Dispose();
            Marshal.FreeHGlobal(_buffer);
            Marshal.FreeHGlobal(_overlapped);
        }
    }

    internal static bool IsBluetoothDualSense(string path) => HidNative.IsBluetoothDualSense(path);
}

/// <summary>Raw input reports and feature reports of a Bluetooth DualSense, on handles of its own.</summary>
internal sealed class HidInput : IPadInput
{
    private readonly SafeFileHandle _read, _feature;
    private int _disposed;
    private readonly nint _buffer, _overlapped;
    private readonly ManualResetEvent _done = new(false);
    private readonly int _inputLength, _featureLength;

    public string Path { get; }
    public bool Bluetooth { get; private init; }

    /// <param name="read">Opened overlapped, for reading; both handles are owned from here on.</param>
    internal HidInput(string path, SafeFileHandle read, SafeFileHandle feature, int inputLength, int featureLength)
    {
        Path = path; _read = read; _feature = feature; _inputLength = inputLength; _featureLength = featureLength;
        _buffer = Marshal.AllocHGlobal(inputLength);
        _overlapped = Marshal.AllocHGlobal(Marshal.SizeOf<NativeOverlapped>());
    }

    public static HidInput? Open(string path, out string error)
    {
        var read = HidNative.Open(path, HidNative.GenericRead | HidNative.GenericWrite, overlapped: true);
        var feature = HidNative.Open(path, HidNative.GenericRead | HidNative.GenericWrite, overlapped: false);
        if (read.IsInvalid || feature.IsInvalid || !HidNative.Caps(feature, out var caps))
        {
            error = $"خواندن ورودی دسته ممکن نشد (خطای {Marshal.GetLastWin32Error()}). اگر HidHide دسته را پنهان کرده، DualSense Studio را در فهرست Applications آن اضافه کنید.";
            read.Dispose(); feature.Dispose();
            return null;
        }
        error = "";
        return new HidInput(path, read, feature, caps.InputReportByteLength, caps.FeatureReportByteLength) { Bluetooth = true };
    }

    /// <summary>
    /// The first DualSense or Edge, wired before Bluetooth, on a handle that can only read. It keeps two reports
    /// instead of Windows' 32, so a slow reader sees the latest state. Null when there is none to open.
    /// </summary>
    public static HidInput? OpenToWatch(string skip)
    {
        foreach (var (path, bluetooth) in HidNative.DualSenses().OrderBy(p => p.Bluetooth))
        {
            if (path.Equals(skip, StringComparison.OrdinalIgnoreCase)) continue;
            var read = HidNative.Open(path, HidNative.GenericRead, overlapped: true);
            var query = HidNative.Open(path, 0, overlapped: false);
            if (!read.IsInvalid && !query.IsInvalid && HidNative.Caps(query, out var caps))
            {
                HidNative.HidD_SetNumInputBuffers(read, 2);
                return new HidInput(path, read, query, caps.InputReportByteLength, caps.FeatureReportByteLength) { Bluetooth = bluetooth };
            }
            read.Dispose(); query.Dispose();
        }
        return null;
    }

    /// <summary>Waits for the next input report; 0 on timeout, -1 when the device is gone.</summary>
    public int Read(byte[] report, int timeoutMs)
    {
        _done.Reset();
        Marshal.StructureToPtr(new NativeOverlapped { EventHandle = _done.SafeWaitHandle.DangerousGetHandle() }, _overlapped, false);
        if (!HidNative.ReadFile(_read, _buffer, _inputLength, 0, _overlapped) && Marshal.GetLastWin32Error() != HidNative.IoPending) return -1;
        if (!_done.WaitOne(timeoutMs))
        {
            HidNative.CancelIoEx(_read, _overlapped);
            HidNative.GetOverlappedResult(_read, _overlapped, out _, true);
            return 0;
        }
        if (!HidNative.GetOverlappedResult(_read, _overlapped, out var count, false)) return -1;
        count = Math.Min(count, report.Length);
        Marshal.Copy(_buffer, report, 0, count);
        return count;
    }

    /// <summary>Feature report as the pad answers it over Bluetooth (id first, CRC at the end), or null.</summary>
    public byte[]? GetFeature(byte id)
    {
        var buffer = new byte[Math.Max(_featureLength, 64)];
        buffer[0] = id;
        return HidNative.HidD_GetFeature(_feature, buffer, buffer.Length) ? buffer : null;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        if (!_read.IsInvalid && !_read.IsClosed) HidNative.CancelIoEx(_read, 0);
        _read.Dispose(); _feature.Dispose();
        _done.Dispose();
        Marshal.FreeHGlobal(_buffer);
        Marshal.FreeHGlobal(_overlapped);
    }
}

internal static class HidNative
{
    public const uint GenericRead = 0x80000000, GenericWrite = 0x40000000;
    public const int IoPending = 997;
    private const uint ShareReadWrite = 3, OpenExisting = 3, Overlapped = 0x40000000;

    public static SafeFileHandle Open(string path, uint access, bool overlapped) =>
        CreateFile(path, access, ShareReadWrite, 0, OpenExisting, overlapped ? Overlapped : 0, 0);

    /// <summary>SDL's path when it is a Bluetooth DualSense, otherwise the first one found.</summary>
    public static string? FindBluetoothDualSense(string? preferred)
    {
        foreach (var path in Candidates(preferred))
            if (IsBluetoothDualSense(path)) return path;
        return null;
    }

    /// <summary>A wired DualSense (054C:0CE6 with the 48-byte USB output report), such as the virtual one.</summary>
    public static string? FindWiredDualSense() => WiredDualSenses().FirstOrDefault();

    /// <summary>Every wired DualSense HID interface (054C:0CE6 with USB-sized output reports), real or virtual.</summary>
    public static List<string> WiredDualSenses()
    {
        var found = new List<string>();
        foreach (var path in Candidates(null))
        {
            using var handle = Open(path, 0, overlapped: false);
            if (handle.IsInvalid) continue;
            var attributes = new HiddAttributes { Size = Marshal.SizeOf<HiddAttributes>() };
            if (HidD_GetAttributes(handle, ref attributes) && attributes.VendorId == 0x054C && attributes.ProductId == 0x0CE6
                && Caps(handle, out var caps) && caps.OutputReportByteLength is > 0 and < HidOutput.BluetoothReportLength)
                found.Add(path);
        }
        return found;
    }

    /// <summary>Every DualSense and Edge gamepad interface, real or virtual, and whether it is the Bluetooth one.</summary>
    public static List<(string Path, bool Bluetooth)> DualSenses()
    {
        var found = new List<(string, bool)>();
        foreach (var path in Candidates(null))
        {
            using var handle = Open(path, 0, overlapped: false);
            if (handle.IsInvalid) continue;
            var attributes = new HiddAttributes { Size = Marshal.SizeOf<HiddAttributes>() };
            if (HidD_GetAttributes(handle, ref attributes) && attributes.VendorId == 0x054C && attributes.ProductId is (0x0CE6 or 0x0DF2)
                && Caps(handle, out var caps) && caps.OutputReportByteLength > 0)
                found.Add((path, caps.OutputReportByteLength >= HidOutput.BluetoothReportLength));
        }
        return found;
    }

    /// <summary>
    /// Windows lists a DualSense, but none can be opened: HidHide hides it from this program. (It is hidden per
    /// program path, so a copy in another folder is a different program.) The bridge's virtual pad does not count.
    /// </summary>
    public static bool DualSenseHidden(string virtualPath) => DualSenseHidden(Candidates(null), virtualPath, path =>
    {
        using var handle = Open(path, 0, overlapped: false);
        return handle.IsInvalid ? Marshal.GetLastWin32Error() : 0;
    });

    internal static bool DualSenseHidden(IEnumerable<string> paths, string virtualPath, Func<string, int> open)
    {
        const int AccessDenied = 5;
        var hidden = false;
        foreach (var path in paths)
        {
            if (!IsDualSensePath(path) || path.Equals(virtualPath, StringComparison.OrdinalIgnoreCase)) continue;
            var error = open(path);
            if (error == 0) return false;
            hidden |= error == AccessDenied;
        }
        return hidden;
    }

    // "VID_054C&PID_0CE6" with a cable, "VID&0002054C_PID&0DF2" over Bluetooth.
    private static bool IsDualSensePath(string path) => path.Contains("054C", StringComparison.OrdinalIgnoreCase)
        && (path.Contains("0CE6", StringComparison.OrdinalIgnoreCase) || path.Contains("0DF2", StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> Candidates(string? preferred)
    {
        if (!string.IsNullOrEmpty(preferred) && preferred.StartsWith(@"\\?\", StringComparison.Ordinal)) yield return preferred;
        HidD_GetHidGuid(out var guid);
        if (CM_Get_Device_Interface_List_Size(out var length, ref guid, null, 0) != 0 || length <= 1) yield break;
        var buffer = new char[length];
        if (CM_Get_Device_Interface_List(ref guid, null, buffer, length, 0) != 0) yield break;
        foreach (var path in new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries))
            if (!path.Equals(preferred, StringComparison.OrdinalIgnoreCase)) yield return path;
    }

    // Sony VID with the DualSense or Edge PID, and the 547-byte output reports only the Bluetooth descriptor has.
    public static bool IsBluetoothDualSense(string path)
    {
        using var handle = Open(path, 0, overlapped: false);
        if (handle.IsInvalid) return false;
        var attributes = new HiddAttributes { Size = Marshal.SizeOf<HiddAttributes>() };
        if (!HidD_GetAttributes(handle, ref attributes) || attributes.VendorId != 0x054C || attributes.ProductId is not (0x0CE6 or 0x0DF2)) return false;
        return Caps(handle, out var caps) && caps.OutputReportByteLength >= HidOutput.BluetoothReportLength;
    }

    public static bool Caps(SafeFileHandle handle, out HidpCaps caps)
    {
        caps = default;
        if (!HidD_GetPreparsedData(handle, out var data)) return false;
        try { return HidP_GetCaps(data, out caps) == 0x00110000; }
        finally { HidD_FreePreparsedData(data); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct HiddAttributes { public int Size; public ushort VendorId, ProductId, VersionNumber; }
    [StructLayout(LayoutKind.Sequential)] public struct HidpCaps
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        private ushort R0, R1, R2, R3, R4, R5, R6, R7, R8, R9, R10, R11, R12, R13, R14, R15, R16;
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices, NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices, NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool WriteFile(SafeFileHandle file, nint buffer, int length, nint written, nint overlapped);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ReadFile(SafeFileHandle file, nint buffer, int length, nint read, nint overlapped);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetOverlappedResult(SafeFileHandle file, nint overlapped, out int transferred, [MarshalAs(UnmanagedType.Bool)] bool wait);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool CancelIoEx(SafeFileHandle file, nint overlapped);
    [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetAttributes(SafeFileHandle device, ref HiddAttributes attributes);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetPreparsedData(SafeFileHandle device, out nint data);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_FreePreparsedData(nint data);
    [DllImport("hid.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool HidD_GetFeature(SafeFileHandle device, [In, Out] byte[] buffer, int length);
    [DllImport("hid.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool HidD_SetNumInputBuffers(SafeFileHandle device, uint count);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(nint data, out HidpCaps caps);
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_List_SizeW", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_Interface_List_Size(out int length, ref Guid interfaceClass, string? deviceId, uint flags);
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_ListW", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_Interface_List(ref Guid interfaceClass, string? deviceId, [Out] char[] buffer, int length, uint flags);
}
