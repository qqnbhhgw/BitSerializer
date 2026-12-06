using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using BitSerializer;
using BitSerializer.CrcAlgorithms;
using Shouldly;

namespace BitSerializerTests;

#region Upgrade 1: Abstract [BitSerialize] base types

[BitSerialize]
public abstract partial class AbstractFrameBase
{
    [BitField(8)] public byte Version { get; set; }
    [BitField(8)] public byte Flags { get; set; }
}

[BitSerialize]
public partial class ConcreteFrameAlpha : AbstractFrameBase
{
    [BitField(16)] public ushort SensorId { get; set; }
    [BitField] public float Reading { get; set; }
}

[BitSerialize]
public partial class ConcreteFrameBeta : AbstractFrameBase
{
    [BitField(32)] public uint Sequence { get; set; }
    [BitField(1)] public bool Active { get; set; }
    [BitField(7)] public byte Channel { get; set; }
}

[BitSerialize]
public partial class AbstractFrameEnvelope
{
    [BitField(8)] public byte FrameKind { get; set; }

    [BitField]
    [BitFieldRelated(nameof(FrameKind))]
    [BitPoly(1, typeof(ConcreteFrameAlpha))]
    [BitPoly(2, typeof(ConcreteFrameBeta))]
    public AbstractFrameBase Body { get; set; } = new ConcreteFrameAlpha();
}

#endregion

#region Upgrade 2: Native bool, Half, float, double types

[BitSerialize]
public partial class PackedBoolFlagsPacket
{
    [BitField(1)] public bool B0 { get; set; }
    [BitField(1)] public bool B1 { get; set; }
    [BitField(1)] public bool B2 { get; set; }
    [BitField(1)] public bool B3 { get; set; }
    [BitField(1)] public bool B4 { get; set; }
    [BitField(1)] public bool B5 { get; set; }
    [BitField(1)] public bool B6 { get; set; }
    [BitField(1)] public bool B7 { get; set; }
}

[BitSerialize]
public partial class MixedPackedBoolPacket
{
    [BitField(1)] public bool Enabled { get; set; }
    [BitField(1), BitFieldValue(true, Verify = true)] public bool SyncBit { get; set; }
    [BitField(6)] public byte Mode { get; set; }
    [BitField(8)] public bool ByteFlag { get; set; }
    [BitField(16, Endian = BitEndian.Little)] public bool WideLittleFlag { get; set; }
    [BitField(32)] public bool Wide32Flag { get; set; }
    [BitField(8), BitFieldValue(false, Verify = true)] public bool MustBeFalse { get; set; }
}

public sealed class InvertedBoolToByteConverter : IBitFieldValueConverter<bool, byte>
{
    public static byte OnSerializeConvert(bool value) => value ? (byte)0x00 : (byte)0xAA;
    public static bool OnDeserializeConvert(byte wireValue) => wireValue == 0x00;
}

public sealed class QuantizedFloatConverter : IBitFieldValueConverter<float, ushort>
{
    public static ushort OnSerializeConvert(float value) => (ushort)Math.Clamp((int)MathF.Round(value * 100f), 0, ushort.MaxValue);
    public static float OnDeserializeConvert(ushort wireValue) => wireValue / 100f;
}

[BitSerialize]
public partial class BoolAndFloatConverterPacket
{
    [BitField(8), BitFieldRelated(null, typeof(InvertedBoolToByteConverter))]
    public bool InvertedFlag { get; set; }

    [BitField(16), BitFieldRelated(null, typeof(QuantizedFloatConverter))]
    public float TemperatureC { get; set; }
}

[BitSerialize]
public partial class FloatingPointScalarPacket
{
    [BitField] public Half H { get; set; }
    [BitField] public float F { get; set; }
    [BitField] public double D { get; set; }
}

[BitSerialize]
public partial class FloatingPointPerFieldEndianPacket
{
    [BitField(Endian = BitEndian.Little)] public Half LittleHalf { get; set; }
    [BitField(Endian = BitEndian.Big)] public Half BigHalf { get; set; }
    [BitField(Endian = BitEndian.Little)] public float LittleFloat { get; set; }
    [BitField(Endian = BitEndian.Big)] public float BigFloat { get; set; }
    [BitField(Endian = BitEndian.Little)] public double LittleDouble { get; set; }
    [BitField(Endian = BitEndian.Big)] public double BigDouble { get; set; }
}

[BitSerialize]
public partial class UnalignedBoolAndFloatPacket
{
    [BitField(3)] public byte Prefix { get; set; }
    [BitField(1)] public bool Flag { get; set; }
    [BitField] public Half H { get; set; }
    [BitField] public float F { get; set; }
    [BitField] public double D { get; set; }
    [BitField(4)] public byte Suffix { get; set; }
}

[BitSerialize]
public partial class BoolAndFloatCollectionsPacket
{
    [BitField(1), BitFieldCount(8)] public bool[] PackedBoolArray { get; set; } = new bool[8];
    [BitField(8), BitFieldCount(4)] public bool[] AlignedBoolArray { get; set; } = new bool[4];
    [BitField(8)] public byte BoolListCount { get; set; }
    [BitField(1), BitFieldRelated(nameof(BoolListCount))] public List<bool> PackedBoolList { get; set; } = new();
    [BitField(8)] public byte HalfCount { get; set; }
    [BitField, BitFieldRelated(nameof(HalfCount))] public Half[] Halfs { get; set; } = Array.Empty<Half>();
    [BitField, BitFieldCount(3)] public float[] FixedFloats { get; set; } = new float[3];
    [BitField(8)] public byte DoubleCount { get; set; }
    [BitField, BitFieldRelated(nameof(DoubleCount))] public List<double> Doubles { get; set; } = new();
}

[BitSerialize]
public partial class FloatConsumeRemainingPacket
{
    [BitField(8)] public byte Tag { get; set; }
    [BitField, BitFieldConsumeRemaining] public float[] TailFloats { get; set; } = Array.Empty<float>();
}

[BitSerialize]
public partial class BoolConsumeRemainingPacket
{
    [BitField(8)] public byte Tag { get; set; }
    [BitField(8), BitFieldConsumeRemaining] public bool[] TailBools { get; set; } = Array.Empty<bool>();
}

[BitSerialize]
public partial class FloatPadIfShortPacket
{
    [BitField(8)] public byte Tag { get; set; }
    [BitField, BitFieldCount(4, PadIfShort = true)] public float[] Values { get; set; } = new float[4];
}

