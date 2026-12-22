using System.Runtime.InteropServices;
using static DualSenseStudio.App.Services.HapticAudio;

namespace DualSenseStudio.App.Services;

/// <summary>
/// WASAPI pieces for the USB haptic lane: a four-channel stream to the DualSense's own audio function
/// (1-2 speaker, 3-4 actuators), converted by Windows to the device format.
/// </summary>
internal static class Wasapi
{
    internal static IAudioClient Activate(string id)
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
        IMMDevice? device = null;
        try
        {
            HapticAudio.Check(enumerator.GetDevice(id, out device));
            return HapticAudio.Activate<IAudioClient>(device) ?? throw new InvalidOperationException("IAudioClient در دسترس نیست.");
        }
        finally { HapticAudio.Release(device); HapticAudio.Release(enumerator); }
    }

    internal static WaveFormat Float(int channels, uint mask) => new()
    {
        Tag = 0xFFFE, Channels = (ushort)channels, SamplesPerSec = 48000, AvgBytesPerSec = (uint)(48000 * channels * 4),
        BlockAlign = (ushort)(channels * 4), BitsPerSample = 32, Size = 22, ValidBits = 32, ChannelMask = mask,
        SubFormat = new("00000003-0000-0010-8000-00aa00389b71"),
    };

    internal const uint Shared = 0, AutoConvert = 0x80000000 | 0x08000000;

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    internal struct WaveFormat
    {
        public ushort Tag, Channels;
        public uint SamplesPerSec, AvgBytesPerSec;
        public ushort BlockAlign, BitsPerSample, Size, ValidBits;
        public uint ChannelMask;
        public Guid SubFormat;
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioClient
    {
        [PreserveSig] int Initialize(uint shareMode, uint flags, long bufferDuration, long periodicity, ref WaveFormat format, nint session);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(uint shareMode, nint format, out nint closest);
        [PreserveSig] int GetMixFormat(out nint format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(nint handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioRenderClient
    {
        [PreserveSig] int GetBuffer(uint frames, out nint data);
        [PreserveSig] int ReleaseBuffer(uint frames, uint flags);
    }

    internal static T Service<T>(IAudioClient client) where T : class
    {
        var iid = typeof(T).GUID;
        HapticAudio.Check(client.GetService(ref iid, out var service));
        return (T)service;
    }
}

/// <summary>Four-channel stream to a USB DualSense: the same layout games use for native haptics.</summary>
internal sealed class UsbControllerStream : IHapticStream
{
    public const int TargetFrames = 960; // keep ~20 ms queued
    private readonly Wasapi.IAudioClient _client;
    private readonly Wasapi.IAudioRenderClient _render;
    private readonly uint _bufferFrames;
    private float[] _scratch = new float[TargetFrames * 4];
    public string DeviceId { get; }

    public UsbControllerStream(string deviceId)
    {
        DeviceId = deviceId;
        _client = Wasapi.Activate(deviceId);
        try
        {
            var format = Wasapi.Float(4, 0x33); // front left/right = speaker, back left/right = actuators
            HapticAudio.Check(_client.Initialize(Wasapi.Shared, Wasapi.AutoConvert, 400_000, 0, ref format, 0));
            HapticAudio.Check(_client.GetBufferSize(out _bufferFrames));
            _render = Wasapi.Service<Wasapi.IAudioRenderClient>(_client);
            HapticAudio.Check(_client.Start());
        }
        catch { HapticAudio.Release(_client); throw; }
    }

    /// <summary>Frames to render now to stay about 20 ms ahead of the device.</summary>
    public int Wanted()
    {
        HapticAudio.Check(_client.GetCurrentPadding(out var padding));
        return (int)Math.Clamp(TargetFrames - (long)padding, 0, _bufferFrames - padding);
    }

    public void Write(ReadOnlySpan<float> speaker, ReadOnlySpan<float> left, ReadOnlySpan<float> right)
    {
        var frames = left.Length;
        if (frames == 0) return;
        if (_scratch.Length < frames * 4) _scratch = new float[frames * 4];
        for (var i = 0; i < frames; i++)
        {
            _scratch[i * 4] = speaker[i * 2]; _scratch[i * 4 + 1] = speaker[i * 2 + 1];
            _scratch[i * 4 + 2] = left[i]; _scratch[i * 4 + 3] = right[i];
        }
        HapticAudio.Check(_render.GetBuffer((uint)frames, out var data));
        Marshal.Copy(_scratch, 0, data, frames * 4);
        HapticAudio.Check(_render.ReleaseBuffer((uint)frames, 0));
    }

    public void Dispose()
    {
        try { _client.Stop(); } catch { }
        HapticAudio.Release(_render); HapticAudio.Release(_client);
    }
}
