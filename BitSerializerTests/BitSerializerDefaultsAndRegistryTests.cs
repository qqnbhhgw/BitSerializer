using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using BitSerializer;
using Shouldly;

namespace BitSerializerTests;

public partial class BitSerializerDefaultsAndRegistryTests
{
    #region Manual IBitSerializable Types (exercise BitSerializerDefaults)

    private enum ManualFailureMode
    {
        None,
        ThrowCapacityDefaultReason,
        ThrowCapacityCustomReason,
        ThrowNeedMoreData,
        ThrowInvalidData,
        ThrowUserException,
        ReturnNegativeBits,
        ReturnExcessBits,
    }

    private sealed class ManualClassPacket : IBitSerializable
    {
        public ushort Header { get; set; }
        public byte Payload { get; set; }
        public ManualFailureMode FailureMode { get; set; }
        public List<string> Events { get; } = new();
        public int LastBeforeSerializeSpanLength { get; private set; }
        public int LastAfterSerializeSpanLength { get; private set; }
        public object? LastContext { get; private set; }

        public int GetTotalBitLength() => 24;

        public object? SerializeContext()
        {
            Events.Add("SerializeContext");
            return "s-ctx";
        }

        public void BeforeSerialize(object? serializeContext, Span<byte> afterSerializedBytes)
        {
            Events.Add("BeforeSerialize");
            LastContext = serializeContext;
            LastBeforeSerializeSpanLength = afterSerializedBytes.Length;
        }

        public void AfterSerialize(object? serializeContext, Span<byte> afterSerializedBytes)
        {
            Events.Add("AfterSerialize");
            LastContext = serializeContext;
            LastAfterSerializeSpanLength = afterSerializedBytes.Length;
        }

        public object? DeserializeContext()
        {
            Events.Add("DeserializeContext");
            return "d-ctx";
        }

        public void BeforeDeserialize(object? deserializeContext, ReadOnlySpan<byte> bytes)
        {
            Events.Add("BeforeDeserialize");
            LastContext = deserializeContext;
        }

        public void AfterDeserialize(object? deserializeContext, ReadOnlySpan<byte> bytes)
        {
            Events.Add("AfterDeserialize");
            LastContext = deserializeContext;
        }

        public int SerializeMSB(Span<byte> bytes, int bitOffset)
        {
            Events.Add("SerializeMSB");
            if (FailureMode == ManualFailureMode.ReturnNegativeBits)
                return -1;
            if (FailureMode == ManualFailureMode.ReturnExcessBits)
                return bytes.Length * 8 + 8;

            BitHelperMSB.SetValueLength(bytes, bitOffset, 16, Header);
            BitHelperMSB.SetValueLength(bytes, bitOffset + 16, 8, Payload);
            return 24;
        }

        public int SerializeLSB(Span<byte> bytes, int bitOffset)
        {
            Events.Add("SerializeLSB");
            if (FailureMode == ManualFailureMode.ReturnNegativeBits)
                return -1;
            if (FailureMode == ManualFailureMode.ReturnExcessBits)
                return bytes.Length * 8 + 8;

            BitHelperLSB.SetValueLength(bytes, bitOffset, 16, Header);
            BitHelperLSB.SetValueLength(bytes, bitOffset + 16, 8, Payload);
            return 24;
        }

        public int DeserializeMSB(ReadOnlySpan<byte> bytes, int bitOffset)
        {
            Events.Add("DeserializeMSB");
            ThrowIfConfigured();
            if (FailureMode == ManualFailureMode.ReturnExcessBits)
                return bytes.Length * 8 + 8;
            if (bytes.Length * 8 - bitOffset < 24)
                BitThrowHelper.ThrowNeedMoreData("Need 3 bytes.");

            Header = BitHelperMSB.ValueLength<ushort>(bytes, bitOffset, 16);
            Payload = BitHelperMSB.ValueLength<byte>(bytes, bitOffset + 16, 8);
            return 24;
        }

