using System;
using System.Collections.Generic;
using System.Linq;

namespace BitSerializer.Generator.Models;

internal class ContainingTypeInfo : IEquatable<ContainingTypeInfo>
{
    public string Name { get; set; } = "";
    public string TypeParameterList { get; set; } = "";
    public bool IsClass { get; set; }
    public bool IsRecord { get; set; }

    public bool Equals(ContainingTypeInfo? other)
    {
        if (other is null) return false;
        return Name == other.Name
            && TypeParameterList == other.TypeParameterList
            && IsClass == other.IsClass
            && IsRecord == other.IsRecord;
    }

    public override bool Equals(object? obj) => Equals(obj as ContainingTypeInfo);
    public override int GetHashCode() => unchecked(Name.GetHashCode() * 397 ^ TypeParameterList.GetHashCode());
}

internal class CrcGroup : IEquatable<CrcGroup>
{
    public string TargetFieldName { get; set; } = "";
    public string AlgorithmTypeFullName { get; set; } = "";
    public int BitWidth { get; set; }
    public ulong InitialValue { get; set; }
    public bool ValidateOnDeserialize { get; set; }
    public bool SupportsStaticCompute { get; set; }
    /// <summary>Bit offset (within this type) of the CRC result field.</summary>
    public int CrcFieldBitOffset { get; set; }
    /// <summary>Bit length of the CRC result field.</summary>
    public int CrcFieldBitLength { get; set; }
    /// <summary>Primitive numeric type name of the CRC result field (e.g., "ushort", "uint").</summary>
    public string CrcFieldTypeName { get; set; } = "";
    /// <summary>Byte offset of the start of the included range (within this type's serialized bytes). Only meaningful when <see cref="HasDynamicInclude"/> is false.</summary>
    public int IncludeStartByte { get; set; }
    /// <summary>Byte offset one past the end of the included range. Only meaningful when <see cref="HasDynamicInclude"/> is false.</summary>
    public int IncludeEndByte { get; set; }
    /// <summary>True when any include field has runtime-variable bit length (polymorphic auto-length, terminated string, dynamic list, type parameter, etc.). Emitter uses runtime bit-offset locals instead of IncludeStartByte/IncludeEndByte.</summary>
    public bool HasDynamicInclude { get; set; }
    /// <summary>Member name of the first include field in declaration order. Emitter uses it to mark the CRC range start.</summary>
    public string FirstIncludeMemberName { get; set; } = "";
    /// <summary>Member name of the last include field in declaration order. Emitter uses it to mark the CRC range end.</summary>
    public string LastIncludeMemberName { get; set; } = "";

    /// <summary>WholeBuffer mode: CRC covers the entire type buffer (totalBytes - SkipHead - SkipTail). No [BitCrcInclude] aggregation.</summary>
    public bool IsWholeBuffer { get; set; }
    /// <summary>WholeBuffer mode: bytes to skip at the start of the type's serialized buffer (e.g. frame start delimiter).</summary>
    public int SkipHeadBytes { get; set; }
    /// <summary>WholeBuffer mode: bytes to skip at the end of the type's serialized buffer (must cover the CRC field itself plus any trailing fields like frame end delimiter).</summary>
    public int SkipTailBytes { get; set; }

    public bool Equals(CrcGroup? other)
    {
        if (other is null) return false;
        return TargetFieldName == other.TargetFieldName
            && AlgorithmTypeFullName == other.AlgorithmTypeFullName
            && BitWidth == other.BitWidth
            && InitialValue == other.InitialValue
            && ValidateOnDeserialize == other.ValidateOnDeserialize
            && SupportsStaticCompute == other.SupportsStaticCompute
            && CrcFieldBitOffset == other.CrcFieldBitOffset
            && CrcFieldBitLength == other.CrcFieldBitLength
            && CrcFieldTypeName == other.CrcFieldTypeName
            && IncludeStartByte == other.IncludeStartByte
            && IncludeEndByte == other.IncludeEndByte
            && HasDynamicInclude == other.HasDynamicInclude
            && FirstIncludeMemberName == other.FirstIncludeMemberName
            && LastIncludeMemberName == other.LastIncludeMemberName
            && IsWholeBuffer == other.IsWholeBuffer
            && SkipHeadBytes == other.SkipHeadBytes
            && SkipTailBytes == other.SkipTailBytes;
    }

