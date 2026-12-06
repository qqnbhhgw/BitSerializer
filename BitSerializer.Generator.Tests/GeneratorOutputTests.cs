using System;
using System.Linq;
using BitSerializer.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Shouldly;

namespace BitSerializer.Generator.Tests;

public class GeneratorOutputTests
{
    [Fact]
    public void TypeShapes_ClassStructRecordAndNested_GenerateAndCompileCleanly()
    {
        const string source = """
            using BitSerializer;

            namespace Demo.Shapes;

            [BitSerialize]
            public partial class SimpleClass
            {
                [BitField(8)] public byte A { get; set; }
                [BitField(16)] public ushort B { get; set; }
            }

            [BitSerialize]
            public partial struct SimpleStruct
            {
                [BitField(8)] public byte A { get; set; }
                [BitField(16)] public ushort B { get; set; }
            }

            [BitSerialize]
            public partial record class SimpleRecordClass
            {
                [BitField(8)] public byte A { get; set; }
                [BitField(16)] public ushort B { get; set; }
            }

            [BitSerialize]
            public partial record struct SimpleRecordStruct
            {
                [BitField(8)] public byte A { get; set; }
                [BitField(16)] public ushort B { get; set; }
            }

            public partial class OuterContainer
            {
                public partial record InnerContainer
                {
                    [BitSerialize]
                    public partial class DeepPacket
                    {
                        [BitField(32)] public uint Value { get; set; }
                    }
                }
            }
            """;

        var result = GeneratorTestHarness.AssertCompilesCleanly(source, allowWarnings: false);

        result.GetGeneratedSource("SimpleClass.g.cs").ShouldContain("partial class SimpleClass : global::BitSerializer.IBitSerializableGenerated");
        result.GetGeneratedSource("SimpleStruct.g.cs").ShouldContain("partial struct SimpleStruct : global::BitSerializer.IBitSerializableGenerated");
        result.GetGeneratedSource("SimpleRecordClass.g.cs").ShouldContain("partial record class SimpleRecordClass : global::BitSerializer.IBitSerializableGenerated");
        result.GetGeneratedSource("SimpleRecordStruct.g.cs").ShouldContain("partial record struct SimpleRecordStruct : global::BitSerializer.IBitSerializableGenerated");

        var nestedSource = result.GetGeneratedSource("DeepPacket.g.cs");
        nestedSource.ShouldContain("partial class OuterContainer");
        nestedSource.ShouldContain("partial record class InnerContainer");
        nestedSource.ShouldContain("partial class DeepPacket : global::BitSerializer.IBitSerializableGenerated");

        var registry = result.GetGeneratedSource("BitSerializerRegistryInit.g.cs");
        registry.ShouldContain("[global::System.Runtime.CompilerServices.ModuleInitializer]");
        registry.ShouldContain("BitSerializerRegistry.Register<global::Demo.Shapes.SimpleClass>()");
        registry.ShouldContain("BitSerializerRegistry.Register<global::Demo.Shapes.SimpleStruct>()");
        registry.ShouldContain("BitSerializerRegistry.Register<global::Demo.Shapes.SimpleRecordClass>()");
        registry.ShouldContain("BitSerializerRegistry.Register<global::Demo.Shapes.SimpleRecordStruct>()");
        registry.ShouldContain("BitSerializerRegistry.Register<global::Demo.Shapes.OuterContainer.InnerContainer.DeepPacket>()");
    }

    [Fact]
    public void GlobalNamespace_TypeWithoutNamespace_GeneratesWithoutNamespaceDirective()
    {
        const string source = """
            using BitSerializer;

            [BitSerialize]
            public partial class GlobalPacket
            {
                [BitField(16)] public ushort Code { get; set; }
            }
            """;

        var result = GeneratorTestHarness.AssertCompilesCleanly(source, allowWarnings: false);
        var generated = result.GetGeneratedSource("GlobalPacket.g.cs");
        generated.ShouldNotContain("namespace ");
        generated.ShouldContain("partial class GlobalPacket : global::BitSerializer.IBitSerializableGenerated");
    }

