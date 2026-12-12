using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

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


internal sealed class ScreenCapture : IDisposable
{
    private IntPtr memoryDc;
    private IntPtr bitmap;
    private IntPtr originalBitmap;
    private IntPtr pixels;
    private int width;
    private int height;
    private byte[] grayscale = [];

    public unsafe double Score(IntPtr desktop, PixelBox box, Pattern pattern)
    {
        if (!Copy(desktop, box))
            return 0;

        Span<byte> sample = stackalloc byte[pattern.Width * pattern.Height];
        var source = new ReadOnlySpan<byte>((void*)pixels, width * box.Height * 4);
        Pattern.Sample(source, width * 4, box.Width, box.Height, sample, pattern.Width, pattern.Height);
        return pattern.Score(sample);
    }

    public unsafe byte[]? ReadGray(IntPtr desktop, PixelBox box)
    {
        if (!Copy(desktop, box))
            return null;

        if (grayscale.Length < box.Width * box.Height)
            grayscale = new byte[box.Width * box.Height];

        BgraGrayscale.Convert((byte*)pixels, width * 4, box.Width, box.Height, grayscale);
        return grayscale;
    }

    public BitmapSource Snapshot(IntPtr desktop, PixelBox box)
    {
        if (!Copy(desktop, box))
            throw new InvalidOperationException("Не удалось снять кадр Roblox.");

        byte[] copy = new byte[width * box.Height * 4];
        Marshal.Copy(pixels, copy, 0, copy.Length);
        var image = BitmapSource.Create(box.Width, box.Height, 96, 96, PixelFormats.Bgr32, null, copy, width * 4);
        image.Freeze();
        return image;
    }

    private bool Copy(IntPtr desktop, PixelBox box)
    {
        if (desktop == IntPtr.Zero || !box.HasArea)
            return false;

        if (memoryDc == IntPtr.Zero)
            memoryDc = Native.CreateCompatibleDC(desktop);

        if (memoryDc == IntPtr.Zero)
            return false;

        if (width < box.Width || height < box.Height)
        {
            int nextWidth = Math.Max(width, box.Width);
            int nextHeight = Math.Max(height, box.Height);
            var info = new Native.BitmapInfo
            {
                Size = 40, Width = nextWidth, Height = -nextHeight, Planes = 1, BitCount = 32
            };
            var replacement = Native.CreateDIBSection(memoryDc, ref info, 0, out var buffer, IntPtr.Zero, 0);
            if (replacement == IntPtr.Zero)
                return false;

            IntPtr previous = Native.SelectObject(memoryDc, replacement);
            if (previous == IntPtr.Zero || previous == new IntPtr(-1))
            {
                Native.DeleteObject(replacement);
                return false;
            }

            if (bitmap == IntPtr.Zero)
                originalBitmap = previous;
            else
                Native.DeleteObject(bitmap);

            bitmap = replacement;
            pixels = buffer;
            width = nextWidth;
            height = nextHeight;
        }

        return Native.BitBlt(memoryDc, 0, 0, box.Width, box.Height, desktop, box.X, box.Y, 0x00CC0020) && Native.GdiFlush();
    }

    public void Dispose()
    {
        if (bitmap != IntPtr.Zero)
        {
            Native.SelectObject(memoryDc, originalBitmap);
            Native.DeleteObject(bitmap);
            bitmap = IntPtr.Zero;
        }

        if (memoryDc != IntPtr.Zero)
        {
            Native.DeleteDC(memoryDc);
            memoryDc = IntPtr.Zero;
        }
        pixels = IntPtr.Zero;
        width = height = 0;
    }
}

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BitmapInfo
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ClrUsed, ClrImportant;
    }

    internal delegate bool WindowEnumerator(IntPtr window, IntPtr parameter);
    [DllImport("user32.dll")] internal static extern bool EnumWindows(WindowEnumerator callback, IntPtr parameter);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] internal static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] internal static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")] internal static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] internal static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("user32.dll")] internal static extern bool RegisterHotKey(IntPtr window, int id, uint mods, uint key);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("gdi32.dll")] internal static extern bool GdiFlush();
    [DllImport("gdi32.dll")] internal static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] internal static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] internal static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] internal static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] internal static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info,
        uint usage, out IntPtr pixels, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] internal static extern bool BitBlt(IntPtr dest, int x, int y, int width, int height,
        IntPtr src, int srcX, int srcY, uint operation);
}