[BitSerialize]
public partial class FloatByteLengthPacket
{
    [BitField(8)] public byte PayloadBytes { get; set; }
    [BitField, BitFieldRelated(nameof(PayloadBytes), RelationKind = BitRelationKind.ByteLength)]
    public List<double> Values { get; set; } = new();
    [BitField(8)] public byte Trailer { get; set; }
}

[BitSerialize]
public partial class FloatCrcPacket
{
    [BitField, BitCrcInclude(nameof(Crc))] public Half H { get; set; }
    [BitField, BitCrcInclude(nameof(Crc))] public float F { get; set; }
    [BitField, BitCrcInclude(nameof(Crc))] public double D { get; set; }
    [BitField(32), BitCrc(typeof(Crc32), ValidateOnDeserialize = true)] public uint Crc { get; set; }
}

#endregion

#region Upgrade 4: Zero-boxing structs for open generic test

[BitSerialize]
public partial struct ZeroBoxGeneratedStructPayload
{
    [BitField(16)] public ushort X { get; set; }
    [BitField(16)] public ushort Y { get; set; }
}

[BitSerialize]
public partial class ZeroBoxOpenGenericEnvelope<TPayload> where TPayload : IBitSerializable, new()
{
    [BitField(8)] public byte Version { get; set; }
    [BitField] public TPayload Payload { get; set; } = default!;
    [BitField(16)] public ushort Trailer { get; set; }
}

public struct ManualStructForZeroBox : IBitSerializable
{
    public ushort A;
    public ushort B;

    public int GetTotalBitLength() => 32;

    public int SerializeMSB(Span<byte> bytes, int bitOffset) => SerializeMSB(bytes, bitOffset, null);
    public int SerializeLSB(Span<byte> bytes, int bitOffset) => SerializeLSB(bytes, bitOffset, null);
    public int DeserializeMSB(ReadOnlySpan<byte> bytes, int bitOffset) => DeserializeMSB(bytes, bitOffset, null);
    public int DeserializeLSB(ReadOnlySpan<byte> bytes, int bitOffset) => DeserializeLSB(bytes, bitOffset, null);

    public int SerializeMSB(Span<byte> bytes, int bitOffset, object? context)
    {
        if ((bitOffset & 7) == 0)
        {
            BinaryPrimitives.WriteUInt16BigEndian(bytes.Slice(bitOffset >> 3), A);
            BinaryPrimitives.WriteUInt16BigEndian(bytes.Slice((bitOffset >> 3) + 2), B);
        }
        else
        {
            BitHelperMSB.SetValueLength(bytes, bitOffset, 16, A);
            BitHelperMSB.SetValueLength(bytes, bitOffset + 16, 16, B);
        }
        return 32;
    }

    public int SerializeLSB(Span<byte> bytes, int bitOffset, object? context)
    {
        if ((bitOffset & 7) == 0)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.Slice(bitOffset >> 3), A);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.Slice((bitOffset >> 3) + 2), B);
        }
        else
        {
            BitHelperLSB.SetValueLength(bytes, bitOffset, 16, A);
            BitHelperLSB.SetValueLength(bytes, bitOffset + 16, 16, B);
        }
        return 32;
    }

    public int DeserializeMSB(ReadOnlySpan<byte> bytes, int bitOffset, object? context)
    {
        if ((bitOffset & 7) == 0)
        {
            A = BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(bitOffset >> 3));
            B = BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice((bitOffset >> 3) + 2));
        }
        else
        {
            A = BitHelperMSB.ValueLength<ushort>(bytes, bitOffset, 16);
            B = BitHelperMSB.ValueLength<ushort>(bytes, bitOffset + 16, 16);
        }
        return 32;
    }

    public int DeserializeLSB(ReadOnlySpan<byte> bytes, int bitOffset, object? context)
    {
        if ((bitOffset & 7) == 0)
        {
            A = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(bitOffset >> 3));
            B = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice((bitOffset >> 3) + 2));
        }
        else
        {
            A = BitHelperLSB.ValueLength<ushort>(bytes, bitOffset, 16);
            B = BitHelperLSB.ValueLength<ushort>(bytes, bitOffset + 16, 16);
        }
        return 32;
    }
}

#endregion

public class BitSerializerV013EnhancementTests
{
    #region Upgrade 1 Tests

    [Fact]
    public void AbstractBitSerializeBase_PolymorphicRoundTrip_MSB_And_LSB()
    {
        var alphaEnv = new AbstractFrameEnvelope
        {
            Body = new ConcreteFrameAlpha
            {
                Version = 2,
                Flags = 0x5A,
                SensorId = 0x1234,
                Reading = -42.75f,
            }
        };
        var betaEnv = new AbstractFrameEnvelope
        {
            Body = new ConcreteFrameBeta
            {
                Version = 3,
                Flags = 0xA5,
                Sequence = 0xDEADBEEF,
                Active = true,
                Channel = 0x3F,
            }
        };

        foreach (bool isMsb in new[] { true, false })
        {
            byte[] alphaBytes = isMsb ? BitSerializerMSB.Serialize(alphaEnv) : BitSerializerLSB.Serialize(alphaEnv);
            alphaBytes.Length.ShouldBe(9);
            var alphaRt = isMsb
                ? BitSerializerMSB.Deserialize<AbstractFrameEnvelope>(alphaBytes)
                : BitSerializerLSB.Deserialize<AbstractFrameEnvelope>(alphaBytes);
            alphaRt.FrameKind.ShouldBe((byte)1);
            var alphaBody = alphaRt.Body.ShouldBeOfType<ConcreteFrameAlpha>();
            alphaBody.Version.ShouldBe((byte)2);
            alphaBody.Flags.ShouldBe((byte)0x5A);
            alphaBody.SensorId.ShouldBe((ushort)0x1234);
            alphaBody.Reading.ShouldBe(-42.75f);

            byte[] betaBytes = isMsb ? BitSerializerMSB.Serialize(betaEnv) : BitSerializerLSB.Serialize(betaEnv);
            betaBytes.Length.ShouldBe(8);
            var betaRt = isMsb
                ? BitSerializerMSB.Deserialize<AbstractFrameEnvelope>(betaBytes)
                : BitSerializerLSB.Deserialize<AbstractFrameEnvelope>(betaBytes);
            betaRt.FrameKind.ShouldBe((byte)2);
            var betaBody = betaRt.Body.ShouldBeOfType<ConcreteFrameBeta>();
            betaBody.Version.ShouldBe((byte)3);
            betaBody.Flags.ShouldBe((byte)0xA5);
            betaBody.Sequence.ShouldBe(0xDEADBEEFu);
            betaBody.Active.ShouldBeTrue();
            betaBody.Channel.ShouldBe((byte)0x3F);

            // TryDeserializeInto reuse path
            var reuse = new AbstractFrameEnvelope { Body = new ConcreteFrameAlpha() };
            var st = isMsb
                ? BitSerializerMSB.TryDeserializeInto(alphaBytes, reuse, out int consumed)
                : BitSerializerLSB.TryDeserializeInto(alphaBytes, reuse, out consumed);
            st.ShouldBe(OperationStatus.Done);
            consumed.ShouldBe(alphaBytes.Length);
            ((ConcreteFrameAlpha)reuse.Body).Reading.ShouldBe(-42.75f);
        }
    }

