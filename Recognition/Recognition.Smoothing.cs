using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DeltaruneMusic;

internal sealed partial class Recognition
{
    // Average pixel-art edges so changes in resolution do not change the sampled contours.
    private byte[] Smooth(byte[] pixels, PixelBox box, int radius)
    {
        int width = box.Width, height = box.Height;
        int length = width * height;
        if (smooth.Length < length)
        {
            smooth = new byte[length];
            horizontal = new byte[length];
        }

        int diameter = radius * 2 + 1;
        if (!blurAverages.TryGetValue(diameter, out var averages))
        {
            // The running sum uses at most diameter full-brightness pixels.
            blurAverages[diameter] = averages = new byte[diameter * byte.MaxValue + 1];
            for (int i = 0; i < averages.Length; i++)
                averages[i] = (byte)(i / diameter);
        }
        for (int y = 0; y < height; y++)
        {
            int row = y * width;
            int sum = 0;
            for (int dx = -radius; dx <= radius; dx++)
                sum += pixels[row + Math.Clamp(dx, 0, width - 1)];
            int x = 0;
            for (; x < Math.Min(radius, width); x++)
            {
                horizontal[row + x] = averages[sum];
                sum += pixels[row + Math.Min(width - 1, x + radius + 1)] - pixels[row];
            }
            for (; x < width - radius - 1; x++)
            {
                horizontal[row + x] = averages[sum];
                sum += pixels[row + x + radius + 1] - pixels[row + x - radius];
            }
            for (; x < width; x++)
            {
                horizontal[row + x] = averages[sum];
                sum += pixels[row + width - 1] - pixels[row + x - radius];
            }
        }

        // Traverse the intermediate image by rows so reads and writes are contiguous.
        if (columnTotals.Length < width)
            columnTotals = new int[width];
        Array.Clear(columnTotals, 0, width);
        for (int dy = -radius; dy <= radius; dy++)
        {
            int row = Math.Clamp(dy, 0, height - 1) * width;
            for (int x = 0; x < width; x++)
                columnTotals[x] += horizontal[row + x];
        }

        // For diameter <= 255 the reciprocal error is below 1/diameter for every possible sum.
        bool vectorize = Sse41.IsSupported && diameter <= 255;
        var reciprocal = Vector128.Create(((1 << 24) + diameter - 1) / diameter);
        for (int y = 0; y < height; y++)
        {
            int row = y * width;
            int top = Math.Max(0, y - radius) * width;
            int bottom = Math.Min(height - 1, y + radius + 1) * width;
            int x = 0;
            if (vectorize)
            {
                for (; x <= width - 16; x += 16)
                {
                    var first = AverageFour(x, top, bottom, reciprocal);
                    var second = AverageFour(x + 4, top, bottom, reciprocal);
                    var third = AverageFour(x + 8, top, bottom, reciprocal);
                    var fourth = AverageFour(x + 12, top, bottom, reciprocal);
                    var bytes = Sse2.PackUnsignedSaturate(Sse2.PackSignedSaturate(first, second),
                        Sse2.PackSignedSaturate(third, fourth));
                    bytes.CopyTo(smooth.AsSpan(row + x, 16));
                }
            }
            for (; x < width; x++)
            {
                int sum = columnTotals[x];
                smooth[row + x] = averages[sum];
                columnTotals[x] = sum - horizontal[top + x] + horizontal[bottom + x];
            }
        }

        return smooth;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Vector128<int> AverageFour(int x, int top, int bottom, Vector128<int> reciprocal)
    {
        var totals = columnTotals.AsSpan(x, 4);
        var sums = Vector128.Create<int>(totals);
        var outgoing = Sse41.ConvertToVector128Int32(Vector128.CreateScalar(
            MemoryMarshal.Read<uint>(horizontal.AsSpan(top + x, 4))).AsByte());
        var incoming = Sse41.ConvertToVector128Int32(Vector128.CreateScalar(
            MemoryMarshal.Read<uint>(horizontal.AsSpan(bottom + x, 4))).AsByte());
        (sums - outgoing + incoming).CopyTo(totals);
        return Sse2.ShiftRightLogical(Sse41.MultiplyLow(sums, reciprocal), 24);
    }
}
