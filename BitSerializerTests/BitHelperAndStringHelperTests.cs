using System;
using System.Text;
using BitSerializer;
using Shouldly;

namespace BitSerializerTests;

public class BitHelperAndStringHelperTests
{
    #region BitHelperMSB & BitHelperLSB 64-bit Fast Path, Slow Path, SetValueRange, and Validation

    [Theory]
    [InlineData(0, 64, 0x0123_4567_89AB_CDEFUL)]
    [InlineData(0, 48, 0x0000_1234_5678_9ABCUL)]
    [InlineData(3, 40, 0x0000_00AB_CDEF_1234UL)]
    [InlineData(7, 57, 0x01FF_1234_5678_9ABCUL)]
    [InlineData(5, 60, 0x0ABC_DEF0_1234_5678UL)] // crosses 8-byte boundary -> slow path
    [InlineData(3, 64, 0xFEDC_BA98_7654_3210UL)] // 64 bits unaligned -> slow path
    [InlineData(1, 33, 0x0000_0001_ABCD_EF01UL)] // 33 bits in 64-bit fast path
    public void BitHelper_64Bit_FastAndSlowPaths_RoundTrip_AndPreserveSurroundingBits(int startBit, int bitCount, ulong expected)
    {
        ulong mask = bitCount == 64 ? ulong.MaxValue : (1UL << bitCount) - 1;
        ulong maskedExpected = expected & mask;

        // MSB with canary pattern (0xA5) to verify no clobbering outside [startBit, startBit + bitCount)
        byte[] msbBuf = new byte[12];
        msbBuf.AsSpan().Fill(0xA5);
        BitHelperMSB.SetValueLength(msbBuf, startBit, bitCount, expected);
        BitHelperMSB.ValueLength<ulong>(msbBuf, startBit, bitCount).ShouldBe(maskedExpected);
        if (startBit > 0)
            BitHelperMSB.ValueLength<byte>(msbBuf, 0, startBit).ShouldBe((byte)((0xA5 >> (8 - startBit)) & ((1 << startBit) - 1)));
        int afterBit = startBit + bitCount;
        int tailBits = Math.Min(8, msbBuf.Length * 8 - afterBit);
        byte expectedTailMsb = BitHelperMSB.ValueLength<byte>(new byte[] { 0xA5, 0xA5, 0xA5, 0xA5, 0xA5, 0xA5, 0xA5, 0xA5, 0xA5, 0xA5, 0xA5, 0xA5 }, afterBit, tailBits);
        BitHelperMSB.ValueLength<byte>(msbBuf, afterBit, tailBits).ShouldBe(expectedTailMsb);

        // LSB with canary pattern (0x5A)
        byte[] lsbBuf = new byte[12];
        lsbBuf.AsSpan().Fill(0x5A);
        BitHelperLSB.SetValueLength(lsbBuf, startBit, bitCount, expected);
        BitHelperLSB.ValueLength<ulong>(lsbBuf, startBit, bitCount).ShouldBe(maskedExpected);
        if (startBit > 0)
            BitHelperLSB.ValueLength<byte>(lsbBuf, 0, startBit).ShouldBe((byte)(0x5A & ((1 << startBit) - 1)));
        byte expectedTailLsb = BitHelperLSB.ValueLength<byte>(new byte[] { 0x5A, 0x5A, 0x5A, 0x5A, 0x5A, 0x5A, 0x5A, 0x5A, 0x5A, 0x5A, 0x5A, 0x5A }, afterBit, tailBits);
        BitHelperLSB.ValueLength<byte>(lsbBuf, afterBit, tailBits).ShouldBe(expectedTailLsb);
    }

