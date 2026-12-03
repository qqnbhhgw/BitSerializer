using System.Buffers;
using BitSerializer;
using BitSerializer.CrcAlgorithms;
using Shouldly;

namespace BitSerializerTests;

public partial class BitSerializerPerformanceEdgeCaseTests
{
    public enum SmallEnum : byte
    {
        Zero = 0,
        One = 1,
        Two = 2,
        Three = 3
    }

    public enum UShortEnum : ushort
    {
        Alpha = 0x1234,
        Beta = 0xABCD
    }

    [BitSerialize]
    public partial class PackedBitFieldsData
    {
        // 8-bit pack: 4 + 4
        [BitField(4)] public byte NibbleA { get; set; }
        [BitField(4)] public sbyte NibbleB { get; set; }

        // 8-bit pack: 2 + 6
        [BitField(2)] public SmallEnum Kind { get; set; }
        [BitField(6)] public byte Flags { get; set; }

        // 16-bit pack: 12 + 4
        [BitField(12)] public ushort Twelve { get; set; }
        [BitField(4)] public byte Four { get; set; }

        // 32-bit pack: 20 + 12
        [BitField(20)] public uint Twenty { get; set; }
        [BitField(12)] public short TwelveSigned { get; set; }

        // 64-bit pack: 28 + 36
        [BitField(28)] public uint Upper28 { get; set; }
        [BitField(36)] public ulong Lower36 { get; set; }
    }

    [BitSerialize]
    public partial class UnalignedWrapper
    {
        [BitField(3)] public byte Prefix { get; set; }
        [BitField] public PackedBitFieldsData Inner { get; set; } = new();
        [BitField(5)] public byte Suffix { get; set; }
    }

    [BitSerialize]
    public partial class BulkPrimitiveArraysData
    {
        // Odd 1-byte header to force unaligned byte offsets for 16/32/64-bit bulk spans!
        [BitField(8)] public byte Header { get; set; } = 0x5A;

        [BitField, BitFieldCount(17)]
        public byte[] FixedBytes { get; set; } = new byte[17];

        [BitField(8)] public byte DynCount { get; set; }

        [BitField, BitFieldRelated(nameof(DynCount))]
        public List<ushort> DynUShorts { get; set; } = new();

        [BitField, BitFieldCount(5)]
        public int[] FixedInts { get; set; } = new int[5];

        [BitField, BitFieldCount(3)]
        public ulong[] FixedULongs { get; set; } = new ulong[3];

        [BitField, BitFieldCount(2)]
        public UShortEnum[] EnumArray { get; set; } = new UShortEnum[2];

        [BitField, BitFieldCount(6, PadIfShort = true)]
        public byte[] PaddedBytes { get; set; } = [];
    }

    [BitSerialize]
    public partial class ConsumeRemainingUShortData
    {
        [BitField(8)] public byte Tag { get; set; }

        [BitField, BitFieldConsumeRemaining]
        public ushort[] Tail { get; set; } = [];
    }

    [BitSerialize]
    public partial class StaticShortCheckData
    {
        [BitField(8)] public byte A { get; set; }
        [BitField(32)] public uint B { get; set; }
        [BitField(16)] public ushort C { get; set; }
    }

    [BitSerialize]
    public partial class SmallInnerData
    {
        [BitField(8)] public byte Value { get; set; }
    }

    [BitSerialize]
    public partial class OversizedNestedSlotOuter
    {
        [BitField(32)] public SmallInnerData Inner { get; set; } = new();
    }

    [BitSerialize]
    public partial class DynamicInnerData
    {
        [BitTerminatedString] public string Name { get; set; } = "a";
    }

    [BitSerialize]
    public partial class DynamicNestedThenSubByteOuter
    {
        [BitField] public DynamicInnerData Inner { get; set; } = new();
        [BitField(4)] public byte Hi { get; set; }
        [BitField(4)] public byte Lo { get; set; }
    }

    [BitSerialize]
    public partial struct ExplicitHookStruct
    {
        [BitField(8)] public byte Value { get; set; }
        [BitIgnore] public static int BeforeCount;
        void IBitSerializable.BeforeSerialize(object? ctx, Span<byte> bytes) => BeforeCount++;
    }