        public int DeserializeLSB(ReadOnlySpan<byte> bytes, int bitOffset)
        {
            Events.Add("DeserializeLSB");
            ThrowIfConfigured();
            if (FailureMode == ManualFailureMode.ReturnExcessBits)
                return bytes.Length * 8 + 8;
            if (bytes.Length * 8 - bitOffset < 24)
                BitThrowHelper.ThrowNeedMoreData("Need 3 bytes.");

            Header = BitHelperLSB.ValueLength<ushort>(bytes, bitOffset, 16);
            Payload = BitHelperLSB.ValueLength<byte>(bytes, bitOffset + 16, 8);
            return 24;
        }

        private void ThrowIfConfigured()
        {
            switch (FailureMode)
            {
                case ManualFailureMode.ThrowCapacityDefaultReason:
                    BitThrowHelper.ThrowCapacity(nameof(Payload), 4);
                    break;
                case ManualFailureMode.ThrowCapacityCustomReason:
                    BitThrowHelper.ThrowCapacity(nameof(Payload), 4, "custom capacity error");
                    break;
                case ManualFailureMode.ThrowNeedMoreData:
                    BitThrowHelper.ThrowNeedMoreData("need more bytes");
                    break;
                case ManualFailureMode.ThrowInvalidData:
                    BitThrowHelper.ThrowInvalidData("corrupt manual data");
                    break;
                case ManualFailureMode.ThrowUserException:
                    throw new FormatException("user domain error");
            }
        }
    }

    private struct ManualStructPacket : IBitSerializable
    {
        public ushort A;
        public byte B;
        public ManualFailureMode FailureMode;
        public int BeforeDeserializeCalls;
        public int AfterDeserializeCalls;

        public int GetTotalBitLength() => 24;

        public void BeforeDeserialize(object? deserializeContext, ReadOnlySpan<byte> bytes)
        {
            BeforeDeserializeCalls++;
        }

        public void AfterDeserialize(object? deserializeContext, ReadOnlySpan<byte> bytes)
        {
            AfterDeserializeCalls++;
        }

        public int SerializeMSB(Span<byte> bytes, int bitOffset)
        {
            BinaryPrimitives.WriteUInt16BigEndian(bytes.Slice(bitOffset >> 3), A);
            bytes[(bitOffset >> 3) + 2] = B;
            return 24;
        }

