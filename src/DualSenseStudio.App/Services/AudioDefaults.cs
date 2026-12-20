using System.Runtime.InteropServices;
using static DualSenseStudio.App.Services.HapticAudio;

namespace DualSenseStudio.App.Services;

/// <summary>
/// Windows tends to make a newly plugged DualSense the default playback and recording device: all PC
/// sound would go to the controller and every app (voice chat included) would record its silent
/// microphone. Games reach the pad's audio by device, not as the default, so the bridge puts the
/// user's previous defaults back. Setting a default uses IPolicyConfig, the interface the Sound control
/// panel itself uses; it is undocumented but unchanged since Windows 7.
/// </summary>
internal static class AudioDefaults
{
    // (data flow, role): playback and recording, each for console, multimedia and communications.
    private static readonly (int Flow, int Role)[] Slots = [(0, 0), (0, 1), (0, 2), (1, 0), (1, 1), (1, 2)];

    public static string?[] Capture()
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
        try { return Slots.Select(slot => DefaultId(enumerator, slot.Flow, slot.Role)).ToArray(); }
        finally { Release(enumerator); }
    }

    /// <summary>Restores defaults that became a DualSense; returns which ones ("playback"/"recording").</summary>
    public static List<string> RestoreIfTakenByController(string?[] previous)
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
        IPolicyConfig? policy = null;
        var restored = new List<string>();
        try
        {
            for (var i = 0; i < Slots.Length; i++)
            {
                var now = DefaultId(enumerator, Slots[i].Flow, Slots[i].Role);
                if (previous[i] == null || now == null || now == previous[i] || !IsController(enumerator, now)) continue;
                policy ??= (IPolicyConfig)new PolicyConfigClient();
                if (policy.SetDefaultEndpoint(previous[i]!, Slots[i].Role) == 0)
                {
                    var kind = Slots[i].Flow == 0 ? "playback" : "recording";
                    if (!restored.Contains(kind)) restored.Add(kind);
                }
            }
        }
        finally { Release(policy); Release(enumerator); }
        return restored;
    }

    private static string? DefaultId(IMMDeviceEnumerator enumerator, int flow, int role)
    {
        if (enumerator.GetDefaultAudioEndpoint(flow, role, out var device) != 0) return null;
        try { return device.GetId(out var id) == 0 ? id : null; }
        finally { Release(device); }
    }

    private static bool IsController(IMMDeviceEnumerator enumerator, string id)
    {
        if (enumerator.GetDevice(id, out var device) != 0) return false;
        try
        {
            if (device.OpenPropertyStore(0, out var store) != 0) return false;
            try { return ReadString(store, DeviceFriendlyName).Contains("Wireless Controller", StringComparison.OrdinalIgnoreCase); }
            finally { Release(store); }
        }
        finally { Release(device); }
    }

    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient { }

    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat(nint a, nint b);
        [PreserveSig] int GetDeviceFormat(nint a, int b, nint c);
        [PreserveSig] int ResetDeviceFormat(nint a);
        [PreserveSig] int SetDeviceFormat(nint a, nint b, nint c);
        [PreserveSig] int GetProcessingPeriod(nint a, int b, nint c, nint d);
        [PreserveSig] int SetProcessingPeriod(nint a, nint b);
        [PreserveSig] int GetShareMode(nint a, nint b);
        [PreserveSig] int SetShareMode(nint a, nint b);
        [PreserveSig] int GetPropertyValue(nint a, nint b, nint c);
        [PreserveSig] int SetPropertyValue(nint a, nint b, nint c);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        [PreserveSig] int SetEndpointVisibility(nint a, int b);
    }
}