    public override bool Equals(object? obj) => Equals(obj as CrcGroup);
    public override int GetHashCode() => TargetFieldName.GetHashCode();
}

internal class TypeModel : IEquatable<TypeModel>
{
    public string Namespace { get; set; } = "";
    public string TypeName { get; set; } = "";
    public string TypeParameterList { get; set; } = "";
    public string FullyQualifiedName { get; set; } = "";
    public bool IsClass { get; set; }
    public bool IsRecord { get; set; }
    public List<BitFieldModel> Fields { get; set; } = new();
    public int TotalBitLength { get; set; }
    public bool HasDynamicLength { get; set; }
    /// <summary>
    /// Containing types from outermost to innermost (for nested types).
    /// </summary>
    public List<ContainingTypeInfo> ContainingTypes { get; set; } = new();
    /// <summary>
    /// True if this is an open generic type (has unresolved type parameters).
    /// </summary>
    public bool IsOpenGeneric { get; set; }
    /// <summary>
    /// True if this is an abstract type (cannot be instantiated or registered in BitSerializerRegistry).
    /// </summary>
    public bool IsAbstract { get; set; }
    /// <summary>
    /// True if the base type also has [BitSerialize] (needs 'new' keyword on methods).
    /// </summary>
    public bool HasBitSerializableBaseType { get; set; }
    /// <summary>
    /// The total bit length of the base type (for derived types with [BitSerialize] base).
    /// </summary>
    public int BaseBitLength { get; set; }
    /// <summary>
    /// True if the base type contains dynamic-length fields (terminated strings, manual IBitSerializable, etc.).
    /// </summary>
    public bool BaseHasDynamicLength { get; set; }

    /// <summary>
    /// CRC groups aggregated from [BitCrc] and [BitCrcInclude] attributes.
    /// </summary>
    public List<CrcGroup> CrcGroups { get; set; } = new();

    /// <summary>
    /// v0.12.1: synthesized metadata for [BitField] members inherited from [BitSerialize]
    /// ancestors. NOT iterated by the emit main loops (base.Serialize / base.Deserialize handle
    /// them) — present only so cross-inheritance [BitFieldRelated(nameof(BaseField))] references
    /// can resolve at analysis time and downstream emit decisions (carrier type, bit width,
    /// converter expectations) have the same metadata as for own-class carriers.
    /// </summary>
    public List<BitFieldModel> InheritedFields { get; set; } = new();

    public bool HasSerializeContext { get; set; }
    public bool HasBeforeSerialize { get; set; }
    public bool HasAfterSerialize { get; set; }
    public bool HasDeserializeContext { get; set; }
    public bool HasBeforeDeserialize { get; set; }
    public bool HasAfterDeserialize { get; set; }
    public bool HasExplicitHook { get; set; }
    public bool CanSkipClearOnSerialize { get; set; }

    public bool Equals(TypeModel? other)
    {
        if (other is null) return false;
        return FullyQualifiedName == other.FullyQualifiedName
            && TypeParameterList == other.TypeParameterList
            && IsOpenGeneric == other.IsOpenGeneric
            && IsAbstract == other.IsAbstract
            && TotalBitLength == other.TotalBitLength
            && HasDynamicLength == other.HasDynamicLength
            && HasBitSerializableBaseType == other.HasBitSerializableBaseType
            && BaseBitLength == other.BaseBitLength
            && BaseHasDynamicLength == other.BaseHasDynamicLength
            && HasSerializeContext == other.HasSerializeContext
            && HasBeforeSerialize == other.HasBeforeSerialize
            && HasAfterSerialize == other.HasAfterSerialize
            && HasDeserializeContext == other.HasDeserializeContext
            && HasBeforeDeserialize == other.HasBeforeDeserialize
            && HasAfterDeserialize == other.HasAfterDeserialize
            && HasExplicitHook == other.HasExplicitHook
            && CanSkipClearOnSerialize == other.CanSkipClearOnSerialize
            && ContainingTypes.Count == other.ContainingTypes.Count
            && ContainingTypes.SequenceEqual(other.ContainingTypes)
            && Fields.Count == other.Fields.Count
            && Fields.SequenceEqual(other.Fields, BitFieldModelComparer.Instance)
            && CrcGroups.Count == other.CrcGroups.Count
            && CrcGroups.SequenceEqual(other.CrcGroups)
            && InheritedFields.Count == other.InheritedFields.Count
            && InheritedFields.SequenceEqual(other.InheritedFields, BitFieldModelComparer.Instance);
    }