        public int SerializeLSB(Span<byte> bytes, int bitOffset)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.Slice(bitOffset >> 3), A);
            bytes[(bitOffset >> 3) + 2] = B;
            return 24;
        }

        public int DeserializeMSB(ReadOnlySpan<byte> bytes, int bitOffset)
            => DeserializeMSB(bytes, bitOffset, null);

        public int DeserializeMSB(ReadOnlySpan<byte> bytes, int bitOffset, object? context)
        {
            ThrowIfConfigured();
            if (FailureMode == ManualFailureMode.ReturnExcessBits)
                return bytes.Length * 8 + 8;
            if (bytes.Length * 8 - bitOffset < 24)
                BitThrowHelper.ThrowNeedMoreData("Need 3 bytes.");

            A = BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(bitOffset >> 3));
            B = bytes[(bitOffset >> 3) + 2];
            return 24;
        }

        public int DeserializeMSBInto(ReadOnlySpan<byte> bytes, int bitOffset, object? context, bool reuseOnly)
            => DeserializeMSB(bytes, bitOffset, context);

        public int DeserializeLSB(ReadOnlySpan<byte> bytes, int bitOffset)
            => DeserializeLSB(bytes, bitOffset, null);

        public int DeserializeLSB(ReadOnlySpan<byte> bytes, int bitOffset, object? context)
        {
            ThrowIfConfigured();
            if (FailureMode == ManualFailureMode.ReturnExcessBits)
                return bytes.Length * 8 + 8;
            if (bytes.Length * 8 - bitOffset < 24)
                BitThrowHelper.ThrowNeedMoreData("Need 3 bytes.");

            A = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(bitOffset >> 3));
            B = bytes[(bitOffset >> 3) + 2];
            return 24;
        }

        public int DeserializeLSBInto(ReadOnlySpan<byte> bytes, int bitOffset, object? context, bool reuseOnly)
            => DeserializeLSB(bytes, bitOffset, context);

        private void ThrowIfConfigured()
        {
            switch (FailureMode)
            {
                case ManualFailureMode.ThrowCapacityDefaultReason:
                    BitThrowHelper.ThrowCapacity(nameof(B), 2);
                    break;
                case ManualFailureMode.ThrowNeedMoreData:
                    BitThrowHelper.ThrowNeedMoreData("struct need more");
                    break;
                case ManualFailureMode.ThrowInvalidData:
                    BitThrowHelper.ThrowInvalidData("struct invalid");
                    break;
            }
        }
    }

    private struct MinimalManualStructPacket : IBitSerializable
    {
        public ushort A;
        public byte B;
        public int GetTotalBitLength() => 24;
        public int SerializeMSB(Span<byte> bytes, int bitOffset)
        {
            BinaryPrimitives.WriteUInt16BigEndian(bytes.Slice(bitOffset >> 3), A);
            bytes[(bitOffset >> 3) + 2] = B;
            return 24;
        }
        public int SerializeLSB(Span<byte> bytes, int bitOffset)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.Slice(bitOffset >> 3), A);
            bytes[(bitOffset >> 3) + 2] = B;
            return 24;
        }
        public int DeserializeMSB(ReadOnlySpan<byte> bytes, int bitOffset)
        {
            A = BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(bitOffset >> 3));
            B = bytes[(bitOffset >> 3) + 2];
            return 24;
        }
        public int DeserializeLSB(ReadOnlySpan<byte> bytes, int bitOffset)
        {
            A = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(bitOffset >> 3));
            B = bytes[(bitOffset >> 3) + 2];
            return 24;
        }
    }

    [BitSerialize]
    public partial class RegistrySamplePacket
    {
        [BitField(16)] public ushort Id { get; set; }
        [BitField(8)] public byte Flags { get; set; }
    }

    private sealed class UnregisteredManualPacket : IBitSerializable
    {
        public int GetTotalBitLength() => 8;
        public int SerializeLSB(Span<byte> bytes, int bitOffset) => 8;
        public int SerializeMSB(Span<byte> bytes, int bitOffset) => 8;
        public int DeserializeLSB(ReadOnlySpan<byte> bytes, int bitOffset) => 8;
        public int DeserializeMSB(ReadOnlySpan<byte> bytes, int bitOffset) => 8;
    }

    #endregion

    #region Manual Class via BitSerializerDefaults (MSB & LSB)

    [Fact]
    public void ManualClass_AllEntryPoints_RoundTrip_MSB_And_LSB()
    {
        var original = new ManualClassPacket { Header = 0x1234, Payload = 0xAB };
        BitSerializerMSB.GetRequiredByteCount(original).ShouldBe(3);
        BitSerializerLSB.GetRequiredByteCount(original).ShouldBe(3);

        // MSB array + TrySerialize + Span
        byte[] msbArray = BitSerializerMSB.Serialize(original);
        msbArray.ShouldBe(new byte[] { 0x12, 0x34, 0xAB });
        original.Events.ShouldBe(new[] { "SerializeContext", "BeforeSerialize", "SerializeMSB", "AfterSerialize" });
        original.LastContext.ShouldBe("s-ctx");

        original.Events.Clear();
        byte[] msbTryBuf = new byte[6];
        msbTryBuf.AsSpan().Fill(0xEE);
        BitSerializerMSB.TrySerialize(original, msbTryBuf, out int msbWritten).ShouldBe(OperationStatus.Done);
        msbWritten.ShouldBe(3);
        msbTryBuf[..3].ShouldBe(new byte[] { 0x12, 0x34, 0xAB });
        msbTryBuf[3..].ShouldBe(new byte[] { 0xEE, 0xEE, 0xEE });
        original.LastBeforeSerializeSpanLength.ShouldBe(3);
        original.LastAfterSerializeSpanLength.ShouldBe(3);

        byte[] msbSpanBuf = new byte[6];
        msbSpanBuf.AsSpan().Fill(0xDD);
        BitSerializerMSB.Serialize(original, msbSpanBuf);
        msbSpanBuf[..3].ShouldBe(new byte[] { 0x12, 0x34, 0xAB });
        msbSpanBuf[3..].ShouldBe(new byte[] { 0xDD, 0xDD, 0xDD });
        // Compatibility Serialize(span) passes full span to hooks
        original.LastBeforeSerializeSpanLength.ShouldBe(6);
        original.LastAfterSerializeSpanLength.ShouldBe(6);

        var msbDeserialized = BitSerializerMSB.Deserialize<ManualClassPacket>(msbArray);
        msbDeserialized.Header.ShouldBe((ushort)0x1234);
        msbDeserialized.Payload.ShouldBe((byte)0xAB);
        msbDeserialized.Events.ShouldBe(new[] { "DeserializeContext", "BeforeDeserialize", "DeserializeMSB", "AfterDeserialize" });

        var msbTarget = new ManualClassPacket();
        BitSerializerMSB.TryDeserializeInto(msbArray, msbTarget, out int msbConsumed).ShouldBe(OperationStatus.Done);
        msbConsumed.ShouldBe(3);
        msbTarget.Header.ShouldBe((ushort)0x1234);
        msbTarget.Payload.ShouldBe((byte)0xAB);

        // LSB array + TrySerialize + Span + Deserialize + TryDeserializeInto
        original.Events.Clear();
        byte[] lsbArray = BitSerializerLSB.Serialize(original);
        lsbArray.ShouldBe(new byte[] { 0x34, 0x12, 0xAB });
        original.Events.ShouldBe(new[] { "SerializeContext", "BeforeSerialize", "SerializeLSB", "AfterSerialize" });

        byte[] lsbTryBuf = new byte[5];
        lsbTryBuf.AsSpan().Fill(0xEE);
        BitSerializerLSB.TrySerialize(original, lsbTryBuf, out int lsbWritten).ShouldBe(OperationStatus.Done);
        lsbWritten.ShouldBe(3);
        lsbTryBuf[..3].ShouldBe(new byte[] { 0x34, 0x12, 0xAB });
        lsbTryBuf[3..].ShouldBe(new byte[] { 0xEE, 0xEE });

        byte[] lsbSpanBuf = new byte[5];
        lsbSpanBuf.AsSpan().Fill(0xCC);
        BitSerializerLSB.Serialize(original, lsbSpanBuf);
        lsbSpanBuf[..3].ShouldBe(new byte[] { 0x34, 0x12, 0xAB });
        lsbSpanBuf[3..].ShouldBe(new byte[] { 0xCC, 0xCC });
        original.LastBeforeSerializeSpanLength.ShouldBe(5);

        var lsbDeserialized = BitSerializerLSB.Deserialize<ManualClassPacket>(lsbArray);
        lsbDeserialized.Header.ShouldBe((ushort)0x1234);
        lsbDeserialized.Payload.ShouldBe((byte)0xAB);
        lsbDeserialized.Events.ShouldBe(new[] { "DeserializeContext", "BeforeDeserialize", "DeserializeLSB", "AfterDeserialize" });

        var lsbTarget = new ManualClassPacket();
        BitSerializerLSB.TryDeserializeInto(lsbArray, lsbTarget, out int lsbConsumed).ShouldBe(OperationStatus.Done);
        lsbConsumed.ShouldBe(3);
        lsbTarget.Header.ShouldBe((ushort)0x1234);
        lsbTarget.Payload.ShouldBe((byte)0xAB);
    }

    [Fact]
    public void ManualClass_ErrorAndStatusPaths_MSB_And_LSB()
    {
        var packet = new ManualClassPacket { Header = 0x1234, Payload = 0x56 };

        // Destination too small
        BitSerializerMSB.TrySerialize(packet, new byte[2], out int wMsb).ShouldBe(OperationStatus.DestinationTooSmall);
        wMsb.ShouldBe(0);
        BitSerializerLSB.TrySerialize(packet, new byte[2], out int wLsb).ShouldBe(OperationStatus.DestinationTooSmall);
        wLsb.ShouldBe(0);

        Should.Throw<ArgumentException>(() => BitSerializerMSB.Serialize(packet, new byte[2]));
        Should.Throw<ArgumentException>(() => BitSerializerLSB.Serialize(packet, new byte[2]));

        // Invalid bitsWritten returned by manual serializer
        foreach (var badMode in new[] { ManualFailureMode.ReturnNegativeBits, ManualFailureMode.ReturnExcessBits })
        {
            var bad = new ManualClassPacket { FailureMode = badMode };
            Should.Throw<InvalidOperationException>(() => BitSerializerMSB.Serialize(bad));
            Should.Throw<InvalidOperationException>(() => BitSerializerLSB.Serialize(bad));
            Should.Throw<InvalidOperationException>(() => BitSerializerMSB.TrySerialize(bad, new byte[4], out _));
            Should.Throw<InvalidOperationException>(() => BitSerializerLSB.TrySerialize(bad, new byte[4], out _));
        }

        // Null destination on TryDeserializeInto
        Should.Throw<ArgumentNullException>(() => BitSerializerMSB.TryDeserializeInto<ManualClassPacket>(new byte[3], null!, out _));
        Should.Throw<ArgumentNullException>(() => BitSerializerLSB.TryDeserializeInto<ManualClassPacket>(new byte[3], null!, out _));

        // DeserializeRoot wraps NeedMoreData into InvalidDataException
        Should.Throw<InvalidDataException>(() => BitSerializerMSB.Deserialize<ManualClassPacket>(new byte[2]));
        Should.Throw<InvalidDataException>(() => BitSerializerLSB.Deserialize<ManualClassPacket>(new byte[2]));

        // TryDeserializeInto status mapping (MSB & LSB)
        byte[] valid = { 0x12, 0x34, 0x56 };

        var capDefault = new ManualClassPacket { FailureMode = ManualFailureMode.ThrowCapacityDefaultReason };
        BitSerializerMSB.TryDeserializeInto(valid, capDefault, out _).ShouldBe(OperationStatus.DestinationTooSmall);
        BitSerializerLSB.TryDeserializeInto(valid, capDefault, out _).ShouldBe(OperationStatus.DestinationTooSmall);

        var capCustom = new ManualClassPacket { FailureMode = ManualFailureMode.ThrowCapacityCustomReason };
        BitSerializerMSB.TryDeserializeInto(valid, capCustom, out _).ShouldBe(OperationStatus.DestinationTooSmall);
        BitSerializerLSB.TryDeserializeInto(valid, capCustom, out _).ShouldBe(OperationStatus.DestinationTooSmall);

        var needMore = new ManualClassPacket { FailureMode = ManualFailureMode.ThrowNeedMoreData };
        BitSerializerMSB.TryDeserializeInto(valid, needMore, out _).ShouldBe(OperationStatus.NeedMoreData);
        BitSerializerLSB.TryDeserializeInto(valid, needMore, out _).ShouldBe(OperationStatus.NeedMoreData);

        var excessBits = new ManualClassPacket { FailureMode = ManualFailureMode.ReturnExcessBits };
        BitSerializerMSB.TryDeserializeInto(valid, excessBits, out _).ShouldBe(OperationStatus.NeedMoreData);
        BitSerializerLSB.TryDeserializeInto(valid, excessBits, out _).ShouldBe(OperationStatus.NeedMoreData);

        var invalidData = new ManualClassPacket { FailureMode = ManualFailureMode.ThrowInvalidData };
        BitSerializerMSB.TryDeserializeInto(valid, invalidData, out _).ShouldBe(OperationStatus.InvalidData);
        BitSerializerLSB.TryDeserializeInto(valid, invalidData, out _).ShouldBe(OperationStatus.InvalidData);

        // User domain exceptions propagate
        var userErr = new ManualClassPacket { FailureMode = ManualFailureMode.ThrowUserException };
        Should.Throw<FormatException>(() => BitSerializerMSB.TryDeserializeInto(valid, userErr, out _));
        Should.Throw<FormatException>(() => BitSerializerLSB.TryDeserializeInto(valid, userErr, out _));
    }

    #endregion

    #region Manual Struct via BitSerializerDefaults (Non-Boxing Struct Paths)

    [Fact]
    public void ManualStruct_DeserializeAndTryDeserialize_UpdatesByRef_MSB_And_LSB()
    {
        var original = new ManualStructPacket { A = 0x5678, B = 0x9A };

        // MSB
        byte[] msbBytes = BitSerializerMSB.Serialize(original);
        msbBytes.ShouldBe(new byte[] { 0x56, 0x78, 0x9A });

        var msbDeserialized = BitSerializerMSB.Deserialize<ManualStructPacket>(msbBytes);
        msbDeserialized.A.ShouldBe((ushort)0x5678);
        msbDeserialized.B.ShouldBe((byte)0x9A);
        msbDeserialized.BeforeDeserializeCalls.ShouldBe(1);
        msbDeserialized.AfterDeserializeCalls.ShouldBe(1);

        var msbRef = new ManualStructPacket();
        BitSerializerMSB.TryDeserialize(msbBytes, ref msbRef, out int msbConsumed).ShouldBe(OperationStatus.Done);
        msbConsumed.ShouldBe(3);
        msbRef.A.ShouldBe((ushort)0x5678);
        msbRef.B.ShouldBe((byte)0x9A);
        msbRef.BeforeDeserializeCalls.ShouldBe(1);
        msbRef.AfterDeserializeCalls.ShouldBe(1);

        // LSB
        byte[] lsbBytes = BitSerializerLSB.Serialize(original);
        lsbBytes.ShouldBe(new byte[] { 0x78, 0x56, 0x9A });

        var lsbDeserialized = BitSerializerLSB.Deserialize<ManualStructPacket>(lsbBytes);
        lsbDeserialized.A.ShouldBe((ushort)0x5678);
        lsbDeserialized.B.ShouldBe((byte)0x9A);
        lsbDeserialized.BeforeDeserializeCalls.ShouldBe(1);
        lsbDeserialized.AfterDeserializeCalls.ShouldBe(1);

        var lsbRef = new ManualStructPacket();
        BitSerializerLSB.TryDeserialize(lsbBytes, ref lsbRef, out int lsbConsumed).ShouldBe(OperationStatus.Done);
        lsbConsumed.ShouldBe(3);
        lsbRef.A.ShouldBe((ushort)0x5678);
        lsbRef.B.ShouldBe((byte)0x9A);
        lsbRef.BeforeDeserializeCalls.ShouldBe(1);
        lsbRef.AfterDeserializeCalls.ShouldBe(1);
    }

    [Fact]
    public void ManualStruct_ErrorPaths_MSB_And_LSB()
    {
        // Short buffer in Deserialize<T> -> InvalidDataException
        Should.Throw<InvalidDataException>(() => BitSerializerMSB.Deserialize<ManualStructPacket>(new byte[1]));
        Should.Throw<InvalidDataException>(() => BitSerializerLSB.Deserialize<ManualStructPacket>(new byte[1]));

        byte[] valid = { 0x11, 0x22, 0x33 };

        // Capacity -> DestinationTooSmall
        var cap = new ManualStructPacket { FailureMode = ManualFailureMode.ThrowCapacityDefaultReason };
        BitSerializerMSB.TryDeserialize(valid, ref cap, out _).ShouldBe(OperationStatus.DestinationTooSmall);
        BitSerializerLSB.TryDeserialize(valid, ref cap, out _).ShouldBe(OperationStatus.DestinationTooSmall);

        // NeedMoreData (exception & excess bits)
        var need = new ManualStructPacket { FailureMode = ManualFailureMode.ThrowNeedMoreData };
        BitSerializerMSB.TryDeserialize(valid, ref need, out _).ShouldBe(OperationStatus.NeedMoreData);
        BitSerializerLSB.TryDeserialize(valid, ref need, out _).ShouldBe(OperationStatus.NeedMoreData);

        var excess = new ManualStructPacket { FailureMode = ManualFailureMode.ReturnExcessBits };
        BitSerializerMSB.TryDeserialize(valid, ref excess, out _).ShouldBe(OperationStatus.NeedMoreData);
        BitSerializerLSB.TryDeserialize(valid, ref excess, out _).ShouldBe(OperationStatus.NeedMoreData);

        // InvalidData
        var invalid = new ManualStructPacket { FailureMode = ManualFailureMode.ThrowInvalidData };
        BitSerializerMSB.TryDeserialize(valid, ref invalid, out _).ShouldBe(OperationStatus.InvalidData);
        BitSerializerLSB.TryDeserialize(valid, ref invalid, out _).ShouldBe(OperationStatus.InvalidData);
    }

    [Fact]
    public void MinimalManualStruct_Deserialize_DoesNotLoseMutationsToDimBoxing()
    {
        var src = new MinimalManualStructPacket { A = 0x5678, B = 0x9A };

        // MSB Deserialize & TryDeserialize
        byte[] msbBytes = BitSerializerMSB.Serialize(src);
        msbBytes.ShouldBe(new byte[] { 0x56, 0x78, 0x9A });

        var msb = BitSerializerMSB.Deserialize<MinimalManualStructPacket>(msbBytes);
        msb.A.ShouldBe((ushort)0x5678);
        msb.B.ShouldBe((byte)0x9A);

        var msbRef = default(MinimalManualStructPacket);
        BitSerializerMSB.TryDeserialize(msbBytes, ref msbRef, out int msbConsumed).ShouldBe(OperationStatus.Done);
        msbConsumed.ShouldBe(3);
        msbRef.A.ShouldBe((ushort)0x5678);
        msbRef.B.ShouldBe((byte)0x9A);

        // LSB Deserialize & TryDeserialize
        byte[] lsbBytes = BitSerializerLSB.Serialize(src);
        lsbBytes.ShouldBe(new byte[] { 0x78, 0x56, 0x9A });

        var lsb = BitSerializerLSB.Deserialize<MinimalManualStructPacket>(lsbBytes);
        lsb.A.ShouldBe((ushort)0x5678);
        lsb.B.ShouldBe((byte)0x9A);

        var lsbRef = default(MinimalManualStructPacket);
        BitSerializerLSB.TryDeserialize(lsbBytes, ref lsbRef, out int lsbConsumed).ShouldBe(OperationStatus.Done);
        lsbConsumed.ShouldBe(3);
        lsbRef.A.ShouldBe((ushort)0x5678);
        lsbRef.B.ShouldBe((byte)0x9A);

        // Verify ManualStructTraits<T> avoids DIM boxing on hot TryDeserialize path (0 bytes allocated)
        _ = BitSerializerMSB.TryDeserialize(msbBytes, ref msbRef, out _);
        _ = BitSerializerLSB.TryDeserialize(lsbBytes, ref lsbRef, out _);
        OperationStatus s1 = default, s2 = default;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            s1 = BitSerializerMSB.TryDeserialize(msbBytes, ref msbRef, out _);
            s2 = BitSerializerLSB.TryDeserialize(lsbBytes, ref lsbRef, out _);
        }
        long after = GC.GetAllocatedBytesForCurrentThread();
        s1.ShouldBe(OperationStatus.Done);
        s2.ShouldBe(OperationStatus.Done);
        (after - before).ShouldBe(0L);
    }

    #endregion

    #region BitSerializerRegistry & Non-Generic Type APIs

    [Fact]
    public void NonGenericRegistryApis_MSB_And_LSB_RoundTrip()
    {
        var packet = new RegistrySamplePacket { Id = 0x1234, Flags = 0x5A };

        // MSB: Serialize(object, Type) & Deserialize(byte[]/ReadOnlySpan, Type)
        byte[] msbBytes = BitSerializerMSB.Serialize(packet, typeof(RegistrySamplePacket));
        msbBytes.ShouldBe(new byte[] { 0x12, 0x34, 0x5A });

        byte[] msbSpan = new byte[5];
        msbSpan.AsSpan().Fill(0xFE);
        BitSerializerMSB.Serialize(packet, typeof(RegistrySamplePacket), msbSpan);
        msbSpan[..3].ShouldBe(new byte[] { 0x12, 0x34, 0x5A });
        msbSpan[3..].ShouldBe(new byte[] { 0xFE, 0xFE });

        var msbObjFromArray = BitSerializerMSB.Deserialize(msbBytes, typeof(RegistrySamplePacket));
        var msbTyped = msbObjFromArray.ShouldBeOfType<RegistrySamplePacket>();
        msbTyped.Id.ShouldBe((ushort)0x1234);
        msbTyped.Flags.ShouldBe((byte)0x5A);

        var msbObjFromSpan = BitSerializerMSB.Deserialize((ReadOnlySpan<byte>)msbBytes, typeof(RegistrySamplePacket));
        msbObjFromSpan.ShouldBeOfType<RegistrySamplePacket>().Id.ShouldBe((ushort)0x1234);

        // LSB: Serialize(object, Type), Serialize(object, Type, Span) & Deserialize(byte[]/ReadOnlySpan, Type)
        byte[] lsbBytes = BitSerializerLSB.Serialize(packet, typeof(RegistrySamplePacket));
        lsbBytes.ShouldBe(new byte[] { 0x34, 0x12, 0x5A });

        byte[] lsbSpan = new byte[5];
        lsbSpan.AsSpan().Fill(0xFD);
        BitSerializerLSB.Serialize(packet, typeof(RegistrySamplePacket), lsbSpan);
        lsbSpan[..3].ShouldBe(new byte[] { 0x34, 0x12, 0x5A });
        lsbSpan[3..].ShouldBe(new byte[] { 0xFD, 0xFD });

        var lsbObjFromArray = BitSerializerLSB.Deserialize(lsbBytes, typeof(RegistrySamplePacket));
        var lsbTyped = lsbObjFromArray.ShouldBeOfType<RegistrySamplePacket>();
        lsbTyped.Id.ShouldBe((ushort)0x1234);
        lsbTyped.Flags.ShouldBe((byte)0x5A);

        var lsbObjFromSpan = BitSerializerLSB.Deserialize((ReadOnlySpan<byte>)lsbBytes, typeof(RegistrySamplePacket));
        lsbObjFromSpan.ShouldBeOfType<RegistrySamplePacket>().Id.ShouldBe((ushort)0x1234);
    }

    [Fact]
    public void NonGenericRegistryApis_UnregisteredType_ThrowsInvalidOperation()
    {
        var unregistered = new UnregisteredManualPacket();
        byte[] buf = new byte[4];

        Should.Throw<InvalidOperationException>(() => BitSerializerMSB.Serialize(unregistered, typeof(UnregisteredManualPacket)));
        Should.Throw<InvalidOperationException>(() => BitSerializerMSB.Serialize(unregistered, typeof(UnregisteredManualPacket), buf));
        Should.Throw<InvalidOperationException>(() => BitSerializerMSB.Deserialize(buf, typeof(UnregisteredManualPacket)));
        Should.Throw<InvalidOperationException>(() => BitSerializerMSB.Deserialize((ReadOnlySpan<byte>)buf, typeof(UnregisteredManualPacket)));

        Should.Throw<InvalidOperationException>(() => BitSerializerLSB.Serialize(unregistered, typeof(UnregisteredManualPacket)));
        Should.Throw<InvalidOperationException>(() => BitSerializerLSB.Serialize(unregistered, typeof(UnregisteredManualPacket), buf));
        Should.Throw<InvalidOperationException>(() => BitSerializerLSB.Deserialize(buf, typeof(UnregisteredManualPacket)));
        Should.Throw<InvalidOperationException>(() => BitSerializerLSB.Deserialize((ReadOnlySpan<byte>)buf, typeof(UnregisteredManualPacket)));
    }

    [Fact]
    public void Registry_ManualRegistration_EnablesNonGenericDispatch()
    {
        BitSerializerRegistry.Register<ManualClassPacket>();

        var src = new ManualClassPacket { Header = 0xABCD, Payload = 0x77 };
        byte[] bytes = BitSerializerMSB.Serialize(src, typeof(ManualClassPacket));
        bytes.ShouldBe(new byte[] { 0xAB, 0xCD, 0x77 });

        var dst = BitSerializerMSB.Deserialize(bytes, typeof(ManualClassPacket)).ShouldBeOfType<ManualClassPacket>();
        dst.Header.ShouldBe((ushort)0xABCD);
        dst.Payload.ShouldBe((byte)0x77);
    }

    #endregion
}