    [Fact]
    public void BitHelper_64Bit_ExactSizedBuffer_NearEndUsesSlowPathCorrectly()
    {
        // 5-byte buffer (40 bits), read/write 36 bits starting at bit 2 -> totalBits=38 <= 64,
        // but startByte + 8 > bytes.Length so it falls back to Slow path.
        byte[] msb = new byte[5];
        ulong val = 0x0000_000A_BCDE_F123UL;
        BitHelperMSB.SetValueLength(msb, 2, 36, val);
        BitHelperMSB.ValueLength<ulong>(msb, 2, 36).ShouldBe(val);

        byte[] lsb = new byte[5];
        BitHelperLSB.SetValueLength(lsb, 2, 36, val);
        BitHelperLSB.ValueLength<ulong>(lsb, 2, 36).ShouldBe(val);
    }

    [Fact]
    public void BitHelperMSB_SetValueRange_ValidAndInvalid()
    {
        byte[] buf = new byte[10];
        BitHelperMSB.SetValueRange(buf, 0, 8, (byte)0xAB);
        BitHelperMSB.ValueLength<byte>(buf, 0, 8).ShouldBe((byte)0xAB);

        BitHelperMSB.SetValueRange(buf, 8, 24, (ushort)0x1234);
        BitHelperMSB.ValueLength<ushort>(buf, 8, 16).ShouldBe((ushort)0x1234);

        BitHelperMSB.SetValueRange(buf, 24, 64, 0x00AB_CDEF_12UL);
        BitHelperMSB.ValueLength<ulong>(buf, 24, 40).ShouldBe(0x00AB_CDEF_12UL);

        // Invalid ranges: bitCount <= 0 or > maxBits
        Should.Throw<ArgumentException>(() => BitHelperMSB.SetValueRange(buf, 8, 8, (byte)1));
        Should.Throw<ArgumentException>(() => BitHelperMSB.SetValueRange(buf, 10, 8, (byte)1));
        Should.Throw<ArgumentException>(() => BitHelperMSB.SetValueRange(buf, 0, 9, (byte)1));
    }

    [Fact]
    public void BitHelper_InvalidBitLength_ThrowsArgumentException()
    {
        byte[] buf = new byte[16];

        // LSB
        Should.Throw<ArgumentException>(() => BitHelperLSB.ValueLength<byte>(buf, 0, 0));
        Should.Throw<ArgumentException>(() => BitHelperLSB.ValueLength<byte>(buf, 0, 9));
        Should.Throw<ArgumentException>(() => BitHelperLSB.ValueLength<ushort>(buf, 0, -1));
        Should.Throw<ArgumentException>(() => BitHelperLSB.SetValueLength(buf, 0, 0, (byte)1));
        Should.Throw<ArgumentException>(() => BitHelperLSB.SetValueLength(buf, 0, 17, (ushort)1));

        // MSB
        Should.Throw<ArgumentException>(() => BitHelperMSB.ValueLength<byte>(buf, 0, 0));
        Should.Throw<ArgumentException>(() => BitHelperMSB.ValueLength<byte>(buf, 0, 9));
        Should.Throw<ArgumentException>(() => BitHelperMSB.ValueLength<uint>(buf, 0, 33));
        Should.Throw<ArgumentException>(() => BitHelperMSB.SetValueLength(buf, 0, 0, (byte)1));
        Should.Throw<ArgumentException>(() => BitHelperMSB.SetValueLength(buf, 0, 65, 1UL));
    }

    #endregion

    #region BitStringHelper Boundary & Truncation Tests

