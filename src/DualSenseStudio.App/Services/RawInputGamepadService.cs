using System.Runtime.InteropServices;
using System.Windows.Interop;
using DualSenseStudio.App.Models;

namespace DualSenseStudio.App.Services;

/// <summary>
/// Reads standard USB/Bluetooth HID gamepads through the Windows Raw Input and
/// HID parser APIs. No vendor-specific report layout or console protocol is used.
/// </summary>
public sealed class RawInputGamepadService : IDisposable
{
    private const int WmInput = 0x00FF, WmInputDeviceChange = 0x00FE;
    private const uint RidInput = 0x10000003, RidiPreparsedData = 0x20000005, RidiDeviceInfo = 0x2000000B;
    private const uint RimTypeHid = 2, RidevInputSink = 0x00000100, RidevDevNotify = 0x00002000;
    private const int HidpInput = 0, HidpSuccess = 0x00110000;
    private readonly Dictionary<nint, HidDevice> _devices = [];
    private readonly PadState _state = new();
    private HwndSource? _source;
    private nint _window;

    public bool IsConnected { get; private set; }
    public string DeviceLabel { get; private set; } = "دسته استاندارد HID";

    public void Initialize(HwndSource source)
    {
        _source = source; _window = source.Handle; source.AddHook(WndProc);
        var devices = new[]
        {
            new RawInputDevice { UsagePage = 0x01, Usage = 0x05, Flags = RidevInputSink | RidevDevNotify, Target = _window },
            new RawInputDevice { UsagePage = 0x01, Usage = 0x04, Flags = RidevInputSink | RidevDevNotify, Target = _window }
        };
        RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<RawInputDevice>());
        RefreshConnectedDevices();
    }

    public bool CopyStateTo(PadState target)
    {
        if (!IsConnected) return false;
        target.LeftX = _state.LeftX; target.LeftY = _state.LeftY; target.RightX = _state.RightX; target.RightY = _state.RightY;
        target.A = _state.A; target.B = _state.B; target.X = _state.X; target.Y = _state.Y;
        target.LeftShoulder = _state.LeftShoulder; target.RightShoulder = _state.RightShoulder;
        target.LeftTrigger = _state.LeftTrigger; target.RightTrigger = _state.RightTrigger;
        target.Up = _state.Up; target.Down = _state.Down; target.Left = _state.Left; target.Right = _state.Right;
        target.Start = _state.Start; target.Back = _state.Back;
        target.LeftThumb = _state.LeftThumb; target.RightThumb = _state.RightThumb; target.Guide = _state.Guide;
        return true;
    }

    private nint WndProc(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == WmInput) ReadInput(lParam);
        else if (message == WmInputDeviceChange) RefreshConnectedDevices();
        return 0;
    }

    private void ReadInput(nint rawHandle)
    {
        uint size = 0, headerSize = (uint)Marshal.SizeOf<RawInputHeader>();
        if (GetRawInputData(rawHandle, RidInput, null, ref size, headerSize) != 0 || size < headerSize + 8) return;
        var buffer = new byte[size];
        if (GetRawInputData(rawHandle, RidInput, buffer, ref size, headerSize) != size) return;
        var pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            var header = Marshal.PtrToStructure<RawInputHeader>(pinned.AddrOfPinnedObject());
            if (header.Type != RimTypeHid) return;
            var offset = (int)headerSize; var reportSize = BitConverter.ToUInt32(buffer, offset); var reportCount = BitConverter.ToUInt32(buffer, offset + 4);
            if (reportSize == 0 || reportCount == 0) return;
            var device = GetDevice(header.Device); if (device is null) return;
            for (var i = 0u; i < reportCount; i++)
            {
                var start = offset + 8 + (int)(i * reportSize); if (start + reportSize > buffer.Length) break;
                var report = new byte[reportSize]; Buffer.BlockCopy(buffer, start, report, 0, (int)reportSize); ParseReport(device, report);
            }
            IsConnected = true;
        }
        finally { pinned.Free(); }
    }

    private void ParseReport(HidDevice device, byte[] report)
    {
        _state.LeftX = ReadAxis(device, report, 0x30, false, _state.LeftX);
        _state.LeftY = ReadAxis(device, report, 0x31, true, _state.LeftY);
        _state.RightX = ReadAxis(device, report, 0x32, false, _state.RightX);
        _state.RightY = ReadAxis(device, report, 0x35, true, _state.RightY);
        _state.LeftTrigger = Math.Clamp((ReadAxis(device, report, 0x33, false, -1) + 1) / 2, 0, 1);
        _state.RightTrigger = Math.Clamp((ReadAxis(device, report, 0x34, false, -1) + 1) / 2, 0, 1);

        var active = ReadButtons(device, report);
        // Standard face-position mapping: bottom->A, right->B, left->X, top->Y.
        // This maps Cross/Circle/Square/Triangle by position without using a console protocol.
        _state.A = active.Contains(2); _state.B = active.Contains(3); _state.X = active.Contains(1); _state.Y = active.Contains(4);
        _state.LeftShoulder = active.Contains(5); _state.RightShoulder = active.Contains(6); _state.Back = active.Contains(9); _state.Start = active.Contains(10);
        _state.LeftThumb = active.Contains(11); _state.RightThumb = active.Contains(12); _state.Guide = active.Contains(13);

        var hat = ReadValue(device, report, 0x39);
        _state.Up = hat is 0 or 1 or 7; _state.Right = hat is 1 or 2 or 3; _state.Down = hat is 3 or 4 or 5; _state.Left = hat is 5 or 6 or 7;
    }

    private static double ReadAxis(HidDevice device, byte[] report, ushort usage, bool invert, double fallback)
    {
        var cap = FindCap(device, usage); if (cap is null || !TryRead(device, report, cap.Value, usage, out var raw)) return fallback;
        var min = cap.Value.LogicalMin; var max = cap.Value.LogicalMax; if (max <= min) return fallback;
        var normalized = Math.Clamp((raw - min) / (double)(max - min) * 2 - 1, -1, 1); return invert ? -normalized : normalized;
    }

    private static int ReadValue(HidDevice device, byte[] report, ushort usage)
    {
        var cap = FindCap(device, usage); return cap is not null && TryRead(device, report, cap.Value, usage, out var raw) ? raw : -1;
    }

    private static HidpValueCaps? FindCap(HidDevice device, ushort usage)
    {
        foreach (var cap in device.ValueCaps)
            if (cap.UsagePage == 0x01 && (cap.IsRange != 0 ? usage >= cap.UsageMin && usage <= cap.UsageMax : cap.UsageMin == usage)) return cap;
        return null;
    }
    private static bool TryRead(HidDevice device, byte[] report, HidpValueCaps cap, ushort usage, out int value)
    {
        value = 0; if (cap.ReportId != 0 && (report.Length == 0 || report[0] != cap.ReportId)) return false;
        var result = HidP_GetUsageValue(HidpInput, cap.UsagePage, cap.LinkCollection, usage, out var raw, device.PreparsedData, report, (uint)report.Length); value = unchecked((int)raw); return result == HidpSuccess;
    }

    private static HashSet<ushort> ReadButtons(HidDevice device, byte[] report)
    {
        var list = new UsageAndPage[128]; uint length = (uint)list.Length;
        if (HidP_GetUsagesEx(HidpInput, 0, list, ref length, device.PreparsedData, report, (uint)report.Length) != HidpSuccess) return [];
        return list.Take((int)length).Where(x => x.UsagePage == 0x09).Select(x => x.Usage).ToHashSet();
    }

    private HidDevice? GetDevice(nint handle)
    {
        if (_devices.TryGetValue(handle, out var cached)) return cached;
        uint size = 0; GetRawInputDeviceInfo(handle, RidiPreparsedData, nint.Zero, ref size); if (size == 0) return null;
        var ppd = Marshal.AllocHGlobal((int)size);
        if (GetRawInputDeviceInfo(handle, RidiPreparsedData, ppd, ref size) == uint.MaxValue || HidP_GetCaps(ppd, out var caps) != HidpSuccess) { Marshal.FreeHGlobal(ppd); return null; }
        var count = caps.NumberInputValueCaps; var values = new HidpValueCaps[Math.Max(1, (int)count)];
        if (count > 0 && HidP_GetValueCaps(HidpInput, values, ref count, ppd) != HidpSuccess) values = [];
        else if (count < values.Length) Array.Resize(ref values, count);
        var device = new HidDevice(ppd, values); _devices[handle] = device; return device;
    }

    private void RefreshConnectedDevices()
    {
        uint count = 0; var listSize = (uint)Marshal.SizeOf<RawInputDeviceList>(); GetRawInputDeviceList(null, ref count, listSize);
        if (count == 0) { IsConnected = false; return; }
        var list = new RawInputDeviceList[count]; if (GetRawInputDeviceList(list, ref count, listSize) == uint.MaxValue) return;
        IsConnected = list.Any(item => IsGamepad(item.Device));
    }

    private static bool IsGamepad(nint handle)
    {
        var info = new RidDeviceInfo { Size = (uint)Marshal.SizeOf<RidDeviceInfo>() }; uint size = info.Size;
        return GetRawInputDeviceInfoInfo(handle, RidiDeviceInfo, ref info, ref size) != uint.MaxValue && info.Type == RimTypeHid && info.UsagePage == 0x01 && info.Usage is 0x04 or 0x05;
    }

    public void Dispose()
    {
        if (_source != null) _source.RemoveHook(WndProc);
        foreach (var device in _devices.Values) if (device.PreparsedData != 0) Marshal.FreeHGlobal(device.PreparsedData);
        _devices.Clear();
    }

    private sealed record HidDevice(nint PreparsedData, HidpValueCaps[] ValueCaps);
    [StructLayout(LayoutKind.Sequential)] private struct RawInputDevice { public ushort UsagePage, Usage; public uint Flags; public nint Target; }
    [StructLayout(LayoutKind.Sequential)] private struct RawInputDeviceList { public nint Device; public uint Type; }
    [StructLayout(LayoutKind.Sequential)] private struct RawInputHeader { public uint Type, Size; public nint Device, WParam; }
    [StructLayout(LayoutKind.Sequential)] private struct UsageAndPage { public ushort Usage, UsagePage; }
    [StructLayout(LayoutKind.Sequential)] private struct RidDeviceInfo { public uint Size, Type, VendorId, ProductId, VersionNumber; public ushort UsagePage, Usage; private ulong Reserved; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct HidpCaps
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        private ushort R0,R1,R2,R3,R4,R5,R6,R7,R8,R9,R10,R11,R12,R13,R14,R15,R16;
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices, NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices, NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct HidpValueCaps
    {
        public ushort UsagePage; public byte ReportId, IsAlias; public ushort BitField, LinkCollection, LinkUsage, LinkUsagePage;
        public byte IsRange, IsStringRange, IsDesignatorRange, IsAbsolute, HasNull, Reserved;
        public ushort BitSize, ReportCount, R0,R1,R2,R3,R4; public uint UnitsExp, Units; public int LogicalMin, LogicalMax, PhysicalMin, PhysicalMax;
        public ushort UsageMin, UsageMax, StringMin, StringMax, DesignatorMin, DesignatorMax, DataIndexMin, DataIndexMax;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices(RawInputDevice[] devices, uint count, uint size);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint GetRawInputData(nint input, uint command, byte[]? data, ref uint size, uint headerSize);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint GetRawInputDeviceList([Out] RawInputDeviceList[]? list, ref uint count, uint size);
    [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW", SetLastError = true)] private static extern uint GetRawInputDeviceInfo(nint device, uint command, nint data, ref uint size);
    [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW", SetLastError = true)] private static extern uint GetRawInputDeviceInfoInfo(nint device, uint command, ref RidDeviceInfo data, ref uint size);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(nint preparsedData, out HidpCaps caps);
    [DllImport("hid.dll")] private static extern int HidP_GetValueCaps(int reportType, [Out] HidpValueCaps[] valueCaps, ref ushort valueCapsLength, nint preparsedData);
    [DllImport("hid.dll")] private static extern int HidP_GetUsageValue(int reportType, ushort usagePage, ushort linkCollection, ushort usage, out uint usageValue, nint preparsedData, byte[] report, uint reportLength);
    [DllImport("hid.dll")] private static extern int HidP_GetUsagesEx(int reportType, ushort linkCollection, [Out] UsageAndPage[] buttonList, ref uint usageLength, nint preparsedData, byte[] report, uint reportLength);
}