    [Fact]
    public void PackedBitFields_RoundTrip_AlignedAndUnaligned_MsbAndLsb()
    {
        var src = new PackedBitFieldsData
        {
            NibbleA = 0x0A,
            NibbleB = 0x05,
            Kind = SmallEnum.Three,
            Flags = 0x2B,
            Twelve = 0x0ABC,
            Four = 0x0D,
            Twenty = 0x0F1234,
            TwelveSigned = 0x0765,
            Upper28 = 0x09ABCDEF,
            Lower36 = 0x0000_000F_1234_5678UL
        };

        // MSB aligned
        var msbBytes = BitSerializerMSB.Serialize(src);
        msbBytes.Length.ShouldBe(16);
        var msbOut = BitSerializerMSB.Deserialize<PackedBitFieldsData>(msbBytes);
        AssertPackedEqual(msbOut, src);

        var msbReuse = new PackedBitFieldsData();
        BitSerializerMSB.TryDeserializeInto(msbBytes, msbReuse, out int msbConsumed).ShouldBe(OperationStatus.Done);
        msbConsumed.ShouldBe(16);
        AssertPackedEqual(msbReuse, src);

        // LSB aligned
        var lsbBytes = BitSerializerLSB.Serialize(src);
        lsbBytes.Length.ShouldBe(16);
        var lsbOut = BitSerializerLSB.Deserialize<PackedBitFieldsData>(lsbBytes);
        AssertPackedEqual(lsbOut, src);

        var lsbReuse = new PackedBitFieldsData();
        BitSerializerLSB.TryDeserializeInto(lsbBytes, lsbReuse, out int lsbConsumed).ShouldBe(OperationStatus.Done);
        lsbConsumed.ShouldBe(16);
        AssertPackedEqual(lsbReuse, src);

        // Nested at unaligned bitOffset = 3 (both MSB and LSB)
        var wrap = new UnalignedWrapper { Prefix = 5, Inner = src, Suffix = 21 };
        var wrapMsb = BitSerializerMSB.Serialize(wrap);
        var wrapMsbOut = BitSerializerMSB.Deserialize<UnalignedWrapper>(wrapMsb);
        wrapMsbOut.Prefix.ShouldBe((byte)5);
        wrapMsbOut.Suffix.ShouldBe((byte)21);
        AssertPackedEqual(wrapMsbOut.Inner, src);

        var wrapLsb = BitSerializerLSB.Serialize(wrap);
        var wrapLsbOut = BitSerializerLSB.Deserialize<UnalignedWrapper>(wrapLsb);
        wrapLsbOut.Prefix.ShouldBe((byte)5);
        wrapLsbOut.Suffix.ShouldBe((byte)21);
        AssertPackedEqual(wrapLsbOut.Inner, src);
    }

    private static void AssertPackedEqual(PackedBitFieldsData actual, PackedBitFieldsData expected)
    {
        actual.NibbleA.ShouldBe(expected.NibbleA);
        actual.NibbleB.ShouldBe(expected.NibbleB);
        actual.Kind.ShouldBe(expected.Kind);
        actual.Flags.ShouldBe(expected.Flags);
        actual.Twelve.ShouldBe(expected.Twelve);
        actual.Four.ShouldBe(expected.Four);
        actual.Twenty.ShouldBe(expected.Twenty);
        actual.TwelveSigned.ShouldBe(expected.TwelveSigned);
        actual.Upper28.ShouldBe(expected.Upper28);
        actual.Lower36.ShouldBe(expected.Lower36);
    }

