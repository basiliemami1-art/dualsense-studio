using System.Collections.Concurrent;
using System.Diagnostics;
using DualSenseStudio.App.Models;

namespace DualSenseStudio.App.Services;

public sealed partial class ControllerEngine
{
    // Once a second: the idle clock (sticks, triggers and buttons as the player moves them; Bluetooth
    // only, since a cabled pad charges) and the low-battery warning, once per discharge.
    private void UpdatePower(AppSettings settings, long now)
    {
        var bridge = _bridge.Status;
        var viaBridge = bridge.State == BridgeState.Running && bridge.Battery >= 0;
        var viaSdl = _sdl.IsConnected && _sdl.IsBluetooth && _applied?.NativeHapticsPassthrough != true;
        if (viaSdl && PadActivity.Moved(_activityRef, _lastRaw)) { _activityRef = _lastRaw with { }; _lastActivity = now; }
        if (viaBridge) _lastActivity = Math.Max(_lastActivity, bridge.LastActivity);
        if (!viaSdl && !viaBridge) _lastActivity = now; // the clock starts once a Bluetooth pad is there
        var (percent, charging) = viaBridge ? (bridge.Battery, bridge.Charging) : _sdl.IsConnected ? _sdl.GetBattery() : (-1, false);

        if (settings.IdleOffMinutes > 0 && (viaSdl || viaBridge) && !charging && now - _lastActivity >= settings.IdleOffMinutes * 60000L)
        {
            _lastActivity = now;
            PowerOff($"DualSense پس از {settings.IdleOffMinutes} دقیقه بی‌استفادگی خاموش شد؛ برای روشن کردن دکمهٔ PS را بزنید.");
        }

        if (percent >= 0 && (charging || percent >= 30)) _lowWarned = false;
        else if (settings.LowBatteryWarning && percent is >= 0 and <= 20 && !charging && !_lowWarned)
        {
            _lowWarned = true;
            _messages.Enqueue($"باتری DualSense کم است ({percent}٪)؛ دسته را به شارژ بزنید.");
            _batteryNotices.Enqueue(percent);
            // Five short ticks on the pad itself, where GenericPad owns the actuators (a game in front hides notifications).
            if (_applied?.NativeHapticsPassthrough != true && _sdl.IsConnected)
            {
                if (_audio.Ready && !_paused && _applied?.MuteGameRumble != true) _audio.PlayTest(15);
                else if (_sdl.SupportsRumble && _applied?.MuteGameRumble != true) _rumble.Test(true, false, now);
            }
        }
    }

    private void PowerOff(string done)
    {
        string? path = null, serial = null;
        if (_applied?.NativeHapticsPassthrough != true && _sdl.IsConnected && _sdl.IsBluetooth) { path = _sdl.Path; serial = _sdl.Serial; }
        else if (_bridge.Status is { State: BridgeState.Running, PadPath.Length: > 0 } bridge) path = bridge.PadPath;
        else path = HidNative.FindBluetoothDualSense(null);
        if (string.IsNullOrEmpty(path))
        { _messages.Enqueue("دستهٔ بلوتوثی پیدا نشد؛ خاموش کردن از برنامه فقط برای اتصال بلوتوث است (دستهٔ USB شارژ می‌شود)."); return; }
        if (Interlocked.Exchange(ref _powerBusy, 1) != 0) return;
        ThreadPool.QueueUserWorkItem(_ => FinishPowerOff(() => (BluetoothPower.TurnOff(path, serial, out var error), error), done));
    }

    // Runs on a pool thread, where an exception nobody catches ends the whole app.
    internal void FinishPowerOff(Func<(bool Ok, string Error)> turnOff, string done)
    {
        try
        {
            var (ok, error) = turnOff();
            _messages.Enqueue(ok
                ? done.Length > 0 ? done : "DualSense خاموش شد؛ برای روشن کردن دکمهٔ PS را بزنید."
                : $"خاموش کردن DualSense انجام نشد: {error}");
        }
        catch (Exception ex)
        {
            AppLog.Error("Controller power-off", ex);
            _messages.Enqueue($"خاموش کردن DualSense انجام نشد: {ex.Message}");
        }
        finally { Volatile.Write(ref _powerBusy, 0); }
    }
}
