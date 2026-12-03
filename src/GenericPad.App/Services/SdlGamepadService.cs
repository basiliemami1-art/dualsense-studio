using System.Runtime.InteropServices;
using GenericPad.App.Models;

namespace GenericPad.App.Services;

// Owned by ControllerEngine's input thread. UI and feedback callbacks never access SDL.
public sealed class SdlGamepadService : IDisposable
{
    private nint _gamepad;
    private bool _initialized;
    private bool _passthrough;
    private bool _motion;
    private long _nextScan;
    public bool IsConnected => _gamepad != 0 && SDL_GamepadConnected(_gamepad);
    public uint SelectedId { get; private set; }
    public string DeviceName { get; private set; } = "DualSense";
    public string LastError { get; private set; } = "";
    public bool SupportsRumble { get; private set; }
    public bool SupportsLed { get; private set; }
    public bool IsBluetooth { get; private set; }
    public bool HasGyro { get; private set; }
    public bool HasAccel { get; private set; }
    /// <summary>Back buttons and Fn keys (DualSense Edge).</summary>
    public bool HasEdgeButtons { get; private set; }
    /// <summary>HID interface path of the open controller (SDL's HIDAPI driver), for the audio lane.</summary>
    public string Path { get; private set; } = "";
    /// <summary>For a Bluetooth DualSense, SDL reads its address from the pairing report ("a0-ab-51-…").</summary>
    public string Serial { get; private set; } = "";
    public List<(uint Id, string Name)> Devices { get; } = [];