    [Fact]
    public void BulkPrimitiveArrays_OddOffsets_RoundTrip_MsbAndLsb()
    {
        var src = new BulkPrimitiveArraysData
        {
            Header = 0x7E,
            FixedBytes = Enumerable.Range(1, 17).Select(i => (byte)(i * 7)).ToArray(),
            DynUShorts = new List<ushort> { 0x0102, 0xABCD, 0xFFFF, 0x0042 },
            FixedInts = new[] { -1, 0, int.MinValue, int.MaxValue, 0x12345678 },
            FixedULongs = new[] { 0UL, 0x0123456789ABCDEFUL, ulong.MaxValue },
            EnumArray = new[] { UShortEnum.Alpha, UShortEnum.Beta },
            PaddedBytes = new byte[] { 0xAA, 0xBB }
        };

        // MSB
        byte[] msb = BitSerializerMSB.Serialize(src);
        var msbDe = BitSerializerMSB.Deserialize<BulkPrimitiveArraysData>(msb);
        AssertBulkEqual(msbDe, src);

        var msbReuse = new BulkPrimitiveArraysData
        {
            FixedBytes = new byte[17],
            DynUShorts = new List<ushort>(8),
            FixedInts = new int[5],
            FixedULongs = new ulong[3],
            EnumArray = new UShortEnum[2],
            PaddedBytes = new byte[6]
        };
        BitSerializerMSB.TryDeserializeInto(msb, msbReuse, out int msbConsumed).ShouldBe(OperationStatus.Done);
        msbConsumed.ShouldBe(msb.Length);
        AssertBulkEqual(msbReuse, src);

        // LSB
        byte[] lsb = BitSerializerLSB.Serialize(src);
        var lsbDe = BitSerializerLSB.Deserialize<BulkPrimitiveArraysData>(lsb);
        AssertBulkEqual(lsbDe, src);

        var lsbReuse = new BulkPrimitiveArraysData
        {
            FixedBytes = new byte[17],
            DynUShorts = new List<ushort>(8),
            FixedInts = new int[5],
            FixedULongs = new ulong[3],
            EnumArray = new UShortEnum[2],
            PaddedBytes = new byte[6]
        };
        BitSerializerLSB.TryDeserializeInto(lsb, lsbReuse, out int lsbConsumed).ShouldBe(OperationStatus.Done);
        lsbConsumed.ShouldBe(lsb.Length);
        AssertBulkEqual(lsbReuse, src);
    }

    private static void AssertBulkEqual(BulkPrimitiveArraysData actual, BulkPrimitiveArraysData expected)
    {
        actual.Header.ShouldBe(expected.Header);
        actual.FixedBytes.ShouldBe(expected.FixedBytes);
        actual.DynUShorts.ShouldBe(expected.DynUShorts);
        actual.FixedInts.ShouldBe(expected.FixedInts);
        actual.FixedULongs.ShouldBe(expected.FixedULongs);
        actual.EnumArray.ShouldBe(expected.EnumArray);
        actual.PaddedBytes.ShouldBe(new byte[] { 0xAA, 0xBB, 0, 0, 0, 0 });
    }

    [Fact]
    public void ConsumeRemaining_UShortArray_MsbAndLsb()
    {
        var src = new ConsumeRemainingUShortData
        {
            Tag = 0x99,
            Tail = new ushort[] { 0x1122, 0x3344, 0x5566, 0x7788, 0x99AA }
        };

        var msb = BitSerializerMSB.Serialize(src);
        BitSerializerMSB.Deserialize<ConsumeRemainingUShortData>(msb).Tail.ShouldBe(src.Tail);

        var lsb = BitSerializerLSB.Serialize(src);
        BitSerializerLSB.Deserialize<ConsumeRemainingUShortData>(lsb).Tail.ShouldBe(src.Tail);
    }

