using System.Runtime.InteropServices;
using static DeltaruneMusic.GpuPatchReader;

namespace DeltaruneMusic;

internal sealed unsafe class GraphicsCapture : IDisposable
{
    private const int Bgra8 = 87;
    private static readonly Guid CaptureInterop = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
    private static readonly Guid ItemInterface = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    private static readonly Guid FreeThreadedPool = new("589B103F-6BBC-5DF5-A991-02E28B3B66D5");
    private static readonly Guid DxgiDevice = new("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
    private static readonly Guid SurfaceAccess = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
    private static readonly Guid TextureInterface = new("6F15AAF2-D208-4E89-9AB4-489535D34F9C");
    private static readonly Guid Closable = new("30D5A829-7FA4-4026-83BB-D75BAE4EA99E");
    private static readonly Guid CursorControl = new("2C39AE40-7D2E-5044-804E-8B6799D4CF9E");

    private IntPtr device, context, winrtDevice, pool, session, frame, texture;
    private IntPtr target;
    private long retryAt, firstFrameDeadline;
    private PixelBox mappedClient;
    public uint Discarded { get; private set; }
    private Size poolSize;
    private PixelBox frameBounds;
    private bool initialized, triedBorder;
    private GpuPatchReader? reader;

    public bool BorderRequested { get; private set; }
    public bool Running => session != IntPtr.Zero;

    public FrameStatus Poll(IntPtr window, PixelBox client)
    {
        Discarded = 0;
        if (target != window)
        {
            CloseWindow();
            target = window;
            retryAt = 0;
        }
        if (!Running)
        {
            if (Environment.TickCount64 < retryAt) return FrameStatus.Unavailable;
            retryAt = Environment.TickCount64 + 1500;
            Open(window);
            if (Running)
            {
                retryAt = 0;
                firstFrameDeadline = Environment.TickCount64 + 2500;
            }
        }
        // A system prompt may complete after the first frame. Apply the grant in place.
        if (Running && !triedBorder && CaptureBorder.State == CaptureBorder.Permission.Allowed)
        {
            triedBorder = true;
            BorderRequested = CaptureBorder.Apply(session);
        }
        return Update(window, client);
    }

    private void Open(IntPtr window)
    {
        IntPtr interop = IntPtr.Zero, item = IntPtr.Zero, factory = IntPtr.Zero;
        try
        {
            Initialize();
            interop = Factory("Windows.Graphics.Capture.GraphicsCaptureItem", CaptureInterop);
            Guid iid = ItemInterface;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, Guid*, IntPtr*, int>)Slot(interop, 3))(
                interop, window, &iid, &item));
            Size size = default;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, Size*, int>)Slot(item, 7))(item, &size));
            if (size.Width < 1 || size.Height < 1)
                return;

            factory = Factory("Windows.Graphics.Capture.Direct3D11CaptureFramePool", FreeThreadedPool);
            IntPtr created = IntPtr.Zero;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, int, Size, IntPtr*, int>)Slot(factory, 6))(
                factory, winrtDevice, Bgra8, 2, size, &created));
            pool = created;
            poolSize = size;

            IntPtr captureSession = IntPtr.Zero;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Slot(pool, 10))(
                pool, item, &captureSession));
            session = captureSession;
            triedBorder = CaptureBorder.State == CaptureBorder.Permission.Allowed;
            BorderRequested = triedBorder && CaptureBorder.Apply(session);
            Guid cursor = CursorControl;
            if (Marshal.QueryInterface(session, ref cursor, out var control) >= 0)
            {
                ((delegate* unmanaged[Stdcall]<IntPtr, byte, int>)Slot(control, 7))(control, 0);
                Marshal.Release(control);
            }

            Check(((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(session, 6))(session));
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or EntryPointNotFoundException or DllNotFoundException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            CloseWindow();
        }
        finally
        {
            Release(ref factory);
            Release(ref item);
            Release(ref interop);
        }
    }

    private FrameStatus Update(IntPtr window, PixelBox client)
    {
        if (!Running)
            return FrameStatus.Unavailable;

        IntPtr latest = IntPtr.Zero, surface = IntPtr.Zero, access = IntPtr.Zero;
        try
        {
            var nextFrame = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(pool, 7);
            for (int i = 0; i < 2; ++i)
            {
                IntPtr next = IntPtr.Zero;
                Check(nextFrame(pool, &next));
                if (next == IntPtr.Zero)
                    break;
                if (latest != IntPtr.Zero) Discarded++;
                Close(ref latest);
                latest = next;
            }

            if (latest == IntPtr.Zero)
            {
                if (firstFrameDeadline == 0) return FrameStatus.Unchanged;
                if (Environment.TickCount64 > firstFrameDeadline)
                {
                    CloseWindow();
                    retryAt = Environment.TickCount64 + 1000;
                }
                return FrameStatus.Unavailable;
            }
            ReleaseFrame();
            Size size = default;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, Size*, int>)Slot(latest, 8))(latest, &size));
            if (size != poolSize && size.Width > 0 && size.Height > 0)
            {
                Close(ref latest);
                Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, int, Size, int>)Slot(pool, 6))(
                    pool, winrtDevice, Bgra8, 2, size));
                poolSize = size;
                mappedClient = default;
                return FrameStatus.Unchanged;
            }

            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(latest, 6))(latest, &surface));
            Guid iid = SurfaceAccess;
            Check(Marshal.QueryInterface(surface, ref iid, out access));
            Guid textureId = TextureInterface;
            IntPtr nextTexture = IntPtr.Zero;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Slot(access, 3))(
                access, &textureId, &nextTexture));
            texture = nextTexture;
            frame = latest;
            latest = IntPtr.Zero;

            firstFrameDeadline = 0;
            if (mappedClient == client) return FrameStatus.Ready;
            mappedClient = client;

            // The capture includes the title bar. Translate desktop coordinates from the
            // client rectangle into that frame before copying a region from the GPU.
            frameBounds = new PixelBox(client.X, client.Y, poolSize.Width, poolSize.Height);
            if ((poolSize.Width != client.Width || poolSize.Height != client.Height) &&
                DwmGetWindowAttribute(window, 9, out Native.Rect rect, Marshal.SizeOf<Native.Rect>()) >= 0)
                frameBounds = frameBounds with { X = rect.Left, Y = rect.Top };

            return FrameStatus.Ready;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            Dispose();
            retryAt = Environment.TickCount64 + 1000;
            return FrameStatus.Unavailable;
        }
        finally
        {
            Release(ref access);
            Release(ref surface);
            Close(ref latest);
        }
    }

    public byte[]? ReadGray(PixelBox box) => reader?.Read(texture, frameBounds, box);

    public byte[]? ReadColor(PixelBox bounds) => reader?.Read(texture, frameBounds, bounds, color: true);

    private void Initialize()
    {
        if (winrtDevice != IntPtr.Zero)
            return;

        if (!initialized)
        {
            Check(RoInitialize(1)); // RO_INIT_MULTITHREADED on the capture worker.
            initialized = true;
        }
        Check(D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7, out device, IntPtr.Zero, out context));
        Guid iid = DxgiDevice;
        Check(Marshal.QueryInterface(device, ref iid, out var dxgi));
        try { Check(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out winrtDevice)); }
        finally { Marshal.Release(dxgi); }
        reader = new GpuPatchReader(device, context);
    }

    internal static IntPtr Factory(string runtimeClass, Guid iid)
    {
        Check(WindowsCreateString(runtimeClass, runtimeClass.Length, out var name));
        try
        {
            Check(RoGetActivationFactory(name, ref iid, out var factory));
            return factory;
        }
        finally { WindowsDeleteString(name); }
    }

    public void ReleaseFrame()
    {
        Release(ref texture);
        Close(ref frame);
    }

    public void CloseWindow()
    {
        mappedClient = default;
        ReleaseFrame();
        Close(ref session);
        Close(ref pool);
        reader?.Dispose();
    }

    public void Dispose()
    {
        CloseWindow();
        Release(ref winrtDevice);
        Release(ref context);
        Release(ref device);
        if (initialized)
        {
            RoUninitialize();
            initialized = false;
        }
    }

    private static void Close(ref IntPtr ptr)
    {
        Guid iid = Closable;
        if (ptr != IntPtr.Zero && Marshal.QueryInterface(ptr, ref iid, out var closable) >= 0)
        {
            ((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(closable, 6))(closable);
            Marshal.Release(closable);
        }
        Release(ref ptr);
    }

    private static void Check(int result) => Marshal.ThrowExceptionForHR(result);

    [StructLayout(LayoutKind.Sequential)] private readonly record struct Size(int Width, int Height);

    [DllImport("combase.dll")] private static extern int RoInitialize(uint type);
    [DllImport("combase.dll")] private static extern void RoUninitialize();
    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string text, int length, out IntPtr name);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(IntPtr name);
    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(IntPtr name, ref Guid iid, out IntPtr factory);
    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr device);
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out Native.Rect rect, int size);
}
