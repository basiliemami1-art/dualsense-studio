using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;
using Microsoft.Win32.SafeHandles;
using Nefarius.ViGEm.Client.Exceptions;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.DualShock4;
using Nefarius.ViGEm.Client.Targets.Xbox360;
using Nefarius.ViGEm.Client.Targets.Xbox360.Exceptions;
using Xunit;

/// <summary>
/// The parts that talk to the controller and to Windows, with stand-ins at the very border: no driver, no
/// controller and no sound device is touched. Each test ends what it started, and looks whether that worked.
/// </summary>
public sealed class LinkTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dss-link-" + Guid.NewGuid().ToString("N"));
    private readonly string _appLog = AppLog.Folder, _bridgeLog = BridgeLog.Path;

    public LinkTests()
    {
        Directory.CreateDirectory(_folder);
        AppLog.Folder = _folder;
        BridgeLog.Path = Path.Combine(_folder, "bridge.txt");
    }

    public void Dispose()
    {
        BridgeLog.Flush();
        AppLog.Folder = _appLog; BridgeLog.Path = _bridgeLog;
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    private static void Until(Func<bool> done, string what, int ms = 5000)
    {
        for (var end = Environment.TickCount64 + ms; !done(); Thread.Sleep(2)) Assert.True(Environment.TickCount64 < end, "Timed out: " + what);
    }

    private static long Took(Action what) { var watch = Stopwatch.StartNew(); what(); return watch.ElapsedMilliseconds; }

    // ---- Threads by their names, as Windows has them ------------------------------------------------------

    [DllImport("kernel32.dll")] private static extern nint OpenThread(uint access, bool inherit, uint id);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll")] private static extern int GetThreadDescription(nint thread, out nint name);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);

    private static int Threads(params string[] names)
    {
        var count = 0;
        foreach (ProcessThread thread in Process.GetCurrentProcess().Threads)
        {
            var handle = OpenThread(0x0800, false, (uint)thread.Id);
            if (handle == 0) continue;
            if (GetThreadDescription(handle, out var text) >= 0 && text != 0)
            {
                if (names.Contains(Marshal.PtrToStringUni(text))) count++;
                LocalFree(text);
            }
            CloseHandle(handle);
        }
        return count;
    }
    private static readonly string[] BridgeThreads = ["DualSense Bluetooth input", "DualSense Bluetooth audio pacer", "Virtual DualSense isochronous clock", "USB/IP server", "USB/IP connection"];
    private static void NoThreads(params string[] names) => Until(() => Threads(names) == 0, "left running: " + string.Join(", ", names));

    // ---- Reports to and from the controller: a pipe in place of the HID device -----------------------------

    private sealed class Cable : IDisposable
    {
        private readonly string _name = "dss-" + Guid.NewGuid().ToString("N");
        public NamedPipeServerStream Pad { get; }
        public string Path => @"\\.\pipe\" + _name;
        public Cable(int buffer = 0) => Pad = new(_name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, buffer, buffer);
        public SafeFileHandle Plug(uint access = HidNative.GenericRead | HidNative.GenericWrite)
        {
            var handle = HidNative.Open(Path, access, overlapped: true);
            Assert.False(handle.IsInvalid);
            Pad.WaitForConnection();
            return handle;
        }
        public void Dispose() => Pad.Dispose();
    }

    private static byte[] Report(int length, byte id = 0x31) { var r = new byte[length]; r[0] = id; for (var i = 1; i < length; i++) r[i] = (byte)i; return r; }

    [Fact]
    public async Task A_report_reaches_the_controller_whole_and_filled_up_with_zeros()
    {
        using var cable = new Cable();
        using var output = new HidOutput(cable.Path, cable.Plug(), HidOutput.BluetoothReportLength);
        var report = Report(78);
        var got = new byte[HidOutput.BluetoothReportLength];
        var reading = Task.Run(() => cable.Pad.ReadExactly(got));
        Assert.True(output.Write(report, 2000, out var error));
        await reading;
        Assert.Equal(0, error);
        Assert.Equal(report, got[..78]);
        Assert.All(got[78..], b => Assert.Equal(0, b));
    }

    [Fact]
    public async Task A_report_nobody_takes_is_called_back_and_never_arrives_late()
    {
        using var cable = new Cable();
        using var output = new HidOutput(cable.Path, cable.Plug(), HidOutput.BluetoothReportLength);
        var error = 0;
        var took = Took(() => Assert.False(output.Write(Report(78, 0x77), 40, out error)));
        Assert.Equal(1460, error);
        Assert.InRange(took, 30, 1000);
        var got = new byte[HidOutput.BluetoothReportLength];
        var reading = Task.Run(() => cable.Pad.ReadExactly(got));
        Assert.True(output.Write(Report(78, 0x31), 2000, out _));
        await reading;
        Assert.Equal(0x31, got[0]); // the late one is gone, not in front of this one
    }

    [Fact]
    public void A_controller_that_leaves_during_a_report_is_an_answer_and_not_an_exception()
    {
        var cable = new Cable();
        using var output = new HidOutput(cable.Path, cable.Plug(), HidOutput.BluetoothReportLength);
        var leaving = new Thread(() => { Thread.Sleep(60); cable.Dispose(); });
        leaving.Start();
        var error = 0;
        Assert.InRange(Took(() => Assert.False(output.Write(Report(78), 3000, out error))), 20, 2000);
        Assert.NotEqual(0, error); Assert.NotEqual(1460, error);
        leaving.Join();
        Assert.False(output.Write(Report(78), 3000, out error));
        Assert.NotEqual(0, error);
    }

    [Fact]
    public void Closing_waits_for_the_report_under_way_happens_once_and_later_reports_are_refused()
    {
        using var cable = new Cable();
        var handle = cable.Plug();
        var output = new HidOutput(cable.Path, handle, HidOutput.BluetoothReportLength);
        var results = new ConcurrentQueue<(bool Ok, int Error)>();
        var writers = Enumerable.Range(0, 3).Select(_ => new Thread(() =>
        {
            var error = 0;
            for (var i = 0; i < 1000 && error != 6; i++) { var ok = output.Write(Report(78), 30, out error); results.Enqueue((ok, error)); }
        })).ToArray();
        foreach (var w in writers) w.Start();
        Assert.True(SpinWait.SpinUntil(() => !results.IsEmpty, 5000)); // they are at it
        Assert.InRange(Took(() => { output.Dispose(); output.Dispose(); }), 0, 1000);
        foreach (var w in writers) Assert.True(w.Join(3000));
        Assert.True(handle.IsClosed);
        Assert.All(results, r => Assert.True(!r.Ok && r.Error is 1460 or 6, $"{r}"));
        Assert.Equal(3, results.Count(r => r.Error == 6)); // each was refused once, and stopped
    }

    [Theory]
    [InlineData(547, 547, true)]
    [InlineData(547, 78, true)]  // the whole buffer
    [InlineData(78, 78, true)]   // only the report with this id, which is shorter than the buffer
    [InlineData(77, 78, true)]   // the same without its id byte
    [InlineData(0, 78, true)]    // a driver that does not count
    [InlineData(40, 78, false)]
    [InlineData(200, 547, false)]
    public void What_a_driver_says_it_sent(int sent, int report, bool whole) => Assert.Equal(whole, HidOutput.Whole(sent, report));

    [Fact]
    public void Reading_gives_reports_silence_and_the_end_apart()
    {
        var cable = new Cable(1024);
        var read = cable.Plug();
        using var nothing = new SafeFileHandle(-1, false);
        var input = new HidInput(cable.Path, read, nothing, 78, 64);
        var report = new byte[128];
        Assert.InRange(Took(() => Assert.Equal(0, input.Read(report, 40))), 30, 1000);
        cable.Pad.Write(Report(78));
        Assert.Equal(78, input.Read(report, 2000));
        Assert.Equal(Report(78), report[..78]);
        Assert.Equal(0, input.Read(report, 20)); // read once, not twice
        var shorter = new byte[10];
        cable.Pad.Write(Report(78));
        Assert.Equal(10, input.Read(shorter, 2000));
        Assert.Null(input.GetFeature(0x05));
        var leaving = new Thread(() => { Thread.Sleep(40); cable.Dispose(); });
        leaving.Start();
        Assert.Equal(-1, input.Read(report, 3000));
        Assert.Equal(-1, input.Read(report, 3000));
        leaving.Join();
        input.Dispose(); input.Dispose();
        Assert.True(read.IsClosed);
    }

    // ---- The pad games see --------------------------------------------------------------------------------

    private sealed class Xbox(Bus bus) : IXbox360Controller
    {
        private byte _byte; private short _short; private ushort _buttons;
        public readonly Dictionary<string, object> State = [];
        public bool Connected; public int Connects, Disconnects, Reports;
        public int UserIndex => bus.NoIndex ? throw new Xbox360UserIndexNotReportedException() : 2;
        public ref byte LeftTrigger => ref _byte; public ref byte RightTrigger => ref _byte;
        public ref short LeftThumbX => ref _short; public ref short LeftThumbY => ref _short;
        public ref short RightThumbX => ref _short; public ref short RightThumbY => ref _short;
        public ref ushort ButtonState => ref _buttons;
        public void SetButtonState(Xbox360Button button, bool pressed) => State[button.Name] = pressed;
        public void SetAxisValue(Xbox360Axis axis, short value) => State[axis.Name] = value;
        public void SetSliderValue(Xbox360Slider slider, byte value) => State[slider.Name] = value;
        public void SetButtonsFull(ushort buttons) { }
        public event Xbox360FeedbackReceivedEventHandler? FeedbackReceived;
        public void Rumble(byte large, byte small) => FeedbackReceived?.Invoke(this, new Xbox360FeedbackReceivedEventArgs(large, small, 0));
        public int ButtonCount => 0; public int AxisCount => 0; public int SliderCount => 0;
        public bool AutoSubmitReport { get; set; } = true;
        public void Connect() { if (bus.FailConnect) throw new VigemNoFreeSlotException("no slot"); Connects++; Connected = true; }
        public void Disconnect() { if (!Connected) throw new VigemTargetNotPluggedInException(); Disconnects++; Connected = false; }
        public void SetButtonState(int index, bool pressed) { } public void SetAxisValue(int index, short value) { } public void SetSliderValue(int index, byte value) { }
        public void ResetReport() { }
        public void SubmitReport() { if (bus.FailSubmit) throw new VigemTargetNotPluggedInException("pulled out"); Reports++; }
        public bool Neutral => State.Values.All(v => v is false or (byte)0 or (short)0);
    }

    private sealed class Sony(Bus bus) : IDualShock4Controller
    {
        private byte _byte;
        public readonly Dictionary<string, object> State = [];
        public DualShock4DPadDirection? Direction;
        public bool Connected; public int Disconnects, Reports;
        public ref byte LeftTrigger => ref _byte; public ref byte RightTrigger => ref _byte; public ref byte LeftThumbX => ref _byte;
        public ref byte LeftThumbY => ref _byte; public ref byte RightThumbX => ref _byte; public ref byte RightThumbY => ref _byte;
        public void SetButtonState(DualShock4Button button, bool pressed) => State[button.Name] = pressed;
        public void SetDPadDirection(DualShock4DPadDirection direction) => Direction = direction;
        public void SetAxisValue(DualShock4Axis axis, byte value) => State[axis.Name] = value;
        public void SetSliderValue(DualShock4Slider slider, byte value) => State[slider.Name] = value;
        public void SetButtonsFull(ushort buttons) { } public void SetSpecialButtonsFull(byte buttons) { } public void SubmitRawReport(byte[] buffer) { }
        public IEnumerable<byte> AwaitRawOutputReport() => []; public IEnumerable<byte> AwaitRawOutputReport(int timeout, out bool timedOut) { timedOut = true; return []; }
#pragma warning disable CS0618 // the same event the app uses
        public event DualShock4FeedbackReceivedEventHandler? FeedbackReceived;
#pragma warning restore CS0618
        public void Rumble(byte large, byte small) => FeedbackReceived?.Invoke(this, new DualShock4FeedbackReceivedEventArgs(large, small, new LightbarColor(0, 0, 0)));
        public int ButtonCount => 0; public int AxisCount => 0; public int SliderCount => 0;
        public bool AutoSubmitReport { get; set; } = true;
        public void Connect() { if (bus.FailConnect) throw new VigemNoFreeSlotException("no slot"); Connected = true; }
        public void Disconnect() { Disconnects++; Connected = false; }
        public void SetButtonState(int index, bool pressed) { } public void SetAxisValue(int index, short value) { } public void SetSliderValue(int index, byte value) { }
        public void ResetReport() { }
        public void SubmitReport() => Reports++;
        public void Dispose() { }
    }

    /// <summary>ViGEmBus with nothing behind it.</summary>
    private sealed class Bus : IPadBus
    {
        public bool FailConnect, FailSubmit, NoIndex; public int Closed;
        public readonly List<Xbox> Xboxes = []; public readonly List<Sony> Sonys = [];
        public IXbox360Controller Xbox360() { Xboxes.Add(new(this)); return Xboxes[^1]; }
        public IDualShock4Controller DualShock4() { Sonys.Add(new(this)); return Sonys[^1]; }
        public void Dispose() => Closed++;
    }

    private static PadState Everything() => new()
    {
        A = true, B = true, X = true, Y = true, Up = true, Left = true, Start = true, Back = true, Guide = true, Touchpad = true, LeftThumb = true, RightThumb = true,
        LeftShoulder = true, RightShoulder = true, LeftTrigger = 1, RightTrigger = .5, LeftX = -1, LeftY = 1, RightX = .5, RightY = -.5,
    };

    [Fact]
    public void Without_the_driver_there_is_a_reason_and_no_pad_and_it_is_asked_again()
    {
        Exception why = new VigemBusNotFoundException();
        var bus = new Bus(); var asked = 0;
        using var pad = new VirtualPadService(() => { asked++; return why == null! ? bus : throw why; });
        pad.TryConnect();
        Assert.False(pad.IsConnected);
        Assert.Contains("ViGEmBus نصب نیست", pad.LastError);
        pad.Update(Everything()); pad.RefreshPlayerIndex(); // nothing to do, nothing to break
        Assert.Equal((0, -1), (pad.ReportsSent, pad.PlayerIndex));
        // Another reason is not called a missing driver.
        foreach (var other in new Exception[] { new VigemBusVersionMismatchException(), new VigemBusAccessFailedException(), new InvalidOperationException("The device is busy") })
        {
            why = other;
            pad.TryConnect();
            Assert.False(pad.IsConnected);
            Assert.DoesNotContain("نصب نیست", pad.LastError);
        }
        why = null!;
        pad.TryConnect();
        Assert.True(pad.IsConnected);
        Assert.Equal((5, "", 2), (asked, pad.LastError, pad.PlayerIndex));
    }

    [Fact]
    public void A_pad_that_cannot_be_plugged_in_leaves_nothing_open()
    {
        var buses = new List<Bus>();
        using var pad = new VirtualPadService(() => { buses.Add(new Bus { FailConnect = buses.Count < 2 }); return buses[^1]; });
        pad.TryConnect(); pad.TryConnect();
        Assert.False(pad.IsConnected); Assert.NotEqual("", pad.LastError);
        Assert.All(buses, b => Assert.Equal(1, b.Closed));
        var felt = new List<(byte, byte)>();
        pad.RumbleFeedback += (low, high) => felt.Add((low, high));
        pad.TryConnect();
        Assert.True(pad.IsConnected);
        buses[0].Xboxes[0].Rumble(9, 9); // from the pad that never was
        buses[2].Xboxes[0].Rumble(200, 100);
        Assert.Equal([(200, 100)], felt);
        pad.TryConnect(); // already there
        Assert.Equal(3, buses.Count);
    }

    [Fact]
    public void Pulled_out_and_back_the_new_pad_gets_the_whole_state_and_a_neutral_one_too()
    {
        var buses = new List<Bus>();
        using var pad = new VirtualPadService(() => { buses.Add(new Bus { NoIndex = true }); return buses[^1]; });
        var felt = 0; pad.RumbleFeedback += (_, _) => felt++;
        pad.TryConnect();
        Assert.Equal(-1, pad.PlayerIndex); // Windows has not numbered it yet
        buses[0].NoIndex = false;
        pad.Update(Everything());
        Assert.Equal(2, pad.PlayerIndex);
        pad.Update(Everything()); // the same again is not sent
        var first = buses[0].Xboxes[0];
        Assert.Equal((1, 1), (first.Reports, (int)pad.ReportsSent));
        Assert.Equal(((byte)255, (byte)128, short.MinValue, short.MaxValue), (first.State["LeftTrigger"], first.State["RightTrigger"], first.State["LeftThumbX"], first.State["LeftThumbY"]));

        buses[0].FailSubmit = true;
        pad.Update(new PadState { A = true });
        Assert.False(pad.IsConnected); Assert.NotEqual("", pad.LastError);
        Assert.Equal((1, 1), (first.Disconnects, buses[0].Closed));
        first.Rumble(255, 255);
        Assert.Equal(0, felt); // an old pad's motors are nobody's

        pad.TryConnect();
        pad.Update(Everything());
        var second = buses[1].Xboxes[0];
        Assert.Equal((1, false), (second.Reports, second.Neutral)); // not taken for the report the old pad had
        pad.Update(new PadState());
        Assert.Equal((2, true), (second.Reports, second.Neutral));
        pad.Dispose(); pad.Dispose();
        Assert.Equal((1, 1, false), (second.Disconnects, buses[1].Closed, pad.IsConnected));
    }

    [Fact]
    public void A_DualShock_4_gets_the_same_state_and_changing_the_kind_unplugs_the_old_pad()
    {
        var buses = new List<Bus>();
        using var pad = new VirtualPadService(() => { buses.Add(new Bus()); return buses[^1]; });
        pad.TryConnect();
        pad.Kind = VirtualPadKind.Xbox360;
        Assert.True(pad.IsConnected);
        pad.Kind = VirtualPadKind.DualShock4;
        Assert.False(pad.IsConnected);
        Assert.Equal((1, 1), (buses[0].Xboxes[0].Disconnects, buses[0].Closed));
        (byte, byte) felt = default; pad.RumbleFeedback += (low, high) => felt = (low, high);
        pad.TryConnect();
        var sony = buses[1].Sonys[0];
        Assert.Equal((true, -1), (pad.IsConnected, pad.PlayerIndex));
        pad.Update(Everything());
        Assert.Equal(DualShock4DPadDirection.Northwest, sony.Direction);
        Assert.Equal(((byte)255, (byte)128), (sony.State["LeftTrigger"], sony.State["RightTrigger"]));
        pad.Update(new PadState());
        Assert.Equal(DualShock4DPadDirection.None, sony.Direction);
        Assert.All(sony.State.Values.OfType<bool>(), Assert.False);
        sony.Rumble(10, 20);
        Assert.Equal((10, 20), felt);
        pad.Dispose();
        sony.Rumble(30, 40);
        Assert.Equal((10, 20), felt);
        Assert.Equal((2, 1), (sony.Reports, sony.Disconnects));
    }

    // ---- The bridge: a Bluetooth pad, this PC and a game, all three made up ---------------------------------

    /// <summary>A Bluetooth DualSense: what it was sent, and what it would be doing now because of that.</summary>
    private sealed class Radio
    {
        public readonly ConcurrentQueue<byte[]> Sent = new();
        public readonly ConcurrentQueue<byte[]> Next = new();
        public volatile bool Gone, Deaf, Refuse;
        public volatile int WriteMs, RefuseNext;
        public int InputClosed, OutputClosed, UsedClosed;
        public volatile byte Right, Left, MotorL, MotorR;
        public readonly In Input; public readonly Out Output;
        public Radio() { Input = new(this); Output = new(this); }
        public byte[][] Audio => Sent.Where(r => r[0] == 0x39).ToArray();
        public static bool Loud(byte[] packet) => packet.AsSpan(12, Ds5Bluetooth.HapticBytes).ContainsAnyExcept((byte)0);
        public bool AtRest => Right is 0 or 5 && Left is 0 or 5 && MotorL == 0 && MotorR == 0;

        public sealed class In(Radio radio) : IPadInput
        {
            public string Path => @"\\?\hid#test";
            public bool Bluetooth => true;
            public byte[]? GetFeature(byte id) { if (radio.Deaf) return null; var f = new byte[64]; f[0] = id; f[6] = 0x10; return f; }
            public int Read(byte[] report, int timeoutMs)
            {
                if (radio.InputClosed > 0) radio.UsedClosed++;
                Thread.Sleep(2);
                if (radio.Gone) return -1;
                if (!radio.Next.TryDequeue(out var now)) { now = new byte[78]; now[0] = 0x31; now[1] = 1; now[2] = now[3] = now[4] = now[5] = 128; now[9] = 8; }
                now.CopyTo(report, 0);
                return now.Length;
            }
            public void Dispose() => Interlocked.Increment(ref radio.InputClosed);
        }

        public sealed class Out(Radio radio) : IPadOutput
        {
            private readonly object _lock = new();
            public bool Write(ReadOnlySpan<byte> report, int timeoutMs, out int error)
            {
                lock (_lock)
                {
                    error = 0;
                    if (radio.OutputClosed > 0) { error = 6; return false; }
                    if (radio.WriteMs > 0) Thread.Sleep(radio.WriteMs);
                    if (radio.Gone || radio.Refuse) { error = 1167; return false; }
                    if (radio.RefuseNext > 0) { radio.RefuseNext--; error = 1460; return false; }
                    radio.Sent.Enqueue(report.ToArray());
                    if (report[0] != 0x31) return true;
                    var usb = report.Slice(2); // usb[i] of report 0x02
                    if ((usb[1] & 4) != 0) radio.Right = usb.Slice(12, 10).ContainsAnyExcept((byte)0) ? usb[11] : (byte)0;
                    if ((usb[1] & 8) != 0) radio.Left = usb.Slice(23, 10).ContainsAnyExcept((byte)0) ? usb[22] : (byte)0;
                    if ((usb[1] & 3) != 0 || (usb[39] & 4) != 0) { radio.MotorR = usb[3]; radio.MotorL = usb[4]; }
                    return true;
                }
            }
            public void Dispose() { lock (_lock) radio.OutputClosed++; }
        }
    }

    private static int FreePort() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); var p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }

    private sealed class Desk : BridgeHost, IDisposable
    {
        private readonly int _port = FreePort();
        private readonly string _virtual = DualSenseBridge.VirtualPath;
        public readonly List<Radio> Radios = [];
        public Radio Radio => Radios[^1];
        public volatile bool Installed = true, Present = true, Plugs = true, Stuck, Deaf;
        /// <summary>What Windows refuses to answer, by the name of the question.</summary>
        public volatile string Broken = "";
        private void Ask(string what) { if (Broken == what) throw new InvalidOperationException("refused: " + what); }
        public volatile Game? Game;
        public int Attaches, Stops, Fixes, Restored; public volatile bool Taken;
        public readonly ManualResetEventSlim Asked = new();
        public override int Port => _port;
        public override int ImportMs => 120;
        public override int WatchMs => 10;
        public override int RetryMs => 60;
        public override string? UsbIp() { Ask("UsbIp"); return Installed ? "usbip.exe" : null; }
        public override string? Pad() { Ask("Pad"); return Present ? @"\\?\hid#test" : null; }
        public override (IPadInput Input, IPadOutput Output) Open(string path) { lock (Radios) Radios.Add(new Radio { Deaf = Deaf }); return (Radio.Input, Radio.Output); }
        public override (bool Ok, string Message) Attach(CancellationToken cancel)
        {
            Attaches++; Asked.Set();
            if (Stuck) { cancel.WaitHandle.WaitOne(20000); return (false, "stuck"); }
            if (!Plugs) return (false, "refused by Windows");
            Game = new Game(_port);
            return (true, "");
        }
        public override void StopAttempts() { Stops++; Game?.Dispose(); Game = null; }
        public override List<string> WiredDualSenses() => Game is { Gone: false } ? [@"\\?\hid#wired", @"\\?\hid#virtual"] : [@"\\?\hid#wired"];
        public override Func<List<string>> KeepDefaults() => () => { if (!Taken) return []; Taken = false; Restored++; return ["playback", "recording"]; };
        public override HidHideState HidHide(string? pad) { Ask("HidHide"); return HidHideState.PadVisible; }
        public override string FixHidHide(string? pad) { Ask("FixHidHide"); Fixes++; return "fixed"; }
        public void Dispose() { Game?.Dispose(); DualSenseBridge.SetVirtualPath(_virtual); }
    }

    /// <summary>Windows with a game that has the virtual pad.</summary>
    private sealed class Game : IDisposable
    {
        private readonly TcpClient _tcp;
        private readonly NetworkStream _stream;
        public UsbIpChecks.Client Usb { get; }
        public volatile bool Gone;
        public Game(int port)
        {
            _tcp = new TcpClient("127.0.0.1", port) { NoDelay = true };
            _stream = _tcp.GetStream(); _stream.ReadTimeout = 5000;
            _stream.Write([0x01, 0x11, 0x80, 0x03, 0, 0, 0, 0, .. Encoding.ASCII.GetBytes("1-1"), .. new byte[29]]);
            var import = new byte[8 + 312];
            _stream.ReadExactly(import);
            Assert.Equal(0, import[7]);
            Usb = new(_stream);
        }
        public void Command(byte[] report) { Usb.Send(0, 3, data: report); Assert.Equal(0, Usb.Receive(false, 0).Status); }
        /// <summary>The link breaks in the middle of a transfer: its header says more than ever comes.</summary>
        public void Cut() { Gone = true; var half = new byte[60]; half[3] = 1; half[7] = 99; half[19] = 3; half[27] = 48; _stream.Write(half); _tcp.Close(); }
        public void Dispose() { Gone = true; _tcp.Dispose(); }
    }

    private static byte[] Command(byte flags) { var r = new byte[48]; r[0] = 2; r[1] = flags; return r; }
    private static byte[] TriggerWall(bool left = false) { var r = Command((byte)(left ? 8 : 4)); var at = left ? 22 : 11; r[at] = 0x21; r[at + 1] = 0xF0; r[at + 2] = 3; return r; }
    private static byte[] Motors(byte left, byte right) { var r = Command(3); r[3] = right; r[4] = left; return r; }

    /// <summary>What a game plays on the pad's four channels, in real time: speaker, then the two actuators.</summary>
    private static void Play(BridgeSession session, int ms, double haptic, double speaker = 0)
    {
        var start = Stopwatch.GetTimestamp();
        var pcm = new byte[480 * 8];
        for (var at = 0; at < ms; at += 10)
        {
            for (var f = 0; f < 480; f++)
            {
                var wave = Math.Sin(2 * Math.PI * 120 * (at * 48 + f) / 48000) * 32000;
                for (var c = 0; c < 4; c++) BitConverter.TryWriteBytes(pcm.AsSpan(f * 8 + c * 2), (short)(wave * (c < 2 ? speaker : haptic)));
            }
            session.Audio(pcm);
            while (Stopwatch.GetElapsedTime(start).TotalMilliseconds < at + 10) Thread.Sleep(1);
        }
    }

    private BridgeSession Bridge(Desk desk, BridgeOptions? options = null) => BridgeSession.Start("test", _ => { }, attach: false, options: options, host: desk);

    [Theory]
    [InlineData("paused")]
    [InlineData("cut")]
    [InlineData("stopped")]
    public void Nothing_a_game_switched_on_in_the_controller_outlives_it(string end)
    {
        using var desk = new Desk();
        var options = new BridgeOptions(HdRumble: false); // the pad's own motors
        using var session = Bridge(desk, options);
        using var game = new Game(session.Port);
        var radio = desk.Radio;
        game.Command(TriggerWall()); game.Command(TriggerWall(left: true)); game.Command(Motors(200, 90));
        Assert.Equal((0x21, 0x21, 200, 90), (radio.Right, radio.Left, radio.MotorL, radio.MotorR));
        switch (end)
        {
            case "paused": session.Options = options with { Vibration = 3, Trigger = 3 }; break;
            case "cut": game.Cut(); break;
            default: session.Dispose(); break;
        }
        Until(() => radio.AtRest, $"let go after {end}: R {radio.Right:X2} L {radio.Left:X2} motors {radio.MotorL}/{radio.MotorR}", 2500);
        if (end == "paused")
        {
            // While paused the game goes on and nothing of it is felt; afterwards its triggers are there again.
            game.Command(TriggerWall());
            Assert.True(radio.AtRest);
            session.Options = options;
            Until(() => (radio.Right, radio.Left) == (0x21, 0x21), "the game's triggers back");
            Assert.Equal((0, 0), (radio.MotorL, radio.MotorR)); // a motor waits for the game's next word
        }
        else if (end == "cut")
        {
            Assert.True(session.Alive);
            using var next = new Game(session.Port); // and Windows may plug it in again
            next.Command(TriggerWall());
            Assert.Equal(0x21, radio.Right);
        }
    }

    [Fact]
    public void Motors_the_controller_plays_itself_stop_when_the_rumble_becomes_haptics()
    {
        using var desk = new Desk();
        using var session = Bridge(desk, new BridgeOptions(HdRumble: true));
        using var game = new Game(session.Port);
        var radio = desk.Radio;
        // Beside the game's own haptics its rumble goes to the pad as it is.
        Play(session, 80, .8);
        game.Command(Motors(200, 200));
        Assert.Equal((200, 200), (radio.MotorL, radio.MotorR));
        // Its haptics are over, and only then does it end the rumble.
        Until(() => session.Snapshot().Source != FeedbackSource.GameHaptics, "haptics over");
        game.Command(Motors(0, 0));
        Until(() => radio.AtRest, "motors off", 1500);

        // The same when the player asks for HD haptics in the middle of it.
        session.Options = session.Options with { HdRumble = false };
        game.Command(Motors(150, 0));
        Assert.Equal(150, radio.MotorL);
        session.Options = session.Options with { HdRumble = true };
        Until(() => radio.AtRest, "motors off after the switch", 1500);
    }

    [Fact]
    public void Plain_rumble_goes_out_as_strong_as_the_player_set_it()
    {
        using var desk = new Desk();
        using var session = Bridge(desk, new BridgeOptions(Feel: new RumbleFeel()));
        using var game = new Game(session.Port);
        int Peak()
        {
            for (var i = 0; i < 12; i++) { game.Command(Motors(20, 0)); Thread.Sleep(15); }
            desk.Radio.Sent.Clear();
            for (var i = 0; i < 20; i++) { game.Command(Motors(20, 0)); Thread.Sleep(15); }
            return desk.Radio.Audio.SelectMany(p => p.AsSpan(12, Ds5Bluetooth.HapticBytes).ToArray()).Max(b => Math.Abs((int)(sbyte)b));
        }
        var plain = Peak();
        session.Options = session.Options with { Feel = new RumbleFeel(LowPercent: 150, Texture: 2) };
        var strong = Peak();
        Assert.True(plain > 0 && strong >= plain * 2, $"{plain} and then {strong}");
        // The pad's own motors stay out of it.
        Assert.Equal((0, 0), (desk.Radio.MotorL, desk.Radio.MotorR));
    }

    [Fact]
    public void A_late_transfer_is_caught_up_and_a_pause_is_not()
    {
        long ms = Stopwatch.Frequency / 1000, start = 1000 * ms, now = start;
        var clock = new IsoClock();
        double At(long due) => (due - start) / (double)ms;
        Assert.Equal(10, At(clock.Next(now, 10 * ms)), 1);
        Assert.Equal(20, At(clock.Next(now, 10 * ms)), 1);             // two waiting: exactly real time
        now = start + 45 * ms;                                         // 25 ms late
        var before = At(clock.Next(now, 10 * ms));
        Assert.Equal(52.5, before, 1);
        for (var i = 4; i <= 20; i++)
        {
            now = start + (long)(before * ms);
            var due = At(clock.Next(now, 10 * ms));
            Assert.True(due - before >= 7.4, $"transfer {i} only {due - before:0.0} ms after the last"); // never a burst
            before = due;
        }
        Assert.Equal(200, before, 1);                                  // back on time
        now = start + 5000 * ms;                                       // a pause is no debt
        Assert.Equal(5010, At(clock.Next(now, 10 * ms)), 1);
    }

    /// <summary>
    /// Windows hands over the next sound only when the last one is done, and the game's commands travel the same way. One
    /// that waits for the radio holds the sound up; that time has to be caught up, or the haptics run dry bit by bit.
    /// </summary>
    [Fact]
    public void Commands_that_wait_for_the_radio_do_not_eat_into_the_games_haptics()
    {
        const int Ms = 4000;
        using var desk = new Desk();
        using var session = Bridge(desk);
        using var game = new Game(session.Port);
        var radio = desk.Radio;
        var pcm = new byte[480 * 8];
        for (var f = 0; f < 480; f++)
            for (var c = 2; c < 4; c++) BitConverter.TryWriteBytes(pcm.AsSpan(f * 8 + c * 2), (short)(Math.Sin(2 * Math.PI * 100 * f / 48000) * 20000));
        var iso = Enumerable.Repeat(384, 10).ToArray();
        var send = new object();
        var clock = Stopwatch.StartNew();
        double played = 0, last = 0;
        var windows = new Thread(() =>
        {
            for (var i = 0; i < 2; i++) lock (send) game.Usb.Send(0, 1, data: pcm, iso: iso);
            while (clock.ElapsedMilliseconds < Ms)
            {
                if (game.Usb.Receive(false, 0).IsoActual.Length == 0) continue; // a command, done
                played += 10; last = clock.Elapsed.TotalMilliseconds;
                lock (send) game.Usb.Send(0, 1, data: pcm, iso: iso);
            }
        });
        windows.Start();
        while (clock.ElapsedMilliseconds < Ms - 300)
        {
            Thread.Sleep(170);
            radio.WriteMs = 30; // the radio is busy once
            lock (send) game.Usb.Send(0, 3, data: TriggerWall());
            Thread.Sleep(30);
            radio.WriteMs = 0;
        }
        windows.Join();
        var state = session.Snapshot();
        Assert.True(last - played < 60, $"{last - played:0} ms of {last:0} lost, {state.Underruns} gaps");
    }

    [Fact]
    public void A_command_the_radio_missed_is_said_twice()
    {
        using var desk = new Desk();
        using var session = Bridge(desk);
        using var game = new Game(session.Port);
        game.Command(TriggerWall());
        Assert.Equal(0x21, desk.Radio.Right);
        desk.Radio.RefuseNext = 1;
        var off = Command(4); off[11] = 5;
        game.Command(off);
        Assert.True(desk.Radio.AtRest);
    }

    [Fact]
    public void A_start_that_is_no_longer_wanted_ends_at_once_and_leaves_nothing()
    {
        using var desk = new Desk { Stuck = true };
        using var cancel = new CancellationTokenSource();
        Exception? ended = null;
        var starting = new Thread(() => { try { BridgeSession.Start("test", _ => { }, host: desk, cancel: cancel.Token).Dispose(); } catch (Exception ex) { ended = ex; } });
        starting.Start();
        Assert.True(desk.Asked.Wait(5000));
        var took = Took(() => { cancel.Cancel(); Assert.True(starting.Join(8000)); });
        Assert.InRange(took, 0, 2500);
        Assert.IsAssignableFrom<OperationCanceledException>(ended);
        Assert.Equal((1, 1, 1, 0), (desk.Radio.InputClosed, desk.Radio.OutputClosed, desk.Stops, desk.Radio.UsedClosed));
        NoThreads(BridgeThreads);
        var again = new TcpListener(IPAddress.Loopback, desk.Port); again.Start(); again.Stop(); // the port is free
    }

    [Fact]
    public void A_start_that_fails_closes_the_controller_it_had_opened()
    {
        using var desk = new Desk();
        var taken = new TcpListener(IPAddress.Loopback, desk.Port);
        taken.Start();
        Assert.Contains(desk.Port.ToString(), Assert.Throws<InvalidOperationException>(() => BridgeSession.Start("test", _ => { }, host: desk)).Message);
        taken.Stop();
        desk.Deaf = true;
        Assert.Contains("0x05", Assert.Throws<InvalidOperationException>(() => BridgeSession.Start("test", _ => { }, host: desk)).Message);
        desk.Deaf = false; desk.Plugs = false;
        Assert.Equal("refused by Windows", Assert.Throws<InvalidOperationException>(() => BridgeSession.Start("test", _ => { }, host: desk)).Message);
        Assert.Equal(3, desk.Radios.Count);
        Assert.All(desk.Radios, r => Assert.Equal((1, 1, 0), (r.InputClosed, r.OutputClosed, r.UsedClosed)));
        NoThreads(BridgeThreads);
    }

    [Fact]
    public void Stopping_in_full_traffic_with_a_slow_radio_does_not_hang()
    {
        for (var turn = 0; turn < 3; turn++)
        {
            using var desk = new Desk();
            var session = Bridge(desk);
            var game = new Game(session.Port);
            var radio = desk.Radio;
            var on = true;
            radio.WriteMs = 25;
            var playing = new Thread(() => { while (Volatile.Read(ref on)) Play(session, 40, .8, .3); });
            var commanding = new Thread(() => { try { while (Volatile.Read(ref on)) { game.Command(TriggerWall()); game.Command(Motors(99, 99)); } } catch (Exception ex) when (ex is IOException or ObjectDisposedException) { } });
            var setting = new Thread(() => { for (var i = 0; Volatile.Read(ref on); i++) { session.Options = new BridgeOptions(Vibration: i % 4, Trigger: i % 3, MicMuted: i % 2 == 0, HeadphoneVolume: i % 100); Thread.Sleep(3); } });
            foreach (var t in new[] { playing, commanding, setting }) t.Start();
            Thread.Sleep(200);
            Assert.InRange(Took(session.Dispose), 0, 3000);
            session.Dispose();
            var sent = radio.Sent.Count;
            Volatile.Write(ref on, false);
            foreach (var t in new[] { playing, commanding, setting }) Assert.True(t.Join(6000));
            game.Dispose();
            Assert.Equal((1, 1, 0, sent), (radio.InputClosed, radio.OutputClosed, radio.UsedClosed, radio.Sent.Count));
            Assert.True(radio.AtRest, $"R {radio.Right:X2} motors {radio.MotorL}/{radio.MotorR}");
            NoThreads(BridgeThreads);
        }
    }

    [Fact]
    public void What_the_player_presses_goes_to_the_game_and_the_battery_and_microphone_do_not()
    {
        using var desk = new Desk();
        var profile = -1; var taps = 0;
        using var session = Bridge(desk);
        session.ProfileRequested = p => profile = p; session.MuteTapped = () => taps++;
        var radio = desk.Radio;
        byte[] Blue(byte face = 8, byte system = 0, byte battery = 0x08, byte jack = 0) { var r = new byte[78]; r[0] = 0x31; r[1] = 1; r[2] = r[3] = r[4] = r[5] = 128; r[9] = face; r[11] = system; r[54] = battery; r[55] = jack; return r; }
        var pad = new PadState();
        Until(() => session.CopyInput(pad) && pad.IsNeutral, "first report");
        var before = session.RouteVersion;
        for (var i = 0; i < 20; i++) radio.Next.Enqueue(Blue(face: 0x28, battery: 0x15, jack: 1));
        Until(() => session.CopyInput(pad) && pad.A, "cross");
        Until(() => session.Snapshot() is { Battery: > 0, Charging: true } && session.UseHeadphones && session.RouteVersion > before, "battery and headphones");
        for (var i = 0; i < 5; i++) radio.Next.Enqueue(Blue(face: 0x00, system: 0x10)); // Fn + up
        Until(() => profile == 0, "profile");
        for (var i = 0; i < 5; i++) radio.Next.Enqueue(Blue(system: 0x04));
        Until(() => taps == 1, "mute");
        // A game listens: the pad is told, its frames are taken, and muting ends it.
        session.MicrophoneOpened(true);
        Assert.True(session.MicrophoneOn);
        Assert.Contains(radio.Sent, r => r[0] == 0x32 && r[4] == 3);
        var voice = new byte[78]; voice[0] = 0x31; voice[1] = 2; voice[3] = 0x48;
        radio.Next.Enqueue(voice);
        var pcm = new byte[192];
        Until(() => session.Microphone.Frames + session.Microphone.Failed > 0, "microphone frame");
        session.ReadMicrophone(pcm);
        session.Options = session.Options with { MicMuted = true };
        Assert.False(session.MicrophoneOn);
        Assert.Contains(radio.Sent, r => r[0] == 0x32 && r[4] == 2);
        pcm.AsSpan().Fill(1);
        session.ReadMicrophone(pcm);
        Assert.All(pcm, b => Assert.Equal(0, b));
        // The pad walks away.
        radio.Gone = true;
        Until(() => !session.Alive, "link lost");
        Assert.InRange(Took(session.Dispose), 0, 2500);
    }

    private static string Drain(DualSenseBridge bridge) { var all = new StringBuilder(); while (bridge.TryReadMessage(out var m)) all.AppendLine(m); return all.ToString(); }

    [Fact]
    public void The_bridge_comes_and_goes_with_its_controller_its_driver_and_the_players_wish()
    {
        using var desk = new Desk { Installed = false, Present = false };
        using var bridge = new DualSenseBridge(desk);
        Assert.Equal(BridgeState.Off, bridge.Status.State);
        bridge.SetEnabled(true);
        Until(() => bridge.Status.State == BridgeState.NeedsUsbIp, "driver missing");
        desk.Installed = true;
        Until(() => bridge.Status.State == BridgeState.WaitingForPad, "no pad");
        desk.Taken = true;
        desk.Present = true;
        Until(() => bridge.Status.State == BridgeState.Running, "running");
        Until(() => desk.Restored == 1 && DualSenseBridge.VirtualPath.Contains("virtual"), "defaults back and own pad known");
        bridge.Configure(new BridgeOptions(Vibration: 2));
        Until(() => desk.Radio.Sent.Any(r => r[0] == 0x31 && (r[4] & 0x40) != 0 && r[39] == 4), "intensity at once");
        bridge.FixHidHide();
        Until(() => desk.Fixes == 1 && bridge.Status.State == BridgeState.Running, "HidHide");

        for (var turn = 0; turn < 4; turn++)
        {
            var radio = desk.Radio;
            desk.Game!.Command(TriggerWall());
            radio.Gone = true;
            Until(() => desk.Radios.Count > 0 && !ReferenceEquals(desk.Radio, radio) && bridge.Status.State == BridgeState.Running, "back after the link was lost");
            Assert.Equal((1, 1, 0), (radio.InputClosed, radio.OutputClosed, radio.UsedClosed));
        }
        Assert.Contains("ارتباط بلوتوث دسته قطع شد", Drain(bridge));
        var last = desk.Radio;
        desk.Game!.Command(TriggerWall());
        Assert.InRange(Took(() => bridge.StopAndWait(4000)), 0, 3000);
        Assert.Equal((BridgeState.Off, 1, true), (bridge.Status.State, last.OutputClosed, last.AtRest));
        NoThreads(BridgeThreads);
        bridge.SetEnabled(true);
        Until(() => bridge.Status.State == BridgeState.Running, "and on again");
        Assert.InRange(Took(bridge.Dispose), 0, 3000);
        Assert.Equal(1, desk.Radio.OutputClosed);
        NoThreads([.. BridgeThreads, "DualSense USB bridge"]);
    }

    [Theory, InlineData("UsbIp"), InlineData("Pad"), InlineData("HidHide")]
    public void A_question_Windows_does_not_answer_costs_one_round_and_not_the_program(string what)
    {
        using var desk = new Desk { Broken = what };
        using var bridge = new DualSenseBridge(desk);
        bridge.SetEnabled(true);
        Until(() => bridge.Status is { State: BridgeState.Failed } s && s.Detail.Contains("refused: " + what), "said so");
        desk.Broken = "";
        Until(() => bridge.Status.State == BridgeState.Running, "running once Windows answers");
        Assert.InRange(Took(() => bridge.StopAndWait(4000)), 0, 3000);
        Assert.Equal(BridgeState.Off, bridge.Status.State);
    }

    [Fact]
    public void A_HidHide_that_cannot_be_changed_is_reported()
    {
        using var desk = new Desk { Broken = "FixHidHide" };
        using var bridge = new DualSenseBridge(desk);
        var answers = new ConcurrentQueue<string>();
        bridge.HidHideAnswered = answers.Enqueue;
        bridge.FixHidHide();
        Until(() => answers.Any(a => a.Contains("refused: FixHidHide")), "answered");
        desk.Broken = "";
        bridge.FixHidHide();
        Until(() => answers.Contains("fixed"), "and works again");
    }

    [Fact]
    public void A_tool_that_leaves_a_program_behind_does_not_hold_up_the_bridge()
    {
        (int Code, string Output) answer = default;
        // The one left behind keeps the pipe open for twenty seconds.
        Assert.InRange(Took(() => answer = UsbIpTool.Ask("cmd.exe", "/c start /b ping -n 20 127.0.0.1", 5000)), 0, 8000);
        Assert.Equal(0, answer.Code);
        Assert.Equal((3, "ready"), UsbIpTool.Ask("cmd.exe", "/c echo ready& exit 3", 5000) is var (code, said) ? (code, said.Trim()) : default);
        Assert.InRange(Took(() => answer = UsbIpTool.Ask("ping.exe", "-n 20 127.0.0.1", 300)), 0, 3000);
        Assert.Equal(-1, answer.Code);
    }

    [Fact]
    public void The_microphone_ends_up_as_the_game_and_the_player_left_it()
    {
        using var desk = new Desk();
        using var session = Bridge(desk);
        for (var round = 0; round < 150; round++)
        {
            bool open = round % 2 == 0, muted = round % 3 == 0;
            using var both = new Barrier(2);
            var player = new Thread(() => { both.SignalAndWait(); session.Options = session.Options with { MicMuted = !muted }; session.Options = session.Options with { MicMuted = muted }; });
            player.Start();
            both.SignalAndWait();
            session.MicrophoneOpened(!open); session.MicrophoneOpened(open);
            player.Join();
            Assert.Equal(open && !muted, session.MicrophoneOn);
            // The pad was told the same last.
            var told = desk.Radio.Sent.LastOrDefault(r => r[0] == 0x32);
            Assert.Equal(open && !muted, told != null && told[4] == 3);
        }
    }

    [Fact]
    public void Switching_the_bridge_off_or_closing_the_app_does_not_wait_for_a_start()
    {
        using var desk = new Desk { Stuck = true };
        var bridge = new DualSenseBridge(desk);
        bridge.SetEnabled(true);
        Assert.True(desk.Asked.Wait(5000));
        Assert.InRange(Took(() => bridge.StopAndWait(10000)), 0, 2500);
        Assert.Equal(BridgeState.Off, bridge.Status.State);
        Assert.Equal((1, 1), (desk.Radio.InputClosed, desk.Radio.OutputClosed));
        desk.Asked.Reset();
        bridge.SetEnabled(true);
        Assert.True(desk.Asked.Wait(5000));
        Assert.InRange(Took(bridge.Dispose), 0, 2500);
        Assert.All(desk.Radios, r => Assert.Equal((1, 1, 0), (r.InputClosed, r.OutputClosed, r.UsedClosed)));
        NoThreads([.. BridgeThreads, "DualSense USB bridge"]);
    }

    // ---- The game's haptics on their way to the pad ----------------------------------------------------------

    [Fact]
    public void Silence_sends_nothing_a_gap_is_counted_and_nothing_old_comes_back()
    {
        using var desk = new Desk();
        using var session = Bridge(desk);
        var radio = desk.Radio;
        Play(session, 300, 0);
        Assert.Empty(radio.Audio);
        Assert.Equal((0L, 0L, FeedbackSource.Waiting), (session.Snapshot().HapticPackets, session.Snapshot().Underruns, session.Snapshot().Source));

        Play(session, 500, .8);
        Assert.Equal(FeedbackSource.GameHaptics, session.Snapshot().Source);
        Assert.InRange(radio.Audio.Length, 16, 25); // one every 21.33 ms, after a cushion of two
        Assert.Contains(radio.Audio, Radio.Loud);
        // The game stalls in the middle of its sound.
        Until(() => session.Snapshot().Underruns >= 1, "underrun");
        // It closes the stream while more is on its way.
        Play(session, 100, .8);
        session.AudioStopped();
        Thread.Sleep(60);
        var sent = radio.Audio.Length; var dry = session.Snapshot().Underruns;
        Thread.Sleep(150);
        Assert.Equal((sent, dry), (radio.Audio.Length, session.Snapshot().Underruns)); // no tail, and an end is not a fault
        // It comes back with a voice only: whatever the actuators had before is gone.
        Play(session, 400, 0, .5);
        var back = radio.Audio[sent..];
        Assert.True(back.Length > 8, $"{back.Length} packets");
        Assert.DoesNotContain(back, Radio.Loud);
        Assert.All(back, p => Assert.Equal(0xD3, p[140])); // and it has the speaker
        Assert.True(session.Snapshot().Speaker);
        Until(() => !session.Snapshot().Speaker, "lane closes by itself");
    }

    [Fact]
    public void Plain_rumble_plays_as_haptics_until_the_game_ends_it_or_is_gone()
    {
        using var desk = new Desk();
        using var session = Bridge(desk);
        var radio = desk.Radio;
        using (var game = new Game(session.Port))
        {
            game.Command(Motors(255, 120));
            Until(() => radio.Audio.Any(Radio.Loud), "rumble as haptics");
            Assert.True(radio.AtRest); // not on the pad's own motors as well
            Assert.Equal(FeedbackSource.ConvertedRumble, session.Snapshot().Source);
            game.Command(Motors(0, 0));
            Until(() => session.Snapshot().Source == FeedbackSource.Waiting, "ended by the game");
            game.Command(Motors(255, 255));
            Until(() => session.Snapshot().Source == FeedbackSource.ConvertedRumble, "again");
            game.Cut();
        }
        Until(() => session.Snapshot().Source == FeedbackSource.Waiting, "ended by the cut");
        Thread.Sleep(100);
        var sent = radio.Audio.Length;
        Thread.Sleep(100);
        Assert.Equal(sent, radio.Audio.Length);
        // Vibration off: neither way.
        session.Options = session.Options with { Vibration = 3 };
        using var second = new Game(session.Port);
        second.Command(Motors(255, 255));
        Play(session, 200, .8);
        Assert.DoesNotContain(radio.Audio[sent..], Radio.Loud);
        Assert.True(radio.AtRest);
    }

    // ---- HD haptics in compatibility mode ---------------------------------------------------------------------

    private sealed class Speaker : IHapticStream
    {
        public volatile float Peak; public volatile bool Broken; public int Closed, Written; private long _at;
        public int Wanted() { if (Broken) throw new COMException("device gone", unchecked((int)0x88890004)); var now = Environment.TickCount64; if (now - _at < 8) return 0; _at = now; return 480; }
        public void Write(ReadOnlySpan<float> speaker, ReadOnlySpan<float> left, ReadOnlySpan<float> right)
        {
            Assert.Equal(0, Closed);
            foreach (var v in left) Peak = Math.Max(Peak, Math.Abs(v));
            foreach (var v in right) Peak = Math.Max(Peak, Math.Abs(v));
            foreach (var v in speaker) Assert.Equal(0, v);
            Written++;
        }
        public void Dispose() => Closed++;
    }

    [Fact]
    public void Another_way_to_the_controller_starts_silent_and_the_old_one_is_closed()
    {
        var radio = new Radio(); var speaker = new Speaker();
        var audio = new ControllerAudio(t => t.Bluetooth ? new(radio.Output, null) : new(null, speaker));
        Assert.False(audio.Ready);
        audio.SetTarget(new(true, "test"));
        Until(() => audio.Ready, "Bluetooth");
        Thread.Sleep(100);
        Assert.Empty(radio.Audio); // silence is not sent
        audio.SetRumble(60000, 60000, 5000);
        Until(() => radio.Audio.Any(Radio.Loud) && audio.Status is { Streaming: true, Transport: "Bluetooth 0x39" }, "felt over Bluetooth");
        // The cable goes in while the game still vibrates.
        audio.SetTarget(new(false, UsbEndpointId: "test"));
        Until(() => speaker.Written > 0, "USB");
        var sent = radio.Sent.Count;
        Until(() => speaker.Written > 15, "USB runs");
        Assert.Equal((0f, 1, sent), (speaker.Peak, radio.OutputClosed, radio.Sent.Count)); // what began on one way does not go on on the other
        audio.SetRumble(60000, 0, 200);
        Until(() => speaker.Peak > .2f, "felt over USB");
        audio.SetTarget(null);
        Until(() => !audio.Ready && speaker.Closed == 1, "handed over");
        audio.SetRumble(60000, 0, 60000);
        Assert.InRange(Took(audio.Dispose), 0, 1500);
        Assert.Equal((1, 1), (radio.OutputClosed, speaker.Closed));
        NoThreads("DualSense HD haptics", "Game audio capture");
    }

    [Fact]
    public void A_way_that_breaks_is_closed_said_once_and_tried_again()
    {
        var radios = new List<Radio>(); var speakers = new List<Speaker>(); var refuse = false;
        using var audio = new ControllerAudio(t =>
        {
            if (refuse) return new(null, null, "in use");
            if (t.Bluetooth) { radios.Add(new Radio()); return new(radios[^1].Output, null); }
            speakers.Add(new Speaker()); return new(null, speakers[^1]);
        });
        var said = new List<string>();
        bool Said(string what) { while (audio.TryReadMessage(out var m)) said.Add(m!); return said.Any(m => m.Contains(what)); }
        audio.SetTarget(new(true, "test"));
        Until(() => audio.Ready, "Bluetooth");
        radios[0].Refuse = true;
        audio.SetRumble(60000, 60000, 60000);
        Until(() => radios[0].OutputClosed == 1, "closed after twenty lost packets");
        Assert.True(Said("پاسخ نمی‌دهد"));
        Until(() => radios.Count == 2 && audio.Ready, "opened again");
        Thread.Sleep(150);
        Assert.Empty(radios[1].Audio); // the old rumble does not come back on its own
        audio.SetTarget(new(false, UsbEndpointId: "test"));
        Until(() => speakers.Count == 1 && speakers[0].Written > 0, "USB");
        speakers[0].Broken = true;
        Until(() => speakers[0].Closed == 1 && Said("جریان USB دسته قطع شد"), "USB lost");
        Until(() => speakers.Count == 2 && speakers[1].Written > 0, "USB again");
        refuse = true;
        audio.SetTarget(new(true, "other"));
        Until(() => Said("in use") && !audio.Ready && audio.Status.Error.Contains("in use"), "refused");
        said.Clear();
        Thread.Sleep(2300);
        Assert.False(Said("in use")); // tried again, not said again
        refuse = false;
        Until(() => audio.Ready, "free at last");
    }

    // ---- The sound of one game -----------------------------------------------------------------------------

    /// <summary>Windows' capture of one process, with packets from the test. Silent ones carry rubbish, as Windows' may.</summary>
    private sealed class Loopback : Wasapi.IAudioClient, GameAudioCapture.IAudioCaptureClient, IDisposable
    {
        private readonly ConcurrentQueue<(float[] Stereo, bool Silent)> _packets = new();
        private readonly GCHandle _memory = GCHandle.Alloc(new float[48000], GCHandleType.Pinned);
        private nint _event; private (float[] Stereo, bool Silent) _now;
        public int Started, Stopped, Held, Fail;
        [DllImport("kernel32.dll")] private static extern bool SetEvent(nint handle);
        public void Send(float value, int frames, bool silent = false) { _packets.Enqueue((Enumerable.Repeat(value, frames * 2).ToArray(), silent)); SetEvent(_event); }
        public int Initialize(uint shareMode, uint flags, long bufferDuration, long periodicity, ref Wasapi.WaveFormat format, nint session)
        { Assert.Equal((48000u, 2, 32), (format.SamplesPerSec, format.Channels, format.BitsPerSample)); return Fail; }
        public int SetEventHandle(nint handle) { _event = handle; return 0; }
        public int GetService(ref Guid iid, out object service) { service = this; return 0; }
        public int Start() { Started++; return 0; }
        public int Stop() { Stopped++; return 0; }
        public int GetNextPacketSize(out uint frames) { frames = _packets.TryPeek(out var p) ? (uint)p.Stereo.Length / 2 : 0; return Fail; }
        public int GetBuffer(out nint data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition)
        {
            _packets.TryDequeue(out _now); Held++;
            _now.Stereo.CopyTo((float[])_memory.Target!, 0);
            data = _memory.AddrOfPinnedObject(); frames = (uint)_now.Stereo.Length / 2; flags = _now.Silent ? 2u : 0; devicePosition = qpcPosition = 0;
            return 0;
        }
        public int ReleaseBuffer(uint frames) { Held--; return 0; }
        public int GetBufferSize(out uint frames) { frames = 0; return 0; } public int GetStreamLatency(out long latency) { latency = 0; return 0; }
        public int GetCurrentPadding(out uint frames) { frames = 0; return 0; } public int IsFormatSupported(uint shareMode, nint format, out nint closest) { closest = 0; return 0; }
        public int GetMixFormat(out nint format) { format = 0; return 0; } public int GetDevicePeriod(out long a, out long b) { a = b = 0; return 0; } public int Reset() => 0;
        public void Dispose() => _memory.Free();
    }

    [Fact]
    public void The_sound_of_a_game_is_taken_as_it_is_and_silence_is_silence()
    {
        using var windows = new Loopback();
        var heard = new List<float>();
        var buffer = new BassBuffer(); var samples = new float[2400];
        using (var tapped = new GameAudioCapture(7, s => heard.AddRange(s), pid => { Assert.Equal(7u, pid); return windows; }))
        {
            windows.Send(.5f, 480); windows.Send(.5f, 3000); windows.Send(.9f, 480, silent: true);
            Assert.True(tapped.Available.WaitOne(1000));
            tapped.Pull(buffer);
            Assert.Equal((480 + 3000 + 480) * 2, heard.Count);
            Assert.All(heard.Take(6960), v => Assert.Equal(.5f, v));
            Assert.All(heard.Skip(6960), v => Assert.Equal(0, v));
            buffer.Read(samples);
            Assert.All(samples, v => Assert.Equal(0, v)); // all of it went to the listener
            tapped.Pull(buffer); // nothing there: no wait
            Assert.Equal((1, 0), (windows.Started, windows.Held));
        }
        Assert.Equal(1, windows.Stopped);
        using (var bass = new GameAudioCapture(7, null, _ => windows))
        {
            windows.Send(.5f, 240);
            bass.Pull(buffer); buffer.Read(samples);
            Assert.Contains(samples, v => v > .05f);
            for (var i = 0; i < 8; i++) windows.Send(.9f, 1200, silent: true);
            bass.Pull(buffer); buffer.Read(samples);
            Assert.All(samples, v => Assert.InRange(Math.Abs(v), 0, .001f));
            // A game that never pauses must not keep its caller for ever.
            for (var i = 0; i < 100; i++) windows.Send(.1f, 48);
            bass.Pull(buffer);
            Assert.True(windows.GetNextPacketSize(out var left) == 0 && left == 48);
        }
        windows.Fail = unchecked((int)0x88890004);
        Assert.ThrowsAny<Exception>(() => new GameAudioCapture(7, null, _ => windows));
        Assert.Throws<TimeoutException>(() => new GameAudioCapture(7, null, _ => throw new TimeoutException()));
        Assert.Equal(0, windows.Held);
    }

    private sealed class Heard(uint pid) : IGameCapture
    {
        public uint Pid => pid; public readonly AutoResetEvent Signal = new(false); public volatile bool Broken; public int Closed;
        public WaitHandle Available => Signal;
        public void Pull(BassBuffer buffer) { if (Broken) throw new COMException("invalidated"); buffer.Write([pid]); }
        public void Dispose() { Closed++; }
    }

    [Fact]
    public void Another_game_a_game_that_ends_and_one_that_cannot_be_heard()
    {
        var opened = new ConcurrentQueue<Heard>(); var said = new ConcurrentQueue<string>(); var fail = false;
        using var worker = new GameAudioWorker(said.Enqueue, pid => { if (fail) throw new UnauthorizedAccessException("not allowed"); var h = new Heard(pid); opened.Enqueue(h); return h; }, "listening");
        var samples = new float[4];
        Until(() => worker.Select(1) != null, "first game");
        var first = worker.Select(1)!;
        opened.Last().Signal.Set();
        Until(() => { first.Read(samples); return samples[^1] == 1; }, "its sound");
        Assert.NotSame(first, worker.Select(2)); // at once: not one sample of the old game for the new one
        Until(() => worker.Select(2) != null, "second game");
        Assert.NotSame(first, worker.Select(2));
        Until(() => opened.First().Closed == 1, "first closed");
        // Its process ends while it is listened to.
        fail = true;
        opened.Last().Broken = true; opened.Last().Signal.Set();
        Until(() => worker.Select(2) == null && opened.Last().Closed == 1, "second closed");
        Assert.Null(worker.Select(3));
        Until(() => said.Any(m => m.Contains("not allowed")), "why");
        fail = false;
        Until(() => worker.Select(4) != null, "the next game is not made to wait");
        Assert.Null(worker.Select(0));
        Until(() => opened.All(h => h.Closed == 1), "nothing is listened to");
        Until(() => worker.Select(5) != null, "last");
        Assert.InRange(Took(worker.Dispose), 0, 1000);
        Assert.All(opened, h => Assert.Equal(1, h.Closed));
        NoThreads("Game audio capture");
    }

    // ---- The rim of the screen ---------------------------------------------------------------------------------

    private static void Paint(byte[] pixels, bool hurt)
    {
        for (var y = 0; y < ScreenSense.Height; y++)
            for (var x = 0; x < ScreenSense.Width; x++)
            {
                var i = (y * ScreenSense.Width + x) * 4;
                var rim = x < 6 || x >= ScreenSense.Width - 6 || y < 4 || y >= ScreenSense.Height - 4;
                (pixels[i], pixels[i + 1], pixels[i + 2]) = hurt && rim ? ((byte)10, (byte)10, (byte)230) : ((byte)90, (byte)90, (byte)90);
            }
    }

    [Fact]
    public void The_screen_is_looked_at_only_when_allowed_and_only_the_game_in_front()
    {
        var looks = new ConcurrentQueue<uint>(); var hurt = false; var made = 0;
        ScreenSense Look() { made++; return new((pid, pixels) => { looks.Enqueue(pid); Paint(pixels, hurt); return pid != 9; }); }
        var smart = new SmartHaptics(_ => { }, (pid, tap) => new Heard(pid)) { Look = Look };
        var pad = new PadState();
        void Update(uint pid) => smart.Update(pid == 0 ? SmartState.NoGame : SmartState.Listening, pid, "Game", pad, Environment.TickCount64);
        smart.Configure(new(true, SmartProfile.Shooter, false, 0, 0));
        Update(5); Thread.Sleep(350);
        Assert.Equal((0, false), (made, smart.Status().Seeing)); // not allowed: not even made
        smart.Configure(new(true, SmartProfile.Shooter, true, 0, 0));
        Thread.Sleep(350);
        Update(5);
        Until(() => smart.Status().Seeing, "seen");
        Assert.All(looks, pid => Assert.Equal(5u, pid));
        Assert.Equal(0, smart.Status().Danger);
        hurt = true;
        Until(() => smart.Status().Danger > .3f, "danger");
        Update(9); // another window whose picture cannot be read
        Until(() => smart.Status() is { Seeing: false, Danger: 0 }, "nothing remembered");
        Update(0);
        Thread.Sleep(300);
        var before = looks.Count;
        Thread.Sleep(600);
        Assert.Equal(before, looks.Count); // no game in front, nothing looked at
        Update(5);
        Until(() => looks.Count > before, "again");
        smart.Configure(new(true, SmartProfile.Shooter, false, 0, 0)); // permission taken back
        before = looks.Count;
        Thread.Sleep(600);
        Assert.Equal((before, 1, false), (looks.Count, made, smart.Status().Seeing));
        NoThreads("Screen rim");
        smart.Dispose();
    }

    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateBitmap(int width, int height, uint planes, uint bits, byte[] data);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint item);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);

    [Fact]
    public void Points_are_taken_from_where_the_window_is_now()
    {
        // A desktop of 1000 × 400: the left half is red, the right half green, the last 100 rows black.
        var desktop = new byte[1000 * 400 * 4];
        for (var y = 0; y < 300; y++) for (var x = 0; x < 1000; x++) desktop[(y * 1000 + x) * 4 + (x < 500 ? 2 : 1)] = 200;
        var screen = CreateCompatibleDC(0); var bitmap = CreateBitmap(1000, 400, 1, 32, desktop); var old = SelectObject(screen, bitmap);
        try
        {
            var pixels = new byte[ScreenSense.Width * ScreenSense.Height * 4];
            (int R, int G) Sum() { int r = 0, g = 0; for (var i = 0; i < pixels.Length; i += 4) { r += pixels[i + 2]; g += pixels[i + 1]; } return (r, g); }
            Assert.True(ScreenSense.Points(screen, 0, 0, 480, 270, pixels));
            Assert.True(Sum() is { R: > 0, G: 0 });
            Assert.True(ScreenSense.Points(screen, 510, 20, 480, 270, pixels)); // moved
            Assert.True(Sum() is { R: 0, G: > 0 });
            Assert.True(ScreenSense.Points(screen, 0, 0, 1000, 300, pixels));   // made larger
            Assert.True(Sum() is { R: > 0, G: > 0 });
            Assert.False(ScreenSense.Points(screen, 0, 300, 1000, 100, pixels)); // black: protected or full screen
            Assert.False(ScreenSense.Points(0x1234567, 0, 0, 480, 270, pixels));
        }
        finally { SelectObject(screen, old); DeleteObject(bitmap); DeleteDC(screen); }
        Assert.False(ScreenSense.Capture(uint.MaxValue, new byte[ScreenSense.Width * ScreenSense.Height * 4])); // no such process has the window in front
    }

    // ---- What a game is run in ------------------------------------------------------------------------------------

    /// <summary>The decisions of one evening, on a clock of their own.</summary>
    private sealed class Evening : IDisposable
    {
        public readonly GameLibrary Library; public readonly GameWatch Watch;
        public readonly List<string> Said = []; public readonly List<string> Notices = []; public readonly List<int> Profiles = [];
        public AppSettings Settings = new(LearnGames: true, AutoNativeForGames: true, BluetoothBridge: true, NativeHapticsPassthrough: false);
        public GameTracker.Tracked Game = new(); public HapticReport Haptics = new(); public BridgeStatus Bridge = new();
        public bool Native, Bluetooth = true, Driver = true, Steam; public long Now = 1_000_000; public int Asked;
        public Evening(string folder)
        {
            Library = new(Path.Combine(folder, "games.json"));
            Watch = new(Library, Said.Add, (title, _) => Notices.Add(title), p => { Profiles.Add(p); Settings = Settings with { ActiveProfile = p }; }, () => { Asked++; return Driver; }, _ => Steam);
        }
        public void Run(int ms = 250) { for (var t = 0; t < ms; t += 250) { Now += 250; Watch.Update(Settings, Now, Game, Haptics, Bridge, Native, Bluetooth); } }
        public void Play(string exe, bool front = true) { Game = new(exe, exe.Length == 0 ? 0 : exe.GetHashCode() | 1, front); Run(); }
        public void Up(long commands = 0, long haptic = 0, long session = 1) => Bridge = new BridgeStatus(BridgeState.Running, "") with { Drive = new GameDrive(session, Commands: commands, HapticMs: haptic) };
        public int Learned(string exe) => Library.Get(exe)?.Learned ?? 0;
        public void Dispose() => Library.Dispose();
    }

    [Fact]
    public void A_trial_is_asked_for_and_ends_with_an_answer()
    {
        using var evening = new Evening(_folder);
        evening.Play("Alpha");
        Assert.Equal(("Alpha", 0, ""), (evening.Watch.Game, evening.Watch.Decision.Mode, evening.Watch.DecisionGame));
        evening.Watch.RequestTrial("Alpha");
        evening.Run();
        Assert.True(evening.Watch.Decision is { Probe: true, Mode: 1 });
        // It drives the pad: native from now on.
        evening.Up(); evening.Run(5000);
        Assert.True(evening.Watch.Decision.Probe);
        evening.Up(commands: 3); evening.Run();
        Assert.Equal((1, 1, false, ""), (evening.Learned("Alpha"), evening.Watch.Decision.Mode, evening.Watch.Decision.Probe, evening.Watch.TrialRequest));

        // Another one does not. Only the time it is in front counts.
        evening.Bridge = new();
        evening.Play("Beta");
        evening.Watch.RequestTrial("Beta");
        evening.Run(); evening.Up(session: 2); evening.Run(20000);
        evening.Game = evening.Game with { Foreground = false }; evening.Run(60000);
        Assert.Equal((0, true), (evening.Learned("Beta"), evening.Watch.Decision.Probe));
        evening.Game = evening.Game with { Foreground = true }; evening.Run(GamePolicy.ProbeMs - 20000 + 500);
        Assert.Equal((2, 2, false), (evening.Learned("Beta"), evening.Watch.Decision.Mode, evening.Watch.Decision.Probe));
    }

    [Theory]
    [InlineData(false)] // the virtual pad never came up
    [InlineData(true)]  // it came up, and went away for good in the middle
    public void A_trial_without_a_pad_does_not_leave_the_game_without_one(bool cameUp)
    {
        using var evening = new Evening(_folder);
        evening.Play("Alpha");
        evening.Watch.RequestTrial("Alpha");
        evening.Run();
        if (cameUp) { evening.Up(); evening.Run(5000); }
        evening.Bridge = new(BridgeState.Failed, "no virtual pad");
        evening.Run(GamePolicy.ProbeStartMs - 1000);
        Assert.True(evening.Watch.Decision.Probe);
        evening.Run(2000);
        Assert.Equal((0, 0, ""), (evening.Watch.Decision.Mode, evening.Learned("Alpha"), evening.Watch.TrialRequest));
        Assert.Contains(evening.Said, m => m.Contains("no virtual pad"));
        evening.Run(5000);
        Assert.False(evening.Watch.Decision.Probe);
    }

    [Fact]
    public void A_trial_needs_everything_it_uses_and_ends_with_its_game()
    {
        using var evening = new Evening(_folder);
        evening.Driver = false;
        evening.Play("Alpha");
        evening.Watch.RequestTrial("Alpha");
        evening.Run(5000);
        Assert.Equal((false, 1), (evening.Watch.Decision.Probe, evening.Asked)); // Windows is not asked four times a second
        evening.Driver = true; evening.Run(60000);
        Assert.True(evening.Watch.Decision.Probe);
        // Closed in the middle: nothing is concluded, and the next game has nothing to do with it.
        evening.Up(); evening.Run(5000);
        evening.Play("");
        Assert.Equal((0, 0, ""), (evening.Watch.Decision.Mode, evening.Learned("Alpha"), evening.Watch.Game));
        evening.Play("Beta");
        Assert.False(evening.Watch.Decision.Probe);
        evening.Play("Alpha");
        Assert.True(evening.Watch.Decision.Probe); // still asked for
        evening.Play("Beta");
        evening.Play("Alpha", front: false);
        Assert.False(evening.Watch.Decision.Probe); // not from behind other windows
        evening.Bluetooth = false; evening.Play("Alpha");
        Assert.False(evening.Watch.Decision.Probe);
        evening.Bluetooth = true; evening.Settings = evening.Settings with { NativeHapticsPassthrough = true }; evening.Run();
        Assert.False(evening.Watch.Decision.Probe);
    }

    [Fact]
    public void A_games_profile_comes_with_it_and_the_players_own_comes_back()
    {
        using var evening = new Evening(_folder);
        evening.Library.Update("Alpha", e => e with { Profile = 2 });
        evening.Library.Update("Beta", e => e with { Profile = 3 });
        evening.Settings = evening.Settings with { ActiveProfile = 1 };
        evening.Play("Alpha"); evening.Run(2000);
        Assert.Equal([2], evening.Profiles);
        evening.Play("Beta");                 // straight from one to the other
        Assert.Equal([2, 3], evening.Profiles);
        evening.Play("Gamma");                // one without a profile of its own
        Assert.Equal([2, 3, 1], evening.Profiles);
        evening.Play("Alpha"); evening.Play("");
        Assert.Equal([2, 3, 1, 2, 1], evening.Profiles);
        evening.Settings = evening.Settings with { ActiveProfile = 2 };
        evening.Play("Alpha"); evening.Play("");
        Assert.Equal(5, evening.Profiles.Count); // already the right one
    }

    [Fact]
    public void In_native_mode_a_game_is_learned_from_and_the_player_told_what_is_wrong_once()
    {
        using var evening = new Evening(_folder);
        evening.Settings = evening.Settings with { NativeHapticsPassthrough = true }; evening.Native = true;
        evening.Up(); evening.Play("Alpha"); evening.Run(5000);
        evening.Up(commands: 1); evening.Run();
        Assert.Equal(1, evening.Learned("Alpha"));
        evening.Up(session: 2); evening.Play("Beta"); evening.Run(GamePolicy.ProbeMs - 1000);
        Assert.Empty(evening.Notices);
        evening.Run(90000);
        Assert.Equal((1, 0), (evening.Notices.Count, evening.Learned("Beta"))); // the player's choice: said, not decided
        // From Steam with plain rumble only: Steam Input has the pad.
        evening.Steam = true; evening.Settings = evening.Settings with { LearnGames = false };
        evening.Up(session: 3); evening.Play("Gamma"); evening.Run(1000);
        evening.Up(session: 3, commands: 9); evening.Run(GamePolicy.ProbeMs);
        Assert.Equal(2, evening.Notices.Count);
        Assert.Contains("لرزش ساده", evening.Notices[1]);
        // Over a cable its haptic sound gives it away.
        evening.Haptics = new HapticReport(Game: "Delta", GameFromAudio: true); evening.Game = new(); evening.Run();
        Assert.Equal(("Delta", 1), (evening.Watch.Game, evening.Learned("Delta")));
    }

    // ---- All of it in the engine -----------------------------------------------------------------------------------

    private sealed class NoPad : IVirtualPad
    {
        public VirtualPadKind Kind { get; set; } public bool IsConnected { get; private set; } public string LastError => ""; public int PlayerIndex => -1; public long ReportsSent => 0;
#pragma warning disable CS0067
        public event Action<byte, byte>? RumbleFeedback;
#pragma warning restore CS0067
        public void TryConnect() => IsConnected = true; public void Update(PadState pad) { } public void RefreshPlayerIndex() { } public void Dispose() => IsConnected = false;
    }

    private static readonly AppSettings Quiet = new(Deadzone: 0, TriggerThreshold: 0, PollingHz: 250, HdHaptics: true, BluetoothBridge: false, MuteButtonMic: false,
        ManageHapticLevels: false, LearnGames: false, AutoNativeForGames: false, LowBatteryWarning: false, SmartHaptics: true, SmartScreen: false);

    [Fact]
    public void Only_the_game_in_front_is_listened_to_and_it_keeps_its_name_behind_the_window()
    {
        using var simulated = new SimulatedDualSense();
        using var desk = new Desk();
        var speaker = new Speaker(); var opened = new ConcurrentQueue<Heard>();
        var front = new GameTracker.Tracked("Alpha", 41, true);
        var library = new GameLibrary(Path.Combine(_folder, "games.json"));
        using var engine = new ControllerEngine(Quiet, new NoPad(), library, padHidden: () => false,
            listen: (pid, _) => { var h = new Heard(pid); opened.Enqueue(h); return h; }, game: () => Volatile.Read(ref front), pc: desk,
            way: _ => new(null, speaker), sound: () => new("test", "Pad", HapticAudio.StateActive, 4, false, 1, 1, 1, 0x33, false));
        Until(() => engine.Smart is { State: SmartState.Listening, Game: "Alpha" }, "listening", 10000);
        Assert.Equal(41u, Assert.Single(opened).Pid);
        // Alt+Tab to the Studio: no listener, no sound taken, and the page still knows which game it is about.
        Volatile.Write(ref front, front with { Foreground = false });
        Until(() => engine.Smart is { State: SmartState.NoGame, Game: "Alpha" } && opened.All(h => h.Closed == 1), "behind the window");
        library.Update("Alpha", e => e with { NoSmart = true });
        Until(() => engine.Smart is { LeftOut: true, Game: "Alpha" }, "left out");
        Volatile.Write(ref front, front with { Foreground = true });
        Until(() => engine.Smart.State == SmartState.Excluded, "stays out in front");
        Thread.Sleep(150);
        Assert.Single(opened); // never listened to again
        library.Update("Alpha", e => e with { NoSmart = false });
        Until(() => engine.Smart.State == SmartState.Listening && opened.Count == 2, "back");
        Volatile.Write(ref front, new("Beta", 42, true));
        Until(() => engine.Smart is { State: SmartState.Listening, Game: "Beta" } && opened.Count == 3, "another game");
        Assert.Equal(42u, opened.Last().Pid);
        Volatile.Write(ref front, new());
        Until(() => engine.Smart is { State: SmartState.NoGame, Game: "" } && opened.All(h => h.Closed == 1), "closed");
        engine.Dispose();
        Assert.Equal(1, speaker.Closed);
        NoThreads("DualSense HD haptics", "Game audio capture", "DualSense USB bridge", "DualSense input and feedback");
    }
}
