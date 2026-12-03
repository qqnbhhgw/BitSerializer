using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace BitSerializer.CrcAlgorithms;

/// <summary>
/// CRC-32/ISO-HDLC（IEEE 802.3 / zlib / PKZIP）：多项式 0xEDB88320（反射 0x04C11DB7），
/// 位反射输入/输出，初始值 0xFFFFFFFF，输出异或 0xFFFFFFFF。
/// 对 ASCII "123456789" 结果为 0xCBF43926。
/// 当使用默认 InitialValue = 0 时，Reset 会将其翻转为标准 0xFFFFFFFF。
/// 若需自定义初始值，传入已翻转的值（即与 0xFFFFFFFF 异或后的值）。
///
/// 采用 Slicing-by-8 查表（8 × 256 项 = 8KB）+ 无越界检查指针访问。
/// </summary>
public sealed class Crc32 : IBitCrcAlgorithm, IBitCrcAlgorithm<Crc32>
{
    private static readonly uint[] Tables = BuildTables();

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
        ref uint t = ref MemoryMarshal.GetArrayDataReference(Tables);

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
