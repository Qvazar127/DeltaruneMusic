using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace DeltaruneMusic;

internal static unsafe class BgraGrayscale
{
    // Split the green weight so the signed byte multiply does not saturate any pair.
    private static readonly Vector128<sbyte> Weights = Vector128.Create(29 | (75 << 8) | (77 << 16)).AsSByte();
    private static readonly Vector128<sbyte> ExtraGreen = Vector128.Create(75 << 8).AsSByte();

    private static readonly Vector256<sbyte> WideWeights = Vector256.Create(Weights, Weights);
    private static readonly Vector256<sbyte> WideExtraGreen = Vector256.Create(ExtraGreen, ExtraGreen);
    private static readonly Vector256<int> PackedPixelOrder = Vector256.Create(0, 4, 1, 5, 2, 6, 3, 7);

    public static void Convert(byte* source, int stride, int width, int height, byte[] result)
    {
        fixed (byte* target = result)
        {
            for (int y = 0; y < height; ++y)
            {
                byte* input = source + y * stride;
                byte* output = target + y * width;
                int x = 0;
                if (Avx2.IsSupported)
                {
                    for (; x <= width - 32; x += 32)
                    {
                        byte* pixels = input + x * 4;
                        var first = WideLuma(Avx.LoadVector256(pixels), Avx.LoadVector256(pixels + 32));
                        var second = WideLuma(Avx.LoadVector256(pixels + 64), Avx.LoadVector256(pixels + 96));
                        var packed = Avx2.PackUnsignedSaturate(first, second);
                        // Horizontal adds and packing run in separate 128-bit lanes.
                        Avx.Store(output + x, Avx2.PermuteVar8x32(packed.AsInt32(), PackedPixelOrder).AsByte());
                    }
                }

                if (Ssse3.IsSupported)
                {
                    for (; x <= width - 8; x += 8)
                    {
                        var first = Sse2.LoadVector128(input + x * 4);
                        var second = Sse2.LoadVector128(input + x * 4 + 16);
                        // The 16-bit sum is unsigned. Shift logically before packing its eight luma bytes.
                        var sums = Ssse3.HorizontalAdd(WeightedPairs(first), WeightedPairs(second)).AsUInt16();
                        var gray = Sse2.ShiftRightLogical(sums, 8).AsInt16();
                        Unsafe.WriteUnaligned(output + x, Sse2.PackUnsignedSaturate(gray, gray).AsUInt64().ToScalar());
                    }
                }

                for (; x < width; ++x)
                {
                    int offset = x * 4;
                    output[x] = (byte)((29 * input[offset] + 150 * input[offset + 1] + 77 * input[offset + 2]) >> 8);
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<short> WideLuma(Vector256<byte> first, Vector256<byte> second)
    {
        var sums = Avx2.HorizontalAdd(WideWeightedPairs(first), WideWeightedPairs(second)).AsUInt16();
        return Avx2.ShiftRightLogical(sums, 8).AsInt16();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<short> WideWeightedPairs(Vector256<byte> pixels) =>
        Avx2.Add(Avx2.MultiplyAddAdjacent(pixels, WideWeights), Avx2.MultiplyAddAdjacent(pixels, WideExtraGreen));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> WeightedPairs(Vector128<byte> pixels) =>
        Sse2.Add(Ssse3.MultiplyAddAdjacent(pixels, Weights), Ssse3.MultiplyAddAdjacent(pixels, ExtraGreen));
}