    #endregion

    #region Upgrade 2 Tests: bool

    [Fact]
    public void PackedBoolFlags_ExactWireBitOrder_MSB_And_LSB()
    {
        var flags = new PackedBoolFlagsPacket
        {
            B0 = true,  // MSB bit 7 (0x80), LSB bit 0 (0x01)
            B1 = false,
            B2 = true,  // MSB bit 5 (0x20), LSB bit 2 (0x04)
            B3 = false,
            B4 = false,
            B5 = true,  // MSB bit 2 (0x04), LSB bit 5 (0x20)
            B6 = true,  // MSB bit 1 (0x02), LSB bit 6 (0x40)
            B7 = false,
        };
        flags.GetTotalBitLength().ShouldBe(8);

        byte[] msb = BitSerializerMSB.Serialize(flags);
        msb.ShouldBe(new byte[] { 0b1010_0110 });
        var msbRt = BitSerializerMSB.Deserialize<PackedBoolFlagsPacket>(msb);
        msbRt.B0.ShouldBeTrue();
        msbRt.B1.ShouldBeFalse();
        msbRt.B2.ShouldBeTrue();
        msbRt.B5.ShouldBeTrue();
        msbRt.B6.ShouldBeTrue();
        msbRt.B7.ShouldBeFalse();

        byte[] lsb = BitSerializerLSB.Serialize(flags);
        lsb.ShouldBe(new byte[] { 0b0110_0101 });
        var lsbRt = BitSerializerLSB.Deserialize<PackedBoolFlagsPacket>(lsb);
        lsbRt.B0.ShouldBeTrue();
        lsbRt.B1.ShouldBeFalse();
        lsbRt.B2.ShouldBeTrue();
        lsbRt.B5.ShouldBeTrue();
        lsbRt.B6.ShouldBeTrue();
        lsbRt.B7.ShouldBeFalse();
    }

    [Fact]
    public void MixedBoolPacket_WidthsEndianConstantsAndNonZeroNormalization()
    {
        var pkt = new MixedPackedBoolPacket
        {
            Enabled = true,
            SyncBit = false, // pinned to true by [BitFieldValue(true)]
            Mode = 0x2A,
            ByteFlag = true,
            WideLittleFlag = true,
            Wide32Flag = true,
            MustBeFalse = true, // pinned to false by [BitFieldValue(false)]
        };

        byte[] msb = BitSerializerMSB.Serialize(pkt);
        // Byte 0: Enabled(1)=1, SyncBit(1)=1, Mode(6)=0x2A => 11_101010 = 0xEA
        // Byte 1: ByteFlag=0x01
        // Bytes 2..3: WideLittleFlag (LittleEndian 16-bit) = 0x01, 0x00
        // Bytes 4..7: Wide32Flag (BigEndian 32-bit) = 0x00, 0x00, 0x00, 0x01
        // Byte 8: MustBeFalse = 0x00
        msb.ShouldBe(new byte[] { 0xEA, 0x01, 0x01, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00 });
        pkt.SyncBit.ShouldBeTrue();
        pkt.MustBeFalse.ShouldBeFalse();

        // Arbitrary non-zero wire values must safely normalize to CLR true
        byte[] nonZeroWire = new byte[] { 0xEA, 0x42, 0xFF, 0x00, 0x12, 0x34, 0x56, 0x78, 0x00 };
        var rt = BitSerializerMSB.Deserialize<MixedPackedBoolPacket>(nonZeroWire);
        rt.Enabled.ShouldBeTrue();
        rt.SyncBit.ShouldBeTrue();
        rt.Mode.ShouldBe((byte)0x2A);
        rt.ByteFlag.ShouldBeTrue();
        rt.WideLittleFlag.ShouldBeTrue();
        rt.Wide32Flag.ShouldBeTrue();
        rt.MustBeFalse.ShouldBeFalse();

        // Violating [BitFieldValue(true, Verify = true)] fails with InvalidData
        byte[] badSync = (byte[])msb.Clone();
        badSync[0] &= 0b1011_1111; // clear SyncBit
        var target = new MixedPackedBoolPacket();
        BitSerializerMSB.TryDeserializeInto(badSync, target, out _).ShouldBe(OperationStatus.InvalidData);
        Should.Throw<System.IO.InvalidDataException>(() => BitSerializerMSB.Deserialize<MixedPackedBoolPacket>(badSync));

        // Violating [BitFieldValue(false, Verify = true)] fails with InvalidData
        byte[] badFalse = (byte[])msb.Clone();
        badFalse[8] = 0x7F;
        BitSerializerMSB.TryDeserializeInto(badFalse, target, out _).ShouldBe(OperationStatus.InvalidData);
    }

    [Fact]
    public void BoolAndFloatConverters_RoundTrip_MSB_And_LSB()
    {
        var pkt = new BoolAndFloatConverterPacket
        {
            InvertedFlag = false,
            TemperatureC = 36.75f,
        };
        byte[] msb = BitSerializerMSB.Serialize(pkt);
        msb.ShouldBe(new byte[] { 0xAA, 0x0E, 0x5B }); // 3675 = 0x0E5B

        var rtMsb = BitSerializerMSB.Deserialize<BoolAndFloatConverterPacket>(msb);
        rtMsb.InvertedFlag.ShouldBeFalse();
        rtMsb.TemperatureC.ShouldBe(36.75f);

        pkt.InvertedFlag = true;
        byte[] lsb = BitSerializerLSB.Serialize(pkt);
        lsb.ShouldBe(new byte[] { 0x00, 0x5B, 0x0E });
        var rtLsb = BitSerializerLSB.Deserialize<BoolAndFloatConverterPacket>(lsb);
        rtLsb.InvertedFlag.ShouldBeTrue();
        rtLsb.TemperatureC.ShouldBe(36.75f);
    }