    public override bool Equals(object? obj) => Equals(obj as TypeModel);
    public override int GetHashCode()
    {
        unchecked
        {
            var hash = FullyQualifiedName.GetHashCode();
            hash = hash * 397 ^ TypeParameterList.GetHashCode();
            hash = hash * 397 ^ IsOpenGeneric.GetHashCode();
            hash = hash * 397 ^ IsAbstract.GetHashCode();
            hash = hash * 397 ^ TotalBitLength;
            hash = hash * 397 ^ HasDynamicLength.GetHashCode();
            hash = hash * 397 ^ HasBitSerializableBaseType.GetHashCode();
            hash = hash * 397 ^ BaseBitLength;
            hash = hash * 397 ^ BaseHasDynamicLength.GetHashCode();
            hash = hash * 397 ^ Fields.Count;
            return hash;
        }
    }
}

internal class BitFieldModelComparer : IEqualityComparer<BitFieldModel>
{
    public static readonly BitFieldModelComparer Instance = new();

    public bool Equals(BitFieldModel? x, BitFieldModel? y)
    {
        if (x is null && y is null) return true;
        if (x is null || y is null) return false;
        return x.MemberName == y.MemberName
            && x.BitStartIndex == y.BitStartIndex
            && x.BitLength == y.BitLength
            && x.MemberTypeFullName == y.MemberTypeFullName
            && x.IsList == y.IsList
            && x.IsBool == y.IsBool
            && x.IsFloatingPoint == y.IsFloatingPoint
            && x.IsNestedType == y.IsNestedType
            && x.ListElementIsReferenceType == y.ListElementIsReferenceType
            && x.ListElementIsNumericOrEnum == y.ListElementIsNumericOrEnum
            && x.ListElementIsEnum == y.ListElementIsEnum
            && x.ListElementEnumUnderlyingTypeName == y.ListElementEnumUnderlyingTypeName
            && x.ListElementIsBool == y.ListElementIsBool
            && x.ListElementIsFloatingPoint == y.ListElementIsFloatingPoint
            && x.NestedCanSkipClear == y.NestedCanSkipClear
            && x.IsTypeParameter == y.IsTypeParameter
            && x.IsPolymorphic == y.IsPolymorphic
            && x.FixedCount == y.FixedCount
            && x.RelatedMemberName == y.RelatedMemberName
            && x.SecondaryRelatedMemberName == y.SecondaryRelatedMemberName
            && x.SecondaryRelationKind == y.SecondaryRelationKind
            && x.SecondaryRelatedFieldTypeName == y.SecondaryRelatedFieldTypeName
            && x.SecondaryRelatedFieldBitWidth == y.SecondaryRelatedFieldBitWidth
            && x.SecondaryValueConverterTypeFullName == y.SecondaryValueConverterTypeFullName
            && x.SecondaryValueConverterHasSerialize == y.SecondaryValueConverterHasSerialize
            && x.SecondaryValueConverterHasDeserialize == y.SecondaryValueConverterHasDeserialize
            && x.SecondaryValueConverterSerializeHasContext == y.SecondaryValueConverterSerializeHasContext
            && x.SecondaryValueConverterDeserializeHasContext == y.SecondaryValueConverterDeserializeHasContext
            && x.ValueConverterTypeFullName == y.ValueConverterTypeFullName
            && x.ValueConverterHasSerialize == y.ValueConverterHasSerialize
            && x.ValueConverterHasDeserialize == y.ValueConverterHasDeserialize
            && x.ValueConverterSerializeHasContext == y.ValueConverterSerializeHasContext
            && x.ValueConverterDeserializeHasContext == y.ValueConverterDeserializeHasContext
            && x.ValueConverterIsStronglyTyped == y.ValueConverterIsStronglyTyped
            && x.ValueConverterIsContextTyped == y.ValueConverterIsContextTyped
            && x.ValueConverterWireTypeFullName == y.ValueConverterWireTypeFullName
            && x.ValueConverterContextTypeFullName == y.ValueConverterContextTypeFullName
            && x.ValueConverterWireBitWidth == y.ValueConverterWireBitWidth
            && x.IsPotentiallyDynamic == y.IsPotentiallyDynamic
            && x.IsFixedString == y.IsFixedString
            && x.FixedStringByteLength == y.FixedStringByteLength
            && x.FixedStringPadding == y.FixedStringPadding
            && x.IsTerminatedString == y.IsTerminatedString
            && x.StringEncodingName == y.StringEncodingName
            && x.IsLengthPrefixString == y.IsLengthPrefixString
            && x.LengthPrefixBits == y.LengthPrefixBits
            && x.LengthPrefixMaxBytes == y.LengthPrefixMaxBytes
            && x.IsLengthFieldString == y.IsLengthFieldString
            && x.LengthFieldMemberName == y.LengthFieldMemberName
            && x.LengthFieldMaxBytes == y.LengthFieldMaxBytes
            && x.LengthFieldBitWidth == y.LengthFieldBitWidth
            && x.LengthFieldTypeName == y.LengthFieldTypeName
            && x.IsManualBitSerializable == y.IsManualBitSerializable
            && x.ListElementIsManualBitSerializable == y.ListElementIsManualBitSerializable
            && x.ListElementIsTypeParameter == y.ListElementIsTypeParameter
            && x.ListElementHasDynamicLength == y.ListElementHasDynamicLength
            && x.ListElementHasOwnContext == y.ListElementHasOwnContext
            && x.NestedHasOwnContext == y.NestedHasOwnContext
            && x.IsCrcResult == y.IsCrcResult
            && x.CrcAlgorithmTypeFullName == y.CrcAlgorithmTypeFullName
            && x.CrcInitialValue == y.CrcInitialValue
            && x.CrcValidateOnDeserialize == y.CrcValidateOnDeserialize
            && x.CrcSupportsStaticCompute == y.CrcSupportsStaticCompute
            && x.CrcWholeBuffer == y.CrcWholeBuffer
            && x.CrcSkipHeadBytes == y.CrcSkipHeadBytes
            && x.CrcSkipTailBytes == y.CrcSkipTailBytes
            && x.CrcTargetFieldName == y.CrcTargetFieldName
            && x.PadIfShort == y.PadIfShort
            && x.ConsumeRemaining == y.ConsumeRemaining
            && x.RelationKind == y.RelationKind
            && x.Endian == y.Endian
            && x.HasConstantValue == y.HasConstantValue
            && x.ConstantValue == y.ConstantValue
            && x.ConstantValueVerify == y.ConstantValueVerify
            && x.ConstantValueIsUnsignedOverflow == y.ConstantValueIsUnsignedOverflow
            && x.NestedHasEndianOverride == y.NestedHasEndianOverride
            && x.NestedTypeHasDynamicContent == y.NestedTypeHasDynamicContent
            && x.NestedIsReferenceType == y.NestedIsReferenceType
            && x.NestedEndianKind == y.NestedEndianKind
            && x.NestedEndianTypeFullName == y.NestedEndianTypeFullName
            && PolyMappingsEqual(x.PolyMappings, y.PolyMappings);
    }

    private static bool PolyMappingsEqual(List<PolyMapping>? a, List<PolyMapping>? b)
    {
        if (a == null && b == null) return true;
        if (a == null || b == null) return false;
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i].TypeId != b[i].TypeId) return false;
            if (a[i].ConcreteTypeFullName != b[i].ConcreteTypeFullName) return false;
            if (a[i].HasEndianOverride != b[i].HasEndianOverride) return false;
        }
        return true;
    }

    public int GetHashCode(BitFieldModel obj) => obj.MemberName.GetHashCode();
}