    public void Initialize()
    {
        if (_passthrough || _initialized) return;
        try
        {
            SDL_SetHint("SDL_JOYSTICK_HIDAPI_PS5", "1");
            SDL_SetHint("SDL_JOYSTICK_ENHANCED_REPORTS", "auto");
            SDL_SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");
            _initialized = SDL_Init(0x00002000);
            if (!_initialized) { LastError = Error(); return; }
            SDL_SetGamepadEventsEnabled(false);
            SDL_SetJoystickEventsEnabled(false);
            RefreshDevices();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        { LastError = ex.Message; Dispose(); }
    }

    public bool CopyStateTo(PadState state)
    {
        state.Reset();
        if (_passthrough || !_initialized) return false;
        SDL_UpdateGamepads();
        if (_gamepad != 0 && !IsConnected) CloseDevice();
        if (Environment.TickCount64 >= _nextScan)
        {
            _nextScan = Environment.TickCount64 + 1500;
            RefreshDevices();
        }
        if (!IsConnected) return false;
        state.LeftX = Axis(SDL_GetGamepadAxis(_gamepad, 0)); state.LeftY = -Axis(SDL_GetGamepadAxis(_gamepad, 1));
        state.RightX = Axis(SDL_GetGamepadAxis(_gamepad, 2)); state.RightY = -Axis(SDL_GetGamepadAxis(_gamepad, 3));
        state.LeftTrigger = Trigger(SDL_GetGamepadAxis(_gamepad, 4)); state.RightTrigger = Trigger(SDL_GetGamepadAxis(_gamepad, 5));
        state.A = Button(0); state.B = Button(1); state.X = Button(2); state.Y = Button(3);
        state.Back = Button(4); state.Guide = Button(5); state.Start = Button(6);
        state.LeftThumb = Button(7); state.RightThumb = Button(8);
        state.LeftShoulder = Button(9); state.RightShoulder = Button(10);
        state.Up = Button(11); state.Down = Button(12); state.Left = Button(13); state.Right = Button(14);
        state.Touchpad = Button(20);
        state.Mic = Button(15);
        state.RightBack = Button(16); state.LeftBack = Button(17); state.RightFn = Button(18); state.LeftFn = Button(19);
        return true;
    }

    public void RefreshDevices()
    {
        Devices.Clear();
        if (!_initialized) return;
        var ids = SDL_GetGamepads(out var count);
        if (ids == 0) return;
        try
        {
            for (var i = 0; i < count; i++)
            {
                var id = unchecked((uint)Marshal.ReadInt32(ids, i * sizeof(uint)));
                // PS5 and Edge only: an emulated Xbox can never feed back into itself.
                if (SDL_GetRealGamepadTypeForID(id) != 6) continue;
                // Nor the bridge's virtual DualSense: whatever GenericPad wrote there would loop back to the real pad.
                var virtualPath = DualSenseBridge.VirtualPath;
                if (virtualPath.Length > 0 && string.Equals(Marshal.PtrToStringUTF8(SDL_GetGamepadPathForID(id)), virtualPath, StringComparison.OrdinalIgnoreCase)) continue;
                Devices.Add((id, Marshal.PtrToStringUTF8(SDL_GetGamepadNameForID(id)) ?? "DualSense"));
            }
        }
        finally { SDL_free(ids); }
        if (!IsConnected && Devices.Count > 0) SelectDevice(Devices[0].Id);
    }

    public bool SelectDevice(uint id)
    {
        if (!_initialized || !Devices.Any(d => d.Id == id)) return false;
        if (SelectedId == id && IsConnected) return true;
        var pad = SDL_OpenGamepad(id);
        if (pad == 0) { LastError = Error(); return false; }
        CloseDevice();
        _gamepad = pad;
        SelectedId = id;
        DeviceName = Devices.First(d => d.Id == id).Name;
        var props = SDL_GetGamepadProperties(pad);
        SupportsRumble = SDL_GetBooleanProperty(props, "SDL.joystick.cap.rumble", false);
        SupportsLed = SDL_GetBooleanProperty(props, "SDL.joystick.cap.rgb_led", false);
        IsBluetooth = SDL_GetGamepadConnectionState(pad) == 2;
        Path = Marshal.PtrToStringUTF8(SDL_GetGamepadPath(pad)) ?? "";
        Serial = Marshal.PtrToStringUTF8(SDL_GetGamepadSerial(pad)) ?? "";
        HasGyro = SDL_GamepadHasSensor(pad, SensorGyro);
        HasAccel = SDL_GamepadHasSensor(pad, SensorAccel);
        HasEdgeButtons = SDL_GamepadHasButton(pad, 16) && SDL_GamepadHasButton(pad, 19);
        ApplyMotion();
        LastError = "";
        return true;
    }

    public (string Battery, string Connection) GetPowerInfo()
    {
        if (!IsConnected) return ("—", "قطع");
        var power = SDL_GetGamepadPowerInfo(_gamepad, out var percent);
        var battery = percent is >= 0 and <= 100 ? $"{percent}٪" : "نامشخص";
        if (power == 3) battery += " · شارژ";
        else if (power == 4) battery = "شارژ کامل";
        else if (power == 2) battery = "بدون باتری";
        var connection = SDL_GetGamepadConnectionState(_gamepad) switch { 1 => "USB", 2 => "Bluetooth", _ => "نامشخص" };
        return (battery, connection);
    }

    /// <summary>Battery percent (-1 = unknown) and whether it is charging or full.</summary>
    public (int Percent, bool Charging) GetBattery()
    {
        if (!IsConnected) return (-1, false);
        var power = SDL_GetGamepadPowerInfo(_gamepad, out var percent);
        return (power is 1 or 3 or 4 && percent is >= 0 and <= 100 ? percent : -1, power is 3 or 4);
    }

    public bool Rumble(ushort low, ushort high, uint durationMs)
    {
        if (!IsConnected || !SupportsRumble) return false;
        var ok = SDL_RumbleGamepad(_gamepad, low, high, durationMs);
        if (!ok) LastError = Error();
        return ok;
    }

    public bool SetLightbar(int color)
    {
        if (!IsConnected || !SupportsLed || color == 0) return false;
        var rgb = color switch { 2 => (83, 230, 182), 3 => (150, 100, 255), 4 => (0, 0, 0), _ => (45, 100, 255) };
        return SDL_SetGamepadLED(_gamepad, (byte)rgb.Item1, (byte)rgb.Item2, (byte)rgb.Item3);
    }

    public bool SetPlayerLights(int profile)
    {
        if (!IsConnected) return false;
        var report = DualSenseEffects.PlayerLights(profile);
        return SDL_SendGamepadEffect(_gamepad, report, report.Length);
    }

    /// <summary>The mute button's light: on while the microphone is muted.</summary>
    public bool SetMuteLight(bool muted)
    {
        if (!IsConnected) return false;
        var report = DualSenseEffects.MuteLight(muted);
        return SDL_SendGamepadEffect(_gamepad, report, report.Length);
    }

    public bool SetAdaptiveTriggers(int mode, TriggerZone left = default, TriggerZone right = default) =>
        SetTriggerEffects(DualSenseEffects.TriggerPreset(mode, left, right));

    /// <summary>A 47-byte DualSense effects block that only touches the trigger effects.</summary>
    public bool SetTriggerEffects(byte[] report)
    {
        if (!IsConnected) return false;
        var ok = SDL_SendGamepadEffect(_gamepad, report, report.Length);
        if (!ok) LastError = Error();
        return ok;
    }

    /// <summary>Sensors only run while gyro aiming wants them; they keep the Bluetooth link in full-report mode.</summary>
    public void SetMotionEnabled(bool enabled)
    {
        if (_motion == enabled) return;
        _motion = enabled;
        ApplyMotion();
    }

    /// <summary>Latest gyro (rad/s: pitch, yaw, roll) and accelerometer (m/s², gravity included) samples.</summary>
    public bool ReadMotion(float[] gyro, float[] accel, out bool hasAccel)
    {
        hasAccel = false;
        if (!_motion || !HasGyro || !IsConnected || !SDL_GetGamepadSensorData(_gamepad, SensorGyro, gyro, 3)) return false;
        hasAccel = HasAccel && SDL_GetGamepadSensorData(_gamepad, SensorAccel, accel, 3);
        return true;
    }

    private void ApplyMotion()
    {
        if (_gamepad == 0) return;
        if (HasGyro) SDL_SetGamepadSensorEnabled(_gamepad, SensorGyro, _motion);
        if (HasAccel) SDL_SetGamepadSensorEnabled(_gamepad, SensorAccel, _motion);
    }

    public void SetPassthrough(bool enabled)
    {
        if (_passthrough == enabled) return;
        if (enabled) Dispose();
        _passthrough = enabled;
        if (!enabled) Initialize();
    }

    private void CloseDevice()
    {
        if (_gamepad != 0)
        {
            if (IsConnected) { Rumble(0, 0, 0); SetAdaptiveTriggers(0); }
            SDL_CloseGamepad(_gamepad);
        }
        _gamepad = 0; SelectedId = 0; SupportsRumble = SupportsLed = IsBluetooth = HasGyro = HasAccel = HasEdgeButtons = false; Path = Serial = "";
    }

    public void Dispose()
    {
        CloseDevice();
        if (_initialized) SDL_Quit();
        _initialized = false;
        Devices.Clear();
    }

    private const int SensorAccel = 1, SensorGyro = 2;
    private bool Button(int button) => SDL_GetGamepadButton(_gamepad, button);
    private static double Axis(short value) => value >= 0 ? value / 32767d : value / 32768d;
    private static double Trigger(short value) => Math.Clamp(value / 32767d, 0, 1);
    private static string Error() => Marshal.PtrToStringUTF8(SDL_GetError()) ?? "SDL error";

    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_Init(uint flags);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern void SDL_Quit();
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_SetHint([MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern void SDL_SetGamepadEventsEnabled([MarshalAs(UnmanagedType.I1)] bool enabled);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern void SDL_SetJoystickEventsEnabled([MarshalAs(UnmanagedType.I1)] bool enabled);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern nint SDL_GetGamepads(out int count);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern int SDL_GetRealGamepadTypeForID(uint id);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern nint SDL_GetGamepadNameForID(uint id);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern nint SDL_OpenGamepad(uint id);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern void SDL_CloseGamepad(nint pad);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_GamepadConnected(nint pad);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern void SDL_UpdateGamepads();
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern short SDL_GetGamepadAxis(nint pad, int axis);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_GetGamepadButton(nint pad, int button);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_RumbleGamepad(nint pad, ushort low, ushort high, uint duration);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern int SDL_GetGamepadPowerInfo(nint pad, out int percent);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern int SDL_GetGamepadConnectionState(nint pad);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern uint SDL_GetGamepadProperties(nint pad);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern nint SDL_GetGamepadPath(nint pad);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern nint SDL_GetGamepadSerial(nint pad);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern nint SDL_GetGamepadPathForID(uint id);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_GamepadHasSensor(nint pad, int type);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_GamepadHasButton(nint pad, int button);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_SetGamepadSensorEnabled(nint pad, int type, [MarshalAs(UnmanagedType.I1)] bool enabled);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_GetGamepadSensorData(nint pad, int type, [Out] float[] data, int count);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_GetBooleanProperty(uint props, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.I1)] bool defaultValue);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_SetGamepadLED(nint pad, byte red, byte green, byte blue);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_SendGamepadEffect(nint pad, byte[] data, int size);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern nint SDL_GetError();
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern void SDL_free(nint memory);
}
