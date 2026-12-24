using System.Runtime.CompilerServices;
using DualSenseStudio.App.Services;

/// <summary>The errors that tests provoke belong in a folder of their own, not in the log of the installed app.</summary>
internal static class TestLogs
{
    [ModuleInitializer]
    internal static void Redirect() => AppLog.Folder = Path.Combine(Path.GetTempPath(), "dualsense-studio-tests", "logs");
}
