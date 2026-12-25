using DualSenseStudio.App.Models;

namespace DualSenseStudio.App.Services;

public sealed partial class ControllerEngine
{
    private void UpdateGame(AppSettings requested, long now)
    {
        var tracked = _tracked();
        var before = _watch.Game;
        _watch.Update(requested, now, tracked, _haptics.Current, _bridge.Status, _applied?.NativeHapticsPassthrough == true,
            _sdl.IsConnected && _sdl.IsBluetooth);
        if (before.Length > 0 && _watch.Game != before) _bridge.LetGo();
        // The game in front is the only process whose sound may add haptic texture.
        _audio.SetGameProcess(tracked.Exe.Length > 0 && tracked.Foreground ? (uint)tracked.Pid : 0);
    }
}

/// <summary>
/// Foreground sampling: which game is in front, what to run it in, and what it showed about itself. A game the
/// user asked to try gets a 30 s native trial over the Bluetooth bridge, where everything it sends to the
/// virtual DualSense is visible; it is native if it drives the pad, compatibility if it ignores it.
/// Called a few times a second from the input thread, with its clock; it waits for nothing and opens nothing.
/// </summary>
internal sealed class GameWatch(GameLibrary library, Action<string> say, Action<string, string> notify, Action<int> switchProfile,
    Func<bool> usbIp, Func<int, bool> bySteam)
{
    /// <summary>What was decided for the game in front, and which game that is ("" = nothing decided).</summary>
    public GamePolicy.Decision Decision { get; private set; }
    public string DecisionGame { get; private set; } = "";
    /// <summary>The game that is running, in front or not.</summary>
    public string Game { get; private set; } = "";

    // The game the user asked to try as a DualSense. Trials never start on their own: while one runs, a game
    // that only knows Xbox pads has no controller at all (Onimusha: the pad "dropped" two seconds in).
    private string _trialRequest = "";
    public string TrialRequest => Volatile.Read(ref _trialRequest);
    public void RequestTrial(string exe) => Volatile.Write(ref _trialRequest, exe);
    private void EndTrialRequest(string exe)
    {
        if (string.Equals(TrialRequest, exe, StringComparison.OrdinalIgnoreCase)) RequestTrial("");
    }

    private long _previous, _elapsed, _probeSeen, _probeRunMs, _usbIpCheckedAt = long.MinValue, _watchMs;
    private string _probeGame = "", _driveGame = "", _profileGame = "";
    private int _profileBefore = -1;
    private GameDrive? _driveBase, _watchBase;
    private bool _usbIpInstalled, _watchDone;
    // Native mode: a game that has had the pad in front for 30 s without using its DualSense features.
    private string _watchGame = "";

    /// <param name="native">The controller is handed to the game right now.</param>
    /// <param name="bluetoothPad">A Bluetooth pad is connected to this app.</param>
    public void Update(AppSettings requested, long now, GameTracker.Tracked tracked, HapticReport haptics, BridgeStatus bridge, bool native, bool bluetoothPad)
    {
        _elapsed = _previous == 0 ? 0 : Math.Clamp(now - _previous, 0, 500);
        _previous = now;
        // USB native mode: a game that streams haptics to the controller drives it.
        if (haptics.GameFromAudio && haptics.Game.Length > 0 && library.Get(haptics.Game) is not { Learned: 1 })
            library.Update(haptics.Game, e => e with { Learned = 1, Evidence = "هپتیک USB" });
        var exe = tracked.Exe.Length > 0 ? tracked.Exe : haptics.Game;
        if (exe != Game) { Game = exe; if (exe.Length > 0) library.Update(exe, e => e with { LastPlayed = DateTime.Now }); }
        var entry = exe.Length > 0 ? library.Get(exe) ?? new GameEntry(exe) : null;
        var known = requested.AutoNativeForGames && exe.Length > 0 && exe.Equals(haptics.Game, StringComparison.OrdinalIgnoreCase);
        var decision = entry == null ? default : GamePolicy.Decide(entry, known, requested.LearnGames, CanProbe(requested, exe, tracked, now, bluetoothPad));

        if (decision.Probe)
        {
            if (_probeGame != exe)
            {
                _probeGame = exe; _probeSeen = now; _probeRunMs = 0;
                say($"آزمایش {exe}: دسته {GamePolicy.ProbeMs / 1000} ثانیه به‌صورت DualSense به بازی داده می‌شود تا معلوم شود از آن پشتیبانی می‌کند یا نه.");
            }
            if (bridge.State == BridgeState.Running && bridge.Drive is { } drive)
            {
                _probeSeen = now;
                // The virtual pad came up for this trial, so everything in its session is this game's.
                if (_driveGame != exe || _driveBase?.Session != drive.Session) { _driveGame = exe; _driveBase = new GameDrive(drive.Session); }
                if (GamePolicy.Drove(_driveBase, drive)) decision = Learn(exe, 1, "آزمایش بلوتوث");
                else if (tracked.Foreground && (_probeRunMs += _elapsed) >= GamePolicy.ProbeMs) decision = Learn(exe, 2, "");
            }
            // It never came up, or went away and stayed away: the game must not be left without any pad.
            else if (now - _probeSeen > GamePolicy.ProbeStartMs)
            {
                EndTrialRequest(exe); _probeGame = "";
                say($"آزمایش {exe} انجام نشد ({(bridge.Detail.Length > 0 ? bridge.Detail : "DualSense مجازی بالا نیامد")})؛ حالت انتخابی شما ماند.");
                decision = default;
            }
        }
        else
        {
            WatchNativeGame(exe, entry, tracked, bridge, native);
            if (_probeGame.Length > 0 && _probeGame != exe) _probeGame = ""; // closed mid-trial: tried again next time
            // Native by the user's choice: learn from what the game sends, never conclude it ignores the pad.
            if (requested.LearnGames && entry is { Learned: 0 } && tracked.Exe == exe && native
                && bridge.State == BridgeState.Running && bridge.Drive is { } drive)
            {
                if (_driveGame != exe || _driveBase?.Session != drive.Session) { _driveGame = exe; _driveBase = drive; }
                else if (GamePolicy.Drove(_driveBase, drive)) library.Update(exe, e => e with { Learned = 1, Evidence = "بلوتوث" });
            }
        }

        // The game's own profile while it runs; the previous one comes back when it closes.
        if (exe != _profileGame)
        {
            if (entry is { Profile: >= 0 and < ProfileSlot.Count })
            {
                if (_profileBefore < 0) _profileBefore = requested.ActiveProfile;
                if (entry.Profile != requested.ActiveProfile) switchProfile(entry.Profile);
            }
            else if (_profileBefore >= 0)
            {
                if (_profileBefore != requested.ActiveProfile) switchProfile(_profileBefore);
                _profileBefore = -1;
            }
            _profileGame = exe;
        }
        Decision = decision; DecisionGame = decision.Mode != 0 ? exe : "";
    }

    // Native mode over the bridge: after 30 s in front, a game that never touched the DualSense cannot see
    // it (it only knows Xbox pads), and one started by Steam that only sends plain rumble has probably
    // had the pad taken by Steam Input. Said once per game and bridge session; nothing is switched.
    private void WatchNativeGame(string exe, GameEntry? entry, GameTracker.Tracked tracked, BridgeStatus bridge, bool native)
    {
        if (exe.Length == 0 || tracked.Exe != exe || !native || entry is { Learned: 1 }
            || bridge.State != BridgeState.Running || bridge.Drive is not { } drive) return;
        if (_watchGame != exe || _watchBase?.Session != drive.Session) { _watchGame = exe; _watchBase = drive; _watchMs = 0; _watchDone = false; return; }
        if (_watchDone || !tracked.Foreground || (_watchMs += _elapsed) < GamePolicy.ProbeMs) return;
        _watchDone = true;
        var use = GamePolicy.Use(_watchBase, drive);
        var steam = bySteam(tracked.Pid);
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
        say(n.Text);
        notify(n.Title, n.Text);
    }

    private GamePolicy.Decision Learn(string exe, int verdict, string evidence)
    {
        _probeGame = ""; EndTrialRequest(exe);
        var entry = library.Update(exe, e => e with { Learned = verdict, Evidence = evidence });
        say(verdict == 1
            ? $"{exe} از DualSense پشتیبانی می‌کند؛ از این پس خودکار در حالت بومی اجرا می‌شود."
            : $"{exe} در {GamePolicy.ProbeMs / 1000} ثانیه از DualSense استفاده نکرد؛ از این پس خودکار دستهٔ مجازی برایش به کار می‌رود. در زبانهٔ بازی‌ها می‌توانید عوضش کنید.");
        return GamePolicy.Decide(entry, false, true, false);
    }

    // A trial runs only when the user asked for one, and needs the Bluetooth bridge: compatibility mode
    // chosen, a Bluetooth pad, and usbip-win2.
    private bool CanProbe(AppSettings requested, string exe, GameTracker.Tracked tracked, long now, bool bluetoothPad)
    {
        if (_probeGame == exe) return true;
        if (!exe.Equals(TrialRequest, StringComparison.OrdinalIgnoreCase)) return false;
        if (now >= _usbIpCheckedAt) { _usbIpInstalled = usbIp(); _usbIpCheckedAt = now + 60000; }
        return tracked.Exe == exe && tracked.Foreground && !requested.NativeHapticsPassthrough && requested.BluetoothBridge
            && bluetoothPad && _usbIpInstalled;
    }
}
