using System.Runtime.InteropServices;
namespace DualSenseStudio.App.Services;
public sealed class XInputService : IDisposable
{
    private uint? _activeIndex;
    public (bool Connected, string BatteryText) GetStatus()
    {
        for (uint i = 0; i < 4; i++)
        {
            if (XInputGetState(i, out _) != 0) continue; _activeIndex = i; var text = "متصل";
            if (XInputGetBatteryInformation(i, 0, out var b) == 0) text = b.BatteryType == 1 ? "سیمی" : b.BatteryLevel switch { 0 => "خالی", 1 => "کم", 2 => "متوسط", 3 => "پر", _ => "متصل" };
            return (true, text);
        }
        _activeIndex = null; return (false, "—");
    }
    public bool SetRumble(ushort left, ushort right) { if (_activeIndex is null) GetStatus(); return _activeIndex is uint i && XInputSetState(i, new XInputVibration { LeftMotorSpeed = left, RightMotorSpeed = right }) == 0; }
    public void Dispose() => SetRumble(0, 0);
    [StructLayout(LayoutKind.Sequential)] private struct XInputState { public uint PacketNumber; public XInputGamepad Gamepad; }
    [StructLayout(LayoutKind.Sequential)] private struct XInputGamepad { public ushort Buttons; public byte LeftTrigger, RightTrigger; public short ThumbLX, ThumbLY, ThumbRX, ThumbRY; }
    [StructLayout(LayoutKind.Sequential)] private struct XInputVibration { public ushort LeftMotorSpeed, RightMotorSpeed; }
    [StructLayout(LayoutKind.Sequential)] private struct XInputBatteryInformation { public byte BatteryType, BatteryLevel; }
    [DllImport("xinput1_4.dll")] private static extern uint XInputGetState(uint index, out XInputState state);
    [DllImport("xinput1_4.dll")] private static extern uint XInputSetState(uint index, in XInputVibration vibration);
    [DllImport("xinput1_4.dll")] private static extern uint XInputGetBatteryInformation(uint index, byte deviceType, out XInputBatteryInformation battery);
}
