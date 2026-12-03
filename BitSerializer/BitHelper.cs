using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace BitSerializer;

public static class BitHelperLSB
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T ValueLength<T>(ReadOnlySpan<byte> bytes, int startIndex, int length)
    {
        var maxBits = Unsafe.SizeOf<T>() * 8;
        if ((uint)(length - 1) >= (uint)maxBits)
            BitThrowHelper.ThrowArgumentException($"length 必须在1-{maxBits}之间");

        return UnsafeConvertHelper.ConvertTo<T>(ExtractBitsToULongLSB(bytes, startIndex, length));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetValueLength<T>(Span<byte> bytes, int startIndex, int length, T value)
    {
        var maxBits = Unsafe.SizeOf<T>() * 8;
        if ((uint)(length - 1) >= (uint)maxBits)
            BitThrowHelper.ThrowArgumentException($"length 必须在1-{maxBits}之间");

        WriteBitsFromULongLSB(bytes, startIndex, length, UnsafeConvertHelper.ConvertFrom(value));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong ExtractBitsToULongLSB(ReadOnlySpan<byte> bytes, int startIndex, int bitCount)
    {
        int startByte = startIndex >> 3;
        int startBit = startIndex & 7;
        int totalBits = startBit + bitCount;

        if (totalBits <= 8 && (uint)startByte < (uint)bytes.Length)
        {
            return (uint)((bytes[startByte] >> startBit) & ((1 << bitCount) - 1));
        }

        if (totalBits <= 16 && (ulong)(uint)startByte + 2 <= (ulong)(uint)bytes.Length)
        {
            uint raw = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(startByte));
            return (raw >> startBit) & ((1U << bitCount) - 1);
        }

        if (totalBits <= 32 && (ulong)(uint)startByte + 4 <= (ulong)(uint)bytes.Length)
        {
            uint raw = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(startByte));
            uint mask = bitCount == 32 ? uint.MaxValue : (1U << bitCount) - 1;
            return (raw >> startBit) & mask;
        }

        if (totalBits <= 64 && (ulong)(uint)startByte + 8 <= (ulong)(uint)bytes.Length)
        {
            ulong raw = BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(startByte));
            ulong mask = bitCount == 64 ? ulong.MaxValue : (1UL << bitCount) - 1;
            return (raw >> startBit) & mask;
        }

        return ExtractBitsToULongLSBSlow(bytes, startIndex, startIndex + bitCount);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong ExtractBitsToULongLSBSlow(ReadOnlySpan<byte> bytes, int startIndex, int endIndex)
    {
        int startByte = startIndex >> 3;
        int startBit = startIndex & 7;
        ulong result = 0;
        int endByte = (endIndex - 1) >> 3;
        int resultShift = 0;
        for (int byteIdx = startByte; byteIdx <= endByte && byteIdx < bytes.Length; byteIdx++)
        {
            int lo = byteIdx == startByte ? startBit : 0;
            int hi = byteIdx == endByte ? (endIndex - 1) & 7 : 7;
            int bits = hi - lo + 1;
            ulong extracted = (ulong)((bytes[byteIdx] >> lo) & ((1 << bits) - 1));
            result |= extracted << resultShift;
            resultShift += bits;
        }

        return result;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteBitsFromULongLSB(Span<byte> bytes, int startIndex, int bitCount, ulong value)
    {
        int startByte = startIndex >> 3;
        int startBit = startIndex & 7;
        int totalBits = startBit + bitCount;

        if (totalBits <= 8 && (uint)startByte < (uint)bytes.Length)
        {
            if (bitCount == 8)
            {
                bytes[startByte] = (byte)value;
                return;
            }
            int mask = ((1 << bitCount) - 1) << startBit;
            bytes[startByte] = (byte)((bytes[startByte] & ~mask) | (((int)value << startBit) & mask));
            return;
        }

        if (totalBits <= 16 && (ulong)(uint)startByte + 2 <= (ulong)(uint)bytes.Length)
        {
            if (bitCount == 16)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.Slice(startByte), (ushort)value);
                return;
            }
            uint mask = ((1U << bitCount) - 1) << startBit;
            uint raw = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(startByte));
            raw = (raw & ~mask) | (((uint)value << startBit) & mask);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.Slice(startByte), (ushort)raw);
            return;
        }

        if (totalBits <= 32 && (ulong)(uint)startByte + 4 <= (ulong)(uint)bytes.Length)
        {
            if (bitCount == 32)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.Slice(startByte), (uint)value);
                return;
            }
            uint mask = ((1U << bitCount) - 1) << startBit;
            uint raw = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(startByte));
            raw = (raw & ~mask) | (((uint)value << startBit) & mask);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.Slice(startByte), raw);
            return;
        }

        if (totalBits <= 64 && (ulong)(uint)startByte + 8 <= (ulong)(uint)bytes.Length)
        {
            if (bitCount == 64)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(bytes.Slice(startByte), value);
                return;
            }
            ulong mask = ((1UL << bitCount) - 1) << startBit;
            ulong raw = BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(startByte));
            raw = (raw & ~mask) | ((value << startBit) & mask);
            BinaryPrimitives.WriteUInt64LittleEndian(bytes.Slice(startByte), raw);
            return;
        }

        WriteBitsFromULongLSBSlow(bytes, startIndex, startIndex + bitCount, value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WriteBitsFromULongLSBSlow(Span<byte> bytes, int startIndex, int endIndex, ulong value)
    {
        int startByte = startIndex >> 3;
        int startBit = startIndex & 7;
        int endByte = (endIndex - 1) >> 3;
        int valueShift = 0;
        for (int byteIdx = startByte; byteIdx <= endByte && byteIdx < bytes.Length; byteIdx++)
        {
            int lo = byteIdx == startByte ? startBit : 0;
            int hi = byteIdx == endByte ? (endIndex - 1) & 7 : 7;
            int bits = hi - lo + 1;
            int mask = ((1 << bits) - 1) << lo;
            byte valueBits = (byte)(((value >> valueShift) & ((1UL << bits) - 1)) << lo);
            bytes[byteIdx] = (byte)((bytes[byteIdx] & ~mask) | valueBits);
            valueShift += bits;
        }
    }
}

