using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace BitSerializer.CrcAlgorithms;

/// <summary>
/// CRC-32/ISO-HDLC（IEEE 802.3 / zlib / PKZIP）：多项式 0xEDB88320（反射 0x04C11DB7），
/// 位反射输入/输出，初始值 0xFFFFFFFF，输出异或 0xFFFFFFFF。
/// 对 ASCII "123456789" 结果为 0xCBF43926。
/// 当使用默认 InitialValue = 0 时，Reset 会将其翻转为标准 0xFFFFFFFF。
/// 若需自定义初始值，传入已翻转的值（即与 0xFFFFFFFF 异或后的值）。
///
/// 硬件加速：x64 自动启用 PCLMULQDQ 64 字节并行折叠（>=64B），ARM64 自动启用原生 CRC32 指令；
/// 尾部或不支持硬件指令的平台回退到 Slicing-by-8 查表（8 × 256 项 = 8KB）。
/// </summary>
public sealed class Crc32 : IBitCrcAlgorithm, IBitCrcAlgorithm<Crc32>
{
    private static class TableHolder
    {
        internal static readonly uint[] Tables = BuildTables();
    }

    private uint _crc;

    public int BitWidth => 32;

    public static int AlgorithmBitWidth => 32;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong Compute(ReadOnlySpan<byte> data, ulong initialValue)
    {
        uint crc = initialValue == 0 ? 0xFFFFFFFFu : (uint)initialValue;
        return UpdateCore(crc, data) ^ 0xFFFFFFFFu;
    }

    public void Reset(ulong initialValue)
    {
        // 约定：InitialValue=0 (BitCrc 默认) 使用标准 0xFFFFFFFF
        _crc = initialValue == 0 ? 0xFFFFFFFFu : (uint)initialValue;
    }

    public void Update(ReadOnlySpan<byte> data)
        => _crc = UpdateCore(_crc, data);

    public ulong Result => _crc ^ 0xFFFFFFFFu;

