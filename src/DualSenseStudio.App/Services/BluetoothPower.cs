using System.Runtime.InteropServices;
using DualSenseStudio.App.Models;
using Microsoft.Win32.SafeHandles;

namespace DualSenseStudio.App.Services;

/// <summary>
/// Turns a Bluetooth DualSense off by dropping its Bluetooth link (IOCTL_BTH_DISCONNECT_DEVICE on the
/// PC's radio), which the controller answers by powering down, like holding its PS button. Its address
/// comes from SDL's serial, the HID serial string Windows reports for Bluetooth devices, or the pad's
/// pairing report 0x09. Nothing is written to the controller.
/// </summary>
public static class BluetoothPower
{
    private const uint DisconnectDevice = 0x41000C;

    /// <summary>"a0:ab:51:12:34:56", "a0-ab-51-12-34-56" or "a0ab51123456" as a 48-bit address.</summary>
    public static ulong? ParseAddress(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var hex = new string(text.Where(c => c is not (':' or '-' or ' ')).ToArray());
        return hex.Length == 12 && ulong.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var value) && value != 0 ? value : null;
    }

    /// <summary>Pairing report 0x09: the pad's own address in bytes 1-6, least significant first.</summary>
    public static ulong? FromPairingReport(ReadOnlySpan<byte> report)
    {
        if (report.Length < 7 || report[0] != 0x09) return null;
        ulong value = 0;
        for (var i = 6; i >= 1; i--) value = value << 8 | report[i];
        return value == 0 ? null : value;
    }

    public static string Format(ulong address) =>
        string.Join(":", Enumerable.Range(0, 6).Select(i => ((byte)(address >> (40 - 8 * i))).ToString("X2")));

    public static ulong? AddressOf(string hidPath, string? sdlSerial)
    {
        if (ParseAddress(sdlSerial) is { } fromSdl) return fromSdl;
        using (var query = HidNative.Open(hidPath, 0, overlapped: false))
        {
            if (!query.IsInvalid)
            {
                var buffer = new byte[256];
                if (HidD_GetSerialNumberString(query, buffer, buffer.Length)
                    && ParseAddress(System.Text.Encoding.Unicode.GetString(buffer).TrimEnd('\0')) is { } fromSerial) return fromSerial;
            }
        }
        using var device = HidNative.Open(hidPath, HidNative.GenericRead | HidNative.GenericWrite, overlapped: false);
        if (device.IsInvalid || !HidNative.Caps(device, out var caps) || caps.FeatureReportByteLength < 7) return null;
        var feature = new byte[caps.FeatureReportByteLength];
        feature[0] = 0x09;
        return HidNative.HidD_GetFeature(device, feature, feature.Length) ? FromPairingReport(feature) : null;
    }

    /// <summary>Number of Bluetooth radios Windows reports (0 = Bluetooth off or absent).</summary>
    public static int Radios() { var count = 0; ForEachRadio(_ => { count++; return false; }); return count; }

    public static bool TurnOff(string hidPath, string? sdlSerial, out string error)
    {
        error = "";
        if (AddressOf(hidPath, sdlSerial) is not { } address) { error = "نشانی بلوتوث دسته خوانده نشد."; return false; }
        var lastError = 0;
        var done = ForEachRadio(radio =>
        {
            var target = address;
            if (DeviceIoControl(radio, DisconnectDevice, ref target, sizeof(ulong), IntPtr.Zero, 0, out _, IntPtr.Zero)) return true;
            lastError = Marshal.GetLastWin32Error();
            return false;
        });
        if (!done) error = lastError == 0 ? "رادیوی بلوتوث ویندوز پیدا نشد." : $"ویندوز اتصال بلوتوث دسته را قطع نکرد (خطای {lastError}).";
        else BridgeLog.Write($"Bluetooth pad {Format(address)} turned off from DualSense Studio");
        return done;
    }

    // Calls action for each radio until it returns true; true if one did.
    private static bool ForEachRadio(Func<IntPtr, bool> action)
    {
        var parameters = new FindRadioParams { Size = (uint)Marshal.SizeOf<FindRadioParams>() };
        var find = BluetoothFindFirstRadio(ref parameters, out var radio);
        if (find == IntPtr.Zero) return false;
        try
        {
            do
            {
                try { if (action(radio)) return true; }
                finally { CloseHandle(radio); }
            } while (BluetoothFindNextRadio(find, out radio));
            return false;
        }
        finally { BluetoothFindRadioClose(find); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct FindRadioParams { public uint Size; }
    [DllImport("bthprops.cpl", SetLastError = true)] private static extern IntPtr BluetoothFindFirstRadio(ref FindRadioParams parameters, out IntPtr radio);
    [DllImport("bthprops.cpl", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool BluetoothFindNextRadio(IntPtr find, out IntPtr radio);
    [DllImport("bthprops.cpl", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool BluetoothFindRadioClose(IntPtr find);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(IntPtr device, uint code, ref ulong input, int inputSize, IntPtr output, int outputSize, out int returned, IntPtr overlapped);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("hid.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetSerialNumberString(SafeFileHandle device, [Out] byte[] buffer, int length);
}

/// <summary>Whether a player touched the pad: a button, or a stick or trigger moved past a small deadband.</summary>
public static class PadActivity
{
    private const double Axis = .1;
    private const int RawAxis = 24;

    public static bool Moved(PadState from, PadState now) =>
        from.A != now.A || from.B != now.B || from.X != now.X || from.Y != now.Y || from.Up != now.Up || from.Down != now.Down
        || from.Left != now.Left || from.Right != now.Right || from.Start != now.Start || from.Back != now.Back || from.Guide != now.Guide
        || from.LeftShoulder != now.LeftShoulder || from.RightShoulder != now.RightShoulder || from.LeftThumb != now.LeftThumb
        || from.RightThumb != now.RightThumb || from.Touchpad != now.Touchpad
        || Math.Abs(from.LeftX - now.LeftX) > Axis || Math.Abs(from.LeftY - now.LeftY) > Axis || Math.Abs(from.RightX - now.RightX) > Axis
        || Math.Abs(from.RightY - now.RightY) > Axis || Math.Abs(from.LeftTrigger - now.LeftTrigger) > Axis || Math.Abs(from.RightTrigger - now.RightTrigger) > Axis;

    /// <summary>USB input report 0x01: sticks 1-4, triggers 5-6, buttons 8-10.</summary>
    public static bool Moved(ReadOnlySpan<byte> from, ReadOnlySpan<byte> now)
    {
        if (from.Length < 11 || now.Length < 11) return true;
        for (var i = 1; i <= 6; i++) if (Math.Abs(from[i] - now[i]) > RawAxis) return true;
        return from[8] != now[8] || from[9] != now[9] || from[10] != now[10];
    }

    /// <summary>USB status byte 53: battery level 0-10 in the low nibble, 1 charging / 2 full in the high one.</summary>
    public static (int Percent, bool Charging) Battery(byte status) =>
        (Math.Min(100, (status & 0x0F) * 10 + 5), (status >> 4) is 1 or 2);
}