public class BitHelperMSB
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T ValueLength<T>(ReadOnlySpan<byte> bytes, int startIndex, int length)
    {
        var maxBits = Unsafe.SizeOf<T>() * 8;
        if ((uint)(length - 1) >= (uint)maxBits)
            BitThrowHelper.ThrowArgumentException($"length 必须在1-{maxBits}之间");

        return UnsafeConvertHelper.ConvertTo<T>(ExtractBitsToULongMSB(bytes, startIndex, length));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetValueLength<T>(Span<byte> bytes, int startIndex, int length, T value)
    {
        var maxBits = Unsafe.SizeOf<T>() * 8;
        if ((uint)(length - 1) >= (uint)maxBits)
            BitThrowHelper.ThrowArgumentException($"length 必须在1-{maxBits}之间");

        WriteBitsFromULongMSB(bytes, startIndex, length, UnsafeConvertHelper.ConvertFrom(value));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetValueRange<T>(Span<byte> bytes, int startIndex, int endIndex, T value)
    {
        var bitCount = endIndex - startIndex;
        var maxBits = Unsafe.SizeOf<T>() * 8;
        if ((uint)(bitCount - 1) >= (uint)maxBits)
            BitThrowHelper.ThrowArgumentException($"位长度必须在1-{maxBits}之间");

        WriteBitsFromULongMSB(bytes, startIndex, bitCount, UnsafeConvertHelper.ConvertFrom(value));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong ExtractBitsToULongMSB(ReadOnlySpan<byte> bytes, int startIndex, int bitCount)
    {
        int startByte = startIndex >> 3;
        int startBit = startIndex & 7;
        int totalBits = startBit + bitCount;

        if (totalBits <= 8 && (uint)startByte < (uint)bytes.Length)
        {
            int shift = 8 - totalBits;
            return (uint)((bytes[startByte] >> shift) & ((1 << bitCount) - 1));
        }

        if (totalBits <= 16 && (ulong)(uint)startByte + 2 <= (ulong)(uint)bytes.Length)
        {
            uint raw = BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(startByte));
            int shift = 16 - totalBits;
            return (raw >> shift) & ((1U << bitCount) - 1);
        }

        if (totalBits <= 32 && (ulong)(uint)startByte + 4 <= (ulong)(uint)bytes.Length)
        {
            uint raw = BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(startByte));
            int shift = 32 - totalBits;
            uint mask = bitCount == 32 ? uint.MaxValue : (1U << bitCount) - 1;
            return (raw >> shift) & mask;
        }

        if (totalBits <= 64 && (ulong)(uint)startByte + 8 <= (ulong)(uint)bytes.Length)
        {
            ulong raw = BinaryPrimitives.ReadUInt64BigEndian(bytes.Slice(startByte));
            int shift = 64 - totalBits;
            ulong mask = bitCount == 64 ? ulong.MaxValue : (1UL << bitCount) - 1;
            return (raw >> shift) & mask;
        }

        return ExtractBitsToULongMSBSlow(bytes, startIndex, startIndex + bitCount);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong ExtractBitsToULongMSBSlow(ReadOnlySpan<byte> bytes, int startIndex, int endIndex)
    {
        int bitCount = endIndex - startIndex;
        int startByte = startIndex >> 3;
        int startBit = startIndex & 7;
        ulong result = 0;
        int endByte = (endIndex - 1) >> 3;
        int fieldPos = 0;
        for (int byteIdx = startByte; byteIdx <= endByte && byteIdx < bytes.Length; byteIdx++)
        {
            int lo = byteIdx == startByte ? startBit : 0;
            int hi = byteIdx == endByte ? (endIndex - 1) & 7 : 7;
            int bits = hi - lo + 1;
            ulong extracted = (ulong)((bytes[byteIdx] >> (7 - hi)) & ((1 << bits) - 1));
            int shift2 = bitCount - fieldPos - bits;
            result |= extracted << shift2;
            fieldPos += bits;
        }

        return result;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteBitsFromULongMSB(Span<byte> bytes, int startIndex, int bitCount, ulong value)
    {
        int startByte = startIndex >> 3;
        int startBit = startIndex & 7;
        int totalBits = startBit + bitCount;

        if (totalBits <= 8 && (uint)startByte < (uint)bytes.Length)
        {
            if (bitCount == 8)
            {
                bytes[startByte] = (byte)value;
                return;
            }
            int shift = 8 - totalBits;
            int mask = ((1 << bitCount) - 1) << shift;
            bytes[startByte] = (byte)((bytes[startByte] & ~mask) | (((int)value << shift) & mask));
            return;
        }

        if (totalBits <= 16 && (ulong)(uint)startByte + 2 <= (ulong)(uint)bytes.Length)
        {
            if (bitCount == 16)
            {
                BinaryPrimitives.WriteUInt16BigEndian(bytes.Slice(startByte), (ushort)value);
                return;
            }
            int shift = 16 - totalBits;
            uint mask = ((1U << bitCount) - 1) << shift;
            uint raw = BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(startByte));
            raw = (raw & ~mask) | (((uint)value << shift) & mask);
            BinaryPrimitives.WriteUInt16BigEndian(bytes.Slice(startByte), (ushort)raw);
            return;
        }

        if (totalBits <= 32 && (ulong)(uint)startByte + 4 <= (ulong)(uint)bytes.Length)
        {
            if (bitCount == 32)
            {
                BinaryPrimitives.WriteUInt32BigEndian(bytes.Slice(startByte), (uint)value);
                return;
            }
            int shift = 32 - totalBits;
            uint mask = ((1U << bitCount) - 1) << shift;
            uint raw = BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(startByte));
            raw = (raw & ~mask) | (((uint)value << shift) & mask);
            BinaryPrimitives.WriteUInt32BigEndian(bytes.Slice(startByte), raw);
            return;
        }

        if (totalBits <= 64 && (ulong)(uint)startByte + 8 <= (ulong)(uint)bytes.Length)
        {
            if (bitCount == 64)
            {
                BinaryPrimitives.WriteUInt64BigEndian(bytes.Slice(startByte), value);
                return;
            }
            int shift = 64 - totalBits;
            ulong mask = ((1UL << bitCount) - 1) << shift;
            ulong raw = BinaryPrimitives.ReadUInt64BigEndian(bytes.Slice(startByte));
            raw = (raw & ~mask) | ((value << shift) & mask);
            BinaryPrimitives.WriteUInt64BigEndian(bytes.Slice(startByte), raw);
            return;
        }

        WriteBitsFromULongMSBSlow(bytes, startIndex, startIndex + bitCount, value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WriteBitsFromULongMSBSlow(Span<byte> bytes, int startIndex, int endIndex, ulong value)
    {
        int bitCount = endIndex - startIndex;
        int startByte = startIndex >> 3;
        int startBit = startIndex & 7;
        int endByte = (endIndex - 1) >> 3;
        int fieldPos = 0;
        for (int byteIdx = startByte; byteIdx <= endByte && byteIdx < bytes.Length; byteIdx++)
        {
            int lo = byteIdx == startByte ? startBit : 0;
            int hi = byteIdx == endByte ? (endIndex - 1) & 7 : 7;
            int bits = hi - lo + 1;
            int valueShift = bitCount - fieldPos - bits;
            byte valueBits = (byte)((value >> valueShift) & ((1UL << bits) - 1));
            int byteShift = 7 - hi;
            int mask = ((1 << bits) - 1) << byteShift;
            bytes[byteIdx] = (byte)((bytes[byteIdx] & ~mask) | (valueBits << byteShift));
            fieldPos += bits;
        }
    }
}

public static class UnsafeConvertHelper
{
    /// <summary>
    /// 将 ulong 转换为目标类型 T。
    /// 利用 LE 内存布局，ulong 的低字节直接对应小类型的值，无需逐类型分支。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T ConvertTo<T>(ulong value)
    {
        return Unsafe.As<ulong, T>(ref value);
    }

    /// <summary>
    /// 将类型 T 的值转换为 ulong。
    /// 先清零再写入，确保高位字节为 0（零扩展）。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong ConvertFrom<T>(T value)
    {
        ulong result = 0;
        Unsafe.As<ulong, T>(ref result) = value;
        return result;
    }
}
