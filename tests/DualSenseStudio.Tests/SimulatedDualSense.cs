using System.Collections.Concurrent;
using System.Runtime.InteropServices;

/// <summary>
/// A DualSense that exists only inside SDL (its virtual joystick driver, with Sony's vendor and product
/// ids). The app opens it like a real one, so its own SDL code runs; what it sends back is recorded.
/// Real controllers are hidden from SDL meanwhile: these tests never touch the one on the desk.
/// </summary>
internal sealed unsafe class SimulatedDualSense : IDisposable
{
    private const uint Gamepad = 0x2000;
    private const int Override = 2;
    private readonly RumbleCall _rumble;
    private readonly LedCall _led;
    private readonly EffectCall _effect;
    private readonly SensorCall _sensors;
    private readonly nint _name = Marshal.StringToCoTaskMemUTF8("Simulated DualSense");
    private nint _joystick;
    private uint _id;

    public ConcurrentQueue<(ushort Low, ushort High)> Rumble { get; } = new();
    public ConcurrentQueue<(byte R, byte G, byte B)> Light { get; } = new();
    public ConcurrentQueue<byte[]> Effects { get; } = new();
    public volatile bool SensorsOn;

    public SimulatedDualSense()
    {
        _rumble = (_, low, high) => { Rumble.Enqueue((low, high)); return true; };
        _led = (_, r, g, b) => { Light.Enqueue((r, g, b)); return true; };
        _effect = (_, data, size) => { var copy = new byte[size]; Marshal.Copy(data, copy, 0, size); Effects.Enqueue(copy); return true; };
        _sensors = (_, on) => { SensorsOn = on; return true; };
        // SDL_Quit forgets hints, but SDL falls back to these.
        foreach (var hint in Hidden) Environment.SetEnvironmentVariable(hint, "0");
        Plug();
    }

    private static readonly string[] Hidden =
        ["SDL_JOYSTICK_HIDAPI", "SDL_JOYSTICK_HIDAPI_PS5", "SDL_JOYSTICK_RAWINPUT", "SDL_JOYSTICK_WGI", "SDL_JOYSTICK_DIRECTINPUT", "SDL_JOYSTICK_GAMEINPUT", "SDL_XINPUT_ENABLED"];

    /// <summary>Also puts it back after the app restarted SDL, which drops virtual devices.</summary>
    public void Plug()
    {
        foreach (var hint in Hidden) SDL_SetHintWithPriority(hint, "0", Override);
        if (!SDL_Init(Gamepad)) throw new InvalidOperationException("SDL did not start: " + Error());
        var sensors = stackalloc Sensor[2];
        sensors[0] = new Sensor { Type = 2, Rate = 250 }; // gyro
        sensors[1] = new Sensor { Type = 1, Rate = 250 }; // accelerometer
        var desc = new Desc
        {
            Version = (uint)sizeof(Desc), Type = 1, Vendor = 0x054C, Product = 0x0CE6, Axes = 6, Buttons = 21, Sensors = 2,
            ButtonMask = (1u << 21) - 1, AxisMask = 0x3F, Name = _name, SensorList = (nint)sensors,
            Rumble = Marshal.GetFunctionPointerForDelegate(_rumble), SetLed = Marshal.GetFunctionPointerForDelegate(_led),
            SendEffect = Marshal.GetFunctionPointerForDelegate(_effect), SetSensors = Marshal.GetFunctionPointerForDelegate(_sensors),
        };
        _id = SDL_AttachVirtualJoystick(&desc);
        if (_id == 0) throw new InvalidOperationException("No virtual controller: " + Error());
        _joystick = SDL_OpenJoystick(_id);
        if (_joystick == 0) throw new InvalidOperationException("Virtual controller did not open: " + Error());
        // At rest: SDL starts a trigger axis at its middle otherwise.
        SDL_SetJoystickVirtualAxis(_joystick, 4, short.MinValue); SDL_SetJoystickVirtualAxis(_joystick, 5, short.MinValue);
    }

    public void Unplug()
    {
        if (_id == 0) return;
        SDL_CloseJoystick(_joystick);
        SDL_DetachVirtualJoystick(_id);
        _joystick = 0; _id = 0;
    }

    /// <summary>SDL alone, started and shut down, as the app does when a game takes the controller. Unplug first.</summary>
    public static void RestartSdl() { SDL_Quit(); SDL_Init(Gamepad); SDL_Quit(); }

    /// <summary>SDL was shut down by the app: the handles are gone with it.</summary>
    public void Forget() { _joystick = 0; _id = 0; }

    public void Button(int button, bool down) => SDL_SetJoystickVirtualButton(_joystick, button, down);
    public void Axis(int axis, double value) => SDL_SetJoystickVirtualAxis(_joystick, axis, (short)Math.Round(value * short.MaxValue));
    /// <summary>0 released, 1 fully pressed.</summary>
    public void Trigger(int axis, double value) => SDL_SetJoystickVirtualAxis(_joystick, axis, (short)Math.Round(value * 65535 - 32768));
    public void Motion(float x, float y, float z)
    {
        var gyro = stackalloc float[] { x, y, z };
        var gravity = stackalloc float[] { 0, 9.80665f, 0 };
        var at = SDL_GetTicksNS();
        SDL_SendJoystickVirtualSensorData(_joystick, 2, at, gyro, 3);
        SDL_SendJoystickVirtualSensorData(_joystick, 1, at, gravity, 3);
    }

    public void Dispose()
    {
        Unplug();
        SDL_Quit();
        foreach (var hint in Hidden) Environment.SetEnvironmentVariable(hint, null);
        Marshal.FreeCoTaskMem(_name);
    }

    private static string Error() => Marshal.PtrToStringUTF8(SDL_GetError()) ?? "";

    // SDL_VirtualJoystickDesc, SDL 3.4 (SDL_joystick.h).
    [StructLayout(LayoutKind.Sequential)]
    private struct Desc
    {
        public uint Version;
        public ushort Type, Padding, Vendor, Product, Axes, Buttons, Balls, Hats, Touchpads, Sensors, Padding2A, Padding2B;
        public uint ButtonMask, AxisMask;
        public nint Name, TouchpadList, SensorList, UserData, Update, SetPlayerIndex, Rumble, RumbleTriggers, SetLed, SendEffect, SetSensors, Cleanup;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Sensor { public int Type; public float Rate; }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private delegate bool RumbleCall(nint user, ushort low, ushort high);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private delegate bool LedCall(nint user, byte r, byte g, byte b);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private delegate bool EffectCall(nint user, nint data, int size);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private delegate bool SensorCall(nint user, [MarshalAs(UnmanagedType.I1)] bool on);

    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_Init(uint flags);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern void SDL_Quit();
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern nint SDL_GetError();
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern ulong SDL_GetTicksNS();
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_SetHintWithPriority([MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value, int priority);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern uint SDL_AttachVirtualJoystick(Desc* desc);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_DetachVirtualJoystick(uint id);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern nint SDL_OpenJoystick(uint id);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] private static extern void SDL_CloseJoystick(nint joystick);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_SetJoystickVirtualAxis(nint joystick, int axis, short value);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_SetJoystickVirtualButton(nint joystick, int button, [MarshalAs(UnmanagedType.I1)] bool down);
    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SDL_SendJoystickVirtualSensorData(nint joystick, int type, ulong timestamp, float* data, int count);
}