    #endregion

    #region Upgrade 2 Tests: Half, float, double

    [Fact]
    public void FloatingPointScalars_ExactIeeeWireBytesAndSpecialValues_MSB_And_LSB()
    {
        // Standard finite values with exact wire byte check
        var pkt = new FloatingPointScalarPacket
        {
            H = (Half)1.5f,          // 0x3E00
            F = -12.375f,            // 0xC1460000
            D = 3.141592653589793,   // 0x400921FB54442D18
        };
        pkt.GetTotalBitLength().ShouldBe(16 + 32 + 64);

        byte[] msb = BitSerializerMSB.Serialize(pkt);
        msb.Length.ShouldBe(14);
        BinaryPrimitives.ReadUInt16BigEndian(msb.AsSpan(0, 2)).ShouldBe((ushort)0x3E00);
        BinaryPrimitives.ReadUInt32BigEndian(msb.AsSpan(2, 4)).ShouldBe(0xC1460000u);
        BinaryPrimitives.ReadUInt64BigEndian(msb.AsSpan(6, 8)).ShouldBe(0x400921FB54442D18UL);

        byte[] lsb = BitSerializerLSB.Serialize(pkt);
        BinaryPrimitives.ReadUInt16LittleEndian(lsb.AsSpan(0, 2)).ShouldBe((ushort)0x3E00);
        BinaryPrimitives.ReadUInt32LittleEndian(lsb.AsSpan(2, 4)).ShouldBe(0xC1460000u);
        BinaryPrimitives.ReadUInt64LittleEndian(lsb.AsSpan(6, 8)).ShouldBe(0x400921FB54442D18UL);

        // Special IEEE-754 values: -0.0 (sign bit!), +0.0, +Inf, -Inf, NaN, subnormal Epsilon
        var specials = new[]
        {
            new FloatingPointScalarPacket { H = Half.NegativeZero, F = -0.0f, D = -0.0 },
            new FloatingPointScalarPacket { H = (Half)0.0f, F = 0.0f, D = 0.0 },
            new FloatingPointScalarPacket { H = Half.PositiveInfinity, F = float.PositiveInfinity, D = double.PositiveInfinity },
            new FloatingPointScalarPacket { H = Half.NegativeInfinity, F = float.NegativeInfinity, D = double.NegativeInfinity },
            new FloatingPointScalarPacket { H = Half.Epsilon, F = float.Epsilon, D = double.Epsilon },
            new FloatingPointScalarPacket { H = Half.NaN, F = float.NaN, D = double.NaN },
        };

        foreach (var s in specials)
        {
            foreach (bool isMsb in new[] { true, false })
            {
                byte[] wire = isMsb ? BitSerializerMSB.Serialize(s) : BitSerializerLSB.Serialize(s);
                var rt = isMsb
                    ? BitSerializerMSB.Deserialize<FloatingPointScalarPacket>(wire)
                    : BitSerializerLSB.Deserialize<FloatingPointScalarPacket>(wire);

                BitConverter.HalfToUInt16Bits(rt.H).ShouldBe(BitConverter.HalfToUInt16Bits(s.H));
                BitConverter.SingleToUInt32Bits(rt.F).ShouldBe(BitConverter.SingleToUInt32Bits(s.F));
                BitConverter.DoubleToUInt64Bits(rt.D).ShouldBe(BitConverter.DoubleToUInt64Bits(s.D));
            }
        }
    }

    [Fact]
    public void FloatingPoint_PerFieldEndian_OverridesOuterBitOrder()
    {
        var pkt = new FloatingPointPerFieldEndianPacket
        {
            LittleHalf = (Half)2.5f,
            BigHalf = (Half)(-3.25f),
            LittleFloat = 123.5f,
            BigFloat = -987.25f,
            LittleDouble = 1.23456789012345,
            BigDouble = -9.87654321098765,
        };

        byte[] msb = BitSerializerMSB.Serialize(pkt);
        byte[] lsb = BitSerializerLSB.Serialize(pkt);
        // Every field has explicit Endian, so MSB and LSB wire bytes must be identical!
        msb.ShouldBe(lsb);

        BinaryPrimitives.ReadHalfLittleEndian(msb.AsSpan(0, 2)).ShouldBe(pkt.LittleHalf);
        BinaryPrimitives.ReadHalfBigEndian(msb.AsSpan(2, 2)).ShouldBe(pkt.BigHalf);
        BinaryPrimitives.ReadSingleLittleEndian(msb.AsSpan(4, 4)).ShouldBe(pkt.LittleFloat);
        BinaryPrimitives.ReadSingleBigEndian(msb.AsSpan(8, 4)).ShouldBe(pkt.BigFloat);
        BinaryPrimitives.ReadDoubleLittleEndian(msb.AsSpan(12, 8)).ShouldBe(pkt.LittleDouble);
        BinaryPrimitives.ReadDoubleBigEndian(msb.AsSpan(20, 8)).ShouldBe(pkt.BigDouble);

        var rtMsb = BitSerializerMSB.Deserialize<FloatingPointPerFieldEndianPacket>(msb);
        var rtLsb = BitSerializerLSB.Deserialize<FloatingPointPerFieldEndianPacket>(lsb);
        rtMsb.LittleDouble.ShouldBe(pkt.LittleDouble);
        rtMsb.BigDouble.ShouldBe(pkt.BigDouble);
        rtLsb.LittleFloat.ShouldBe(pkt.LittleFloat);
        rtLsb.BigHalf.ShouldBe(pkt.BigHalf);
    }

