using System.Runtime.InteropServices;

namespace DeltaruneMusic;

// WDA_EXCLUDEFROMCAPTURE affects other desktop recorders too. Only enable it
// while using DXGI, and never use the black rectangle fallback on pre-2004 systems.
internal sealed class ToolsExclusion(IntPtr hwnd)
{
    private const uint ExcludeFromCapture = 0x11;
    private int retries;
    private long retryAt;
    public int Error { get; private set; }
    public bool Requested { get; private set; }
    public bool Applied { get; private set; }

    public void Set(bool enabled)
    {
        if (Requested == enabled) return;
        Requested = enabled;
        retries = 0;
        Error = 0;
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) Apply();
    }

    // Windows can reject the initial call while the window is being composed.
    // Only retry failed requests on the diagnostics timer, never on game frames.
    public void RetryIfDue()
    {
        if (Error != 0 && retries < 4 && Environment.TickCount64 >= retryAt)
        {
            retries++;
            Apply();
        }
    }

    private void Apply()
    {
        if (SetWindowDisplayAffinity(hwnd, Requested ? ExcludeFromCapture : 0))
        {
            Applied = Requested;
            Error = 0;
            return;
        }
        Error = Marshal.GetLastPInvokeError();
        retryAt = Environment.TickCount64 + (250L << retries);
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
}
