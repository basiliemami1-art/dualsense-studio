using System.Diagnostics;
using System.Runtime.InteropServices;
using DualSenseStudio.App.Services;
using static DualSenseStudio.App.Services.HapticAudio;

/// <summary>Who holds the DualSense speaker endpoint: default roles and every audio session on it.</summary>
internal static class AudioSessionProbe
{
    public static void Run()
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
        foreach (var (role, name) in new[] { (0, "console"), (1, "multimedia"), (2, "communications") })
        {
            if (enumerator.GetDefaultAudioEndpoint(0, role, out var device) != 0) { Console.WriteLine($"default {name}: none"); continue; }
            Console.WriteLine($"default {name}: {Name(device)}");
            HapticAudio.Release(device);
        }
        using var audio = new HapticAudio();
        var endpoint = audio.Probe();
        if (endpoint is not { HasHapticChannels: true }) { Console.WriteLine("no 4-channel DualSense endpoint"); return; }
        Console.WriteLine($"DualSense endpoint: {endpoint.Name} default={endpoint.IsDefault} muted={endpoint.Muted} haptic level={endpoint.Haptic:0.00}");
        HapticAudio.Check(enumerator.GetDevice(endpoint.Id, out var dev));
        var manager = HapticAudio.Activate<IAudioSessionManager2>(dev)!;
        HapticAudio.Check(manager.GetSessionEnumerator(out var sessions));
        HapticAudio.Check(sessions.GetCount(out var count));
        Console.WriteLine($"audio sessions on it: {count}");
        for (var i = 0; i < count; i++)
        {
            if (sessions.GetSession(i, out var session) != 0 || session is not IAudioSessionControl2 control) continue;
            control.GetState(out var state);
            control.GetProcessId(out var pid);
            var process = "";
            try { process = pid == 0 ? "(system)" : Process.GetProcessById((int)pid).ProcessName; } catch { process = "(exited)"; }
            Console.WriteLine($"  session {i}: state={(state switch { 0 => "inactive", 1 => "ACTIVE", 2 => "expired", _ => state.ToString() })} pid={pid} process={process} system-sounds={control.IsSystemSoundsSession() == 0}");
            HapticAudio.Release(session);
        }
        HapticAudio.Release(sessions); HapticAudio.Release(manager); HapticAudio.Release(dev); HapticAudio.Release(enumerator);
    }

    private static string Name(IMMDevice device)
    {
        if (device.OpenPropertyStore(0, out var store) != 0) return "?";
        try { return ReadString(store, DeviceFriendlyName); } finally { HapticAudio.Release(store); }
    }
}