    [Fact]
    public void BitStringHelper_StopAtNull_TruncatesEmbeddedNulls_AsciiAndUtf8()
    {
        foreach (var encoding in new[] { BitStringEncoding.ASCII, BitStringEncoding.UTF8 })
        {
            // Leading null -> empty
            BitStringHelper.GetByteCount("\0abc", encoding, stopAtNull: true).ShouldBe(0);
            byte[] dst = new byte[16];
            BitStringHelper.Encode("\0abc", encoding, dst, stopAtNull: true).ShouldBe(0);

            // Embedded null -> stops before '\0'
            BitStringHelper.GetByteCount("abc\0def", encoding, stopAtNull: true).ShouldBe(3);
            int written = BitStringHelper.Encode("abc\0def", encoding, dst, stopAtNull: true);
            written.ShouldBe(3);
            BitStringHelper.Decode(dst.AsSpan(0, written), encoding).ShouldBe("abc");

            // Embedded null combined with maxBytes smaller than prefix
            BitStringHelper.GetByteCount("abcdef\0xyz", encoding, maxBytes: 4, stopAtNull: true).ShouldBe(4);
            written = BitStringHelper.Encode("abcdef\0xyz", encoding, dst, maxBytes: 4, stopAtNull: true);
            written.ShouldBe(4);
            BitStringHelper.Decode(dst.AsSpan(0, written), encoding).ShouldBe("abcd");
        }
    }

    [Fact]
    public void BitStringHelper_TwoByteUtf8Characters_TruncateCleanlyAtEveryBoundary()
    {
        // Each char is 2 UTF-8 bytes (U+0080..U+07FF): total 8 bytes
        const string text = "éñüΩ";
        Encoding.UTF8.GetByteCount(text).ShouldBe(8);

        for (int maxBytes = 1; maxBytes <= 10; maxBytes++)
        {
            int expectedChars = Math.Min(text.Length, maxBytes / 2);
            int expectedBytes = expectedChars * 2;
            string expectedPrefix = text[..expectedChars];

            BitStringHelper.GetByteCount(text, BitStringEncoding.UTF8, maxBytes).ShouldBe(expectedBytes);

            byte[] dst = new byte[16];
            int written = BitStringHelper.Encode(text, BitStringEncoding.UTF8, dst, maxBytes);
            written.ShouldBe(expectedBytes);
            BitStringHelper.Decode(dst.AsSpan(0, written), BitStringEncoding.UTF8).ShouldBe(expectedPrefix);
        }
    }

    [Fact]
    public void BitStringHelper_MixedUtf8AndUnpairedSurrogate_GetByteCountMatchesEncode()
    {
        // Mix of 1-byte ('A'), 2-byte ('é'), 3-byte ('北'), 4-byte ('🚀'), and unpaired high surrogate ('\uD800' -> U+FFFD = 3 bytes)
        string text = "Aé北🚀\uD800Z";
        int fullBytes = Encoding.UTF8.GetByteCount(text);

        for (int maxBytes = 1; maxBytes <= fullBytes + 2; maxBytes++)
        {
            int count = BitStringHelper.GetByteCount(text, BitStringEncoding.UTF8, maxBytes);
            byte[] dst = new byte[maxBytes];
            int written = BitStringHelper.Encode(text, BitStringEncoding.UTF8, dst, maxBytes);

            written.ShouldBe(count);
            written.ShouldBeLessThanOrEqualTo(maxBytes);
        }
    }

    [Fact]
    public void BitStringHelper_EmptyAndZeroByteLimit_EdgeCases()
    {
        BitStringHelper.GetByteCount(null, BitStringEncoding.UTF8).ShouldBe(0);
        BitStringHelper.GetByteCount("", BitStringEncoding.ASCII).ShouldBe(0);

        BitStringHelper.Encode("hello", BitStringEncoding.ASCII, Span<byte>.Empty).ShouldBe(0);
        BitStringHelper.Encode("hello", BitStringEncoding.UTF8, Span<byte>.Empty).ShouldBe(0);
        BitStringHelper.Encode(null, BitStringEncoding.UTF8, new byte[4]).ShouldBe(0);

        BitStringHelper.Decode(ReadOnlySpan<byte>.Empty, BitStringEncoding.ASCII).ShouldBe(string.Empty);
        BitStringHelper.Decode(ReadOnlySpan<byte>.Empty, BitStringEncoding.UTF8).ShouldBe(string.Empty);
    }

    #endregion
}