    [Fact]
    public void UnalignedBitOffset_BoolAndFloatingPoint_MSB_And_LSB()
    {
        var pkt = new UnalignedBoolAndFloatPacket
        {
            Prefix = 0b101,
            Flag = true,
            H = (Half)(-6.5f),
            F = 271828.1875f,
            D = -1.6180339887498949,
            Suffix = 0b1101,
        };
        pkt.GetTotalBitLength().ShouldBe(3 + 1 + 16 + 32 + 64 + 4); // 120 bits = 15 bytes

        foreach (bool isMsb in new[] { true, false })
        {
            byte[] wire = isMsb ? BitSerializerMSB.Serialize(pkt) : BitSerializerLSB.Serialize(pkt);
            wire.Length.ShouldBe(15);

            var rt = isMsb
                ? BitSerializerMSB.Deserialize<UnalignedBoolAndFloatPacket>(wire)
                : BitSerializerLSB.Deserialize<UnalignedBoolAndFloatPacket>(wire);
            rt.Prefix.ShouldBe((byte)0b101);
            rt.Flag.ShouldBeTrue();
            BitConverter.HalfToUInt16Bits(rt.H).ShouldBe(BitConverter.HalfToUInt16Bits(pkt.H));
            BitConverter.SingleToUInt32Bits(rt.F).ShouldBe(BitConverter.SingleToUInt32Bits(pkt.F));
            BitConverter.DoubleToUInt64Bits(rt.D).ShouldBe(BitConverter.DoubleToUInt64Bits(pkt.D));
            rt.Suffix.ShouldBe((byte)0b1101);

            // Also test calling Serialize/Deserialize at a non-zero bitOffset (e.g. bitOffset = 3)
            byte[] shifted = new byte[16];
            int wroteBits = isMsb ? pkt.SerializeMSB(shifted, 3, null) : pkt.SerializeLSB(shifted, 3, null);
            wroteBits.ShouldBe(120);
            var rt2 = new UnalignedBoolAndFloatPacket();
            int readBits = isMsb ? rt2.DeserializeMSB(shifted, 3, null) : rt2.DeserializeLSB(shifted, 3, null);
            readBits.ShouldBe(120);
            rt2.Flag.ShouldBeTrue();
            rt2.D.ShouldBe(pkt.D);
            rt2.F.ShouldBe(pkt.F);
            rt2.H.ShouldBe(pkt.H);
        }
    }

    [Fact]
    public void BoolAndFloatCollections_BulkSimd_ConsumeRemaining_PadIfShort_ByteLength_And_ZeroAlloc()
    {
        var pkt = new BoolAndFloatCollectionsPacket
        {
            PackedBoolArray = new[] { true, false, true, true, false, false, true, false },
            AlignedBoolArray = new[] { false, true, false, true },
            PackedBoolList = new List<bool> { true, true, false, true, false, true, false, false },
            Halfs = new[] { (Half)1.0f, (Half)(-2.5f), (Half)0.25f },
            FixedFloats = new[] { -1.5f, 0.0f, 3.25f },
            Doubles = new List<double> { 1e-100, -1e100, 42.125 },
        };

        foreach (bool isMsb in new[] { true, false })
        {
            byte[] wire = isMsb ? BitSerializerMSB.Serialize(pkt) : BitSerializerLSB.Serialize(pkt);
            var rt = isMsb
                ? BitSerializerMSB.Deserialize<BoolAndFloatCollectionsPacket>(wire)
                : BitSerializerLSB.Deserialize<BoolAndFloatCollectionsPacket>(wire);

            rt.PackedBoolArray.ShouldBe(pkt.PackedBoolArray);
            rt.AlignedBoolArray.ShouldBe(pkt.AlignedBoolArray);
            rt.PackedBoolList.ShouldBe(pkt.PackedBoolList);
            rt.Halfs.ShouldBe(pkt.Halfs);
            rt.FixedFloats.ShouldBe(pkt.FixedFloats);
            rt.Doubles.ShouldBe(pkt.Doubles);

            // Reuse TryDeserializeInto + 0 B allocation verification
            var reuse = new BoolAndFloatCollectionsPacket
            {
                PackedBoolArray = new bool[8],
                AlignedBoolArray = new bool[4],
                PackedBoolList = new List<bool>(16),
                Halfs = new Half[8],
                FixedFloats = new float[3],
                Doubles = new List<double>(8),
            };
            byte[] buf = new byte[wire.Length + 16];
            // Pre-warm
            (isMsb
                ? BitSerializerMSB.TrySerialize(pkt, buf, out int w)
                : BitSerializerLSB.TrySerialize(pkt, buf, out w)).ShouldBe(OperationStatus.Done);
            (isMsb
                ? BitSerializerMSB.TryDeserializeInto(buf.AsSpan(0, w), reuse, out int c)
                : BitSerializerLSB.TryDeserializeInto(buf.AsSpan(0, w), reuse, out c)).ShouldBe(OperationStatus.Done);
            c.ShouldBe(w);

            OperationStatus stSer = default, stDes = default;
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 64; i++)
            {
                stSer = isMsb ? BitSerializerMSB.TrySerialize(pkt, buf, out w) : BitSerializerLSB.TrySerialize(pkt, buf, out w);
                stDes = isMsb ? BitSerializerMSB.TryDeserializeInto(buf.AsSpan(0, w), reuse, out _) : BitSerializerLSB.TryDeserializeInto(buf.AsSpan(0, w), reuse, out _);
            }
            long allocAfter = GC.GetAllocatedBytesForCurrentThread();
            stSer.ShouldBe(OperationStatus.Done);
            stDes.ShouldBe(OperationStatus.Done);
            (allocAfter - allocBefore).ShouldBe(0L);
        }

        // ConsumeRemaining float[]
        var crF = new FloatConsumeRemainingPacket { Tag = 0x55, TailFloats = new[] { 1.25f, -2.5f, 3.75f } };
        var crFRt = BitSerializerMSB.Deserialize<FloatConsumeRemainingPacket>(BitSerializerMSB.Serialize(crF));
        crFRt.Tag.ShouldBe((byte)0x55);
        crFRt.TailFloats.ShouldBe(crF.TailFloats);

        // ConsumeRemaining bool[] with non-zero normalization
        var crB = new BoolConsumeRemainingPacket { Tag = 0x77, TailBools = new[] { true, false, true } };
        byte[] crBWire = BitSerializerLSB.Serialize(crB);
        crBWire.ShouldBe(new byte[] { 0x77, 1, 0, 1 });
        crBWire[1] = 0xFE; // arbitrary non-zero byte -> true
        var crBRt = BitSerializerLSB.Deserialize<BoolConsumeRemainingPacket>(crBWire);
        crBRt.TailBools.ShouldBe(new[] { true, false, true });

        // PadIfShort float[]
        byte[] shortFloatWire = new byte[1 + 8]; // Tag + only 2 floats out of 4
        shortFloatWire[0] = 0x99;
        BinaryPrimitives.WriteSingleBigEndian(shortFloatWire.AsSpan(1, 4), 10.5f);
        BinaryPrimitives.WriteSingleBigEndian(shortFloatWire.AsSpan(5, 4), -20.25f);
        var pfsRt = BitSerializerMSB.Deserialize<FloatPadIfShortPacket>(shortFloatWire);
        pfsRt.Tag.ShouldBe((byte)0x99);
        pfsRt.Values.ShouldBe(new[] { 10.5f, -20.25f, 0f, 0f });

