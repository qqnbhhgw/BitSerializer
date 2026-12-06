using Microsoft.CodeAnalysis;
using Shouldly;

namespace BitSerializer.Generator.Tests;

/// <summary>
/// Covers all active compile-time diagnostics emitted by BitSerializerGenerator / TypeAnalyzer
/// (BITS005–BITS063, excluding analyzer-only BITS009/BITS014 and currently unused BITS001–BITS004/BITS008).
/// </summary>
public class GeneratorDiagnosticTests
{
    [Fact]
    public void BITS005_TypeMustBePartial()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize]
            public class NotPartial { [BitField(8)] public byte A { get; set; } }
            """, "BITS005");
    }

    [Theory]
    [InlineData("public decimal Unsupported { get; set; }")]
    [InlineData("public System.Guid Unsupported { get; set; }")]
    [InlineData("public PlainClass Nested { get; set; } = new();")]
    [InlineData("[BitFieldCount(2)] public PlainClass[] Items { get; set; } = System.Array.Empty<PlainClass>();")]
    public void BITS006_UnsupportedOrNonBitSerializableMember(string memberDecl)
    {
        GeneratorTestHarness.AssertDiagnostic($$"""
            using BitSerializer;
            public class PlainClass { public int X { get; set; } }
            [BitSerialize]
            public partial class BadPacket
            {
                [BitField] {{memberDecl}}
            }
            """, "BITS006");
    }

    [Fact]
    public void BITS007_PolymorphicMissingRelated()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize] public partial class Base { }
            [BitSerialize] public partial class Sub : Base { [BitField(8)] public byte X { get; set; } }
            [BitSerialize]
            public partial class BadPoly
            {
                [BitField, BitPoly(1, typeof(Sub))] public Base Body { get; set; } = new Sub();
            }
            """, "BITS007");
    }

    [Fact]
    public void BITS010_FixedStringMustBeString()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize]
            public partial class Bad { [BitFixedString(4)] public int NotString { get; set; } }
            """, "BITS010");
    }

    [Fact]
    public void BITS011_TerminatedStringMustBeString()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize]
            public partial class Bad { [BitTerminatedString] public int NotString { get; set; } }
            """, "BITS011");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-4)]
    public void BITS012_FixedStringInvalidLength(int byteLength)
    {
        GeneratorTestHarness.AssertDiagnostic($$"""
            using BitSerializer;
            [BitSerialize]
            public partial class Bad { [BitFixedString({{byteLength}})] public string Name { get; set; } = ""; }
            """, "BITS012");
    }

    [Fact]
    public void BITS013_TypeParameterMissingNewConstraint()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize] public partial class PayloadBase { }
            public abstract class BaseHolder<T> where T : PayloadBase
            {
                [BitField] public T Data { get; set; } = default!;
            }
            [BitSerialize]
            public partial class BadGeneric<T> where T : PayloadBase
            {
                [BitField] public T Data { get; set; } = default!;
            }
            """, "BITS013");
    }

    [Theory]
    [InlineData("MissingField")]
    [InlineData("NotACrc")]
    public void BITS015_CrcTargetFieldNotFound(string target)
    {
        GeneratorTestHarness.AssertDiagnostic($$"""
            using BitSerializer;
            [BitSerialize]
            public partial class BadCrc
            {
                [BitField(8), BitCrcInclude("{{target}}")] public byte Data { get; set; }
                [BitField(16)] public ushort NotACrc { get; set; }
            }
            """, "BITS015");
    }

    [Fact]
    public void BITS016_CrcAlgorithmInvalid_NotAlgorithmOrNoPublicCtor()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            public class NotAnAlgo { }
            [BitSerialize]
            public partial class Bad1
            {
                [BitField(8), BitCrcInclude(nameof(Crc))] public byte Data { get; set; }
                [BitField(16), BitCrc(typeof(NotAnAlgo))] public ushort Crc { get; set; }
            }
            """, "BITS016");

        GeneratorTestHarness.AssertDiagnostic("""
            using System;
            using BitSerializer;
            public class PrivateCtorAlgo : IBitCrcAlgorithm
            {
                private PrivateCtorAlgo() { }
                public int BitWidth => 16;
                public ulong Result => 0;
                public void Reset(ulong initialValue) { }
                public void Update(ReadOnlySpan<byte> data) { }
            }
            [BitSerialize]
            public partial class Bad2
            {
                [BitField(8), BitCrcInclude(nameof(Crc))] public byte Data { get; set; }
                [BitField(16), BitCrc(typeof(PrivateCtorAlgo))] public ushort Crc { get; set; }
            }
            """, "BITS016");
    }

    [Fact]
    public void BITS017_CrcIncludeRangeInvalid_NonContiguousAndMisaligned()
    {
        // Non-contiguous included fields
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            using BitSerializer.CrcAlgorithms;
            [BitSerialize]
            public partial class NonContiguous
            {
                [BitField(8), BitCrcInclude(nameof(Crc))] public byte A { get; set; }
                [BitField(8)] public byte Gap { get; set; }
                [BitField(8), BitCrcInclude(nameof(Crc))] public byte B { get; set; }
                [BitField(16), BitCrc(typeof(CrcCcitt))] public ushort Crc { get; set; }
            }
            """, "BITS017");

        // Included range starts on non-byte boundary
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            using BitSerializer.CrcAlgorithms;
            [BitSerialize]
            public partial class MisalignedStart
            {
                [BitField(3)] public byte Prefix { get; set; }
                [BitField(5), BitCrcInclude(nameof(Crc))] public byte A { get; set; }
                [BitField(16), BitCrc(typeof(CrcCcitt))] public ushort Crc { get; set; }
            }
            """, "BITS017");

        // Dynamic list with sub-byte element inside CRC range
        GeneratorTestHarness.AssertDiagnostic("""
            using System.Collections.Generic;
            using BitSerializer;
            using BitSerializer.CrcAlgorithms;
            [BitSerialize]
            public partial class SubByteListInCrc
            {
                [BitField(8), BitCrcInclude(nameof(Crc))] public byte Count { get; set; }
                [BitField(4), BitFieldRelated(nameof(Count)), BitCrcInclude(nameof(Crc))] public List<byte> Nibbles { get; set; } = new();
                [BitField(16), BitCrc(typeof(CrcCcitt))] public ushort Crc { get; set; }
            }
            """, "BITS017");
    }

    [Fact]
    public void BITS018_CrcFieldMustBeByteAligned()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            using BitSerializer.CrcAlgorithms;
            [BitSerialize]
            public partial class MisalignedCrcOffset
            {
                [BitField(8), BitCrcInclude(nameof(Crc))] public byte A { get; set; }
                [BitField(3)] public byte Pad { get; set; }
                [BitField(16), BitCrc(typeof(CrcCcitt))] public ushort Crc { get; set; }
            }
            """, "BITS018");

        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            using BitSerializer.CrcAlgorithms;
            [BitSerialize]
            public partial class NonByteMultipleCrcWidth
            {
                [BitField(8), BitCrcInclude(nameof(Crc))] public byte A { get; set; }
                [BitField(12), BitCrc(typeof(CrcCcitt))] public ushort Crc { get; set; }
            }
            """, "BITS018");
    }

    [Fact]
    public void BITS019_ConsumeRemainingMustBeLastAndPrimitive()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using System;
            using BitSerializer;
            [BitSerialize]
            public partial class NotLast
            {
                [BitField, BitFieldConsumeRemaining] public byte[] Tail { get; set; } = Array.Empty<byte>();
                [BitField(8)] public byte After { get; set; }
            }
            """, "BITS019");

        GeneratorTestHarness.AssertDiagnostic("""
            using System;
            using BitSerializer;
            [BitSerialize] public partial class Item { [BitField(8)] public byte X { get; set; } }
            [BitSerialize]
            public partial class NonPrimitive
            {
                [BitField, BitFieldConsumeRemaining] public Item[] Tail { get; set; } = Array.Empty<Item>();
            }
            """, "BITS019");
    }

    [Fact]
    public void BITS020_PadIfShortMustBePrimitiveElement()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using System;
            using BitSerializer;
            [BitSerialize] public partial class Item { [BitField(8)] public byte X { get; set; } }
            [BitSerialize]
            public partial class BadPad
            {
                [BitField, BitFieldCount(2, PadIfShort = true)] public Item[] Items { get; set; } = Array.Empty<Item>();
            }
            """, "BITS020");
    }

    [Fact]
    public void BITS021_CrcFieldCannotCombineWithRelated()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            using BitSerializer.CrcAlgorithms;
            public class IdentityConv : IBitFieldValueConverter
            {
                public static object OnSerializeConvert(object v) => v;
                public static object OnDeserializeConvert(object v) => v;
            }
            [BitSerialize]
            public partial class BadCrcRelated
            {
                [BitField(8), BitCrcInclude(nameof(Crc))] public byte A { get; set; }
                [BitField(16), BitCrc(typeof(CrcCcitt)), BitFieldRelated(null, typeof(IdentityConv))] public ushort Crc { get; set; }
            }
            """, "BITS021");
    }

    [Fact]
    public void BITS022_CrcInTypeWithDynamicBase()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            using BitSerializer.CrcAlgorithms;
            [BitSerialize]
            public partial class DynamicBase
            {
                [BitTerminatedString] public string Name { get; set; } = "";
            }
            [BitSerialize]
            public partial class DerivedWithCrc : DynamicBase
            {
                [BitField(8), BitCrcInclude(nameof(Crc))] public byte A { get; set; }
                [BitField(16), BitCrc(typeof(CrcCcitt))] public ushort Crc { get; set; }
            }
            """, "BITS022");
    }

    [Fact]
    public void BITS023_ExplicitBitLengthOnVariableContent_EmitsWarningAndStillCompiles()
    {
        const string source = """
            using BitSerializer;
            [BitSerialize] public partial class DynInner { [BitTerminatedString] public string S { get; set; } = ""; }
            [BitSerialize]
            public partial class FixedSlotOuter
            {
                [BitField(64)] public DynInner Inner { get; set; } = new();
            }
            """;

        GeneratorTestHarness.AssertDiagnostic(source, "BITS023", DiagnosticSeverity.Warning);
        GeneratorTestHarness.AssertCompilesCleanly(source, allowWarnings: true);
    }

    [Fact]
    public void BITS024_ByteLengthConverterMissingDirection()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using System;
            using BitSerializer;
            public class SerializeOnlyConv : IBitFieldValueConverter
            {
                public static object OnSerializeConvert(object v) => v;
            }
            [BitSerialize]
            public partial class BadConv1
            {
                [BitField(16)] public ushort Len { get; set; }
                [BitField, BitFieldRelated(nameof(Len), ValueConverterType = typeof(SerializeOnlyConv), RelationKind = BitRelationKind.ByteLength)]
                public byte[] Data { get; set; } = Array.Empty<byte>();
            }
            """, "BITS024");

        GeneratorTestHarness.AssertDiagnostic("""
            using System;
            using BitSerializer;
            public class DeserializeOnlyConv : IBitFieldValueConverter
            {
                public static object OnDeserializeConvert(object v) => v;
            }
            [BitSerialize]
            public partial class BadConv2
            {
                [BitField(16)] public ushort Len { get; set; }
                [BitField, BitFieldRelated(nameof(Len), ValueConverterType = typeof(DeserializeOnlyConv), RelationKind = BitRelationKind.ByteLength)]
                public byte[] Data { get; set; } = Array.Empty<byte>();
            }
            """, "BITS024");
    }

    [Fact]
    public void BITS025_ByteLengthConflictsWithFixedOrConsume()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using System;
            using BitSerializer;
            [BitSerialize]
            public partial class Bad1
            {
                [BitField(16)] public ushort Len { get; set; }
                [BitField, BitFieldCount(4), BitFieldRelated(nameof(Len), RelationKind = BitRelationKind.ByteLength)]
                public byte[] Data { get; set; } = Array.Empty<byte>();
            }
            """, "BITS025");

        GeneratorTestHarness.AssertDiagnostic("""
            using System;
            using BitSerializer;
            [BitSerialize]
            public partial class Bad2
            {
                [BitField(16)] public ushort Len { get; set; }
                [BitField, BitFieldConsumeRemaining, BitFieldRelated(nameof(Len), RelationKind = BitRelationKind.ByteLength)]
                public byte[] Data { get; set; } = Array.Empty<byte>();
            }
            """, "BITS025");
    }

    [Fact]
    public void BITS026_ByteLengthElementNotByteAligned()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using System.Collections.Generic;
            using BitSerializer;
            [BitSerialize]
            public partial class BadElemWidth
            {
                [BitField(16)] public ushort Len { get; set; }
                [BitField(4), BitFieldRelated(nameof(Len), RelationKind = BitRelationKind.ByteLength)]
                public List<byte> Nibbles { get; set; } = new();
            }
            """, "BITS026");
    }

    [Fact]
    public void BITS027_ByteLengthRequiresListOrNested()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize]
            public partial class BadScalarByteLength
            {
                [BitField(16)] public ushort Len { get; set; }
                [BitField(16), BitFieldRelated(nameof(Len), RelationKind = BitRelationKind.ByteLength)]
                public ushort Scalar { get; set; }
            }
            """, "BITS027");
    }

    [Fact]
    public void BITS028_FieldEndianRequiresByteAlignedScalar()
    {
        // Unaligned bit offset
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize]
            public partial class UnalignedOffset
            {
                [BitField(4)] public byte Prefix { get; set; }
                [BitField(16, Endian = BitEndian.Little)] public ushort Val { get; set; }
            }
            """, "BITS028");

        // Non-byte-multiple width (12 bits)
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize]
            public partial class NonByteWidth
            {
                [BitField(12, Endian = BitEndian.Little)] public ushort Val { get; set; }
            }
            """, "BITS028");
    }

    [Fact]
    public void BITS029_CrcWholeBufferConflictsWithInclude()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            using BitSerializer.CrcAlgorithms;
            [BitSerialize]
            public partial class Conflict
            {
                [BitField(8), BitCrcInclude(nameof(Crc))] public byte A { get; set; }
                [BitField(16), BitCrc(typeof(CrcCcitt), WholeBuffer = true, SkipTailBytes = 2)] public ushort Crc { get; set; }
            }
            """, "BITS029");
    }

    [Theory]
    [InlineData(-1, 2)]
    [InlineData(0, -1)]
    public void BITS030_CrcWholeBufferSkipNegative(int skipHead, int skipTail)
    {
        GeneratorTestHarness.AssertDiagnostic($$"""
            using BitSerializer;
            using BitSerializer.CrcAlgorithms;
            [BitSerialize]
            public partial class NegSkip
            {
                [BitField(8)] public byte A { get; set; }
                [BitField(16), BitCrc(typeof(CrcCcitt), WholeBuffer = true, SkipHeadBytes = {{skipHead}}, SkipTailBytes = {{skipTail}})]
                public ushort Crc { get; set; }
            }
            """, "BITS030");
    }

    [Fact]
    public void BITS031_BITS032_BITS036_BITS038_BITS039_LengthPrefixStringDiagnostics()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize] public partial class Bad31 { [BitLengthPrefixString(16)] public int NotStr { get; set; } }
            """, "BITS031");

        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize] public partial class Bad32 { [BitLengthPrefixString(12)] public string S { get; set; } = ""; }
            """, "BITS032");

        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize] public partial class Bad36 { [BitLengthPrefixString(16, MaxBytes = -1)] public string S { get; set; } = ""; }
            """, "BITS036");

        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize]
            public partial class Bad38
            {
                [BitField(3)] public byte Prefix { get; set; }
                [BitLengthPrefixString(8)] public string S { get; set; } = "";
            }
            """, "BITS038");

        GeneratorTestHarness.AssertDiagnostic("""
            using System.Collections.Generic;
            using BitSerializer;
            [BitSerialize]
            public partial class Bad39
            {
                [BitField(8)] public byte Count { get; set; }
                [BitField(4), BitFieldRelated(nameof(Count))] public List<byte> Nibbles { get; set; } = new();
                [BitLengthPrefixString(8)] public string S { get; set; } = "";
            }
            """, "BITS039");
    }

    [Fact]
    public void BITS033_FieldEndianAfterDynamicContent()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using System.Collections.Generic;
            using BitSerializer;
            [BitSerialize]
            public partial class Bad33
            {
                [BitField(8)] public byte Count { get; set; }
                [BitField(4), BitFieldRelated(nameof(Count))] public List<byte> Nibbles { get; set; } = new();
                [BitField(16, Endian = BitEndian.Little)] public ushort Val { get; set; }
            }
            """, "BITS033");
    }

    [Fact]
    public void BITS034_CrcWholeBufferDoesNotCoverCrcField()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            using BitSerializer.CrcAlgorithms;
            [BitSerialize]
            public partial class Bad34
            {
                [BitField(8)] public byte A { get; set; }
                [BitField(16), BitCrc(typeof(CrcCcitt), WholeBuffer = true, SkipTailBytes = 1)] public ushort Crc { get; set; }
            }
            """, "BITS034");
    }

    [Fact]
    public void BITS035_CrcWholeBufferDynamicOnBothSides()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            using BitSerializer.CrcAlgorithms;
            [BitSerialize]
            public partial class Bad35
            {
                [BitTerminatedString] public string Head { get; set; } = "";
                [BitField(16), BitCrc(typeof(CrcCcitt), WholeBuffer = true, SkipTailBytes = 2)] public ushort Crc { get; set; }
                [BitTerminatedString] public string Tail { get; set; } = "";
            }
            """, "BITS035");
    }

    [Fact]
    public void BITS037_FieldEndianOutOfRange()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize]
            public partial class Bad37
            {
                [BitField(16, Endian = (BitEndian)99)] public ushort Val { get; set; }
            }
            """, "BITS037");
    }

    [Fact]
    public void BITS040_And_BITS041_NestedEndianAlignmentGuards()
    {
        // Replaces the manually-toggled #if BITS038_REPRO in BitSerializerPerFieldEndianTests.cs!
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize]
            public partial class InnerLe { [BitField(16, Endian = BitEndian.Little)] public ushort Value { get; set; } }
            [BitSerialize]
            public partial class OuterUnaligned
            {
                [BitField(4)] public byte Prefix { get; set; }
                [BitField] public InnerLe Inner { get; set; } = new();
            }
            """, "BITS040");

        GeneratorTestHarness.AssertDiagnostic("""
            using System;
            using System.Collections.Generic;
            using BitSerializer;
            public class ManualItem : IBitSerializable
            {
                public int GetTotalBitLength() => 16;
                public int SerializeLSB(Span<byte> b, int o) => 16;
                public int SerializeMSB(Span<byte> b, int o) => 16;
                public int DeserializeLSB(ReadOnlySpan<byte> b, int o) => 16;
                public int DeserializeMSB(ReadOnlySpan<byte> b, int o) => 16;
            }
            [BitSerialize]
            public partial class InnerLe { [BitField(16, Endian = BitEndian.Little)] public ushort Value { get; set; } }
            [BitSerialize]
            public partial class OuterAfterDynamic
            {
                [BitField, BitFieldCount(2)] public List<ManualItem> Items { get; set; } = new();
                [BitField] public InnerLe Inner { get; set; } = new();
            }
            """, "BITS041");
    }

    [Fact]
    public void BITS042_BITS043_BITS044_BITS045_FieldValueDiagnostics()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize] public partial class Inner { [BitField(8)] public byte X { get; set; } }
            [BitSerialize] public partial class Bad42 { [BitField, BitFieldValue(1)] public Inner Obj { get; set; } = new(); }
            """, "BITS042");

        // Unsigned overflow (16 doesn't fit in 4 bits) and signed overflow (-9 doesn't fit in 4-bit sbyte)
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize] public partial class Bad43Unsigned { [BitField(4), BitFieldValue(16)] public byte X { get; set; } }
            """, "BITS043");
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize] public partial class Bad43Signed { [BitField(4), BitFieldValue(-9)] public sbyte X { get; set; } }
            """, "BITS043");

        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            using BitSerializer.CrcAlgorithms;
            [BitSerialize]
            public partial class Bad44
            {
                [BitField(8), BitCrcInclude(nameof(Crc))] public byte A { get; set; }
                [BitField(16), BitCrc(typeof(CrcCcitt)), BitFieldValue(0x1234)] public ushort Crc { get; set; }
            }
            """, "BITS044");

        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize] public partial class Bad45 { [BitField(8), BitFieldValue("not-an-int")] public byte X { get; set; } }
            """, "BITS045");
    }

    [Fact]
    public void BITS046_To_BITS050_LengthFieldStringDiagnostics()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize]
            public partial class Bad46
            {
                [BitField(8)] public byte Len { get; set; }
                [BitLengthFieldString(nameof(Len))] public int NotStr { get; set; }
            }
            """, "BITS046");

        // Target missing or declared AFTER the string
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize]
            public partial class Bad47Missing
            {
                [BitLengthFieldString("Nope")] public string S { get; set; } = "";
            }
            """, "BITS047");

        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize]
            public partial class Bad47After
            {
                [BitLengthFieldString(nameof(Len))] public string S { get; set; } = "";
                [BitField(8)] public byte Len { get; set; }
            }
            """, "BITS047");

        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize]
            public partial class Bad48
            {
                [BitField(8)] public byte Len { get; set; }
                [BitField(3)] public byte Pad { get; set; }
                [BitLengthFieldString(nameof(Len))] public string S { get; set; } = "";
            }
            """, "BITS048");

        GeneratorTestHarness.AssertDiagnostic("""
            using System.Collections.Generic;
            using BitSerializer;
            [BitSerialize]
            public partial class Bad49
            {
                [BitField(8)] public byte Len { get; set; }
                [BitField(8)] public byte Count { get; set; }
                [BitField(4), BitFieldRelated(nameof(Count))] public List<byte> Nibbles { get; set; } = new();
                [BitLengthFieldString(nameof(Len))] public string S { get; set; } = "";
            }
            """, "BITS049");

        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize]
            public partial class Bad50
            {
                [BitField(8)] public byte Len { get; set; }
                [BitLengthFieldString(nameof(Len), MaxBytes = -5)] public string S { get; set; } = "";
            }
            """, "BITS050");
    }

    [Fact]
    public void BITS051_To_BITS055_ByteLengthNestedAndCarrierDiagnostics()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize] public partial class UnalignedNested { [BitField(5)] public byte X { get; set; } }
            [BitSerialize]
            public partial class Bad51
            {
                [BitField(8)] public byte Len { get; set; }
                [BitField, BitFieldRelated(nameof(Len), RelationKind = BitRelationKind.ByteLength)]
                public UnalignedNested Inner { get; set; } = new();
            }
            """, "BITS051");

        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize] public partial class AlignedNested { [BitField(8)] public byte X { get; set; } }
            [BitSerialize]
            public partial class Bad52
            {
                [BitField, BitFieldRelated(nameof(Len), RelationKind = BitRelationKind.ByteLength)]
                public AlignedNested Inner { get; set; } = new();
                [BitField(8)] public byte Len { get; set; }
            }
            """, "BITS052");

        GeneratorTestHarness.AssertDiagnostic("""
            using System.Collections.Generic;
            using BitSerializer;
            [BitSerialize]
            public partial class Bad53
            {
                [BitField, BitFieldRelated(nameof(Count))] public List<byte> Items { get; set; } = new();
                [BitField(8)] public byte Count { get; set; }
            }
            """, "BITS053");

        GeneratorTestHarness.AssertDiagnostic("""
            using System.Collections.Generic;
            using BitSerializer;
            [BitSerialize]
            public partial class Bad54
            {
                [BitField(8), BitFieldValue(2)] public byte Count { get; set; }
                [BitField, BitFieldRelated(nameof(Count))] public List<byte> Items { get; set; } = new();
            }
            """, "BITS054");

        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize] public partial class DynInner { [BitTerminatedString] public string S { get; set; } = ""; }
            [BitSerialize]
            public partial class Bad55
            {
                [BitField(8)] public byte Len { get; set; }
                [BitField(32), BitFieldRelated(nameof(Len), RelationKind = BitRelationKind.ByteLength)]
                public DynInner Inner { get; set; } = new();
            }
            """, "BITS055");
    }

    [Fact]
    public void BITS056_To_BITS063_MultiRelatedAndConverterWireWidthDiagnostics()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize] public partial class PBase { }
            [BitSerialize] public partial class PSub : PBase { [BitField(8)] public byte X { get; set; } }
            [BitSerialize]
            public partial class Bad56
            {
                [BitField(8)] public byte A { get; set; }
                [BitField(8)] public byte B { get; set; }
                [BitField(8)] public byte C { get; set; }
                [BitField]
                [BitFieldRelated(nameof(A))]
                [BitFieldRelated(nameof(B), RelationKind = BitRelationKind.ByteLength)]
                [BitFieldRelated(nameof(C))]
                [BitPoly(1, typeof(PSub))]
                public PBase Body { get; set; } = new PSub();
            }
            """, "BITS056");

        GeneratorTestHarness.AssertDiagnostic("""
            using System.Collections.Generic;
            using BitSerializer;
            [BitSerialize]
            public partial class Bad57
            {
                [BitField(8)] public byte A { get; set; }
                [BitField(8)] public byte B { get; set; }
                [BitField]
                [BitFieldRelated(nameof(A))]
                [BitFieldRelated(nameof(B), RelationKind = BitRelationKind.ByteLength)]
                public List<byte> Items { get; set; } = new();
            }
            """, "BITS057");

        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize] public partial class PBase { }
            [BitSerialize] public partial class PSub : PBase { [BitField(8)] public byte X { get; set; } }
            [BitSerialize]
            public partial class Bad58
            {
                [BitField(8)] public byte A { get; set; }
                [BitField(8)] public byte B { get; set; }
                [BitField]
                [BitFieldRelated(nameof(A), RelationKind = BitRelationKind.Count)]
                [BitFieldRelated(nameof(B), RelationKind = BitRelationKind.Count)]
                [BitPoly(1, typeof(PSub))]
                public PBase Body { get; set; } = new PSub();
            }
            """, "BITS058");

        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize] public partial class PBase { }
            [BitSerialize] public partial class PSub : PBase { [BitField(8)] public byte X { get; set; } }
            [BitSerialize]
            public partial class Bad59
            {
                [BitField(8)] public byte Same { get; set; }
                [BitField]
                [BitFieldRelated(nameof(Same), RelationKind = BitRelationKind.Count)]
                [BitFieldRelated(nameof(Same), RelationKind = BitRelationKind.ByteLength)]
                [BitPoly(1, typeof(PSub))]
                public PBase Body { get; set; } = new PSub();
            }
            """, "BITS059");

        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize] public partial class PBase { }
            [BitSerialize] public partial class PSub : PBase { [BitField(8)] public byte X { get; set; } }
            [BitSerialize]
            public partial class Bad60
            {
                [BitField(8)] public byte Kind { get; set; }
                [BitField(8)] public byte Len { get; set; }
                [BitField(16)]
                [BitFieldRelated(nameof(Kind), RelationKind = BitRelationKind.Count)]
                [BitFieldRelated(nameof(Len), RelationKind = BitRelationKind.ByteLength)]
                [BitPoly(1, typeof(PSub))]
                public PBase Body { get; set; } = new PSub();
            }
            """, "BITS060");

        GeneratorTestHarness.AssertDiagnostic("""
            using System.Collections.Generic;
            using BitSerializer;
            [BitSerialize]
            public partial class Bad61
            {
                [BitField, BitFieldRelated("DoesNotExist")] public List<byte> Items { get; set; } = new();
            }
            """, "BITS061");

        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize] public partial class PBase { }
            [BitSerialize] public partial class PSub : PBase { [BitField(8)] public byte X { get; set; } }
            [BitSerialize]
            public partial class Bad62
            {
                [BitField(8)] public byte Kind { get; set; }
                [BitField(8)] public byte Len { get; set; }
                [BitField]
                [BitFieldRelated(nameof(Kind), RelationKind = BitRelationKind.Count)]
                [BitFieldRelated(nameof(Len), RelationKind = (BitRelationKind)99)]
                [BitPoly(1, typeof(PSub))]
                public PBase Body { get; set; } = new PSub();
            }
            """, "BITS062");

        GeneratorTestHarness.AssertDiagnostic("""
            using System.Collections.Generic;
            using BitSerializer;
            [BitSerialize]
            public partial class Bad62Single
            {
                [BitField(8)] public byte Len { get; set; }
                [BitField, BitFieldRelated(nameof(Len), RelationKind = (BitRelationKind)99)]
                public List<byte> Items { get; set; } = new();
            }
            """, "BITS062");

        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            public sealed class TooNarrowConv : IBitFieldValueConverter<int, byte>
            {
                public static byte OnSerializeConvert(int v) => (byte)v;
                public static int OnDeserializeConvert(byte v) => v;
            }
            [BitSerialize]
            public partial class Bad63
            {
                [BitField(16), BitFieldRelated(null, typeof(TooNarrowConv))]
                public int Value { get; set; }
            }
            """, "BITS063");
    }

    [Theory]
    [InlineData("[BitField(0)] public bool Flag { get; set; }")]
    [InlineData("[BitField(65)] public bool Flag { get; set; }")]
    [InlineData("[BitField(8)] public System.Half H { get; set; }")]
    [InlineData("[BitField(16)] public float F { get; set; }")]
    [InlineData("[BitField(32)] public double D { get; set; }")]
    [InlineData("[BitField(0), BitFieldCount(4)] public bool[] Flags { get; set; } = new bool[4];")]
    [InlineData("[BitField(65), BitFieldCount(4)] public bool[] Flags { get; set; } = new bool[4];")]
    [InlineData("[BitField(16), BitFieldCount(4)] public float[] Samples { get; set; } = new float[4];")]
    public void BITS064_InvalidPrimitiveBitLength_BoolAndFloatingPoint(string memberDecl)
    {
        GeneratorTestHarness.AssertDiagnostic($$"""
            using BitSerializer;
            [BitSerialize]
            public partial class Bad64
            {
                {{memberDecl}}
            }
            """, "BITS064");
    }

    [Fact]
    public void BoolAndFloat_FieldValueAndCrcDiagnostics()
    {
        // Floating-point cannot use [BitFieldValue]
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize]
            public partial class BadFloatConst
            {
                [BitField, BitFieldValue(1)] public float Val { get; set; }
            }
            """, "BITS042");

        // bool [BitFieldValue] only allows 0/1 (false/true)
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize]
            public partial class BadBoolConst
            {
                [BitField(8), BitFieldValue(2)] public bool Flag { get; set; }
            }
            """, "BITS043");

        // bool and float cannot be [BitCrc] result fields
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            using BitSerializer.CrcAlgorithms;
            [BitSerialize]
            public partial class BadBoolCrc
            {
                [BitField(8), BitCrcInclude(nameof(Crc))] public byte Data { get; set; }
                [BitField(8), BitCrc(typeof(Crc8))] public bool Crc { get; set; }
            }
            """, "BITS018");

        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            using BitSerializer.CrcAlgorithms;
            [BitSerialize]
            public partial class BadFloatCrc
            {
                [BitField(8), BitCrcInclude(nameof(Crc))] public byte Data { get; set; }
                [BitField, BitCrc(typeof(Crc32))] public float Crc { get; set; }
            }
            """, "BITS018");
    }

    [Fact]
    public void BITS065_RelatedCarrierMustBeIntegralOrEnum()
    {
        // bool carrier for list Count
        GeneratorTestHarness.AssertDiagnostic("""
            using System.Collections.Generic;
            using BitSerializer;
            [BitSerialize]
            public partial class BadBoolCountCarrier
            {
                [BitField(8)] public bool Count { get; set; }
                [BitField, BitFieldRelated(nameof(Count))] public List<byte> Items { get; set; } = new();
            }
            """, "BITS065");

        // float carrier for list ByteLength
        GeneratorTestHarness.AssertDiagnostic("""
            using System.Collections.Generic;
            using BitSerializer;
            [BitSerialize]
            public partial class BadFloatByteLenCarrier
            {
                [BitField] public float ByteLen { get; set; }
                [BitField, BitFieldRelated(nameof(ByteLen), RelationKind = BitRelationKind.ByteLength)]
                public List<byte> Items { get; set; } = new();
            }
            """, "BITS065");

        // float carrier for [BitPoly] discriminator
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize] public abstract partial class PolyBase65 { }
            [BitSerialize] public partial class PolySub65 : PolyBase65 { [BitField(8)] public byte X { get; set; } }
            [BitSerialize]
            public partial class BadFloatPolyDiscriminator
            {
                [BitField] public float Kind { get; set; }
                [BitField, BitFieldRelated(nameof(Kind)), BitPoly(1, typeof(PolySub65))]
                public PolyBase65 Body { get; set; } = new PolySub65();
            }
            """, "BITS065");

        // bool carrier for nested ByteLength
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize] public partial class Inner65 { [BitField(8)] public byte X { get; set; } }
            [BitSerialize]
            public partial class BadBoolNestedByteLen
            {
                [BitField(8)] public bool ByteLen { get; set; }
                [BitField, BitFieldRelated(nameof(ByteLen), RelationKind = BitRelationKind.ByteLength)]
                public Inner65 Body { get; set; } = new();
            }
            """, "BITS065");

        // Strongly-typed float wire converter with mismatched bit width triggers BITS064
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            public sealed class IntToFloatConv : IBitFieldValueConverter<int, float>
            {
                public static float OnSerializeConvert(int v) => v;
                public static int OnDeserializeConvert(float v) => (int)v;
            }
            [BitSerialize]
            public partial class BadFloatWireConvWidth
            {
                [BitField(16), BitFieldRelated(null, typeof(IntToFloatConv))]
                public int Value { get; set; }
            }
            """, "BITS064");
    }

    [Fact]
    public void BITS066_PolymorphicConcreteTypeCannotBeAbstract()
    {
        GeneratorTestHarness.AssertDiagnostic("""
            using BitSerializer;
            [BitSerialize] public abstract partial class PolyBase66 { [BitField(8)] public byte Tag { get; set; } }
            [BitSerialize] public abstract partial class AbstractDerived66 : PolyBase66 { [BitField(8)] public byte Mid { get; set; } }
            [BitSerialize]
            public partial class BadAbstractPolyTarget
            {
                [BitField(8)] public byte Kind { get; set; }
                [BitField, BitFieldRelated(nameof(Kind)), BitPoly(1, typeof(AbstractDerived66))]
                public PolyBase66 Body { get; set; } = default!;
            }
            """, "BITS066");
    }
}