    [Fact]
    public void EmptyCompilation_NoBitSerializeTypes_EmitsNoRegistryAndNoErrors()
    {
        const string source = """
            namespace Empty;
            public class PlainClass { public int X { get; set; } }
            """;

        var result = GeneratorTestHarness.AssertCompilesCleanly(source, allowWarnings: false);
        result.GeneratedSources.ShouldBeEmpty();
    }

    [Fact]
    public void Optimization_CanSkipClearOnSerialize_SkipsClearOnlyWhenAllBitsCovered()
    {
        const string source = """
            using System;
            using BitSerializer;

            namespace Demo.ClearOpt;

            [BitSerialize]
            public partial class FullyCoveredStatic
            {
                [BitField(8)] public byte A { get; set; }
                [BitField(16)] public ushort B { get; set; }
            }

            [BitSerialize]
            public partial class HasBeforeSerializeHook
            {
                [BitField(8)] public byte A { get; set; }
                public void BeforeSerialize(object? ctx, Span<byte> buf) { }
            }

            [BitSerialize]
            public partial class HasSubByteTailGap
            {
                [BitField(5)] public byte FiveBits { get; set; }
            }

            [BitSerialize]
            public partial class HasPadIfShort
            {
                [BitField, BitFieldCount(4, PadIfShort = true)]
                public byte[] Data { get; set; } = Array.Empty<byte>();
            }
            """;

        var result = GeneratorTestHarness.AssertCompilesCleanly(source, allowWarnings: false);

        result.GetGeneratedSource("FullyCoveredStatic.g.cs").ShouldNotContain(".Clear()");
        result.GetGeneratedSource("HasBeforeSerializeHook.g.cs").ShouldContain(".Clear()");
        result.GetGeneratedSource("HasSubByteTailGap.g.cs").ShouldContain(".Clear()");
        result.GetGeneratedSource("HasPadIfShort.g.cs").ShouldContain(".Clear()");
    }

    [Fact]
    public void Optimization_PackedFieldGroup_EmitsSingleIntegerPackInsteadOfBitHelperPerField()
    {
        const string source = """
            using BitSerializer;

            namespace Demo.Pack;

            [BitSerialize]
            public partial class PackedHeader
            {
                [BitField(3)] public byte Version { get; set; }
                [BitField(5)] public byte Type { get; set; }
                [BitField(4)] public byte Flags { get; set; }
                [BitField(12)] public ushort Length { get; set; }
            }
            """;

        var result = GeneratorTestHarness.AssertCompilesCleanly(source, allowWarnings: false);
        var generated = result.GetGeneratedSource("PackedHeader.g.cs");

        // Packed aligned method packs contiguous sub-byte fields into single integer reads/writes
        generated.ShouldContain("SerializeMSBAligned");
        generated.ShouldContain("DeserializeMSBAligned");
        generated.ShouldContain("WriteUInt16BigEndian");
        generated.ShouldContain("ReadUInt16BigEndian");
        // Static byte-aligned layout hoists bounds check with fixed slice
        generated.ShouldContain("var _dst = bytes.Slice(byteOffset, 3);");
    }

