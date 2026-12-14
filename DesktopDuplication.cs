using System.Diagnostics;
using System.Runtime.InteropServices;
using static DeltaruneMusic.GpuPatchReader;

namespace DeltaruneMusic;

internal sealed unsafe class DesktopDuplication : IDisposable
{
    private const int WaitTimeout = unchecked((int)0x887A0027);
    private static readonly Guid FactoryId = new("770AAE78-F26F-4DBA-A829-253C83D1B387");
    private static readonly Guid Output1Id = new("00CDDEA8-939B-4B83-A340-A685226666CC");
    private static readonly Guid TextureId = new("6F15AAF2-D208-4E89-9AB4-489535D34F9C");

    private IntPtr monitor, duplication, device, context, texture;
    private PixelBox outputBounds, lastClient;
    private GpuPatchReader? reader;
    private bool frameHeld;
    private long lastFailure;

    public uint Coalesced { get; private set; }

    public FrameStatus Poll(IntPtr game, PixelBox client, uint timeoutMs = 0)
    {
        Coalesced = 0;
        IntPtr current = MonitorFromWindow(game, 2);
        if (current != monitor)
        {
            Close();
            monitor = current;
        }

        if (current == IntPtr.Zero)
            return FrameStatus.Unavailable;

        if (duplication == IntPtr.Zero)
        {
            if (lastFailure != 0 && Stopwatch.GetElapsedTime(lastFailure) < TimeSpan.FromSeconds(1))
                return FrameStatus.Unavailable;
            if (!Open(current))
                return Unavailable();
        }

        ReleaseFrame();
        FrameInfo frame = default;
        IntPtr resource = IntPtr.Zero;
        var acquire = (delegate* unmanaged[Stdcall]<IntPtr, uint, FrameInfo*, IntPtr*, int>)
            Slot(duplication, 8); // IDXGIOutputDuplication::AcquireNextFrame
        int result = acquire(duplication, timeoutMs, &frame, &resource);
        if (result == WaitTimeout)
            return FrameStatus.Unchanged;
        if (result < 0)
            return Unavailable();

        frameHeld = true;
        try
        {
            // Desktop Duplication can wake for a separate cursor update without changing any image pixels.
            if (frame.LastPresent == 0 && client == lastClient)
                return FrameStatus.Unchanged;
            if (frame.Accumulated > 1) Coalesced = frame.Accumulated - 1;

            Guid id = TextureId;
            if (Marshal.QueryInterface(resource, ref id, out texture) < 0)
                return Unavailable();
            lastClient = client;
            return FrameStatus.Ready;
        }
        finally { Release(ref resource); }
    }

    public byte[]? ReadGray(PixelBox box) => reader?.Read(texture, outputBounds, box);

    public byte[]? ReadColor(PixelBox box) => reader?.Read(texture, outputBounds, box, color: true);

    public void ReleaseFrame()
    {
        Release(ref texture);
        if (!frameHeld)
            return;

        ((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(duplication, 14))(duplication);
        frameHeld = false;
    }

    private FrameStatus Unavailable()
    {
        ReleaseResources();
        lastFailure = Stopwatch.GetTimestamp();
        return FrameStatus.Unavailable;
    }

    private bool Open(IntPtr target)
    {
        Guid factoryId = FactoryId;
        if (CreateDXGIFactory1(ref factoryId, out var factory) < 0)
            return false;

        try
        {
            var enumerateAdapters = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)
                Slot(factory, 12); // IDXGIFactory1::EnumAdapters1
            for (uint index = 0; ; ++index)
            {
                IntPtr adapter = IntPtr.Zero;
                if (enumerateAdapters(factory, index, &adapter) < 0)
                    return false;
                try
                {
                    if (OpenOutput(adapter, target))
                        return true;
                }
                finally { Release(ref adapter); }
            }
        }
        finally { Release(ref factory); }
    }

    private bool OpenOutput(IntPtr adapter, IntPtr target)
    {
        var enumerateOutputs = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)
            Slot(adapter, 7); // IDXGIAdapter::EnumOutputs
        for (uint index = 0; ; ++index)
        {
            IntPtr output = IntPtr.Zero;
            if (enumerateOutputs(adapter, index, &output) < 0)
                return false;

            try
            {
                OutputDescription desc = default;
                var describe = (delegate* unmanaged[Stdcall]<IntPtr, OutputDescription*, int>)
                    Slot(output, 7); // IDXGIOutput::GetDesc
                if (describe(output, &desc) < 0 || desc.Monitor != target || desc.Attached == 0 ||
                    desc.Rotation != 1)
                    continue;

                Guid id = Output1Id;
                if (Marshal.QueryInterface(output, ref id, out var output1) < 0)
                    return false;

                try
                {
                    if (D3D11CreateDevice(adapter, 0, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7,
                            out device, IntPtr.Zero, out context) < 0)
                        return false;

                    // DuplicateOutput must use a D3D device on the monitor's own adapter.
                    var duplicate = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Slot(output1, 22);
                    IntPtr created = IntPtr.Zero;
                    if (duplicate(output1, device, &created) < 0)
                    {
                        ReleaseResources();
                        return false;
                    }

                    duplication = created;
                    var area = desc.Desktop;
                    outputBounds = new PixelBox(area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top);
                    reader = new GpuPatchReader(device, context);
                    return true;
                }
                finally { Release(ref output1); }
            }
            finally { Release(ref output); }
        }
    }

    public void Close()
    {
        ReleaseResources();
        monitor = IntPtr.Zero;
        lastFailure = 0;
    }

    private void ReleaseResources()
    {
        ReleaseFrame();
        reader?.Dispose();
        reader = null;
        lastClient = default;
        Release(ref duplication);
        Release(ref context);
        Release(ref device);
    }

    public void Dispose() => Close();

    [StructLayout(LayoutKind.Sequential)]
    private struct OutputDescription
    {
        public fixed ushort Name[32];
        public Native.Rect Desktop;
        public int Attached, Rotation;
        public IntPtr Monitor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FrameInfo
    {
        public long LastPresent, LastPointerUpdate;
        public uint Accumulated;
        public int RectanglesCoalesced, ProtectedMasked;
        public Native.Point Pointer;
        public int PointerVisible;
        public uint MetadataSize, PointerShapeSize;
    }

    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(ref Guid id, out IntPtr factory);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
}
