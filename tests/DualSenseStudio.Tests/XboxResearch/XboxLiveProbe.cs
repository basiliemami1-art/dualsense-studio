using System.Diagnostics;
using System.Runtime.InteropServices;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;

/// <summary>
/// --xbox: plugs the virtual Xbox Series pad into Windows for real (usbip-win2), then reads it back the
/// way games do: XInput state and rumble, and Windows.Gaming.Input trigger rumble. Unplugs it at the end.
/// </summary>
internal static class XboxLiveProbe
{
    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState { public uint Packet; public ushort Buttons; public byte LeftTrigger, RightTrigger; public short LX, LY, RX, RY; }
    [StructLayout(LayoutKind.Sequential)]
    private struct XInputVibration { public ushort Left, Right; }
    [DllImport("xinput1_4.dll")] private static extern int XInputGetState(int user, out XInputState state);
    [DllImport("xinput1_4.dll")] private static extern int XInputSetState(int user, ref XInputVibration vibration);

    public static async Task Run(string[] args)
    {
        // --vid 0E6F --pid 02A4 --security: try another identity or metadata variant.
        string? Arg(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var vid = Arg("--vid") is { } v ? Convert.ToUInt16(v, 16) : VirtualXboxSeries.VendorId;
        var pid = Arg("--pid") is { } d ? Convert.ToUInt16(d, 16) : VirtualXboxSeries.ProductId;
        var security = args.Contains("--security");
        Console.WriteLine($"XBOX identity {vid:X4}:{pid:X4}, security command {(security ? "listed" : "not listed")}");
        Console.WriteLine("XBOX live probe: attaching the virtual Xbox Series pad…");
        var before = Enumerable.Range(0, 4).Where(i => XInputGetState(i, out _) == 0).ToHashSet();
        Console.WriteLine($"XBOX XInput slots in use before: [{string.Join(",", before)}]");
        using var pad = new XboxSeriesPad(m => Console.WriteLine($"XBOX {m}"), vid, pid, security);
        (byte, byte) rumble = default, triggers = default;
        pad.Device.RumbleFeedback += (s, w) => rumble = (s, w);
        pad.Device.TriggerFeedback += (l, r) => triggers = (l, r);
        var watch = Stopwatch.StartNew();
        while (!pad.Ready && !pad.Failed && watch.ElapsedMilliseconds < 30000) await Task.Delay(100);
        Console.WriteLine($"XBOX ready={pad.Ready} failed={pad.Failed} {pad.Error} after {watch.ElapsedMilliseconds} ms");
        if (!pad.Ready) return;
        await Task.Delay(1000);
        Console.WriteLine($"XBOX Windows asked for Xbox security authentication: {pad.Device.AuthRequested}");

        var slot = -1;
        watch.Restart();
        while (slot < 0 && watch.ElapsedMilliseconds < 20000)
        {
            await Task.Delay(200);
            slot = Enumerable.Range(0, 4).FirstOrDefault(i => !before.Contains(i) && XInputGetState(i, out _) == 0, -1);
        }
        Console.WriteLine($"XBOX new XInput slot: {slot} after {watch.ElapsedMilliseconds} ms · WGI gamepads {Windows.Gaming.Input.Gamepad.Gamepads.Count} · RawGameControllers {Windows.Gaming.Input.RawGameController.RawGameControllers.Count}");
        if (slot < 0) return;
        pad.Device.Update(new PadState { A = true, LeftTrigger = 1, LeftX = -1, RightY = .5 });
        await Task.Delay(100);
        XInputGetState(slot, out var state);
        Console.WriteLine($"XBOX XInput state: buttons 0x{state.Buttons:X4} LT {state.LeftTrigger} RT {state.RightTrigger} LX {state.LX} LY {state.LY} RX {state.RX} RY {state.RY}");
        Console.WriteLine((state.Buttons & 0x1000) != 0 && state.LeftTrigger == 255 && state.LX == short.MinValue && state.RY > 16000
            ? "XBOX PASS: games see A, full LT and the sticks through XInput" : "XBOX FAIL: XInput state does not match");
        pad.Device.Update(new PadState());

        var vibration = new XInputVibration { Left = 40000, Right = 20000 };
        XInputSetState(slot, ref vibration);
        await Task.Delay(200);
        Console.WriteLine($"XBOX XInput rumble arrived as strong {rumble.Item1} weak {rumble.Item2}");
        vibration = default; XInputSetState(slot, ref vibration);
        await Task.Delay(100);

        // Windows.Gaming.Input: the API that carries impulse-trigger rumble.
        var gamepads = Windows.Gaming.Input.Gamepad.Gamepads;
        for (var i = 0; i < 30 && gamepads.Count == 0; i++) { await Task.Delay(100); gamepads = Windows.Gaming.Input.Gamepad.Gamepads; }
        Console.WriteLine($"XBOX WGI gamepads: {gamepads.Count}");
        foreach (var gamepad in gamepads)
            gamepad.Vibration = new Windows.Gaming.Input.GamepadVibration { LeftMotor = .2, RightMotor = .1, LeftTrigger = .8, RightTrigger = .3 };
        await Task.Delay(300);
        Console.WriteLine($"XBOX WGI rumble: strong {rumble.Item1} weak {rumble.Item2} · impulse triggers L {triggers.Item1} R {triggers.Item2}");
        Console.WriteLine(triggers.Item1 > 0 ? "XBOX PASS: impulse-trigger rumble reaches GenericPad" : "XBOX NOTE: no trigger rumble arrived (WGI may only send it to the foreground app)");
        foreach (var gamepad in gamepads) gamepad.Vibration = default;
        await Task.Delay(200);
        Console.WriteLine($"XBOX input reports sent {pad.Device.InputReports} · rumble commands {pad.Device.RumbleCommands}");
    }
}