    [Fact]
    public void Optimization_HookElision_EmitsHookCallsOnlyWhenUserDeclaresHooks()
    {
        const string source = """
            using System;
            using BitSerializer;

            namespace Demo.Hooks;

            [BitSerialize]
            public partial class NoHooksPacket
            {
                [BitField(16)] public ushort Value { get; set; }
            }

            [BitSerialize]
            public partial class WithHooksPacket
            {
                [BitField(16)] public ushort Value { get; set; }

                public object? SerializeContext() => "ctx";
                public void BeforeSerialize(object? ctx, Span<byte> buf) { }
                public void AfterSerialize(object? ctx, Span<byte> buf) { }
                public object? DeserializeContext() => "ctx";
                public void BeforeDeserialize(object? ctx, ReadOnlySpan<byte> buf) { }
                public void AfterDeserialize(object? ctx, ReadOnlySpan<byte> buf) { }
                partial void OnSerializing(object? context) { }
                partial void OnDeserializing(object? context) { }
            }
            """;

        var result = GeneratorTestHarness.AssertCompilesCleanly(source, allowWarnings: false);

        var noHooks = result.GetGeneratedSource("NoHooksPacket.g.cs");
        noHooks.ShouldNotContain("SerializeContext()");
        noHooks.ShouldNotContain("BeforeSerialize(");
        noHooks.ShouldNotContain("AfterSerialize(");
        noHooks.ShouldNotContain("DeserializeContext()");
        noHooks.ShouldNotContain("BeforeDeserialize(");
        noHooks.ShouldNotContain("AfterDeserialize(");

        var withHooks = result.GetGeneratedSource("WithHooksPacket.g.cs");
        withHooks.ShouldContain("SerializeContext()");
        withHooks.ShouldContain("BeforeSerialize(");
        withHooks.ShouldContain("AfterSerialize(");
        withHooks.ShouldContain("DeserializeContext()");
        withHooks.ShouldContain("BeforeDeserialize(");
        withHooks.ShouldContain("AfterDeserialize(");
        withHooks.ShouldContain("OnSerializing(context);");
        withHooks.ShouldContain("OnDeserializing(context);");
    }

    [Fact]
    public void TerminatedString_WithoutImplicitUsings_CompilesCleanly()
    {
        const string source = """
            using BitSerializer;

            namespace Demo.NoImplicit;

            [BitSerialize]
            public partial class TermPacket
            {
                [BitTerminatedString] public string Name { get; set; } = "";
            }
            """;

        GeneratorTestHarness.AssertCompilesCleanly(source, allowWarnings: false, includeImplicitUsings: false);
    }

    [Fact]
    public void CrcCodegen_StaticComputableUsesCompute_CustomAlgorithmUsesInstance()
    {
        const string source = """
            using System;
            using BitSerializer;
            using BitSerializer.CrcAlgorithms;

            namespace Demo.Crc;

            public sealed class CustomXorCrc : IBitCrcAlgorithm
            {
                private byte _acc;
                public int BitWidth => 8;
                public ulong Result => _acc;
                public void Reset(ulong initialValue) => _acc = (byte)initialValue;
                public void Update(ReadOnlySpan<byte> data)
                {
                    foreach (var b in data) _acc ^= b;
                }
            }

            [BitSerialize]
            public partial class BuiltInCrcPacket
            {
                [BitField(16), BitCrcInclude(nameof(Crc))] public ushort Value { get; set; }
                [BitField(16), BitCrc(typeof(CrcCcitt), ValidateOnDeserialize = true)] public ushort Crc { get; set; }
            }

            [BitSerialize]
            public partial class CustomCrcPacket
            {
                [BitField(16), BitCrcInclude(nameof(Crc))] public ushort Value { get; set; }
                [BitField(8), BitCrc(typeof(CustomXorCrc), ValidateOnDeserialize = true)] public byte Crc { get; set; }
            }
            """;

        var result = GeneratorTestHarness.AssertCompilesCleanly(source, allowWarnings: false);

        var builtIn = result.GetGeneratedSource("BuiltInCrcPacket.g.cs");
        builtIn.ShouldContain("CrcCcitt.Compute(");
        builtIn.ShouldNotContain("new global::BitSerializer.CrcAlgorithms.CrcCcitt()");

        var custom = result.GetGeneratedSource("CustomCrcPacket.g.cs");
        custom.ShouldContain("new global::Demo.Crc.CustomXorCrc()");
        custom.ShouldContain(".Reset(");
        custom.ShouldContain(".Update(");
        custom.ShouldContain(".Result");
    }

