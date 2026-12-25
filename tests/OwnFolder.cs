using System.IO;
using System.Runtime.CompilerServices;

namespace DualSenseStudio.App;

/// <summary>
/// A data folder of its own for every test program, set before any of its code runs. Without it the app's code would
/// read and write the settings, games and logs of whoever runs the tests.
/// </summary>
internal static class OwnFolder
{
    public static string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"dualsense-test-{Environment.ProcessId}-{Guid.NewGuid():N}");

    [ModuleInitializer]
    internal static void Use()
    {
        AppContext.SetData("DualSenseStudio.DataDir", Path);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { Directory.Delete(Path, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } };
    }
}
