using System.Runtime.InteropServices;

namespace DeltaruneMusic;

internal sealed unsafe class GpuPatchReader(IntPtr device, IntPtr context) : IDisposable
{
    private IntPtr staging;
    private int width, height;
    private byte[] gray = [];

    public byte[]? Read(IntPtr texture, PixelBox sourceBounds, PixelBox box, bool color = false)
    {
        if (texture == IntPtr.Zero || !box.HasArea)
            return null;

        int x = box.X - sourceBounds.X, y = box.Y - sourceBounds.Y;
        if (x < 0 || y < 0 || x + box.Width > sourceBounds.Width || y + box.Height > sourceBounds.Height)
            return null;

        if (width < box.Width || height < box.Height)
        {
            int nextWidth = Math.Max(box.Width, width), nextHeight = Math.Max(box.Height, height);
            var desc = new TextureDescription
            {
                Width = (uint)nextWidth, Height = (uint)nextHeight, Mips = 1, Array = 1,
                Format = 87, SampleCount = 1, Usage = 3, CpuAccess = 0x20000
            };
            IntPtr replacement = IntPtr.Zero;
            var createTexture = (delegate* unmanaged[Stdcall]<IntPtr, TextureDescription*, IntPtr, IntPtr*, int>)
                Slot(device, 5); // ID3D11Device::CreateTexture2D
            if (createTexture(device, &desc, IntPtr.Zero, &replacement) < 0)
                return null;

            Dispose();
            staging = replacement;
            width = nextWidth;
            height = nextHeight;
        }

        var source = new Box { Left = (uint)x, Top = (uint)y, Right = (uint)(x + box.Width),
            Bottom = (uint)(y + box.Height), Back = 1 };
        var copy = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, uint, IntPtr, uint, Box*, void>)
            Slot(context, 46); // ID3D11DeviceContext::CopySubresourceRegion
        copy(context, staging, 0, 0, 0, 0, texture, 0, &source);

        Mapped memory = default;
        var map = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, Mapped*, int>)
            Slot(context, 14); // ID3D11DeviceContext::Map
        if (map(context, staging, 0, 1, 0, &memory) < 0)
            return null;

        try
        {
            if (color)
            {
                int stride = checked(box.Width * 4);
                byte[] bgra = new byte[checked(stride * box.Height)];
                for (int row = 0; row < box.Height; row++)
                    Marshal.Copy(memory.Data + row * (int)memory.RowPitch, bgra, row * stride, stride);
                return bgra;
            }
            if (gray.Length < box.Width * box.Height)
                gray = new byte[box.Width * box.Height];

            BgraGrayscale.Convert((byte*)memory.Data, (int)memory.RowPitch, box.Width, box.Height, gray);

            return gray;
        }
        finally
        {
            var unmap = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)
                Slot(context, 15); // ID3D11DeviceContext::Unmap
            unmap(context, staging, 0);
        }
    }

    public void Dispose()
    {
        Release(ref staging);
        width = height = 0;
    }

    internal static IntPtr Slot(IntPtr ptr, int index) => (*(IntPtr**)ptr)[index];

    internal static void Release(ref IntPtr ptr)
    {
        if (ptr != IntPtr.Zero)
            Marshal.Release(ptr);
        ptr = IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Box { public uint Left, Top, Front, Right, Bottom, Back; }
    [StructLayout(LayoutKind.Sequential)] private struct Mapped { public IntPtr Data; public uint RowPitch, DepthPitch; }
    [StructLayout(LayoutKind.Sequential)] private struct TextureDescription
    {
        public uint Width, Height, Mips, Array, Format, SampleCount, SampleQuality, Usage, Bind, CpuAccess, Misc;
    }

    [DllImport("d3d11.dll")]
    internal static extern int D3D11CreateDevice(IntPtr adapter, uint driverType, IntPtr software, uint flags,
        IntPtr levels, uint levelCount, uint sdkVersion, out IntPtr device, IntPtr level, out IntPtr context);
}