    [Fact]
    public void StronglyTypedValueConverter_GeneratesDirectTypedCallsWithoutBoxing()
    {
        const string source = """
            using BitSerializer;

            namespace Demo.Converters;

            public sealed class Scale10Converter : IBitFieldValueConverter<int, ushort>
            {
                public static ushort OnSerializeConvert(int value) => (ushort)(value / 10);
                public static int OnDeserializeConvert(ushort value) => value * 10;
            }

            public sealed class CtxScaleConverter : IBitFieldValueConverter<int, ushort, int>
            {
                public static ushort OnSerializeConvert(int value, int ctx) => (ushort)(value + ctx);
                public static int OnDeserializeConvert(ushort value, int ctx) => value - ctx;
            }

            [BitSerialize]
            public partial class TypedConverterPacket
            {
                [BitField(16), BitFieldRelated(null, typeof(Scale10Converter))]
                public int Speed { get; set; }

                [BitField(16), BitFieldRelated(null, typeof(CtxScaleConverter))]
                public int Offset { get; set; }
            }
            """;

        var result = GeneratorTestHarness.AssertCompilesCleanly(source, allowWarnings: false);
        var generated = result.GetGeneratedSource("TypedConverterPacket.g.cs");

        generated.ShouldContain("Scale10Converter.OnSerializeConvert(this.Speed)");
        generated.ShouldContain("Scale10Converter.OnDeserializeConvert(");
        generated.ShouldContain("CtxScaleConverter.OnSerializeConvert(this.Offset, (int)context!)");
        generated.ShouldNotContain("Convert.ToUInt16(");
        generated.ShouldNotContain("Convert.ToInt32(");
    }

    [Fact]
    public void IncrementalGenerator_UnrelatedEditPreservesIdenticalGeneratedOutput()
    {
        const string modelSource = """
            using BitSerializer;

            namespace Demo.Incremental;

            [BitSerialize]
            public partial class Packet
            {
                [BitField(8)] public byte Kind { get; set; }
                [BitField(16)] public ushort Value { get; set; }
            }
            """;

        const string unrelatedV1 = "namespace Demo.Incremental; public class Unrelated { public int A => 1; }";
        const string unrelatedV2 = "namespace Demo.Incremental; public class Unrelated { public int A => 2; }";

        var comp1 = GeneratorTestHarness.CreateCompilation(modelSource, unrelatedV1);
        var generator = new BitSerializerGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: new[] { generator.AsSourceGenerator() },
            parseOptions: (CSharpParseOptions)comp1.SyntaxTrees[0].Options);

        driver = driver.RunGeneratorsAndUpdateCompilation(comp1, out var outComp1, out var diag1);
        diag1.ShouldBeEmpty();
        outComp1.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ShouldBeEmpty();
        var run1Sources = driver.GetRunResult().Results[0].GeneratedSources
            .ToDictionary(s => s.HintName, s => s.SourceText.ToString());

        var unrelatedTree = comp1.SyntaxTrees.Last();
        var newTree = CSharpSyntaxTree.ParseText(unrelatedV2, (CSharpParseOptions)unrelatedTree.Options, path: unrelatedTree.FilePath);
        var comp2 = comp1.ReplaceSyntaxTree(unrelatedTree, newTree);

        driver = driver.RunGeneratorsAndUpdateCompilation(comp2, out var outComp2, out var diag2);
        diag2.ShouldBeEmpty();
        outComp2.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ShouldBeEmpty();
        var run2Sources = driver.GetRunResult().Results[0].GeneratedSources
            .ToDictionary(s => s.HintName, s => s.SourceText.ToString());

