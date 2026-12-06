using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BitSerializer;
using BitSerializer.CrcAlgorithms;
using Shouldly;

namespace BitSerializerTests;

public partial class BitSerializerFeatureMatrixAndLsbTests
{
    #region 1. Unmarked Abstract & Generic Base Classes

    [BitSerialize]
    public partial class GenericPayloadBase
    {
    }

    [BitSerialize]
    public partial class GenericPayloadStatic : GenericPayloadBase
    {
        [BitField(16)] public ushort Code { get; set; }
        [BitField(8)] public byte Level { get; set; }
    }

    [BitSerialize]
    public partial class GenericPayloadDynamic : GenericPayloadBase
    {
        [BitField(8)] public byte Count { get; set; }
        [BitField, BitFieldRelated(nameof(Count))]
        public List<byte> Bytes { get; set; } = new();
    }

    [BitSerialize]
    public partial struct GenericStructPayload
    {
        [BitField(16)] public ushort X { get; set; }
        [BitField(16)] public ushort Y { get; set; }
    }

    // Unmarked abstract intermediate base between [BitSerialize] root and [BitSerialize] leaf
    [BitSerialize]
    public partial class RootHeader
    {
        [BitField(8)] public byte Magic { get; set; }
    }

    public abstract class UnmarkedIntermediateBase : RootHeader
    {
        [BitField(16)] public ushort Sequence { get; set; }
    }

    public abstract class UnmarkedGenericEnvelopeBase<TPayload> : RootHeader where TPayload : IBitSerializable, new()
    {
        [BitField(8)] public byte Version { get; set; }
        [BitField] public TPayload Payload { get; set; } = new();
        [BitField(16)] public ushort Trailer { get; set; }
    }

    [BitSerialize]
    public partial class ConcreteFromUnmarkedIntermediate : UnmarkedIntermediateBase
    {
        [BitField(8)] public byte Tail { get; set; }
    }

    [BitSerialize]
    public partial class ConcreteStaticGenericPacket : UnmarkedGenericEnvelopeBase<GenericPayloadStatic>
    {
        [BitField(8)] public byte Check { get; set; }
    }

    [BitSerialize]
    public partial class ConcreteDynamicGenericPacket : UnmarkedGenericEnvelopeBase<GenericPayloadDynamic>
    {
        [BitField(8)] public byte Check { get; set; }
    }

    [BitSerialize]
    public partial class ConcreteStructGenericPacket : UnmarkedGenericEnvelopeBase<GenericStructPayload>
    {
        [BitField(8)] public byte Check { get; set; }
    }

    [Fact]
    public void UnmarkedGenericBase_StaticDynamicAndStructPayloads_RoundTrip_MSB_And_LSB()
    {
        // Static class payload
        var staticEnv = new ConcreteStaticGenericPacket
        {
            Magic = 0x7E,
            Version = 0x01,
            Payload = new GenericPayloadStatic { Code = 0x1234, Level = 0x56 },
            Trailer = 0xABCD,
            Check = 0xEE,
        };
        staticEnv.GetTotalBitLength().ShouldBe(64);

        var msbStatic = BitSerializerMSB.Serialize(staticEnv);
        msbStatic.ShouldBe(new byte[] { 0x7E, 0x01, 0x12, 0x34, 0x56, 0xAB, 0xCD, 0xEE });
        var rtMsbStatic = BitSerializerMSB.Deserialize<ConcreteStaticGenericPacket>(msbStatic);
        rtMsbStatic.Magic.ShouldBe((byte)0x7E);
        rtMsbStatic.Version.ShouldBe((byte)0x01);
        rtMsbStatic.Payload.Code.ShouldBe((ushort)0x1234);
        rtMsbStatic.Payload.Level.ShouldBe((byte)0x56);
        rtMsbStatic.Trailer.ShouldBe((ushort)0xABCD);
        rtMsbStatic.Check.ShouldBe((byte)0xEE);

        var lsbStatic = BitSerializerLSB.Serialize(staticEnv);
        lsbStatic.ShouldBe(new byte[] { 0x7E, 0x01, 0x34, 0x12, 0x56, 0xCD, 0xAB, 0xEE });
        var rtLsbStatic = BitSerializerLSB.Deserialize<ConcreteStaticGenericPacket>(lsbStatic);
        rtLsbStatic.Payload.Code.ShouldBe((ushort)0x1234);
        rtLsbStatic.Trailer.ShouldBe((ushort)0xABCD);
        rtLsbStatic.Check.ShouldBe((byte)0xEE);

        // Dynamic class payload
        var dynEnv = new ConcreteDynamicGenericPacket
        {
            Magic = 0x7E,
            Version = 0x02,
            Payload = new GenericPayloadDynamic { Bytes = new List<byte> { 0x10, 0x20, 0x30 } },
            Trailer = 0xBEEF,
            Check = 0xAA,
        };
        dynEnv.GetTotalBitLength().ShouldBe(8 + 8 + 8 + 24 + 16 + 8);

        var msbDyn = BitSerializerMSB.Serialize(dynEnv);
        var rtMsbDyn = BitSerializerMSB.Deserialize<ConcreteDynamicGenericPacket>(msbDyn);
        rtMsbDyn.Payload.Count.ShouldBe((byte)3);
        rtMsbDyn.Payload.Bytes.ShouldBe(new byte[] { 0x10, 0x20, 0x30 });
        rtMsbDyn.Trailer.ShouldBe((ushort)0xBEEF);
        rtMsbDyn.Check.ShouldBe((byte)0xAA);

        var lsbDyn = BitSerializerLSB.Serialize(dynEnv);
        var rtLsbDyn = BitSerializerLSB.Deserialize<ConcreteDynamicGenericPacket>(lsbDyn);
        rtLsbDyn.Payload.Bytes.ShouldBe(new byte[] { 0x10, 0x20, 0x30 });
        rtLsbDyn.Trailer.ShouldBe((ushort)0xBEEF);
        rtLsbDyn.Check.ShouldBe((byte)0xAA);
    }

    [BitSerialize]
    public partial class UnalignedNestedStructOuter
    {
        [BitField(4)] public byte PrefixNibble { get; set; }
        [BitField] public GenericStructPayload Payload { get; set; }
        [BitField(4)] public byte SuffixNibble { get; set; }
    }

    [BitSerialize]
    public partial class OpenGenericEnvelope<TPayload> where TPayload : IBitSerializable, new()
    {
        [BitField(8)] public byte Version { get; set; }
        [BitField] public TPayload Payload { get; set; } = new();
        [BitField(16)] public ushort Trailer { get; set; }
    }

