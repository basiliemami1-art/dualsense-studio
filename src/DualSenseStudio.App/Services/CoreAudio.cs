using System.Runtime.InteropServices;

namespace DualSenseStudio.App.Services;

public sealed record AudioEndpointInfo(string Id, string Name, uint State, int Channels, bool Muted,
    float Master, float Speaker, float Haptic, uint SpeakerMask, bool IsDefault)
{
    public bool IsActive => State == HapticAudio.StateActive;
    public bool IsDisabled => State == HapticAudio.StateDisabled;
    public bool HasHapticChannels => IsActive && Channels >= 4;
    public bool StereoSpeakerSetup => SpeakerMask != 0 && System.Numerics.BitOperations.PopCount(SpeakerMask) < 4;
}

/// <summary>
/// Finds the DualSense USB audio function through Windows Core Audio. Its four channels are
/// speaker/headset left-right (1-2) and the left-right haptic actuators (3-4); games with native
/// DualSense support stream haptics there. Owned by one MTA thread; never touches the HID device.
/// </summary>
internal sealed class HapticAudio : IDisposable
{
    public const uint StateActive = 1, StateDisabled = 2, StateNotPresent = 4, StateUnplugged = 8;
    private const int Render = 0, RoleConsole = 0, RoleMultimedia = 1, ActiveSession = 1;
    private const uint ClsCtxAll = 0x17, StateAll = 0xF;
    private const ushort VtUInt = 19, VtLpwstr = 31;
    internal static readonly PropertyKey DeviceFriendlyName = new(new("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);
    private static readonly PropertyKey InterfaceFriendlyName = new(new("026e516e-b814-414b-83cd-856d6fef4822"), 2);
    private static readonly PropertyKey PhysicalSpeakers = new(new("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), 3);
    private static readonly Guid Context = new("6a3d1f6e-2c1b-4b8e-9c61-5e2b7d0c4a11");
    private readonly float[] _peaks = new float[8];
    private IMMDeviceEnumerator? _enumerator;
    private IMMDevice? _device;
    private IAudioEndpointVolume? _volume;
    private IAudioMeterInformation? _meter;
    private string _deviceId = "";

    /// <summary>
    /// Mutes or unmutes Windows' default recording device (the PS5-style mute button); null only reads.
    /// Returns whether it was muted before, or null when there is no recording device or Windows refused.
    /// </summary>
    public static bool? SetDefaultMicrophoneMute(bool? mute)
    {
        const int capture = 1;
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioEndpointVolume? volume = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            if (enumerator.GetDefaultAudioEndpoint(capture, RoleConsole, out device) != 0) return null;
            volume = Activate<IAudioEndpointVolume>(device);
            if (volume == null || volume.GetMute(out var was) != 0) return null;
            var context = Context;
            if (mute is { } wanted && was != wanted && volume.SetMute(wanted, ref context) < 0) return null;
            return was;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { return null; }
        finally { Release(volume); Release(device); Release(enumerator); }
    }

    /// <summary>The best DualSense audio endpoint, or null when the controller has no audio path (Bluetooth).</summary>
    public AudioEndpointInfo? Probe()
    {
        _enumerator ??= (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
        Check(_enumerator.EnumAudioEndpoints(Render, StateAll, out var collection));
        IMMDevice? best = null;
        string bestId = "", bestName = "";
        uint bestState = 0;
        var bestRank = 0;
        try
        {
            Check(collection.GetCount(out var count));
            for (uint i = 0; i < count; i++)
            {
                if (collection.Item(i, out var device) != 0) continue;
                var keep = false;
                try
                {
                    var name = ReadNames(device, out var display);
                    if (name.Length == 0 || device.GetState(out var state) != 0 || device.GetId(out var id) != 0) continue;
                    var rank = Rank(name, state, state == StateActive ? ChannelCount(device) : 0);
                    if (rank <= bestRank) continue;
                    Release(best);
                    best = device; bestId = id; bestName = display; bestState = state; bestRank = rank; keep = true;
                }
                finally { if (!keep) Release(device); }
            }
        }
        finally { Release(collection); }

        if (best == null) { ReleaseDevice(); return null; }
        if (bestId != _deviceId || bestState != StateActive || _volume == null) Attach(best, bestId, bestState);
        else Release(best);
        return Describe(bestId, bestName, bestState);
    }

    // DS4 is also called "Wireless Controller" but has only two channels and no haptic actuators.
    internal static int Rank(string name, uint state, int channels)
    {
        var dualSense = name.Contains("DualSense", StringComparison.OrdinalIgnoreCase);
        if (!dualSense && !name.Contains("Wireless Controller", StringComparison.OrdinalIgnoreCase)) return 0;
        if (state == StateActive) return channels >= 4 ? 5 : dualSense ? 4 : 0;
        if (state == StateDisabled) return dualSense ? 3 : 2;
        return dualSense ? 1 : 0;
    }

    private void Attach(IMMDevice device, string id, uint state)
    {
        ReleaseDevice();
        _device = device; _deviceId = id;
        if (state != StateActive) return;
        _volume = Activate<IAudioEndpointVolume>(device);
        _meter = Activate<IAudioMeterInformation>(device);
    }

    private AudioEndpointInfo Describe(string id, string name, uint state)
    {
        int channels = 0;
        bool muted = false;
        float master = 0, speaker = 0, haptic = 0;
        if (_volume != null)
        {
            if (_volume.GetChannelCount(out var n) == 0) channels = (int)n;
            _volume.GetMute(out muted);
            _volume.GetMasterVolumeLevelScalar(out master);
            speaker = haptic = master;
            if (channels >= 4)
            {
                speaker = Average(0, 1);
                haptic = Average(2, 3);
            }
        }
        var isDefault = state == StateActive && (IsDefault(RoleConsole, id) || IsDefault(RoleMultimedia, id));
        return new(id, name, state, channels, muted, master, speaker, haptic, ReadUInt(_device, PhysicalSpeakers), isDefault);
    }

    private float Average(uint a, uint b)
    {
        _volume!.GetChannelVolumeLevelScalar(a, out var first);
        _volume.GetChannelVolumeLevelScalar(b, out var second);
        return (first + second) / 2;
    }

    /// <summary>Unmutes the controller and sets speaker (1-2) and haptic (3-4) channel levels.</summary>
    public bool SetLevels(float speaker, float haptic, out bool perChannel)
    {
        perChannel = false;
        if (_volume == null) return false;
        var context = Context;
        if (_volume.GetMute(out var muted) == 0 && muted) _volume.SetMute(false, ref context);
        speaker = Math.Clamp(speaker, 0, 1); haptic = Math.Clamp(haptic, 0, 1);
        if (_volume.GetChannelCount(out var channels) == 0 && channels >= 4)
        {
            var ok = _volume.SetChannelVolumeLevelScalar(2, haptic, ref context) == 0;
            ok &= _volume.SetChannelVolumeLevelScalar(3, haptic, ref context) == 0;
            ok &= _volume.SetChannelVolumeLevelScalar(0, speaker, ref context) == 0;
            ok &= _volume.SetChannelVolumeLevelScalar(1, speaker, ref context) == 0;
            if (ok) { perChannel = true; return true; }
        }
        // Fallback: one level for the whole controller, which still scales game haptics.
        return _volume.SetMasterVolumeLevelScalar(haptic, ref context) == 0;
    }

    /// <summary>Live post-mix peaks of the haptic channels; shows whether a game is driving the actuators.</summary>
    public (float Left, float Right) HapticPeaks()
    {
        if (_meter == null || _meter.GetMeteringChannelCount(out var count) != 0 || count < 4 || count > _peaks.Length) return (0, 0);
        return _meter.GetChannelsPeakValues(count, _peaks) == 0 ? (_peaks[2], _peaks[3]) : (0, 0);
    }

    /// <summary>Processes with an active audio stream on the attached endpoint, system sounds excluded.</summary>
    public List<uint> ActiveSessionProcesses()
    {
        var result = new List<uint>();
        if (_device == null || _volume == null) return result;
        var manager = Activate<IAudioSessionManager2>(_device);
        if (manager == null) return result;
        IAudioSessionEnumerator? sessions = null;
        try
        {
            if (manager.GetSessionEnumerator(out sessions) != 0 || sessions.GetCount(out var count) != 0) return result;
            for (var i = 0; i < count; i++)
            {
                if (sessions.GetSession(i, out var session) != 0) continue;
                try
                {
                    if (session is not IAudioSessionControl2 control) continue;
                    if (control.GetState(out var state) != 0 || state != ActiveSession) continue;
                    if (control.IsSystemSoundsSession() == 0) continue;
                    if (control.GetProcessId(out var pid) == 0 && pid != 0) result.Add(pid);
                }
                finally { Release(session); }
            }
        }
        finally { Release(sessions); Release(manager); }
        return result;
    }

    private bool IsDefault(int role, string id)
    {
        if (_enumerator!.GetDefaultAudioEndpoint(Render, role, out var device) != 0) return false;
        try { return device.GetId(out var defaultId) == 0 && defaultId == id; }
        finally { Release(device); }
    }

    private static int ChannelCount(IMMDevice device)
    {
        var volume = Activate<IAudioEndpointVolume>(device);
        try { return volume != null && volume.GetChannelCount(out var count) == 0 ? (int)count : 0; }
        finally { Release(volume); }
    }

    private static string ReadNames(IMMDevice device, out string display)
    {
        display = "";
        if (device.OpenPropertyStore(0, out var store) != 0) return "";
        try
        {
            display = ReadString(store, DeviceFriendlyName);
            return $"{display} {ReadString(store, InterfaceFriendlyName)}".Trim();
        }
        finally { Release(store); }
    }

    internal static string ReadString(IPropertyStore store, PropertyKey key)
    {
        if (store.GetValue(ref key, out var value) != 0) return "";
        try { return value.Type == VtLpwstr && value.Pointer != 0 ? Marshal.PtrToStringUni(value.Pointer) ?? "" : ""; }
        finally { PropVariantClear(ref value); }
    }

    private static uint ReadUInt(IMMDevice? device, PropertyKey key)
    {
        if (device == null || device.OpenPropertyStore(0, out var store) != 0) return 0;
        try
        {
            if (store.GetValue(ref key, out var value) != 0) return 0;
            try { return value.Type == VtUInt ? value.UInt : 0; }
            finally { PropVariantClear(ref value); }
        }
        finally { Release(store); }
    }

    internal static T? Activate<T>(IMMDevice device) where T : class
    {
        var iid = typeof(T).GUID;
        return device.Activate(ref iid, ClsCtxAll, 0, out var instance) == 0 ? instance as T : null;
    }

    private void ReleaseDevice()
    {
        Release(_meter); Release(_volume); Release(_device);
        _meter = null; _volume = null; _device = null; _deviceId = "";
    }

    public void Dispose()
    {
        ReleaseDevice();
        Release(_enumerator); _enumerator = null;
    }

    internal static void Release(object? com) { if (com != null && Marshal.IsComObject(com)) Marshal.ReleaseComObject(com); }
    internal static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

    [DllImport("ole32.dll")] internal static extern int PropVariantClear(ref PropVariant value);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct PropertyKey(Guid FormatId, int PropertyId);

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct PropVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public nint Pointer;
        [FieldOffset(8)] public uint UInt;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class MMDeviceEnumeratorComObject { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        [PreserveSig] int OpenPropertyStore(uint access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out uint state);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(nint notify);
        [PreserveSig] int UnregisterControlChangeNotify(nint notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float decibels, ref Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float decibels);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float decibels, ref Guid context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float decibels);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
        [PreserveSig] int GetMeteringChannelCount(out uint count);
        // COM interfaces marshal arrays as SAFEARRAY unless told otherwise; this one is a plain float*.
        [PreserveSig] int GetChannelsPeakValues(uint count, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] float[] peaks);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(nint sessionGuid, uint flags, out nint control);
        [PreserveSig] int GetSimpleAudioVolume(nint sessionGuid, uint flags, out nint volume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out nint name);
        [PreserveSig] int SetDisplayName(nint name, nint context);
        [PreserveSig] int GetIconPath(out nint path);
        [PreserveSig] int SetIconPath(nint path, nint context);
        [PreserveSig] int GetGroupingParam(out Guid group);
        [PreserveSig] int SetGroupingParam(nint group, nint context);
        [PreserveSig] int RegisterAudioSessionNotification(nint client);
        [PreserveSig] int UnregisterAudioSessionNotification(nint client);
        [PreserveSig] int GetSessionIdentifier(out nint id);
        [PreserveSig] int GetSessionInstanceIdentifier(out nint id);
        [PreserveSig] int GetProcessId(out uint processId);
        [PreserveSig] int IsSystemSoundsSession();
    }
}