        // ByteLength List<double>
        var blD = new FloatByteLengthPacket { Values = new List<double> { 1.5, -2.75 }, Trailer = 0xEE };
        byte[] blDWire = BitSerializerMSB.Serialize(blD);
        blD.PayloadBytes.ShouldBe((byte)16);
        var blDRt = BitSerializerMSB.Deserialize<FloatByteLengthPacket>(blDWire);
        blDRt.Values.ShouldBe(new[] { 1.5, -2.75 });
        blDRt.Trailer.ShouldBe((byte)0xEE);
    }

    [Fact]
    public void FloatCrcPacket_ComputesAndValidatesCrc32()
    {
        var pkt = new FloatCrcPacket
        {
            H = (Half)12.5f,
            F = -3.5f,
            D = 987654321.125,
        };
        byte[] wire = BitSerializerMSB.Serialize(pkt);
        wire.Length.ShouldBe(18);
        pkt.Crc.ShouldBe((uint)Crc32.Compute(wire.AsSpan(0, 14), 0));

        var rt = BitSerializerMSB.Deserialize<FloatCrcPacket>(wire);
        rt.D.ShouldBe(pkt.D);

        wire[5] ^= 0x01; // flip bit inside float field
        var target = new FloatCrcPacket();
        BitSerializerMSB.TryDeserializeInto(wire, target, out _).ShouldBe(OperationStatus.InvalidData);
    }

    #endregion

    #region Upgrade 3 Tests: Hardware-accelerated Crc32 exhaustive differential verification

    private static uint ComputeCrc32BitByBitReference(ReadOnlySpan<byte> data, uint initialValue = 0)
    {
        uint crc = initialValue == 0 ? 0xFFFFFFFFu : initialValue;
        for (int i = 0; i < data.Length; i++)
        {
            crc ^= data[i];
            for (int b = 0; b < 8; b++)
                crc = (crc & 1u) != 0 ? (crc >> 1) ^ 0xEDB88320u : (crc >> 1);
        }
        return ~crc;
    }

    [Fact]
    public void Crc32_HardwareAccelerated_MatchesBitByBitReference_AllBoundaryLengthsAndOffsets()
    {
        var rng = new Random(20261206);
        var lengths = new List<int>();
        for (int i = 0; i <= 140; i++)
            lengths.Add(i);
        lengths.AddRange(new[] { 191, 192, 193, 255, 256, 257, 511, 512, 513, 1023, 1024, 1025, 2048, 4096 });

        byte[] maxBuf = new byte[4096 + 16];
        rng.NextBytes(maxBuf);

        foreach (int len in lengths)
        {
            // Test default initial value (0) and custom non-zero initial value
            foreach (uint init in new uint[] { 0u, 0x12345678u })
            {
                var slice = maxBuf.AsSpan(0, len);
                uint expected = ComputeCrc32BitByBitReference(slice, init);
                Crc32.Compute(slice, init).ShouldBe((ulong)expected, $"Crc32.Compute mismatch at len={len}, init=0x{init:X8}");

                // Streaming instance path
                var inst = new Crc32();
                inst.Reset(init);
                inst.Update(slice);
                inst.Result.ShouldBe((ulong)expected, $"Crc32 streaming mismatch at len={len}, init=0x{init:X8}");
            }
        }

        // Unaligned starting pointers (Slice offsets 1..7) across 64-byte SIMD boundaries
        for (int offset = 1; offset <= 7; offset++)
        {
            foreach (int len in new[] { 63, 64, 65, 127, 128, 129, 1024 })
            {
                var slice = maxBuf.AsSpan(offset, len);
                uint expected = ComputeCrc32BitByBitReference(slice);
                Crc32.Compute(slice, 0).ShouldBe((ulong)expected, $"Unaligned offset={offset}, len={len}");
            }
        }

        // Multi-chunk streaming across 64-byte SIMD thresholds
        var chunkedData = maxBuf.AsSpan(0, 300);
        uint expectedChunked = ComputeCrc32BitByBitReference(chunkedData, 0xCAFEBABEu);
        var streaming = new Crc32();
        streaming.Reset(0xCAFEBABEu);
        streaming.Update(chunkedData.Slice(0, 1));
        streaming.Update(chunkedData.Slice(1, 63));
        streaming.Update(chunkedData.Slice(64, 65));
        streaming.Update(chunkedData.Slice(129, 130));
        streaming.Update(chunkedData.Slice(259, 41));
        streaming.Result.ShouldBe((ulong)expectedChunked);
    }

    #endregion

    #region Upgrade 4 Tests: Zero-boxing open generic struct dispatch

    [Fact]
    public void OpenGenericEnvelope_GeneratedAndManualStructPayloads_ZeroAllocation_MSB_And_LSB()
    {
        // 1. Open generic envelope wrapping generated [BitSerialize] struct
        var genEnv = new ZeroBoxOpenGenericEnvelope<ZeroBoxGeneratedStructPayload>
        {
            Version = 0x11,
            Payload = new ZeroBoxGeneratedStructPayload { X = 0x1234, Y = 0x5678 },
            Trailer = 0x9ABC,
        };
        var genReuse = new ZeroBoxOpenGenericEnvelope<ZeroBoxGeneratedStructPayload>();
        byte[] buf = new byte[32];

        foreach (bool isMsb in new[] { true, false })
        {
            // Warm up JIT + static cctor
            genEnv.GetTotalBitLength().ShouldBe(56);
            (isMsb ? BitSerializerMSB.TrySerialize(genEnv, buf, out int w) : BitSerializerLSB.TrySerialize(genEnv, buf, out w)).ShouldBe(OperationStatus.Done);
            (isMsb ? BitSerializerMSB.TryDeserializeInto(buf.AsSpan(0, w), genReuse, out int c) : BitSerializerLSB.TryDeserializeInto(buf.AsSpan(0, w), genReuse, out c)).ShouldBe(OperationStatus.Done);
            c.ShouldBe(w);
            genReuse.Payload.X.ShouldBe((ushort)0x1234);
            genReuse.Payload.Y.ShouldBe((ushort)0x5678);

            int totalBits = 0;
            OperationStatus stSer = default, stDes = default;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                totalBits = genEnv.GetTotalBitLength();
                stSer = isMsb ? BitSerializerMSB.TrySerialize(genEnv, buf, out w) : BitSerializerLSB.TrySerialize(genEnv, buf, out w);
                stDes = isMsb ? BitSerializerMSB.TryDeserializeInto(buf.AsSpan(0, w), genReuse, out _) : BitSerializerLSB.TryDeserializeInto(buf.AsSpan(0, w), genReuse, out _);
            }
            long after = GC.GetAllocatedBytesForCurrentThread();
            totalBits.ShouldBe(56);
            stSer.ShouldBe(OperationStatus.Done);
            stDes.ShouldBe(OperationStatus.Done);
            (after - before).ShouldBe(0L);
        }

        // 2. Open generic envelope wrapping manual IBitSerializable struct
        var manEnv = new ZeroBoxOpenGenericEnvelope<ManualStructForZeroBox>
        {
            Version = 0x22,
            Payload = new ManualStructForZeroBox { A = 0xCAFE, B = 0xBABE },
            Trailer = 0x7788,
        };
        var manReuse = new ZeroBoxOpenGenericEnvelope<ManualStructForZeroBox>();

        foreach (bool isMsb in new[] { true, false })
        {
            manEnv.GetTotalBitLength().ShouldBe(56);
            (isMsb ? BitSerializerMSB.TrySerialize(manEnv, buf, out int w) : BitSerializerLSB.TrySerialize(manEnv, buf, out w)).ShouldBe(OperationStatus.Done);
            (isMsb ? BitSerializerMSB.TryDeserializeInto(buf.AsSpan(0, w), manReuse, out int c) : BitSerializerLSB.TryDeserializeInto(buf.AsSpan(0, w), manReuse, out c)).ShouldBe(OperationStatus.Done);
            c.ShouldBe(w);
            manReuse.Payload.A.ShouldBe((ushort)0xCAFE);
            manReuse.Payload.B.ShouldBe((ushort)0xBABE);

            int totalBits = 0;
            OperationStatus stSer = default, stDes = default;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                totalBits = manEnv.GetTotalBitLength();
                stSer = isMsb ? BitSerializerMSB.TrySerialize(manEnv, buf, out w) : BitSerializerLSB.TrySerialize(manEnv, buf, out w);
                stDes = isMsb ? BitSerializerMSB.TryDeserializeInto(buf.AsSpan(0, w), manReuse, out _) : BitSerializerLSB.TryDeserializeInto(buf.AsSpan(0, w), manReuse, out _);
            }
            long after = GC.GetAllocatedBytesForCurrentThread();
            totalBits.ShouldBe(56);
            stSer.ShouldBe(OperationStatus.Done);
            stDes.ShouldBe(OperationStatus.Done);
            (after - before).ShouldBe(0L);
        }
    }

    [Fact]
    public void ManualStruct_TopLevel_SerializeAndDeserialize_ZeroAllocation_MSB_And_LSB()
    {
        var item = new ManualStructForZeroBox { A = 0x1357, B = 0x2468 };
        var target = new ManualStructForZeroBox();
        byte[] buf = new byte[16];

        foreach (bool isMsb in new[] { true, false })
        {
            // Warm up
            (isMsb ? BitSerializerMSB.TrySerialize(item, buf, out int w) : BitSerializerLSB.TrySerialize(item, buf, out w)).ShouldBe(OperationStatus.Done);
            w.ShouldBe(4);
            if (isMsb) BitSerializerMSB.Serialize(item, buf.AsSpan(0, 4));
            else BitSerializerLSB.Serialize(item, buf.AsSpan(0, 4));
            (isMsb ? BitSerializerMSB.TryDeserialize(buf.AsSpan(0, 4), ref target, out int c) : BitSerializerLSB.TryDeserialize(buf.AsSpan(0, 4), ref target, out c)).ShouldBe(OperationStatus.Done);
            c.ShouldBe(4);
            target.A.ShouldBe((ushort)0x1357);
            target.B.ShouldBe((ushort)0x2468);

            OperationStatus stSer = default, stDes = default;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                stSer = isMsb ? BitSerializerMSB.TrySerialize(item, buf, out w) : BitSerializerLSB.TrySerialize(item, buf, out w);
                if (isMsb) BitSerializerMSB.Serialize(item, buf.AsSpan(0, 4));
                else BitSerializerLSB.Serialize(item, buf.AsSpan(0, 4));
                stDes = isMsb ? BitSerializerMSB.TryDeserialize(buf.AsSpan(0, 4), ref target, out _) : BitSerializerLSB.TryDeserialize(buf.AsSpan(0, 4), ref target, out _);
            }
            long after = GC.GetAllocatedBytesForCurrentThread();
            stSer.ShouldBe(OperationStatus.Done);
            stDes.ShouldBe(OperationStatus.Done);
            (after - before).ShouldBe(0L);
        }
    }

    [Fact]
    public void OpenGenericCollections_StructAndClassElements_RoundTripAndZeroAllocReuse()
    {
        // 1. Struct element (generated struct) - Count list + ByteLength array + FixedCount array
        var structPkt = new ZeroBoxGenericCollectionsPacket<ZeroBoxGeneratedStructPayload>
        {
            Items = new List<ZeroBoxGeneratedStructPayload>
            {
                new() { X = 1, Y = 2 },
                new() { X = 3, Y = 4 },
            },
            BudgetItems = new[]
            {
                new ZeroBoxGeneratedStructPayload { X = 10, Y = 20 },
                new ZeroBoxGeneratedStructPayload { X = 30, Y = 40 },
            },
            FixedItems = new[]
            {
                new ZeroBoxGeneratedStructPayload { X = 0xAA, Y = 0xBB },
                new ZeroBoxGeneratedStructPayload { X = 0xCC, Y = 0xDD },
            },
        };

        var structReuse = new ZeroBoxGenericCollectionsPacket<ZeroBoxGeneratedStructPayload>
        {
            Items = new List<ZeroBoxGeneratedStructPayload>(4),
            BudgetItems = new ZeroBoxGeneratedStructPayload[4],
            FixedItems = new ZeroBoxGeneratedStructPayload[2],
        };
        byte[] buf = new byte[128];

        foreach (bool isMsb in new[] { true, false })
        {
            byte[] wire = isMsb ? BitSerializerMSB.Serialize(structPkt) : BitSerializerLSB.Serialize(structPkt);
            var rt = isMsb
                ? BitSerializerMSB.Deserialize<ZeroBoxGenericCollectionsPacket<ZeroBoxGeneratedStructPayload>>(wire)
                : BitSerializerLSB.Deserialize<ZeroBoxGenericCollectionsPacket<ZeroBoxGeneratedStructPayload>>(wire);
            rt.Items.Count.ShouldBe(2);
            rt.Items[1].Y.ShouldBe((ushort)4);
            rt.BudgetItems.Length.ShouldBe(2);
            rt.BudgetItems[1].X.ShouldBe((ushort)30);
            rt.FixedItems[0].X.ShouldBe((ushort)0xAA);

            // Reuse + 0 B allocation verification
            (isMsb ? BitSerializerMSB.TrySerialize(structPkt, buf, out int w) : BitSerializerLSB.TrySerialize(structPkt, buf, out w)).ShouldBe(OperationStatus.Done);
            (isMsb ? BitSerializerMSB.TryDeserializeInto(buf.AsSpan(0, w), structReuse, out int c) : BitSerializerLSB.TryDeserializeInto(buf.AsSpan(0, w), structReuse, out c)).ShouldBe(OperationStatus.Done);
            c.ShouldBe(w);

            OperationStatus stSer = default, stDes = default;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 64; i++)
            {
                stSer = isMsb ? BitSerializerMSB.TrySerialize(structPkt, buf, out w) : BitSerializerLSB.TrySerialize(structPkt, buf, out w);
                stDes = isMsb ? BitSerializerMSB.TryDeserializeInto(buf.AsSpan(0, w), structReuse, out _) : BitSerializerLSB.TryDeserializeInto(buf.AsSpan(0, w), structReuse, out _);
            }
            long after = GC.GetAllocatedBytesForCurrentThread();
            stSer.ShouldBe(OperationStatus.Done);
            stDes.ShouldBe(OperationStatus.Done);
            (after - before).ShouldBe(0L);
            structReuse.Items.Count.ShouldBe(2);
            structReuse.Items[0].X.ShouldBe((ushort)1);
            structReuse.BudgetItems[0].Y.ShouldBe((ushort)20);
        }

        // 2. Class element - verify TryDeserializeInto reuses existing class instances in-place
        var classPkt = new ZeroBoxGenericCollectionsPacket<GenericClassItem>
        {
            Items = new List<GenericClassItem> { new() { Val = 0x1111 } },
            BudgetItems = new[] { new GenericClassItem { Val = 0x2222 } },
            FixedItems = new[] { new GenericClassItem { Val = 0x3333 }, new GenericClassItem { Val = 0x4444 } },
        };
        var existingItem0 = new GenericClassItem();
        var existingBudget0 = new GenericClassItem();
        var classReuse = new ZeroBoxGenericCollectionsPacket<GenericClassItem>
        {
            Items = new List<GenericClassItem> { existingItem0, new GenericClassItem() },
            BudgetItems = new[] { existingBudget0, new GenericClassItem() },
            FixedItems = new[] { new GenericClassItem(), new GenericClassItem() },
        };
        byte[] clsWire = BitSerializerMSB.Serialize(classPkt);
        BitSerializerMSB.TryDeserializeInto(clsWire, classReuse, out _).ShouldBe(OperationStatus.Done);
        classReuse.Items.Count.ShouldBe(1);
        ReferenceEquals(classReuse.Items[0], existingItem0).ShouldBeTrue();
        existingItem0.Val.ShouldBe((ushort)0x1111);
        ReferenceEquals(classReuse.BudgetItems[0], existingBudget0).ShouldBeTrue();
        existingBudget0.Val.ShouldBe((ushort)0x2222);
        classReuse.BudgetItems[1].ShouldBeNull();
    }

    [Fact]
    public void ConverterWireTypes_FixedPointFloatPacked_And_IntToFloatWire_RoundTrip()
    {
        var pkt = new ConverterWireMixPacket
        {
            Header = 0xA,
            FixedTemp = 123.5f,
            WireFloatInt = -42,
        };

        foreach (bool isMsb in new[] { true, false })
        {
            byte[] wire = isMsb ? BitSerializerMSB.Serialize(pkt) : BitSerializerLSB.Serialize(pkt);
            wire.Length.ShouldBe(6);

            // Bytes [2..6) must be exact IEEE-754 representation of -42.0f!
            float wireFloat = isMsb
                ? BinaryPrimitives.ReadSingleBigEndian(wire.AsSpan(2, 4))
                : BinaryPrimitives.ReadSingleLittleEndian(wire.AsSpan(2, 4));
            wireFloat.ShouldBe(-42.0f);

            var rt = isMsb
                ? BitSerializerMSB.Deserialize<ConverterWireMixPacket>(wire)
                : BitSerializerLSB.Deserialize<ConverterWireMixPacket>(wire);
            rt.Header.ShouldBe((byte)0xA);
            rt.FixedTemp.ShouldBe(123.5f);
            rt.WireFloatInt.ShouldBe(-42);
        }
    }

    #endregion
}