    private static uint UpdateCore(uint crc, ReadOnlySpan<byte> data)
    {
        int remaining = data.Length;
        if (remaining == 0)
            return crc;

        ref byte ptr = ref MemoryMarshal.GetReference(data);

        if (System.Runtime.Intrinsics.Arm.Crc32.IsSupported)
        {
            return UpdateArm(crc, ref ptr, remaining);
        }

        if (Pclmulqdq.IsSupported && Sse41.IsSupported && BitConverter.IsLittleEndian && remaining >= 64)
        {
            int before = remaining;
            crc = UpdatePclmul(crc, ref ptr, ref remaining);
            if (remaining == 0)
                return crc;
            ptr = ref Unsafe.Add(ref ptr, before - remaining);
        }

        ref uint t = ref MemoryMarshal.GetArrayDataReference(TableHolder.Tables);

        while (remaining >= 8)
        {
            uint lo = BitConverter.IsLittleEndian
                ? Unsafe.ReadUnaligned<uint>(ref ptr)
                : BinaryPrimitives.ReverseEndianness(Unsafe.ReadUnaligned<uint>(ref ptr));
            uint hi = BitConverter.IsLittleEndian
                ? Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref ptr, 4))
                : BinaryPrimitives.ReverseEndianness(Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref ptr, 4)));

            crc ^= lo;
            crc = Unsafe.Add(ref t, (7 * 256) + (byte)crc)
                ^ Unsafe.Add(ref t, (6 * 256) + (byte)(crc >> 8))
                ^ Unsafe.Add(ref t, (5 * 256) + (byte)(crc >> 16))
                ^ Unsafe.Add(ref t, (4 * 256) + (crc >> 24))
                ^ Unsafe.Add(ref t, (3 * 256) + (byte)hi)
                ^ Unsafe.Add(ref t, (2 * 256) + (byte)(hi >> 8))
                ^ Unsafe.Add(ref t, (1 * 256) + (byte)(hi >> 16))
                ^ Unsafe.Add(ref t, hi >> 24);
            ptr = ref Unsafe.Add(ref ptr, 8);
            remaining -= 8;
        }

        while (remaining > 0)
        {
            crc = Unsafe.Add(ref t, (crc ^ ptr) & 0xFF) ^ (crc >> 8);
            ptr = ref Unsafe.Add(ref ptr, 1);
            remaining--;
        }

        return crc;
    }

    private static uint UpdateArm(uint crc, ref byte ptr, int remaining)
    {
        if (System.Runtime.Intrinsics.Arm.Crc32.Arm64.IsSupported)
        {
            while (remaining >= 8)
            {
                ulong v = Unsafe.ReadUnaligned<ulong>(ref ptr);
                if (!BitConverter.IsLittleEndian)
                    v = BinaryPrimitives.ReverseEndianness(v);
                crc = System.Runtime.Intrinsics.Arm.Crc32.Arm64.ComputeCrc32(crc, v);
                ptr = ref Unsafe.Add(ref ptr, 8);
                remaining -= 8;
            }
        }

        while (remaining >= 4)
        {
            uint v = Unsafe.ReadUnaligned<uint>(ref ptr);
            if (!BitConverter.IsLittleEndian)
                v = BinaryPrimitives.ReverseEndianness(v);
            crc = System.Runtime.Intrinsics.Arm.Crc32.ComputeCrc32(crc, v);
            ptr = ref Unsafe.Add(ref ptr, 4);
            remaining -= 4;
        }

        while (remaining > 0)
        {
            crc = System.Runtime.Intrinsics.Arm.Crc32.ComputeCrc32(crc, ptr);
            ptr = ref Unsafe.Add(ref ptr, 1);
            remaining--;
        }

        return crc;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ulong> Fold16(Vector128<ulong> a, Vector128<ulong> b, Vector128<ulong> k)
    {
        Vector128<ulong> t1 = Pclmulqdq.CarrylessMultiply(a, k, 0x00);
        Vector128<ulong> t2 = Pclmulqdq.CarrylessMultiply(a, k, 0x11);
        return Sse2.Xor(Sse2.Xor(t1, t2), b);
    }

    private static uint UpdatePclmul(uint crc, ref byte ptr, ref int remaining)
    {
        // Reflected IEEE 802.3 (0xEDB88320) folding & Barrett constants:
        // k1 = reflected(x^544 mod P) << 1, k2 = reflected(x^480 mod P) << 1
        // k3 = reflected(x^160 mod P) << 1, k4 = reflected(x^96  mod P) << 1
        // k5 = reflected(x^64  mod P) << 1
        // mu' = reflected(floor(x^64 / P)), P' = (0xEDB88320 << 1) | 1
        Vector128<ulong> k1k2 = Vector128.Create(0x154442BD4UL, 0x1C6E41596UL);
        Vector128<ulong> k3k4 = Vector128.Create(0x1751997D0UL, 0x0CCAA009EUL);

        Vector128<ulong> x0 = Sse2.Xor(
            Unsafe.ReadUnaligned<Vector128<ulong>>(ref ptr),
            Vector128.CreateScalar((ulong)crc));
        Vector128<ulong> x1 = Unsafe.ReadUnaligned<Vector128<ulong>>(ref Unsafe.Add(ref ptr, 16));
        Vector128<ulong> x2 = Unsafe.ReadUnaligned<Vector128<ulong>>(ref Unsafe.Add(ref ptr, 32));
        Vector128<ulong> x3 = Unsafe.ReadUnaligned<Vector128<ulong>>(ref Unsafe.Add(ref ptr, 48));
        ptr = ref Unsafe.Add(ref ptr, 64);
        remaining -= 64;

        // 4-way parallel 64-byte folding loop
        while (remaining >= 64)
        {
            Vector128<ulong> y0 = Unsafe.ReadUnaligned<Vector128<ulong>>(ref ptr);
            Vector128<ulong> y1 = Unsafe.ReadUnaligned<Vector128<ulong>>(ref Unsafe.Add(ref ptr, 16));
            Vector128<ulong> y2 = Unsafe.ReadUnaligned<Vector128<ulong>>(ref Unsafe.Add(ref ptr, 32));
            Vector128<ulong> y3 = Unsafe.ReadUnaligned<Vector128<ulong>>(ref Unsafe.Add(ref ptr, 48));

            x0 = Fold16(x0, y0, k1k2);
            x1 = Fold16(x1, y1, k1k2);
            x2 = Fold16(x2, y2, k1k2);
            x3 = Fold16(x3, y3, k1k2);

            ptr = ref Unsafe.Add(ref ptr, 64);
            remaining -= 64;
        }

        // Fold 4 vectors -> 1 vector
        x1 = Fold16(x0, x1, k3k4);
        x2 = Fold16(x1, x2, k3k4);
        x0 = Fold16(x2, x3, k3k4);

        // Fold any remaining 16-byte chunks
        while (remaining >= 16)
        {
            Vector128<ulong> y = Unsafe.ReadUnaligned<Vector128<ulong>>(ref ptr);
            x0 = Fold16(x0, y, k3k4);
            ptr = ref Unsafe.Add(ref ptr, 16);
            remaining -= 16;
        }

        // Fold 128 bits -> 96 bits -> 64 bits
        Vector128<ulong> mask32 = Vector128.Create(0xFFFFFFFFUL, 0UL);
        Vector128<ulong> k5 = Vector128.Create(0x163CD6124UL, 0UL);
        Vector128<ulong> t = Pclmulqdq.CarrylessMultiply(x0, k3k4, 0x10);
        x0 = Sse2.Xor(Sse2.ShiftRightLogical128BitLane(x0, 8), t);
        t = Pclmulqdq.CarrylessMultiply(Sse2.And(x0, mask32), k5, 0x00);
        x0 = Sse2.Xor(Sse2.ShiftRightLogical128BitLane(x0, 4), t);

        // Barrett reduction: 64 bits -> 32 bits
        Vector128<ulong> barrett = Vector128.Create(0x1F7011641UL, 0x1DB710641UL);
        Vector128<ulong> q = Sse2.And(Pclmulqdq.CarrylessMultiply(Sse2.And(x0, mask32), barrett, 0x00), mask32);
        Vector128<ulong> p = Pclmulqdq.CarrylessMultiply(q, barrett, 0x10);
        Vector128<ulong> res = Sse2.Xor(x0, p);
        return Sse41.Extract(res.AsUInt32(), 1);
    }

    private static uint[] BuildTables()
    {
        var tables = new uint[8 * 256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int j = 0; j < 8; j++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }
            tables[i] = c;
        }

        for (int k = 1; k < 8; k++)
        {
            int prevOffset = (k - 1) * 256;
            int curOffset = k * 256;
            for (int i = 0; i < 256; i++)
            {
                uint prev = tables[prevOffset + i];
                tables[curOffset + i] = (prev >> 8) ^ tables[prev & 0xFF];
            }
        }

        return tables;
    }
}
