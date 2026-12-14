using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DeltaruneMusic;

internal sealed class RobloxWindow
{
    private IntPtr tracked;
    private uint trackedProcess;
    private IntPtr checkedWindow;
    private uint checkedProcess;
    private bool checkedRoblox;
    private long nextLookup;

    public uint ProcessId => trackedProcess;

    public bool TryGet(out IntPtr window, out PixelBox bounds, out bool focused)
    {
        focused = TryGetActive(out window, out bounds);
        if (focused)
        {
            Remember(window);
            return true;
        }

        window = tracked;
        if (Usable(window) && Native.GetWindowThreadProcessId(window, out uint owner) != 0 &&
            owner == trackedProcess && GetBounds(window, out bounds))
            return true;

        long now = Environment.TickCount64;
        if (now < nextLookup)
            return false;
        nextLookup = now + 500;

        tracked = IntPtr.Zero;
        long largest = 0;
        Native.EnumWindows((candidate, _) =>
        {
            if (Usable(candidate) && GetBounds(candidate, out var size) &&
                size.Width > 300 && size.Height > 220 &&
                (long)size.Width * size.Height > largest && IsRoblox(candidate))
            {
                largest = (long)size.Width * size.Height;
                Remember(candidate);
            }
            return true;
        }, IntPtr.Zero);

        window = tracked;
        return GetBounds(window, out bounds);
    }

    private void Remember(IntPtr window)
    {
        tracked = window;
        Native.GetWindowThreadProcessId(window, out trackedProcess);
    }

    public bool TryGetActive(out IntPtr window, out PixelBox bounds)
    {
        window = Native.GetForegroundWindow();
        bounds = default;
        return Usable(window) && IsRoblox(window) && GetBounds(window, out bounds);
    }

    private static bool Usable(IntPtr window) =>
        window != IntPtr.Zero && Native.IsWindowVisible(window) && !Native.IsIconic(window);

    private bool IsRoblox(IntPtr window)
    {
        Native.GetWindowThreadProcessId(window, out uint processId);
        if (window == checkedWindow && processId == checkedProcess)
            return checkedRoblox;

        checkedWindow = window;
        checkedProcess = processId;
        checkedRoblox = false;
        try
        {
            using var process = Process.GetProcessById((int)processId);
            checkedRoblox = process.ProcessName is "RobloxPlayerBeta" or "RobloxPlayer" or "Roblox";
        }
        catch (ArgumentException) { }
        catch (Win32Exception) { }
        catch (InvalidOperationException) { }
        return checkedRoblox;
    }

    private static bool GetBounds(IntPtr window, out PixelBox bounds)
    {
        bounds = default;
        var origin = new Native.Point();
        if (window == IntPtr.Zero || !Native.GetClientRect(window, out var rect) ||
            !Native.ClientToScreen(window, ref origin))
            return false;

        bounds = new PixelBox(origin.X, origin.Y, rect.Right, rect.Bottom);
        return bounds.HasArea;
    }
}

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect { public int Left, Top, Right, Bottom; }

    internal delegate bool WindowEnumerator(IntPtr window, IntPtr parameter);
    [DllImport("user32.dll")] internal static extern bool EnumWindows(WindowEnumerator callback, IntPtr parameter);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] internal static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] internal static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")] internal static extern bool RegisterHotKey(IntPtr window, int id, uint mods, uint key);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr window, int id);
}
