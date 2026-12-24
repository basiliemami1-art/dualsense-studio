namespace DualSenseStudio.App.Services;

/// <summary>Where haptics can be played: 48 kHz frames, speaker channels first, then the two actuators.</summary>
internal interface IHapticStream : IDisposable
{
    int Wanted();
    void Write(ReadOnlySpan<float> speaker, ReadOnlySpan<float> left, ReadOnlySpan<float> right);
}

/// <summary>
/// The haptic test in native mode. It plays on the controller's own four-channel Windows output, the one games
/// use: a cabled pad's, or the virtual pad's, which the Bluetooth bridge carries on. So it also checks that path.
/// The stream is open only while the test plays; Windows mixes it with whatever the game is playing.
/// </summary>
internal sealed class NativeHapticTest : IDisposable
{
    /// <summary>Silence after the pattern, so its end is not cut off on the way to a Bluetooth pad.</summary>
    private const int TailFrames = 48000 / 4, MaxChunk = 1440, StalledMs = 3000;
    public const int LengthMs = (HapticPatterns.HapticTestFrames + TailFrames) / 48;
    private readonly Func<string, IHapticStream> _open;
    private readonly object _lock = new();
    private CancellationTokenSource? _current;
    private Thread? _thread;

    public NativeHapticTest(Func<string, IHapticStream>? open = null) => _open = open ?? (id => new UsbControllerStream(id));

    /// <summary>Why the test cannot be felt right now, or "" when it can.</summary>
    public static string Problem(AudioEndpointInfo? endpoint, bool vibrationOff, BridgeStatus bridge, bool padHidden) =>
        vibrationOff ? "شدت لرزش در حالت بومی روی «خاموش» است؛ برای تست آن را روشن کنید."
        : endpoint == null || !endpoint.IsActive && !endpoint.IsDisabled ? NoOutput(bridge, padHidden)
        : endpoint.IsDisabled ? "خروجی صدای DualSense در ویندوز غیرفعال است؛ آن را در تنظیمات صدای ویندوز فعال کنید."
        : endpoint.Channels < 4 ? "خروجی صدای دسته چهار کانال ندارد؛ در تنظیمات صدای ویندوز حالت Quadraphonic را انتخاب کنید."
        : endpoint.Muted ? "صدای دسته در ویندوز بی‌صداست و هپتیک هم قطع می‌شود؛ آن را باز کنید."
        : "";

    /// <summary>Why Windows has no haptic output of a controller: the real cause, not just "connect it".</summary>
    public static string NoOutput(BridgeStatus bridge, bool padHidden) => padHidden ? HiddenNote : bridge.State switch
    {
        BridgeState.NeedsUsbIp or BridgeState.Failed => bridge.Detail,
        BridgeState.Starting or BridgeState.Running => "دستهٔ مجازی هنوز در ویندوز آماده نشده است؛ چند ثانیه صبر کنید و دوباره امتحان کنید.",
        BridgeState.WaitingForPad => "دسته‌ای پیدا نشد؛ آن را با بلوتوث یا کابل USB وصل کنید و چند ثانیه صبر کنید.",
        _ => "خروجی هپتیک دسته در ویندوز پیدا نشد؛ دسته را با کابل USB وصل کنید یا پل بلوتوث را روشن کنید و چند ثانیه صبر کنید.",
    };
    internal const string HiddenNote = "HidHide دسته را از این برنامه پنهان کرده است؛ دکمهٔ «اجازهٔ دیدن دسته» را در بالای پنجره بزنید.";

    /// <summary>
    /// Windows accepting the pattern does not mean the pad got it: whether the bridge's packet count
    /// (<paramref name="sent"/>, refreshed a few times a second) moved on from <paramref name="before"/>.
    /// </summary>
    internal static bool Reached(Func<long> sent, long before, int waitMs = 1000)
    {
        for (var until = Environment.TickCount64 + waitMs; sent() == before; Thread.Sleep(50))
            if (Environment.TickCount64 >= until) return false;
        return true;
    }

    /// <summary>
    /// Starts the test, replacing one that is still playing. <paramref name="failed"/> gets the reason when it
    /// breaks off, <paramref name="played"/> is called when all of it was played. <paramref name="clip"/>: played
    /// instead of the built-in pattern.
    /// </summary>
    public void Play(string endpointId, Action<string> failed, Action? played = null, ControllerAudio.Clip? clip = null)
    {
        lock (_lock)
        {
            _current?.Cancel();
            var cancel = _current = new CancellationTokenSource();
            var before = _thread;
            _thread = new Thread(() => { before?.Join(1000); Run(endpointId, cancel.Token, failed, played, clip); }) { IsBackground = true, Name = "DualSense native haptic test" };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }
    }

    public void Cancel() { lock (_lock) _current?.Cancel(); }

    private void Run(string endpointId, CancellationToken cancel, Action<string> failed, Action? played, ControllerAudio.Clip? clip)
    {
        try
        {
            if (cancel.IsCancellationRequested) return;
            using (var stream = _open(endpointId)) Stream(stream, cancel, clip);
            if (!cancel.IsCancellationRequested) played?.Invoke();
        }
        catch (Exception ex)
        {
            AppLog.Error("Native haptic test", ex);
            if (!cancel.IsCancellationRequested) failed(ex.Message);
        }
    }

    private static void Stream(IHapticStream stream, CancellationToken cancel, ControllerAudio.Clip? clip)
    {
        var length = clip?.Length ?? HapticPatterns.HapticTestFrames;
        float[] left = new float[MaxChunk], right = new float[MaxChunk], speaker = new float[MaxChunk * 2];
        var moved = Environment.TickCount64;
        for (var at = 0; at < length + TailFrames && !cancel.IsCancellationRequested;)
        {
            var frames = Math.Min(stream.Wanted(), MaxChunk);
            if (frames >= 240)
            {
                for (var i = 0; i < frames; i++)
                    (left[i], right[i]) = at + i >= length ? (0, 0) : clip != null ? (clip.Left[at + i], clip.Right[at + i]) : HapticPatterns.Haptic(at + i);
                stream.Write(speaker.AsSpan(0, frames * 2), left.AsSpan(0, frames), right.AsSpan(0, frames));
                at += frames;
                moved = Environment.TickCount64;
            }
            else if (Environment.TickCount64 - moved > StalledMs) throw new TimeoutException("خروجی صدای دسته پاسخ نمی‌دهد.");
            cancel.WaitHandle.WaitOne(4);
        }
    }

    public void Dispose()
    {
        Thread? thread;
        lock (_lock) { _current?.Cancel(); thread = _thread; }
        thread?.Join(2000);
    }
}
