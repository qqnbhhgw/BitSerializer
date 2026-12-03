using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace BitSerializer.CrcAlgorithms;

/// <summary>
/// CRC-16/CCITT-FALSE：多项式 0x1021，无位反射，无输入/输出异或。
/// 常见于 XMODEM / 车载 UART 协议（ATP 使用该算法，初始值 0）。
///
/// 采用 Slicing-by-8 查表（8 × 256 项 = 4KB，常驻 L1 Cache）+ 无越界检查指针访问，
/// 每轮迭代吞吐 8 字节，打断单字节查表的串行数据依赖。
/// </summary>
public sealed class CrcCcitt : IBitCrcAlgorithm, IBitCrcAlgorithm<CrcCcitt>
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
            crc = (ushort)(
                  Unsafe.Add(ref t, (7 * 256) + (byte)((crc >> 8) ^ ptr))
                ^ Unsafe.Add(ref t, (6 * 256) + (byte)((crc & 0xFF) ^ Unsafe.Add(ref ptr, 1)))
                ^ Unsafe.Add(ref t, (5 * 256) + Unsafe.Add(ref ptr, 2))
                ^ Unsafe.Add(ref t, (4 * 256) + Unsafe.Add(ref ptr, 3))
                ^ Unsafe.Add(ref t, (3 * 256) + Unsafe.Add(ref ptr, 4))
                ^ Unsafe.Add(ref t, (2 * 256) + Unsafe.Add(ref ptr, 5))
                ^ Unsafe.Add(ref t, (1 * 256) + Unsafe.Add(ref ptr, 6))
                ^ Unsafe.Add(ref t, Unsafe.Add(ref ptr, 7)));
            ptr = ref Unsafe.Add(ref ptr, 8);
            remaining -= 8;
        }

        while (remaining > 0)
        {
            crc = (ushort)((crc << 8) ^ Unsafe.Add(ref t, (byte)((crc >> 8) ^ ptr)));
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
            ushort crc = (ushort)(i << 8);
            for (int j = 0; j < 8; j++)
            {
                crc = (crc & 0x8000) != 0
                    ? (ushort)((crc << 1) ^ 0x1021)
                    : (ushort)(crc << 1);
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
                tables[curOffset + i] = (ushort)((prev << 8) ^ tables[prev >> 8]);
            }
        }

        return tables;
    }
}
