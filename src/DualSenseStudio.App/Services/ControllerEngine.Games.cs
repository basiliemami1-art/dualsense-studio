using System.Collections.Concurrent;
using System.Diagnostics;
using DualSenseStudio.App.Models;

namespace DualSenseStudio.App.Services;

public sealed partial class ControllerEngine
{
    private long _previousGameTick, _gameElapsed;
    // Foreground sampling: which game is in front, what to run it in, and what it showed about itself. A game the
    // user asked to try gets a 30 s native trial over the Bluetooth bridge, where everything it sends to the
    // virtual DualSense is visible; it is native if it drives the pad, compatibility if it ignores it.
    private void UpdateGame(AppSettings requested, long now)
    {
        _gameElapsed = _previousGameTick == 0 ? 0 : Math.Clamp(now - _previousGameTick, 0, 500);
        _previousGameTick = now;
        var tracked = _tracker.Current;
        var haptics = _haptics.Current;
        // USB native mode: a game that streams haptics to the controller drives it.
        if (haptics.GameFromAudio && haptics.Game.Length > 0 && _library.Get(haptics.Game) is not { Learned: 1 })
            _library.Update(haptics.Game, e => e with { Learned = 1, Evidence = "هپتیک USB" });
        var exe = tracked.Exe.Length > 0 ? tracked.Exe : haptics.Game;
        // The game in front is the only process whose sound may add haptic texture.
        _audio.SetGameProcess(tracked.Exe.Length > 0 && tracked.Foreground ? (uint)tracked.Pid : 0);
        if (exe != _seenGame) { _seenGame = exe; if (exe.Length > 0) _library.Update(exe, e => e with { LastPlayed = DateTime.Now }); }
        var entry = exe.Length > 0 ? _library.Get(exe) ?? new GameEntry(exe) : null;
        var known = requested.AutoNativeForGames && exe.Length > 0 && exe.Equals(haptics.Game, StringComparison.OrdinalIgnoreCase);
        var decision = entry == null ? default : GamePolicy.Decide(entry, known, requested.LearnGames, CanProbe(requested, exe, tracked));
        var bridge = _bridge.Status;

        if (decision.Probe)
        {
            if (_probeGame != exe)
            {
                _probeGame = exe; _probeStarted = now; _probeRunMs = 0;
                _messages.Enqueue($"آزمایش {exe}: دسته {GamePolicy.ProbeMs / 1000} ثانیه به‌صورت DualSense به بازی داده می‌شود تا معلوم شود از آن پشتیبانی می‌کند یا نه.");
            }
            if (bridge.State == BridgeState.Running && bridge.Drive is { } drive)
            {
                // The virtual pad came up for this trial, so everything in its session is this game's.
                if (_driveGame != exe || _driveBase?.Session != drive.Session) { _driveGame = exe; _driveBase = new GameDrive(drive.Session); }
                if (GamePolicy.Drove(_driveBase, drive)) decision = Learn(exe, 1, "آزمایش بلوتوث");
                else if (tracked.Foreground && (_probeRunMs += _gameElapsed) >= GamePolicy.ProbeMs) decision = Learn(exe, 2, "");
            }
            else if (now - _probeStarted > GamePolicy.ProbeStartMs && _probeRunMs == 0)
            {
                EndTrialRequest(exe); _probeGame = "";
                _messages.Enqueue($"آزمایش {exe} انجام نشد ({(bridge.Detail.Length > 0 ? bridge.Detail : "DualSense مجازی بالا نیامد")})؛ حالت انتخابی شما ماند.");
                decision = default;
            }
        }
        else
        {
            WatchNativeGame(exe, entry, tracked, bridge);
            if (_probeGame.Length > 0 && _probeGame != exe) _probeGame = ""; // closed mid-trial: tried again next time
            // Native by the user's choice: learn from what the game sends, never conclude it ignores the pad.
            if (requested.LearnGames && entry is { Learned: 0 } && tracked.Exe == exe && _applied?.NativeHapticsPassthrough == true
                && bridge.State == BridgeState.Running && bridge.Drive is { } drive)
            {
                if (_driveGame != exe || _driveBase?.Session != drive.Session) { _driveGame = exe; _driveBase = drive; }
                else if (GamePolicy.Drove(_driveBase, drive)) _library.Update(exe, e => e with { Learned = 1, Evidence = "بلوتوث" });
            }
        }

        // The game's own profile while it runs; the previous one comes back when it closes.
        if (exe != _profileGame)
        {
            if (entry is { Profile: >= 0 and < ProfileSlot.Count })
            {
                if (_profileBefore < 0) _profileBefore = requested.ActiveProfile;
                if (entry.Profile != requested.ActiveProfile) _profileRequests.Enqueue(entry.Profile);
            }
            else if (_profileBefore >= 0)
            {
                if (_profileBefore != requested.ActiveProfile) _profileRequests.Enqueue(_profileBefore);
                _profileBefore = -1;
            }
            _profileGame = exe;
        }
        _decision = decision; _decisionGame = decision.Mode != 0 ? exe : "";
    }

