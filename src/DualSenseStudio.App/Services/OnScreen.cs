using System.Runtime.InteropServices;

namespace DualSenseStudio.App.Services;

/// <summary>Whether any of a window can be seen. A game or a maximized window on top of it means there is nothing to draw.</summary>
internal static partial class OnScreen
{
    [StructLayout(LayoutKind.Sequential)] internal record struct Area(int Left, int Top, int Right, int Bottom)
    {
        internal readonly bool Holds(in Area other) => Left <= other.Left && Top <= other.Top && Right >= other.Right && Bottom >= other.Bottom;
        internal readonly Area Within(in Area other) => new(Math.Max(Left, other.Left), Math.Max(Top, other.Top), Math.Min(Right, other.Right), Math.Min(Bottom, other.Bottom));
        internal readonly bool Empty => Right <= Left || Bottom <= Top;
    }

    internal static bool Covered(nint window)
    {
        if (window == 0) return false;
        if (IsIconic(window)) return true;
        if (Bounds(window) is not { } mine) return false;
        // What of it lies on each screen; the rest is beyond their edges.
        var parts = new List<Area>(2);
        EnumDisplayMonitors(0, 0, (_, _, ref screen, _) => { if (mine.Within(screen) is { Empty: false } part) parts.Add(part); return true; }, 0);
        if (parts.Count == 0) return false;
        // Everything in front of it, nearest first.
        const int previous = 3, exStyle = -20;
        var above = window;
        for (var i = 0; i < 400 && (above = GetWindow(above, previous)) != 0; i++)
        {
            if (!IsWindowVisible(above) || IsIconic(above) || SeeThrough(GetWindowLong(above, exStyle)) || Bounds(above) is not { } theirs) continue;
            if (parts.Exists(p => theirs.Holds(p)) && !Cloaked(above) && parts.RemoveAll(p => theirs.Holds(p)) > 0 && parts.Count == 0) return true;
        }
        return false;
    }

    /// <summary>Overlays may show what is behind them: click-through, layered, tool or never active windows, and those on
    /// top of everything that bring their own surface. Browsers and most games also bring one, but do not stay on top.</summary>
    internal static bool SeeThrough(int style) =>
        (style & (0x20 | 0x80000 | 0x80 | 0x8000000)) != 0 || (style & 0x200008) == 0x200008;

    // Without the invisible edge that windows are resized by.
    private static Area? Bounds(nint window) => DwmGetWindowAttribute(window, 9, out Area area, 16) >= 0 ? area : null;
    private static bool Cloaked(nint window) => DwmGetWindowAttribute(window, 14, out int cloaked, 4) >= 0 && cloaked != 0;

    private delegate bool Screen(nint monitor, nint dc, ref Area area, nint extra);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc, nint clip, Screen screen, nint extra);
    [LibraryImport("user32.dll")] private static partial nint GetWindow(nint window, uint which);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")] private static partial int GetWindowLong(nint window, int index);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWindowVisible(nint window);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsIconic(nint window);
    [LibraryImport("dwmapi.dll")] private static partial int DwmGetWindowAttribute(nint window, int attribute, out Area value, int size);
    [LibraryImport("dwmapi.dll")] private static partial int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
}
