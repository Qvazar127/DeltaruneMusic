using System.Runtime.InteropServices;
using static DeltaruneMusic.GpuPatchReader;

namespace DeltaruneMusic;

// Ask Windows once per process, on the WPF dispatcher. No waiting on the frame worker.
internal static class CaptureBorder
{
    internal enum Permission { NotRequested, Pending, Allowed, Denied, Unavailable }
    private static readonly Guid Access = new("743ED370-06EC-5040-A58A-901F0F757095");
    private static readonly Guid AsyncInfo = new("00000036-0000-0000-C000-000000000046");
    private static readonly Guid Session3 = new("F2CDD966-22AE-5EA1-9596-3A289344C3BE");
    private static Task? request;
    private static volatile Permission permission;
    public static Permission State => permission;
    public static bool Supported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348);

    public static Task RequestAsync(CaptureMode mode)
    {
        if (CaptureSource.Resolve(mode) != CaptureMode.Wgc || !Supported)
            return Task.CompletedTask;
        return request ??= AskWindows();
    }

    private static async Task AskWindows()
    {
        permission = Permission.Pending;
        IntPtr operation = IntPtr.Zero, info = IntPtr.Zero;
        bool initialized = false;
        try
        {
            Marshal.ThrowExceptionForHR(RoInitialize(0)); // RO_INIT_SINGLETHREADED
            initialized = true;
            operation = BeginRequest();
            Guid iid = AsyncInfo;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(operation, ref iid, out info));
            // IAsyncInfo.Status: Started / Completed / Canceled / Error.
            int status;
            while ((status = ReadInt(info, 7)) == 0)
                await Task.Delay(50);
            int result = status == 1 ? ReadInt(operation, 8) : -1; // IAsyncOperation.GetResults
            permission = result switch
            {
                4 => Permission.Allowed, // AppCapabilityAccessStatus.Allowed
                0 or 2 => Permission.Denied,
                _ => Permission.Unavailable
            };
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException
            or UnauthorizedAccessException or ArgumentException or NotSupportedException or EntryPointNotFoundException)
        {
            permission = Permission.Unavailable;
        }
        finally
        {
            Release(ref info);
            Release(ref operation);
            if (initialized) RoUninitialize();
        }
    }

    private static unsafe IntPtr BeginRequest()
    {
        var factory = GraphicsCapture.Factory("Windows.Graphics.Capture.GraphicsCaptureAccess", Access);
        try
        {
            IntPtr operation = IntPtr.Zero;
            // IGraphicsCaptureAccessStatics.RequestAccessAsync(GraphicsCaptureAccessKind.Borderless)
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int>)
                Slot(factory, 6))(factory, 0, &operation));
            return operation != IntPtr.Zero ? operation : throw new InvalidOperationException();
        }
        finally { Release(ref factory); }
    }

    private static unsafe int ReadInt(IntPtr instance, int slot)
    {
        int result = 0;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)
            Slot(instance, slot))(instance, &result));
        return result;
    }

    public static unsafe bool Apply(IntPtr session)
    {
        if (permission != Permission.Allowed) return false;
        Guid iid = Session3;
        if (Marshal.QueryInterface(session, ref iid, out var control) < 0) return false;
        try
        {
            // IGraphicsCaptureSession3.put_IsBorderRequired(false). Windows has final say.
            return ((delegate* unmanaged[Stdcall]<IntPtr, byte, int>)Slot(control, 7))(control, 0) >= 0;
        }
        finally { Release(ref control); }
    }

    [DllImport("combase.dll")] private static extern int RoInitialize(uint type);
    [DllImport("combase.dll")] private static extern void RoUninitialize();
}