    [BitSerialize]
    public partial class OpenGenericByteLengthEnvelope<TPayload> where TPayload : IBitSerializable, new()
    {
        [BitField(8)] public byte PayloadBytes { get; set; }
        [BitField, BitFieldRelated(nameof(PayloadBytes), RelationKind = BitRelationKind.ByteLength)]
        public TPayload Payload { get; set; } = new();
        [BitField(8)] public byte Tail { get; set; }
    }

    [Fact]
    public void UnmarkedGenericBase_NestedGeneratedStructProperty_RoundTrip_MSB_And_LSB()
    {
        var structEnv = new ConcreteStructGenericPacket
        {
            Magic = 0x7E,
            Version = 0x03,
            Payload = new GenericStructPayload { X = 0x1122, Y = 0x3344 },
            Trailer = 0x5566,
            Check = 0x77,
        };
        var msbStruct = BitSerializerMSB.Serialize(structEnv);
        var rtMsbStruct = BitSerializerMSB.Deserialize<ConcreteStructGenericPacket>(msbStruct);
        rtMsbStruct.Payload.X.ShouldBe((ushort)0x1122);
        rtMsbStruct.Payload.Y.ShouldBe((ushort)0x3344);
        rtMsbStruct.Trailer.ShouldBe((ushort)0x5566);
        rtMsbStruct.Check.ShouldBe((byte)0x77);

        var lsbStruct = BitSerializerLSB.Serialize(structEnv);
        var rtLsbStruct = BitSerializerLSB.Deserialize<ConcreteStructGenericPacket>(lsbStruct);
        rtLsbStruct.Payload.X.ShouldBe((ushort)0x1122);
        rtLsbStruct.Payload.Y.ShouldBe((ushort)0x3344);
        rtLsbStruct.Trailer.ShouldBe((ushort)0x5566);
        rtLsbStruct.Check.ShouldBe((byte)0x77);

        // TryDeserializeInto reuse path & zero-allocation check (no struct boxing)
        var reuseTarget = new ConcreteStructGenericPacket();
        byte[] buf = new byte[16];
        BitSerializerMSB.TrySerialize(structEnv, buf, out int written).ShouldBe(OperationStatus.Done);
        written.ShouldBe(msbStruct.Length);
        BitSerializerMSB.TryDeserializeInto(buf.AsSpan(0, written), reuseTarget, out int consumed).ShouldBe(OperationStatus.Done);
        consumed.ShouldBe(written);
        reuseTarget.Payload.X.ShouldBe((ushort)0x1122);
        reuseTarget.Payload.Y.ShouldBe((ushort)0x3344);

        OperationStatus serSt = default, desSt = default;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            serSt = BitSerializerMSB.TrySerialize(structEnv, buf, out _);
            desSt = BitSerializerMSB.TryDeserializeInto(buf.AsSpan(0, written), reuseTarget, out _);
        }
        long after = GC.GetAllocatedBytesForCurrentThread();
        serSt.ShouldBe(OperationStatus.Done);
        desSt.ShouldBe(OperationStatus.Done);
        (after - before).ShouldBe(0L);