    // Native mode over the bridge: after 30 s in front, a game that never touched the DualSense cannot see
    // it (it only knows Xbox pads), and one started by Steam that only sends plain rumble has probably
    // had the pad taken by Steam Input. Said once per game and bridge session; nothing is switched.
    private void WatchNativeGame(string exe, GameEntry? entry, GameTracker.Tracked tracked, BridgeStatus bridge)
    {
        if (exe.Length == 0 || tracked.Exe != exe || _applied?.NativeHapticsPassthrough != true || entry is { Learned: 1 }
            || bridge.State != BridgeState.Running || bridge.Drive is not { } drive) return;
        if (_watchGame != exe || _watchBase?.Session != drive.Session) { _watchGame = exe; _watchBase = drive; _watchMs = 0; _watchDone = false; return; }
        if (_watchDone || !tracked.Foreground || (_watchMs += _gameElapsed) < GamePolicy.ProbeMs) return;
        _watchDone = true;
        var use = GamePolicy.Use(_watchBase, drive);
        var steam = GameTracker.StartedBy(tracked.Pid, "steam");
        const string steamHint = "در Steam برای این بازی Steam Input را خاموش کنید: Properties › Controller › Disable Steam Input.";
        (string Title, string Text)? notice = use switch
        {
            0 => ($"{exe} دستهٔ PS5 را نمی‌شناسد",
                $"{exe} در {GamePolicy.ProbeMs / 1000} ثانیه هیچ فرمانی به DualSense نفرستاد. اگر دسته در بازی کار نمی‌کند، در تب «بازی‌ها» حالت این بازی را «همیشه سازگار» کنید.{(steam ? " " + steamHint : "")}"),
            1 when steam => ($"{exe}: فقط لرزش ساده",
                $"{exe} از Steam اجرا شده و فقط لرزش ساده می‌فرستد. اگر این بازی هپتیک DualSense دارد، {steamHint}"),
            _ => null,
        };
        if (notice is not { } n) return;
        _messages.Enqueue(n.Text);
        _notices.Enqueue(n);
    }

    private GamePolicy.Decision Learn(string exe, int verdict, string evidence)
    {
        _probeGame = ""; EndTrialRequest(exe);
        var entry = _library.Update(exe, e => e with { Learned = verdict, Evidence = evidence });
        _messages.Enqueue(verdict == 1
            ? $"{exe} از DualSense پشتیبانی می‌کند؛ از این پس خودکار در حالت بومی اجرا می‌شود."
            : $"{exe} در {GamePolicy.ProbeMs / 1000} ثانیه از DualSense استفاده نکرد؛ از این پس خودکار دستهٔ مجازی برایش به کار می‌رود. در زبانهٔ بازی‌ها می‌توانید عوضش کنید.");
        return GamePolicy.Decide(entry, false, true, false);
    }

    // A trial runs only when the user asked for one, and needs the Bluetooth bridge: compatibility mode
    // chosen, a Bluetooth pad, and usbip-win2.
    private bool CanProbe(AppSettings requested, string exe, GameTracker.Tracked tracked)
    {
        if (_probeGame == exe) return true;
        if (!exe.Equals(Volatile.Read(ref _trialRequest), StringComparison.OrdinalIgnoreCase)) return false;
        if (Environment.TickCount64 >= _usbIpCheckedAt) { _usbIpInstalled = DualSenseBridge.FindUsbIp() != null; _usbIpCheckedAt = Environment.TickCount64 + 60000; }
        return tracked.Exe == exe && tracked.Foreground && !requested.NativeHapticsPassthrough && requested.BluetoothBridge
            && _sdl.IsConnected && _sdl.IsBluetooth && _usbIpInstalled;
    }
}
