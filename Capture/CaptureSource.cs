namespace DeltaruneMusic;

// Owned by FrameClock's worker. Only the texture of the current frame is lent to the UI.
internal sealed class CaptureSource : IDisposable
{
    private readonly GraphicsCapture window = new();
    private readonly DesktopDuplication desktop = new();
    private IntPtr target;
    private CaptureMode selection;
    public CaptureMode Active { get; private set; }
    public bool BorderRequested => Active == CaptureMode.Wgc && window.BorderRequested;
    public uint Discarded => Active == CaptureMode.Wgc ? window.Discarded : desktop.Coalesced;

    public static CaptureMode Resolve(CaptureMode mode) => mode == CaptureMode.Auto
        ? (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) ? CaptureMode.Wgc : CaptureMode.Dxgi)
        : mode;

    public FrameStatus Poll(IntPtr hwnd, PixelBox bounds, CaptureMode mode, int hz)
    {
        if (target != hwnd || selection != mode)
        {
            CloseWindow();
            target = hwnd;
            selection = mode;
            Active = Resolve(mode);
            if (Active == CaptureMode.Dxgi) window.Dispose();
        }

        if (Active == CaptureMode.Wgc)
        {
            var status = window.Poll(hwnd, bounds);
            // A new session takes time to deliver its first frame. Only fall back
            // on a real failure, never on an unchanged image or a user's explicit WGC choice.
            if (mode != CaptureMode.Auto || status != FrameStatus.Unavailable || window.Running)
                return status;
            window.Dispose();
            Active = CaptureMode.Dxgi;
        }

        return desktop.Poll(hwnd, bounds, hz == 60 ? 4u : 0u);
    }

    public byte[]? ReadGray(PixelBox box) => Active == CaptureMode.Wgc
        ? window.ReadGray(box) : desktop.ReadGray(box);

    public byte[]? ReadColor(PixelBox box) => Active == CaptureMode.Wgc
        ? window.ReadColor(box) : desktop.ReadColor(box);

    public void ReleaseFrame()
    {
        if (Active == CaptureMode.Wgc) window.ReleaseFrame();
        else desktop.ReleaseFrame();
    }

    public void CloseWindow()
    {
        if (target == IntPtr.Zero) return;
        if (Active == CaptureMode.Wgc) window.CloseWindow();
        else desktop.Close();
        target = IntPtr.Zero;
        Active = CaptureMode.Auto;
    }

    public void Dispose()
    {
        desktop.Dispose();
        window.Dispose();
    }

    // One colour copy for an explicit calibration hotkey while the clock is idle.
    public static byte[]? Snapshot(IntPtr hwnd, PixelBox bounds, CaptureMode mode)
    {
        using var source = new CaptureSource();
        long until = Environment.TickCount64 + 1800;
        do
        {
            var status = source.Poll(hwnd, bounds, mode, 60);
            if (status == FrameStatus.Ready) return source.ReadColor(bounds);
            if (status == FrameStatus.Unavailable && !source.window.Running) return null;
            Thread.Sleep(8);
        } while (Environment.TickCount64 < until);
        return null;
    }
}