        run2Sources.Keys.ShouldBe(run1Sources.Keys, ignoreOrder: true);
        foreach (var (hint, text) in run1Sources)
            run2Sources[hint].ShouldBe(text);
    }

    [Fact]
    public void ComplexFeatureCombination_AllFeaturesCompileTogetherWithoutErrors()
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            using BitSerializer;
            using BitSerializer.CrcAlgorithms;

            namespace Demo.Full;

            [BitSerialize]
            public partial class PolyBase { }

            [BitSerialize]
            public partial class PolyA : PolyBase
            {
                [BitField(16)] public ushort Val { get; set; }
            }

            [BitSerialize]
            public partial class PolyB : PolyBase
            {
                [BitField(8)] public byte Count { get; set; }
                [BitField, BitFieldRelated(nameof(Count))] public byte[] Raw { get; set; } = Array.Empty<byte>();
            }

            [BitSerialize]
            public partial class FullProtocolFrame
            {
                [BitField(8), BitFieldValue(0x7E)] public byte Magic { get; set; }
                [BitField(16, Endian = BitEndian.Little)] public ushort LeSeq { get; set; }
                [BitFixedString(8, Encoding = BitStringEncoding.UTF8, Padding = 0x20)] public string Tag { get; set; } = "";
                [BitLengthPrefixString(8, Encoding = BitStringEncoding.UTF8, MaxBytes = 32)] public string Title { get; set; } = "";
                [BitField(8)] public byte NoteLen { get; set; }
                [BitLengthFieldString(nameof(NoteLen), Encoding = BitStringEncoding.UTF8, MaxBytes = 64)] public string Note { get; set; } = "";
                [BitTerminatedString(Encoding = BitStringEncoding.ASCII)] public string Desc { get; set; } = "";
                [BitField(8)] public byte PolyKind { get; set; }
                [BitField(16)] public ushort PolyBytes { get; set; }
                [BitField]
                [BitFieldRelated(nameof(PolyKind))]
                [BitFieldRelated(nameof(PolyBytes), RelationKind = BitRelationKind.ByteLength)]
                [BitPoly(1, typeof(PolyA))]
                [BitPoly(2, typeof(PolyB))]
                public PolyBase Payload { get; set; } = new PolyA();
                [BitField(16), BitCrc(typeof(Crc16Arc), WholeBuffer = true, SkipHeadBytes = 1, SkipTailBytes = 2, ValidateOnDeserialize = true)]
                public ushort Crc { get; set; }
            }
            """;

        var result = GeneratorTestHarness.AssertCompilesCleanly(source, allowWarnings: false, includeImplicitUsings: false);
        var generated = result.GetGeneratedSource("FullProtocolFrame.g.cs");
        generated.ShouldContain("TrySerializeMSB");
        generated.ShouldContain("TrySerializeLSB");
        generated.ShouldContain("TryDeserializeMSB");
        generated.ShouldContain("TryDeserializeLSB");
        generated.ShouldContain("Crc16Arc.Compute(");
    }

    [Fact]
    public void OpenGenericType_GeneratesMatchingPartialHeader_AndSkippedInRegistry()
    {
        const string source = """
            using System.Collections.Generic;
            using BitSerializer;

            namespace Demo.Generics;

            [BitSerialize]
            public partial class ConcreteItem
            {
                [BitField(16)] public ushort Value { get; set; }
            }

            [BitSerialize]
            public partial class Envelope<TPayload> where TPayload : IBitSerializable, new()
            {
                [BitField(8)] public byte Version { get; set; }
                [BitField] public TPayload Payload { get; set; } = new();
                [BitField(8)] public byte Count { get; set; }
                [BitField, BitFieldRelated(nameof(Count))] public List<TPayload> Extras { get; set; } = new();
            }

            public partial class Outer<TKey>
            {
                [BitSerialize]
                public partial class Inner<TVal> where TVal : IBitSerializable, new()
                {
                    [BitField] public TVal Item { get; set; } = new();
                }
            }
            """;

        var result = GeneratorTestHarness.AssertCompilesCleanly(source, allowWarnings: false, includeImplicitUsings: false);

        var env = result.GetGeneratedSource("Envelope_TPayload.g.cs");
        env.ShouldContain("partial class Envelope<TPayload> : global::BitSerializer.IBitSerializableGenerated");

        var inner = result.GetGeneratedSource("Inner_TVal.g.cs");
        inner.ShouldContain("partial class Outer<TKey>");
        inner.ShouldContain("partial class Inner<TVal> : global::BitSerializer.IBitSerializableGenerated");

        var registry = result.GetGeneratedSource("BitSerializerRegistryInit.g.cs");
        registry.ShouldContain("Register<global::Demo.Generics.ConcreteItem>()");
        registry.ShouldNotContain("Envelope<");
        registry.ShouldNotContain("Inner<");
    }

    [Fact]
    public void FixedString_WithBitCrcInclude_EmitsCrcCalculation()
    {
        const string source = """
            using BitSerializer;
            using BitSerializer.CrcAlgorithms;

            namespace Demo.FixedStrCrc;

            [BitSerialize]
            public partial class FixedStrCrcPacket
            {
                [BitFixedString(9, Encoding = BitStringEncoding.ASCII), BitCrcInclude(nameof(Crc))]
                public string Payload { get; set; } = "";

                [BitField(16), BitCrc(typeof(CrcCcitt), InitialValue = 0xFFFF, ValidateOnDeserialize = true)]
                public ushort Crc { get; set; }
            }
            """;

        var result = GeneratorTestHarness.AssertCompilesCleanly(source, allowWarnings: false, includeImplicitUsings: false);
        var generated = result.GetGeneratedSource("FixedStrCrcPacket.g.cs");
        generated.ShouldContain("CrcCcitt.Compute(");
    }

    [Fact]
    public void AbstractAndNestedInOpenGeneric_SkippedInRegistryAndCompilesCleanly()
    {
        const string source = """
            using BitSerializer;

            namespace Demo.AbstractAndNested;

            [BitSerialize]
            public abstract partial class AbstractFrameBase
            {
                [BitField(8)] public byte Header { get; set; }
            }

            [BitSerialize]
            public partial class ConcreteFrameA : AbstractFrameBase
            {
                [BitField(16)] public ushort Value { get; set; }
            }

            public partial class GenericContainer<T>
            {
                [BitSerialize]
                public partial class NonGenericNestedInGenericOuter
                {
                    [BitField(8)] public byte Tag { get; set; }
                }
            }
            """;

        var result = GeneratorTestHarness.AssertCompilesCleanly(source, allowWarnings: false, includeImplicitUsings: false);
        var registry = result.GetGeneratedSource("BitSerializerRegistryInit.g.cs");
        registry.ShouldContain("Register<global::Demo.AbstractAndNested.ConcreteFrameA>()");
        registry.ShouldNotContain("AbstractFrameBase");
        registry.ShouldNotContain("NonGenericNestedInGenericOuter");
    }

    [Fact]
    public void BoolAndFloatingPoint_GeneratesPackedBitsAndBinaryPrimitivesAndZeroBoxOpenGeneric()
    {
        const string source = """
            using System;
            using BitSerializer;

            namespace Demo.Primitives;

            [BitSerialize]
            public partial class PrimitivePacket
            {
                [BitField(1)] public bool FlagA { get; set; }
                [BitField(1)] public bool FlagB { get; set; }
                [BitField(6)] public byte Mode { get; set; }
                [BitField] public Half Temperature { get; set; }
                [BitField] public float Voltage { get; set; }
                [BitField] public double Latitude { get; set; }
                [BitField, BitFieldCount(4)] public float[] Samples { get; set; } = new float[4];
                [BitField(8), BitFieldCount(4)] public bool[] Flags { get; set; } = new bool[4];
            }

            [BitSerialize]
            public partial class ZeroBoxEnvelope<TPayload> where TPayload : IBitSerializable, new()
            {
                [BitField(8)] public byte Kind { get; set; }
                [BitField] public TPayload Body { get; set; } = default!;
            }
            """;

        var result = GeneratorTestHarness.AssertCompilesCleanly(source, allowWarnings: false, includeImplicitUsings: false);
        var generated = result.GetGeneratedSource("PrimitivePacket.g.cs");
        generated.ShouldContain("BinaryPrimitives.WriteHalfBigEndian");
        generated.ShouldContain("BinaryPrimitives.WriteSingleBigEndian");
        generated.ShouldContain("BinaryPrimitives.WriteDoubleBigEndian");
        generated.ShouldContain("BinaryPrimitives.ReadHalfBigEndian");
        generated.ShouldContain("BinaryPrimitives.ReadSingleBigEndian");
        generated.ShouldContain("BinaryPrimitives.ReadDoubleBigEndian");
        generated.ShouldContain("BinaryPrimitives.ReverseEndianness");

        var env = result.GetGeneratedSource("ZeroBoxEnvelope_TPayload.g.cs");
        env.ShouldContain("BitSerializerDefaults.GetTotalBitLengthGeneric");
        env.ShouldContain("BitSerializerDefaults.SerializeMSBGeneric");
        env.ShouldContain("BitSerializerDefaults.DeserializeMSBGeneric");
        env.ShouldContain("BitSerializerDefaults.TryDeserializeMSBIntoGeneric");
    }

    [Fact]
    public void OpenGenericCollections_And_ConverterWireTypes_GenerateZeroBoxAndProperPacking()
    {
        const string source = """
            using System.Collections.Generic;
            using BitSerializer;

            namespace Demo.ReviewFixes;

            public sealed class FloatToUShort12Conv : IBitFieldValueConverter<float, ushort>
            {
                public static ushort OnSerializeConvert(float v) => (ushort)(v * 10f);
                public static float OnDeserializeConvert(ushort w) => w / 10f;
            }

            public sealed class IntToFloatWireConv : IBitFieldValueConverter<int, float>
            {
                public static float OnSerializeConvert(int v) => v;
                public static int OnDeserializeConvert(float w) => (int)w;
            }

            [BitSerialize]
            public partial class PackedFixedPointPacket
            {
                [BitField(4)] public byte Header { get; set; }
                [BitField(12), BitFieldRelated(null, typeof(FloatToUShort12Conv))] public float FixedTemp { get; set; }
                [BitField(32), BitFieldRelated(null, typeof(IntToFloatWireConv))] public int WireFloatInt { get; set; }
            }

            [BitSerialize]
            public partial class PackedFixedPointWrapper
            {
                [BitField(8)] public byte Seq { get; set; }
                [BitField] public PackedFixedPointPacket Inner { get; set; } = new();
            }

            [BitSerialize]
            public partial class GenericCollectionPacket<TItem> where TItem : IBitSerializable, new()
            {
                [BitField(8)] public byte Count { get; set; }
                [BitField, BitFieldRelated(nameof(Count))] public List<TItem> Items { get; set; } = new();
                [BitField(8)] public byte ByteLen { get; set; }
                [BitField, BitFieldRelated(nameof(ByteLen), RelationKind = BitRelationKind.ByteLength)]
                public TItem[] BudgetItems { get; set; } = System.Array.Empty<TItem>();
            }
            """;

        var result = GeneratorTestHarness.AssertCompilesCleanly(source, allowWarnings: false, includeImplicitUsings: false);

        var packed = result.GetGeneratedSource("PackedFixedPointPacket.g.cs");
        // Header (4) + FixedTemp (12, ushort wire) should pack into a single 16-bit write/read
        packed.ShouldContain("WriteUInt16BigEndian");
        packed.ShouldContain("ReadUInt16BigEndian");
        // WireFloatInt (32, float wire) must emit IEEE-754 Single write/read, not integer cast
        packed.ShouldContain("WriteSingleBigEndian");
        packed.ShouldContain("ReadSingleBigEndian");
        packed.ShouldNotContain(".Clear()");

        // Wrapper containing PackedFixedPointPacket must also skip Clear() via CanTypeSkipClearRecursive
        var wrapper = result.GetGeneratedSource("PackedFixedPointWrapper.g.cs");
        wrapper.ShouldNotContain(".Clear()");

        var genCol = result.GetGeneratedSource("GenericCollectionPacket_TItem.g.cs");
        genCol.ShouldNotContain("Activator.CreateInstance");
        genCol.ShouldContain("new TItem()");
        genCol.ShouldContain("BitSerializerDefaults.GetTotalBitLengthGeneric");
        genCol.ShouldContain("BitSerializerDefaults.SerializeMSBGeneric");
        genCol.ShouldContain("BitSerializerDefaults.DeserializeMSBGeneric");
        genCol.ShouldContain("BitSerializerDefaults.TryDeserializeMSBIntoGeneric");
    }
}
