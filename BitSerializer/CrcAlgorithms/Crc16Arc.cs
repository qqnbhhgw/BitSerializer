using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace BitSerializer.CrcAlgorithms;

/// <summary>
/// CRC-16/ARC（也称 IBM CRC-16 / LHA）：多项式 0x8005（反射 0xA001），
/// 位反射输入/输出，初始值 0，无输出异或。
///
/// 采用 Slicing-by-8 查表（8 × 256 项 = 4KB）+ 无越界检查指针访问。
/// </summary>
public sealed class Crc16Arc : IBitCrcAlgorithm, IBitCrcAlgorithm<Crc16Arc>
{
    private static readonly ushort[] Tables = BuildTables();

    private ushort _crc;

    public int BitWidth => 16;

    public static int AlgorithmBitWidth => 16;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong Compute(ReadOnlySpan<byte> data, ulong initialValue)
        => UpdateCore((ushort)initialValue, data);

    public void Reset(ulong initialValue) => _crc = (ushort)initialValue;

    public void Update(ReadOnlySpan<byte> data)
        => _crc = UpdateCore(_crc, data);

    public ulong Result => _crc;

    private static ushort UpdateCore(ushort crc, ReadOnlySpan<byte> data)
    {
        int remaining = data.Length;
        if (remaining == 0)
            return crc;

        ref byte ptr = ref MemoryMarshal.GetReference(data);
        ref ushort t = ref MemoryMarshal.GetArrayDataReference(Tables);

        while (remaining >= 8)
        {
            uint lo = BitConverter.IsLittleEndian
                ? Unsafe.ReadUnaligned<uint>(ref ptr)
                : BinaryPrimitives.ReverseEndianness(Unsafe.ReadUnaligned<uint>(ref ptr));
            uint hi = BitConverter.IsLittleEndian
                ? Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref ptr, 4))
                : BinaryPrimitives.ReverseEndianness(Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref ptr, 4)));

            lo ^= crc;
            crc = (ushort)(
                  Unsafe.Add(ref t, (7 * 256) + (byte)lo)
                ^ Unsafe.Add(ref t, (6 * 256) + (byte)(lo >> 8))
                ^ Unsafe.Add(ref t, (5 * 256) + (byte)(lo >> 16))
                ^ Unsafe.Add(ref t, (4 * 256) + (lo >> 24))
                ^ Unsafe.Add(ref t, (3 * 256) + (byte)hi)
                ^ Unsafe.Add(ref t, (2 * 256) + (byte)(hi >> 8))
                ^ Unsafe.Add(ref t, (1 * 256) + (byte)(hi >> 16))
                ^ Unsafe.Add(ref t, hi >> 24));
            ptr = ref Unsafe.Add(ref ptr, 8);
            remaining -= 8;
        }

        while (remaining > 0)
        {
            crc = (ushort)(Unsafe.Add(ref t, (byte)((crc ^ ptr) & 0xFF)) ^ (crc >> 8));
            ptr = ref Unsafe.Add(ref ptr, 1);
            remaining--;
        }

        return crc;
    }

    private static ushort[] BuildTables()
    {
        var tables = new ushort[8 * 256];
        for (int i = 0; i < 256; i++)
        {
            ushort crc = (ushort)i;
            for (int j = 0; j < 8; j++)
            {
                crc = (crc & 0x0001) != 0
                    ? (ushort)((crc >> 1) ^ 0xA001)
                    : (ushort)(crc >> 1);
            }
            tables[i] = crc;
        }

        for (int k = 1; k < 8; k++)
        {
            int prevOffset = (k - 1) * 256;
            int curOffset = k * 256;
            for (int i = 0; i < 256; i++)
            {
                ushort prev = tables[prevOffset + i];
                tables[curOffset + i] = (ushort)((prev >> 8) ^ tables[prev & 0xFF]);
            }
        }

        return tables;
    }
}