[BitSerialize]
public partial class GenericClassItem
{
    [BitField(16)] public ushort Val { get; set; }
}

[BitSerialize]
public partial class ZeroBoxGenericCollectionsPacket<TItem> where TItem : IBitSerializable, new()
{
    [BitField(8)] public byte Count { get; set; }
    [BitField, BitFieldRelated(nameof(Count))] public List<TItem> Items { get; set; } = new();
    [BitField(8)] public byte ByteLen { get; set; }
    [BitField, BitFieldRelated(nameof(ByteLen), RelationKind = BitRelationKind.ByteLength)]
    public TItem[] BudgetItems { get; set; } = Array.Empty<TItem>();
    [BitField, BitFieldCount(2)] public TItem[] FixedItems { get; set; } = new TItem[2];
}

public sealed class FixedPoint12Converter : IBitFieldValueConverter<float, ushort>
{
    public static ushort OnSerializeConvert(float value) => (ushort)Math.Round(value * 10f);
    public static float OnDeserializeConvert(ushort wireValue) => wireValue / 10f;
}

public sealed class IntToFloatIeeeConverter : IBitFieldValueConverter<int, float>
{
    public static float OnSerializeConvert(int value) => value;
    public static int OnDeserializeConvert(float wireValue) => (int)wireValue;
}

[BitSerialize]
public partial class ConverterWireMixPacket
{
    [BitField(4)] public byte Header { get; set; }
    [BitField(12), BitFieldRelated(null, typeof(FixedPoint12Converter))] public float FixedTemp { get; set; }
    [BitField(32), BitFieldRelated(null, typeof(IntToFloatIeeeConverter))] public int WireFloatInt { get; set; }
}