        // Non-byte-aligned nested [BitSerialize] struct property (bit-offset slow path)
        var unaligned = new UnalignedNestedStructOuter
        {
            PrefixNibble = 0xA,
            Payload = new GenericStructPayload { X = 0x1234, Y = 0xABCD },
            SuffixNibble = 0x5,
        };
        foreach (bool isMsb in new[] { true, false })
        {
            byte[] wire = isMsb ? BitSerializerMSB.Serialize(unaligned) : BitSerializerLSB.Serialize(unaligned);
            wire.Length.ShouldBe(5);
            var rt = isMsb
                ? BitSerializerMSB.Deserialize<UnalignedNestedStructOuter>(wire)
                : BitSerializerLSB.Deserialize<UnalignedNestedStructOuter>(wire);
            rt.PrefixNibble.ShouldBe((byte)0xA);
            rt.Payload.X.ShouldBe((ushort)0x1234);
            rt.Payload.Y.ShouldBe((ushort)0xABCD);
            rt.SuffixNibble.ShouldBe((byte)0x5);

            var rtInto = new UnalignedNestedStructOuter();
            var st = isMsb
                ? BitSerializerMSB.TryDeserializeInto(wire, rtInto, out int c)
                : BitSerializerLSB.TryDeserializeInto(wire, rtInto, out c);
            st.ShouldBe(OperationStatus.Done);
            c.ShouldBe(5);
            rtInto.Payload.X.ShouldBe((ushort)0x1234);
            rtInto.Payload.Y.ShouldBe((ushort)0xABCD);
        }
    }

    [Fact]
    public void OpenGenericBitSerializeType_StaticDynamicAndStructPayloads_MSB_And_LSB()
    {
        // 1. Static class payload
        var staticEnv = new OpenGenericEnvelope<GenericPayloadStatic>
        {
            Version = 0x01,
            Payload = new GenericPayloadStatic { Code = 0x1234, Level = 0x56 },
            Trailer = 0xABCD,
        };
        staticEnv.GetTotalBitLength().ShouldBe(48);

        foreach (bool isMsb in new[] { true, false })
        {
            byte[] wire = isMsb ? BitSerializerMSB.Serialize(staticEnv) : BitSerializerLSB.Serialize(staticEnv);
            wire.Length.ShouldBe(6);
            var rt = isMsb
                ? BitSerializerMSB.Deserialize<OpenGenericEnvelope<GenericPayloadStatic>>(wire)
                : BitSerializerLSB.Deserialize<OpenGenericEnvelope<GenericPayloadStatic>>(wire);
            rt.Version.ShouldBe((byte)0x01);
            rt.Payload.Code.ShouldBe((ushort)0x1234);
            rt.Payload.Level.ShouldBe((byte)0x56);
            rt.Trailer.ShouldBe((ushort)0xABCD);

            var reuse = new OpenGenericEnvelope<GenericPayloadStatic> { Payload = new GenericPayloadStatic() };
            var st = isMsb
                ? BitSerializerMSB.TryDeserializeInto(wire, reuse, out int consumed)
                : BitSerializerLSB.TryDeserializeInto(wire, reuse, out consumed);
            st.ShouldBe(OperationStatus.Done);
            consumed.ShouldBe(6);
            reuse.Payload.Code.ShouldBe((ushort)0x1234);
        }

        // 2. Dynamic class payload
        var dynEnv = new OpenGenericEnvelope<GenericPayloadDynamic>
        {
            Version = 0x02,
            Payload = new GenericPayloadDynamic { Bytes = new List<byte> { 0x11, 0x22, 0x33 } },
            Trailer = 0xBEEF,
        };
        byte[] dynWire = BitSerializerMSB.Serialize(dynEnv);
        var dynRt = BitSerializerMSB.Deserialize<OpenGenericEnvelope<GenericPayloadDynamic>>(dynWire);
        dynRt.Payload.Count.ShouldBe((byte)3);
        dynRt.Payload.Bytes.ShouldBe(new byte[] { 0x11, 0x22, 0x33 });
        dynRt.Trailer.ShouldBe((ushort)0xBEEF);

        // 3. Struct payload (verifies type-parameter struct write-back without losing mutations)
        var structEnv = new OpenGenericEnvelope<GenericStructPayload>
        {
            Version = 0x03,
            Payload = new GenericStructPayload { X = 0x1357, Y = 0x2468 },
            Trailer = 0x9988,
        };
        foreach (bool isMsb in new[] { true, false })
        {
            byte[] wire = isMsb ? BitSerializerMSB.Serialize(structEnv) : BitSerializerLSB.Serialize(structEnv);
            wire.Length.ShouldBe(7);
            var rt = isMsb
                ? BitSerializerMSB.Deserialize<OpenGenericEnvelope<GenericStructPayload>>(wire)
                : BitSerializerLSB.Deserialize<OpenGenericEnvelope<GenericStructPayload>>(wire);
            rt.Version.ShouldBe((byte)0x03);
            rt.Payload.X.ShouldBe((ushort)0x1357);
            rt.Payload.Y.ShouldBe((ushort)0x2468);
            rt.Trailer.ShouldBe((ushort)0x9988);

            var reuse = new OpenGenericEnvelope<GenericStructPayload>();
            var st = isMsb
                ? BitSerializerMSB.TryDeserializeInto(wire, reuse, out int consumed)
                : BitSerializerLSB.TryDeserializeInto(wire, reuse, out consumed);
            st.ShouldBe(OperationStatus.Done);
            consumed.ShouldBe(7);
            reuse.Payload.X.ShouldBe((ushort)0x1357);
            reuse.Payload.Y.ShouldBe((ushort)0x2468);
        }

        // 4. Open generic with ByteLength carrier + struct payload
        var blStruct = new OpenGenericByteLengthEnvelope<GenericStructPayload>
        {
            Payload = new GenericStructPayload { X = 0xCAFE, Y = 0xBABE },
            Tail = 0x42,
        };
        byte[] blWire = BitSerializerMSB.Serialize(blStruct);
        blStruct.PayloadBytes.ShouldBe((byte)4);
        var blRt = BitSerializerMSB.Deserialize<OpenGenericByteLengthEnvelope<GenericStructPayload>>(blWire);
        blRt.PayloadBytes.ShouldBe((byte)4);
        blRt.Payload.X.ShouldBe((ushort)0xCAFE);
        blRt.Payload.Y.ShouldBe((ushort)0xBABE);
        blRt.Tail.ShouldBe((byte)0x42);
    }

    [Fact]
    public void UnmarkedIntermediateBase_RoundTrip_MSB_And_LSB()
    {
        var intermediate = new ConcreteFromUnmarkedIntermediate
        {
            Magic = 0x7E,
            Sequence = 0x1234,
            Tail = 0x99,
        };
        intermediate.GetTotalBitLength().ShouldBe(32);

        var msbBytes = BitSerializerMSB.Serialize(intermediate);
        msbBytes.ShouldBe(new byte[] { 0x7E, 0x12, 0x34, 0x99 });
        var msbRt = BitSerializerMSB.Deserialize<ConcreteFromUnmarkedIntermediate>(msbBytes);
        msbRt.Magic.ShouldBe((byte)0x7E);
        msbRt.Sequence.ShouldBe((ushort)0x1234);
        msbRt.Tail.ShouldBe((byte)0x99);

        var lsbBytes = BitSerializerLSB.Serialize(intermediate);
        lsbBytes.ShouldBe(new byte[] { 0x7E, 0x34, 0x12, 0x99 });
        var lsbRt = BitSerializerLSB.Deserialize<ConcreteFromUnmarkedIntermediate>(lsbBytes);
        lsbRt.Sequence.ShouldBe((ushort)0x1234);
    }

    #endregion

    #region 2. CRC Gaps (Custom Instance Algorithm, Non-Zero InitialValue, Multi-CRC, Validate=false, LSB)

    /// <summary>
    /// Intentionally implements only IBitCrcAlgorithm (NOT IBitCrcAlgorithm&lt;TSelf&gt;)
    /// so the generator emits the instance-based Reset/Update/Result path.
    /// </summary>
    public sealed class XorSum8Crc : IBitCrcAlgorithm
    {
        private byte _acc;
        public int BitWidth => 8;
        public ulong Result => _acc;
        public void Reset(ulong initialValue) => _acc = (byte)initialValue;
        public void Update(ReadOnlySpan<byte> data)
        {
            for (int i = 0; i < data.Length; i++)
                _acc ^= data[i];
        }
    }

    [BitSerialize]
    public partial class CustomInstanceCrcPacket
    {
        [BitField(8), BitCrcInclude(nameof(Checksum))] public byte A { get; set; }
        [BitField(16), BitCrcInclude(nameof(Checksum))] public ushort B { get; set; }
        [BitField(8), BitCrc(typeof(XorSum8Crc), InitialValue = 0x55, ValidateOnDeserialize = true)]
        public byte Checksum { get; set; }
    }

    [BitSerialize]
    public partial class NonZeroInitCcittPacket
    {
        [BitField, BitFieldCount(9), BitCrcInclude(nameof(Crc))]
        public byte[] Payload { get; set; } = new byte[9];

        [BitField(16), BitCrc(typeof(CrcCcitt), InitialValue = 0xFFFF, ValidateOnDeserialize = true)]
        public ushort Crc { get; set; }
    }

    [BitSerialize]
    public partial class DualCrcPacket
    {
        [BitField(8), BitCrcInclude(nameof(HeaderCrc))] public byte FrameType { get; set; }
        [BitField(8), BitCrcInclude(nameof(HeaderCrc))] public byte Seq { get; set; }
        [BitField(16), BitCrc(typeof(Crc16Arc), ValidateOnDeserialize = true)] public ushort HeaderCrc { get; set; }

        [BitField(16), BitCrcInclude(nameof(BodyCrc))] public ushort Value1 { get; set; }
        [BitField(16), BitCrcInclude(nameof(BodyCrc))] public ushort Value2 { get; set; }
        [BitField(32), BitCrc(typeof(Crc32), ValidateOnDeserialize = true)] public uint BodyCrc { get; set; }
    }

    [BitSerialize]
    public partial class NonValidatingCrcPacket
    {
        [BitField(8), BitCrcInclude(nameof(Crc))] public byte Data { get; set; }
        [BitField(16), BitCrc(typeof(CrcCcitt), ValidateOnDeserialize = false)] public ushort Crc { get; set; }
    }

    [BitSerialize]
    public partial class WholeBufferLsbPacket
    {
        [BitField(8)] public byte Count { get; set; }
        [BitField, BitFieldRelated(nameof(Count))] public List<ushort> Values { get; set; } = new();
        [BitField(16), BitCrc(typeof(Crc16Arc), WholeBuffer = true, SkipTailBytes = 2, ValidateOnDeserialize = true)]
        public ushort Crc { get; set; }
    }

    [Fact]
    public void CustomInstanceCrcAlgorithm_RoundTripAndCorruption_MSB_And_LSB()
    {
        var pkt = new CustomInstanceCrcPacket { A = 0x12, B = 0x3456 };

        // MSB: bytes [0x12, 0x34, 0x56], xor with init 0x55 -> 0x55 ^ 0x12 ^ 0x34 ^ 0x56 = 0x25
        byte[] msb = BitSerializerMSB.Serialize(pkt);
        byte expectedMsb = (byte)(0x55 ^ 0x12 ^ 0x34 ^ 0x56);
        pkt.Checksum.ShouldBe(expectedMsb);
        msb[3].ShouldBe(expectedMsb);
        BitSerializerMSB.Deserialize<CustomInstanceCrcPacket>(msb).Checksum.ShouldBe(expectedMsb);

        msb[1] ^= 0x01;
        Should.Throw<InvalidDataException>(() => BitSerializerMSB.Deserialize<CustomInstanceCrcPacket>(msb));

        // LSB: bytes [0x12, 0x56, 0x34], xor is commutative so same value, still verifies LSB path
        byte[] lsb = BitSerializerLSB.Serialize(pkt);
        lsb.ShouldBe(new byte[] { 0x12, 0x56, 0x34, expectedMsb });
        BitSerializerLSB.Deserialize<CustomInstanceCrcPacket>(lsb).B.ShouldBe((ushort)0x3456);

        lsb[3] ^= 0xFF;
        Should.Throw<InvalidDataException>(() => BitSerializerLSB.Deserialize<CustomInstanceCrcPacket>(lsb));
    }

    [Fact]
    public void CrcCcitt_NonZeroInitialValue_MatchesStandardVector_MSB_And_LSB()
    {
        var pkt = new NonZeroInitCcittPacket { Payload = Encoding.ASCII.GetBytes("123456789") };

        byte[] msb = BitSerializerMSB.Serialize(pkt);
        pkt.Crc.ShouldBe((ushort)0x29B1);
        msb[9].ShouldBe((byte)0x29);
        msb[10].ShouldBe((byte)0xB1);
        BitSerializerMSB.Deserialize<NonZeroInitCcittPacket>(msb).Crc.ShouldBe((ushort)0x29B1);

        byte[] lsb = BitSerializerLSB.Serialize(pkt);
        pkt.Crc.ShouldBe((ushort)0x29B1);
        lsb[9].ShouldBe((byte)0xB1);
        lsb[10].ShouldBe((byte)0x29);
        BitSerializerLSB.Deserialize<NonZeroInitCcittPacket>(lsb).Crc.ShouldBe((ushort)0x29B1);
    }

    [Fact]
    public void MultipleCrcFieldsOnSingleType_BothValidated_MSB_And_LSB()
    {
        var pkt = new DualCrcPacket { FrameType = 0x05, Seq = 0x0A, Value1 = 0x1234, Value2 = 0x5678 };

        foreach (bool isMsb in new[] { true, false })
        {
            byte[] wire = isMsb ? BitSerializerMSB.Serialize(pkt) : BitSerializerLSB.Serialize(pkt);
            wire.Length.ShouldBe(12);

            var rt = isMsb
                ? BitSerializerMSB.Deserialize<DualCrcPacket>(wire)
                : BitSerializerLSB.Deserialize<DualCrcPacket>(wire);
            rt.HeaderCrc.ShouldBe(pkt.HeaderCrc);
            rt.BodyCrc.ShouldBe(pkt.BodyCrc);

            // Corrupt header -> fails HeaderCrc validation
            byte[] badHeader = (byte[])wire.Clone();
            badHeader[0] ^= 0x01;
            Should.Throw<InvalidDataException>(() =>
                _ = isMsb ? BitSerializerMSB.Deserialize<DualCrcPacket>(badHeader) : BitSerializerLSB.Deserialize<DualCrcPacket>(badHeader));

            // Corrupt body -> fails BodyCrc validation
            byte[] badBody = (byte[])wire.Clone();
            badBody[5] ^= 0x01;
            Should.Throw<InvalidDataException>(() =>
                _ = isMsb ? BitSerializerMSB.Deserialize<DualCrcPacket>(badBody) : BitSerializerLSB.Deserialize<DualCrcPacket>(badBody));
        }
    }

    [Fact]
    public void Crc_ValidateOnDeserializeFalse_AcceptsCorruptedCrc()
    {
        var pkt = new NonValidatingCrcPacket { Data = 0x42 };
        byte[] wire = BitSerializerMSB.Serialize(pkt);
        wire[1] ^= 0xFF;

        var rt = BitSerializerMSB.Deserialize<NonValidatingCrcPacket>(wire);
        rt.Data.ShouldBe((byte)0x42);
        rt.Crc.ShouldNotBe(pkt.Crc);
    }

    [Fact]
    public void WholeBufferCrc_LSB_DynamicList_RoundTripAndCorruption()
    {
        var pkt = new WholeBufferLsbPacket { Values = new List<ushort> { 0x1234, 0x5678, 0x9ABC } };
        byte[] lsb = BitSerializerLSB.Serialize(pkt);
        ushort expected = (ushort)Crc16Arc.Compute(lsb.AsSpan(0, lsb.Length - 2), 0);
        pkt.Crc.ShouldBe(expected);

        var rt = BitSerializerLSB.Deserialize<WholeBufferLsbPacket>(lsb);
        rt.Values.ShouldBe(new ushort[] { 0x1234, 0x5678, 0x9ABC });
        rt.Crc.ShouldBe(expected);

        lsb[2] ^= 0x01;
        Should.Throw<InvalidDataException>(() => BitSerializerLSB.Deserialize<WholeBufferLsbPacket>(lsb));
    }

    #endregion

    #region 3. LSB Symmetry & Feature Edge Cases (ByteLength, PadIfShort, ConsumeRemaining, FieldValue, LengthFieldString, MultiRelated, Endian64, Records)

    [BitSerialize]
    public partial class ByteLengthItem
    {
        [BitField(16)] public ushort Key { get; set; }
        [BitField(8)] public byte Val { get; set; }
    }

    [BitSerialize]
    public partial class ByteLengthContainer
    {
        [BitField(16)] public ushort TotalBytes { get; set; }
        [BitField, BitFieldRelated(nameof(TotalBytes), RelationKind = BitRelationKind.ByteLength)]
        public List<ByteLengthItem> Items { get; set; } = new();
    }

    [BitSerialize]
    public partial class PadIfShortVariants
    {
        [BitField(8)] public byte Head { get; set; }
        [BitField, BitFieldCount(4, PadIfShort = true)]
        public ushort[] Words { get; set; } = Array.Empty<ushort>();
        [BitField, BitFieldCount(3, PadIfShort = true)]
        public List<byte> Bytes { get; set; } = new();
    }

    [BitSerialize]
    public partial class ConsumeRemainingUShortPacket
    {
        [BitField(8)] public byte Tag { get; set; }
        [BitField, BitFieldConsumeRemaining]
        public ushort[] Samples { get; set; } = Array.Empty<ushort>();
    }

    [BitSerialize]
    public partial class FieldValueEdgePacket
    {
        [BitField(4), BitFieldValue(0xA)] public byte NibbleMagic { get; set; }
        [BitField(4)] public byte Flags { get; set; }
        [BitField(8), BitFieldValue(-5)] public sbyte SignedConst { get; set; }
        [BitField(16), BitFieldValue(0xBEEF, Verify = false)] public ushort UnverifiedMarker { get; set; }
    }

    [BitSerialize]
    public partial class LengthFieldStringEdgePacket
    {
        [BitField(16)] public ushort Len { get; set; }
        [BitLengthFieldString(nameof(Len), Encoding = BitStringEncoding.UTF8, MaxBytes = 6)]
        public string Text { get; set; } = "";
        [BitField(8)] public byte Tail { get; set; }
    }

    [BitSerialize]
    public partial class MisalignedLengthFieldStringOuter
    {
        [BitField(3)] public byte Prefix { get; set; }
        [BitField] public LengthFieldStringEdgePacket Inner { get; set; } = new();
    }

    [BitSerialize]
    public partial class SignedAnd64BitEndianPacket
    {
        [BitField(16, Endian = BitEndian.Little)] public short Signed16 { get; set; }
        [BitField(32, Endian = BitEndian.Little)] public int Signed32 { get; set; }
        [BitField(64, Endian = BitEndian.Little)] public long Signed64 { get; set; }
        [BitField(64, Endian = BitEndian.Big)] public ulong Unsigned64Big { get; set; }
    }

    [BitSerialize]
    public partial class TerminatedStringEdgePacket
    {
        [BitField(8)] public byte Tag { get; set; }
        [BitTerminatedString(Encoding = BitStringEncoding.UTF8)]
        public string Message { get; set; } = "";
        [BitField(8)] public byte End { get; set; }
    }

    [BitSerialize]
    public partial class MultiPolyBase
    {
    }

    [BitSerialize]
    public partial class MultiPolySubA : MultiPolyBase
    {
        [BitField(16)] public ushort Fixed { get; set; }
    }

    [BitSerialize]
    public partial class MultiPolySubDyn : MultiPolyBase
    {
        [BitField(8)] public byte Count { get; set; }
        [BitField, BitFieldRelated(nameof(Count))] public byte[] Data { get; set; } = Array.Empty<byte>();
    }

    [BitSerialize]
    public partial class MultiPolyUnmapped : MultiPolyBase
    {
        [BitField(8)] public byte Extra { get; set; }
    }

    public sealed class PlusTwoBudgetConverter : IBitFieldValueConverter
    {
        public static object OnSerializeConvert(object value) => (ushort)(Convert.ToUInt16(value) + 2);
        public static object OnDeserializeConvert(object value) => Convert.ToInt32(value) - 2;
    }

    [BitSerialize]
    public partial class MultiRelatedFullFrame
    {
        [BitField(8)] public byte Kind { get; set; }
        [BitField(16)] public ushort WireLength { get; set; }
        [BitField]
        [BitFieldRelated(nameof(Kind))]
        [BitFieldRelated(nameof(WireLength), ValueConverterType = typeof(PlusTwoBudgetConverter), RelationKind = BitRelationKind.ByteLength)]
        [BitPoly(1, typeof(MultiPolySubA))]
        [BitPoly(2, typeof(MultiPolySubDyn))]
        public MultiPolyBase Body { get; set; } = new MultiPolySubA();
    }

    [BitSerialize]
    public partial record class LsbRecordClass
    {
        [BitField(16)] public ushort A { get; set; }
        [BitField(8)] public byte B { get; set; }
    }

    [BitSerialize]
    public partial record struct LsbRecordStruct
    {
        [BitField(16)] public ushort A { get; set; }
        [BitField(8)] public byte B { get; set; }
    }

    [BitSerialize]
    public partial class NestedReuseTarget
    {
        [BitField(8)] public byte Header { get; set; }
        [BitField] public GenericPayloadStatic Inner { get; set; } = new();
    }

    [BitSerialize]
    public partial struct GeneratedValidatedStruct
    {
        [BitField(8), BitFieldValue(0x5A)] public byte Magic { get; set; }
        [BitField(16)] public ushort Value { get; set; }
    }

    [Fact]
    public void ByteLength_LSB_RoundTripAndBudgetChecks()
    {
        var c = new ByteLengthContainer
        {
            Items = new List<ByteLengthItem>
            {
                new() { Key = 0x1122, Val = 0x33 },
                new() { Key = 0x4455, Val = 0x66 },
            }
        };

        byte[] lsb = BitSerializerLSB.Serialize(c);
        c.TotalBytes.ShouldBe((ushort)6);
        lsb[0].ShouldBe((byte)0x06);
        lsb[1].ShouldBe((byte)0x00);

        var rt = BitSerializerLSB.Deserialize<ByteLengthContainer>(lsb);
        rt.Items.Count.ShouldBe(2);
        rt.Items[0].Key.ShouldBe((ushort)0x1122);
        rt.Items[1].Key.ShouldBe((ushort)0x4455);
        rt.Items[1].Val.ShouldBe((byte)0x66);
    }

    [Fact]
    public void PadIfShort_OverlongSource_NonByteElements_ListAndLsb()
    {
        // Source arrays/lists LONGER than BitFieldCount must truncate to Count on serialize
        var src = new PadIfShortVariants
        {
            Head = 0x77,
            Words = new ushort[] { 0x1111, 0x2222, 0x3333, 0x4444, 0x5555, 0x6666 },
            Bytes = new List<byte> { 0xA1, 0xA2, 0xA3, 0xA4 },
        };

        foreach (bool isMsb in new[] { true, false })
        {
            byte[] wire = isMsb ? BitSerializerMSB.Serialize(src) : BitSerializerLSB.Serialize(src);
            wire.Length.ShouldBe(1 + 8 + 3);

            var rt = isMsb
                ? BitSerializerMSB.Deserialize<PadIfShortVariants>(wire)
                : BitSerializerLSB.Deserialize<PadIfShortVariants>(wire);
            rt.Head.ShouldBe((byte)0x77);
            rt.Words.ShouldBe(new ushort[] { 0x1111, 0x2222, 0x3333, 0x4444 });
            rt.Bytes.ShouldBe(new byte[] { 0xA1, 0xA2, 0xA3 });

            // Short stream: only Head + 2 words (5 bytes) -> remaining words & Bytes padded with 0
            byte[] shortWire = wire[..5];
            var shortRt = isMsb
                ? BitSerializerMSB.Deserialize<PadIfShortVariants>(shortWire)
                : BitSerializerLSB.Deserialize<PadIfShortVariants>(shortWire);
            shortRt.Head.ShouldBe((byte)0x77);
            shortRt.Words.ShouldBe(new ushort[] { 0x1111, 0x2222, 0, 0 });
            shortRt.Bytes.ShouldBe(new byte[] { 0, 0, 0 });
        }
    }

    [Fact]
    public void ConsumeRemaining_OddTrailingByteAndTryDeserializeInto_MSB_And_LSB()
    {
        // 1 byte Tag + 5 bytes trailing = 2 whole ushorts (4 bytes) + 1 trailing odd byte left unconsumed
        byte[] wire = { 0x42, 0x12, 0x34, 0x56, 0x78, 0xFF };

        var msb = BitSerializerMSB.Deserialize<ConsumeRemainingUShortPacket>(wire);
        msb.Tag.ShouldBe((byte)0x42);
        msb.Samples.ShouldBe(new ushort[] { 0x1234, 0x5678 });

        var lsb = BitSerializerLSB.Deserialize<ConsumeRemainingUShortPacket>(wire);
        lsb.Tag.ShouldBe((byte)0x42);
        lsb.Samples.ShouldBe(new ushort[] { 0x3412, 0x7856 });

        // TryDeserializeInto with preallocated array of exact/sufficient capacity
        var reuseTarget = new ConsumeRemainingUShortPacket { Samples = new ushort[2] };
        BitSerializerMSB.TryDeserializeInto(wire, reuseTarget, out int consumedMsb).ShouldBe(OperationStatus.Done);
        consumedMsb.ShouldBe(5); // 1 + 2*2 bytes
        reuseTarget.Samples.ShouldBe(new ushort[] { 0x1234, 0x5678 });

        var smallTarget = new ConsumeRemainingUShortPacket { Samples = new ushort[1] };
        BitSerializerMSB.TryDeserializeInto(wire, smallTarget, out _).ShouldBe(OperationStatus.DestinationTooSmall);
        BitSerializerLSB.TryDeserializeInto(wire, smallTarget, out _).ShouldBe(OperationStatus.DestinationTooSmall);
    }

    [Fact]
    public void FieldValue_NegativeSigned_SubByte_And_TryDeserializeIntoInvalidData_MSB_And_LSB()
    {
        var pkt = new FieldValueEdgePacket { Flags = 0x5, UnverifiedMarker = 0x1111 };

        foreach (bool isMsb in new[] { true, false })
        {
            byte[] wire = isMsb ? BitSerializerMSB.Serialize(pkt) : BitSerializerLSB.Serialize(pkt);
            pkt.NibbleMagic.ShouldBe((byte)0xA);
            pkt.SignedConst.ShouldBe((sbyte)-5);
            pkt.UnverifiedMarker.ShouldBe((ushort)0xBEEF);

            // Corrupt unverified marker -> still accepted
            byte[] modifiedMarker = (byte[])wire.Clone();
            modifiedMarker[2] ^= 0xFF;
            var ok = isMsb
                ? BitSerializerMSB.Deserialize<FieldValueEdgePacket>(modifiedMarker)
                : BitSerializerLSB.Deserialize<FieldValueEdgePacket>(modifiedMarker);
            ok.NibbleMagic.ShouldBe((byte)0xA);
            ok.SignedConst.ShouldBe((sbyte)-5);
            ok.UnverifiedMarker.ShouldNotBe((ushort)0xBEEF);

            // Corrupt non-first verified signed constant -> throws InvalidDataException and returns InvalidData
            byte[] badSigned = (byte[])wire.Clone();
            badSigned[1] = 0x01;
            Should.Throw<InvalidDataException>(() =>
                _ = isMsb ? BitSerializerMSB.Deserialize<FieldValueEdgePacket>(badSigned) : BitSerializerLSB.Deserialize<FieldValueEdgePacket>(badSigned));

            var target = new FieldValueEdgePacket();
            var status = isMsb
                ? BitSerializerMSB.TryDeserializeInto(badSigned, target, out _)
                : BitSerializerLSB.TryDeserializeInto(badSigned, target, out _);
            status.ShouldBe(OperationStatus.InvalidData);
        }
    }

    [Fact]
    public void LengthFieldString_EdgeCases_EmptyNullMaxBytesTruncatedAndLsb()
    {
        // Empty & null strings (MSB + LSB)
        foreach (string? text in new string?[] { "", null })
        {
            var src = new LengthFieldStringEdgePacket { Text = text!, Tail = 0xEE };
            byte[] msb = BitSerializerMSB.Serialize(src);
            msb.ShouldBe(new byte[] { 0x00, 0x00, 0xEE });
            BitSerializerMSB.Deserialize<LengthFieldStringEdgePacket>(msb).Text.ShouldBe("");

            byte[] lsb = BitSerializerLSB.Serialize(src);
            lsb.ShouldBe(new byte[] { 0x00, 0x00, 0xEE });
            BitSerializerLSB.Deserialize<LengthFieldStringEdgePacket>(lsb).Text.ShouldBe("");
        }

        // LSB normal UTF-8 round-trip
        var lsbSrc = new LengthFieldStringEdgePacket { Text = "北A", Tail = 0x99 };
        byte[] lsbWire = BitSerializerLSB.Serialize(lsbSrc);
        lsbWire[0].ShouldBe((byte)4); // 3 + 1 bytes, little-endian ushort
        lsbWire[1].ShouldBe((byte)0);
        var lsbRt = BitSerializerLSB.Deserialize<LengthFieldStringEdgePacket>(lsbWire);
        lsbRt.Text.ShouldBe("北A");
        lsbRt.Tail.ShouldBe((byte)0x99);

        // Wire length exceeds MaxBytes (6) -> InvalidData
        byte[] tooLong = { 0x00, 0x07, 0x41, 0x42, 0x43, 0x44, 0x45, 0x46, 0x47, 0xEE };
        Should.Throw<InvalidDataException>(() => BitSerializerMSB.Deserialize<LengthFieldStringEdgePacket>(tooLong));
        var target = new LengthFieldStringEdgePacket();
        BitSerializerMSB.TryDeserializeInto(tooLong, target, out _).ShouldBe(OperationStatus.InvalidData);

        // Truncated wire buffer (claims 4 bytes, only 2 present) -> NeedMoreData / InvalidDataException
        byte[] truncated = { 0x00, 0x04, 0x41, 0x42 };
        Should.Throw<InvalidDataException>(() => BitSerializerMSB.Deserialize<LengthFieldStringEdgePacket>(truncated));
        BitSerializerMSB.TryDeserializeInto(truncated, target, out _).ShouldBe(OperationStatus.NeedMoreData);

        // Nested at non-byte-aligned bitOffset throws at runtime
        var misaligned = new MisalignedLengthFieldStringOuter { Prefix = 1, Inner = new LengthFieldStringEdgePacket { Text = "hi", Tail = 1 } };
        Should.Throw<InvalidDataException>(() => BitSerializerMSB.Serialize(misaligned));
    }

    [Fact]
    public void PerFieldEndian_SignedAnd64Bit_MSB_And_LSB_Frames()
    {
        var src = new SignedAnd64BitEndianPacket
        {
            Signed16 = -12345,
            Signed32 = -0x1234_5678,
            Signed64 = -0x0123_4567_89AB_CDEF,
            Unsigned64Big = 0xFEDC_BA98_7654_3210UL,
        };

        byte[] msb = BitSerializerMSB.Serialize(src);
        byte[] lsb = BitSerializerLSB.Serialize(src);
        // Every field has explicit Endian, so MSB and LSB frames must produce identical wire bytes!
        msb.ShouldBe(lsb);

        var rtMsb = BitSerializerMSB.Deserialize<SignedAnd64BitEndianPacket>(msb);
        rtMsb.Signed16.ShouldBe(src.Signed16);
        rtMsb.Signed32.ShouldBe(src.Signed32);
        rtMsb.Signed64.ShouldBe(src.Signed64);
        rtMsb.Unsigned64Big.ShouldBe(src.Unsigned64Big);

        var rtLsb = BitSerializerLSB.Deserialize<SignedAnd64BitEndianPacket>(lsb);
        rtLsb.Signed16.ShouldBe(src.Signed16);
        rtLsb.Signed32.ShouldBe(src.Signed32);
        rtLsb.Signed64.ShouldBe(src.Signed64);
        rtLsb.Unsigned64Big.ShouldBe(src.Unsigned64Big);
    }

    [Fact]
    public void TerminatedString_MissingTerminatorAndEmbeddedNull_MSB_And_LSB()
    {
        // Embedded '\0' stops at first null and matches GetTotalBitLength()
        var embedded = new TerminatedStringEdgePacket { Tag = 0x11, Message = "abc\0ignored", End = 0x22 };
        embedded.GetTotalBitLength().ShouldBe((1 + 3 + 1 + 1) * 8);

        foreach (bool isMsb in new[] { true, false })
        {
            byte[] wire = isMsb ? BitSerializerMSB.Serialize(embedded) : BitSerializerLSB.Serialize(embedded);
            wire.ShouldBe(new byte[] { 0x11, (byte)'a', (byte)'b', (byte)'c', 0x00, 0x22 });

            var rt = isMsb
                ? BitSerializerMSB.Deserialize<TerminatedStringEdgePacket>(wire)
                : BitSerializerLSB.Deserialize<TerminatedStringEdgePacket>(wire);
            rt.Message.ShouldBe("abc");
            rt.End.ShouldBe((byte)0x22);

            // Missing 0x00 terminator -> InvalidDataException on Deserialize, NeedMoreData on TryDeserializeInto
            byte[] unterminated = { 0x11, (byte)'a', (byte)'b', (byte)'c' };
            Should.Throw<InvalidDataException>(() =>
                _ = isMsb ? BitSerializerMSB.Deserialize<TerminatedStringEdgePacket>(unterminated) : BitSerializerLSB.Deserialize<TerminatedStringEdgePacket>(unterminated));

            var target = new TerminatedStringEdgePacket();
            var status = isMsb
                ? BitSerializerMSB.TryDeserializeInto(unterminated, target, out _)
                : BitSerializerLSB.TryDeserializeInto(unterminated, target, out _);
            status.ShouldBe(OperationStatus.NeedMoreData);
        }
    }

    [Fact]
    public void MultiRelatedPolymorphic_WithConverter_DynamicSubtype_LSB_And_ReuseErrors()
    {
        var dyn = new MultiRelatedFullFrame
        {
            Body = new MultiPolySubDyn { Data = new byte[] { 0xAA, 0xBB, 0xCC } }
        };

        foreach (bool isMsb in new[] { true, false })
        {
            byte[] wire = isMsb ? BitSerializerMSB.Serialize(dyn) : BitSerializerLSB.Serialize(dyn);
            dyn.Kind.ShouldBe((byte)2);
            dyn.WireLength.ShouldBe((ushort)(4 + 2)); // 1(Count) + 3(Data) + 2(converter)

            var rt = isMsb
                ? BitSerializerMSB.Deserialize<MultiRelatedFullFrame>(wire)
                : BitSerializerLSB.Deserialize<MultiRelatedFullFrame>(wire);
            rt.Body.ShouldBeOfType<MultiPolySubDyn>().Data.ShouldBe(new byte[] { 0xAA, 0xBB, 0xCC });

            // Reuse with matching subtype & sufficient array succeeds
            var matchingReuse = new MultiRelatedFullFrame { Body = new MultiPolySubDyn { Data = new byte[3] } };
            var okStatus = isMsb
                ? BitSerializerMSB.TryDeserializeInto(wire, matchingReuse, out int consumed)
                : BitSerializerLSB.TryDeserializeInto(wire, matchingReuse, out consumed);
            okStatus.ShouldBe(OperationStatus.Done);
            consumed.ShouldBe(wire.Length);
            ((MultiPolySubDyn)matchingReuse.Body).Data.ShouldBe(new byte[] { 0xAA, 0xBB, 0xCC });

            // Reuse with mismatched concrete subtype returns DestinationTooSmall
            var mismatchedReuse = new MultiRelatedFullFrame { Body = new MultiPolySubA() };
            var mismatchStatus = isMsb
                ? BitSerializerMSB.TryDeserializeInto(wire, mismatchedReuse, out _)
                : BitSerializerLSB.TryDeserializeInto(wire, mismatchedReuse, out _);
            mismatchStatus.ShouldBe(OperationStatus.DestinationTooSmall);

            // Unknown discriminator returns InvalidData / throws InvalidDataException
            byte[] unknownKind = (byte[])wire.Clone();
            unknownKind[0] = 99;
            Should.Throw<InvalidDataException>(() =>
                _ = isMsb ? BitSerializerMSB.Deserialize<MultiRelatedFullFrame>(unknownKind) : BitSerializerLSB.Deserialize<MultiRelatedFullFrame>(unknownKind));
            var unknownStatus = isMsb
                ? BitSerializerMSB.TryDeserializeInto(unknownKind, matchingReuse, out _)
                : BitSerializerLSB.TryDeserializeInto(unknownKind, matchingReuse, out _);
            unknownStatus.ShouldBe(OperationStatus.InvalidData);
        }

        // Unmapped runtime polymorphic subtype or null throws InvalidOperationException on serialize
        var unmapped = new MultiRelatedFullFrame { Body = new MultiPolyUnmapped { Extra = 1 } };
        Should.Throw<InvalidOperationException>(() => BitSerializerMSB.Serialize(unmapped));
        Should.Throw<InvalidOperationException>(() => BitSerializerLSB.Serialize(unmapped));

        // Null auto-length polymorphic: GetTotalBitLength is null-safe, Serialize throws explicit InvalidOperationException
        var nullPoly = new MultiRelatedFullFrame { Body = null! };
        nullPoly.GetTotalBitLength().ShouldBe(24);
        Should.Throw<InvalidOperationException>(() => BitSerializerMSB.Serialize(nullPoly));
        Should.Throw<InvalidOperationException>(() => BitSerializerLSB.Serialize(nullPoly));
    }

    [BitSerialize]
    public partial class FixedStringCrcPacket
    {
        [BitFixedString(9, Encoding = BitStringEncoding.ASCII), BitCrcInclude(nameof(Crc))]
        public string Payload { get; set; } = "";

        [BitField(16), BitCrc(typeof(CrcCcitt), InitialValue = 0xFFFF, ValidateOnDeserialize = true)]
        public ushort Crc { get; set; }
    }

    [Fact]
    public void FixedString_WithBitCrcInclude_RoundTripAndCorruption_MSB_And_LSB()
    {
        var pkt = new FixedStringCrcPacket { Payload = "123456789" };
        pkt.GetTotalBitLength().ShouldBe(88);

        foreach (bool isMsb in new[] { true, false })
        {
            byte[] wire = isMsb ? BitSerializerMSB.Serialize(pkt) : BitSerializerLSB.Serialize(pkt);
            wire.Length.ShouldBe(11);
            pkt.Crc.ShouldBe((ushort)0x29B1);

            var rt = isMsb
                ? BitSerializerMSB.Deserialize<FixedStringCrcPacket>(wire)
                : BitSerializerLSB.Deserialize<FixedStringCrcPacket>(wire);
            rt.Payload.ShouldBe("123456789");
            rt.Crc.ShouldBe((ushort)0x29B1);

            // Corrupt a character inside the fixed string -> CRC validation rejects
            byte[] bad = (byte[])wire.Clone();
            bad[4] ^= 0x01;
            Should.Throw<InvalidDataException>(() =>
                _ = isMsb
                    ? BitSerializerMSB.Deserialize<FixedStringCrcPacket>(bad)
                    : BitSerializerLSB.Deserialize<FixedStringCrcPacket>(bad));
        }
    }

    [Fact]
    public void Records_LSB_And_TryDeserializeInto_NullNestedAndStructErrors()
    {
        // record class & record struct under LSB
        var rc = new LsbRecordClass { A = 0x1234, B = 0x56 };
        byte[] rcBytes = BitSerializerLSB.Serialize(rc);
        rcBytes.ShouldBe(new byte[] { 0x34, 0x12, 0x56 });
        BitSerializerLSB.Deserialize<LsbRecordClass>(rcBytes).ShouldBe(rc);

        var rs = new LsbRecordStruct { A = 0xABCD, B = 0xEF };
        byte[] rsBytes = BitSerializerLSB.Serialize(rs);
        rsBytes.ShouldBe(new byte[] { 0xCD, 0xAB, 0xEF });
        BitSerializerLSB.Deserialize<LsbRecordStruct>(rsBytes).ShouldBe(rs);

        // Compatibility API short buffer errors
        Should.Throw<ArgumentException>(() => BitSerializerMSB.Serialize(rc, new byte[2]));
        Should.Throw<ArgumentException>(() => BitSerializerLSB.Serialize(rc, new byte[2]));
        Should.Throw<InvalidDataException>(() => BitSerializerMSB.Deserialize<LsbRecordClass>(Array.Empty<byte>()));
        Should.Throw<InvalidDataException>(() => BitSerializerLSB.Deserialize<LsbRecordClass>(new byte[2]));

        // TryDeserializeInto with null regular nested property -> DestinationTooSmall
        var nestedWire = new byte[] { 0x01, 0x12, 0x34, 0x56 };
        var nullNested = new NestedReuseTarget { Inner = null! };
        BitSerializerMSB.TryDeserializeInto(nestedWire, nullNested, out _).ShouldBe(OperationStatus.DestinationTooSmall);
        BitSerializerLSB.TryDeserializeInto(nestedWire, nullNested, out _).ShouldBe(OperationStatus.DestinationTooSmall);

        // Generated struct TrySerialize + TryDeserialize error statuses (MSB & LSB)
        var s = new GeneratedValidatedStruct { Value = 0x1234 };
        byte[] sBuf = new byte[3];
        BitSerializerMSB.TrySerialize(s, new byte[2], out _).ShouldBe(OperationStatus.DestinationTooSmall);
        BitSerializerMSB.TrySerialize(s, sBuf, out int writtenMsb).ShouldBe(OperationStatus.Done);
        writtenMsb.ShouldBe(3);
        sBuf.ShouldBe(new byte[] { 0x5A, 0x12, 0x34 });

        var sOut = default(GeneratedValidatedStruct);
        BitSerializerMSB.TryDeserialize(sBuf.AsSpan(0, 2), ref sOut, out _).ShouldBe(OperationStatus.NeedMoreData);
        BitSerializerMSB.TryDeserialize(new byte[] { 0x00, 0x12, 0x34 }, ref sOut, out _).ShouldBe(OperationStatus.InvalidData);
        BitSerializerMSB.TryDeserialize(sBuf, ref sOut, out int consumedMsb).ShouldBe(OperationStatus.Done);
        consumedMsb.ShouldBe(3);
        sOut.Value.ShouldBe((ushort)0x1234);

        BitSerializerLSB.TrySerialize(s, sBuf, out int writtenLsb).ShouldBe(OperationStatus.Done);
        writtenLsb.ShouldBe(3);
        sBuf.ShouldBe(new byte[] { 0x5A, 0x34, 0x12 });
        BitSerializerLSB.TryDeserialize(sBuf.AsSpan(0, 2), ref sOut, out _).ShouldBe(OperationStatus.NeedMoreData);
        BitSerializerLSB.TryDeserialize(new byte[] { 0xFF, 0x34, 0x12 }, ref sOut, out _).ShouldBe(OperationStatus.InvalidData);
        BitSerializerLSB.TryDeserialize(sBuf, ref sOut, out int consumedLsb).ShouldBe(OperationStatus.Done);
        consumedLsb.ShouldBe(3);
        sOut.Value.ShouldBe((ushort)0x1234);
    }

    #endregion
}