    [Fact]
    public void TryDeserializeInto_NeedMoreData_IsZeroAllocation()
    {
        var dst = new StaticShortCheckData();
        byte[] truncated = new byte[3]; // requires 7 bytes

        for (int i = 0; i < 100; i++)
            BitSerializerMSB.TryDeserializeInto(truncated, dst, out _).ShouldBe(OperationStatus.NeedMoreData);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            var status = BitSerializerMSB.TryDeserializeInto(truncated, dst, out int consumed);
            if (status != OperationStatus.NeedMoreData || consumed != 0)
                throw new InvalidOperationException($"Unexpected status={status}, consumed={consumed}");
        }
        (GC.GetAllocatedBytesForCurrentThread() - before).ShouldBe(0);
    }

    [Fact]
    public void Crc32_SlicingBy8_MatchesBitByBitReference()
    {
        var rng = new Random(12345);
        foreach (int len in new[] { 0, 1, 2, 7, 8, 9, 15, 16, 17, 63, 64, 255, 256, 1024 })
        {
            var data = new byte[len];
            rng.NextBytes(data);

            // Bit-by-bit IEEE CRC-32 reference
            uint refCrc = 0xFFFFFFFFu;
            foreach (byte b in data)
            {
                refCrc ^= b;
                for (int bit = 0; bit < 8; bit++)
                    refCrc = (refCrc & 1) != 0 ? (refCrc >> 1) ^ 0xEDB88320u : (refCrc >> 1);
            }
            ulong expected = refCrc ^ 0xFFFFFFFFu;

            Crc32.Compute(data, 0).ShouldBe(expected);

            var inst = new Crc32();
            inst.Reset(0);
            int split = len / 3;
            inst.Update(data.AsSpan(0, split));
            inst.Update(data.AsSpan(split));
            inst.Result.ShouldBe(expected);
        }
    }

    [Fact]
    public void BitStringHelper_Utf8Truncation_MatchesScalarBoundaries()
    {
        Span<byte> buf = stackalloc byte[16];

        // "北京" = 6 UTF-8 bytes; maxBytes=4 should keep only "北" (3 bytes)
        BitStringHelper.GetByteCount("北京", BitStringEncoding.UTF8, 4).ShouldBe(3);
        int written = BitStringHelper.Encode("北京", BitStringEncoding.UTF8, buf, 4);
        written.ShouldBe(3);
        BitStringHelper.Decode(buf[..written], BitStringEncoding.UTF8).ShouldBe("北");

        // Surrogate pair emoji "A😀B" = 1 + 4 + 1 = 6 bytes; maxBytes=4 should keep only "A" (1 byte)
        BitStringHelper.GetByteCount("A😀B", BitStringEncoding.UTF8, 4).ShouldBe(1);
        written = BitStringHelper.Encode("A😀B", BitStringEncoding.UTF8, buf, 4);
        written.ShouldBe(1);
        BitStringHelper.Decode(buf[..written], BitStringEncoding.UTF8).ShouldBe("A");

        // maxBytes=5 should keep "A😀" (5 bytes)
        BitStringHelper.GetByteCount("A😀B", BitStringEncoding.UTF8, 5).ShouldBe(5);
        written = BitStringHelper.Encode("A😀B", BitStringEncoding.UTF8, buf, 5);
        written.ShouldBe(5);
        BitStringHelper.Decode(buf[..written], BitStringEncoding.UTF8).ShouldBe("A😀");
    }

    [Fact]
    public void DirtyBuffer_OversizedNestedSlotAndDynamicSubByte_AreZeroCleared()
    {
        var outer = new OversizedNestedSlotOuter { Inner = new SmallInnerData { Value = 0xAB } };
        byte[] dirty = { 0xFF, 0xFF, 0xFF, 0xFF };
        BitSerializerMSB.TrySerialize(outer, dirty, out int written).ShouldBe(OperationStatus.Done);
        written.ShouldBe(4);
        dirty.ShouldBe(new byte[] { 0xAB, 0x00, 0x00, 0x00 });

        var dyn = new DynamicNestedThenSubByteOuter
        {
            Inner = new DynamicInnerData { Name = "X" },
            Hi = 0x0A,
            Lo = 0x05
        };
        byte[] dirtyDyn = { 0xFF, 0xFF, 0xFF };
        BitSerializerMSB.TrySerialize(dyn, dirtyDyn, out int dynWritten).ShouldBe(OperationStatus.Done);
        dynWritten.ShouldBe(3);
        dirtyDyn.ShouldBe(new byte[] { (byte)'X', 0x00, 0xA5 });
    }

    [Fact]
    public void StructWithExplicitInterfaceHook_CompilesAndInvokesHook()
    {
        ExplicitHookStruct.BeforeCount = 0;
        var s = new ExplicitHookStruct { Value = 0x42 };
        byte[] buf = new byte[1];
        BitSerializerMSB.TrySerialize(s, buf, out int written).ShouldBe(OperationStatus.Done);
        written.ShouldBe(1);
        buf[0].ShouldBe((byte)0x42);
        ExplicitHookStruct.BeforeCount.ShouldBe(1);
    }
}
