using System.Collections.Generic;
using System.Linq;
using System.Text;
using BitSerializer.Generator.Analysis;
using BitSerializer.Generator.Models;

namespace BitSerializer.Generator.Emitters;

internal static class SerializerEmitter
{
    /// <summary>
    /// Emits statements that auto-backfill related fields before serialization:
    /// - List/array count fields: set from collection length (with overflow check)
    /// - Polymorphic discriminator fields: set from runtime type via [BitPoly] mappings
    /// </summary>
    internal static void EmitAutoBackfill(StringBuilder sb, TypeModel model)
    {
        var fields = model.Fields;
        BitFieldModel? FindCarrier(string name) =>
            fields.Find(f => f.MemberName == name)
            ?? model.InheritedFields.Find(f => f.MemberName == name);
        foreach (var field in fields)
        {
            if (field.IsLengthFieldString && field.LengthFieldMemberName != null)
            {
                var lenField = FindCarrier(field.LengthFieldMemberName);
                if (lenField != null && !lenField.IsInherited)
                    EmitLengthFieldStringBackfill(sb, field, lenField);
                continue;
            }

            if (field.RelatedMemberName == null)
                continue;

            var relatedField = FindCarrier(field.RelatedMemberName);
            if (relatedField == null)
                continue;
            if (relatedField.IsInherited)
                continue;

            if ((field.IsNestedType || field.IsTypeParameter) && field.RelationKind == 1)
            {
                EmitNestedByteLengthBackfill(sb, field, relatedField);
                continue;
            }

            if (field.IsList && !field.FixedCount.HasValue)
            {
                if (field.RelationKind == 1)
                {
                    EmitByteLengthBackfill(sb, field, relatedField);
                }
                else
                {
                    var lengthProp = field.IsArray ? "Length" : "Count";
                    sb.AppendLine($"        if (this.{field.MemberName} != null)");
                    sb.AppendLine("        {");
                    if (relatedField.BitLength < 32)
                    {
                        long maxValue = (1L << relatedField.BitLength) - 1;
                        sb.AppendLine($"            if (this.{field.MemberName}.{lengthProp} > {maxValue})");
                        sb.AppendLine($"                global::BitSerializer.BitThrowHelper.ThrowInvalidOperation($\"Collection '{field.MemberName}' has {{this.{field.MemberName}.{lengthProp}}} elements, which exceeds the maximum ({maxValue}) representable by the {relatedField.BitLength}-bit field '{relatedField.MemberName}'.\");");
                    }

                    sb.AppendLine($"            this.{relatedField.MemberName} = ({relatedField.MemberTypeName})this.{field.MemberName}.{lengthProp};");
                    sb.AppendLine("        }");
                }
            }
            else if (field.IsPolymorphic && field.PolyMappings is { Count: > 0 })
            {
                bool first = true;
                foreach (var mapping in field.PolyMappings)
                {
                    var keyword = first ? "if" : "else if";
                    first = false;
                    sb.AppendLine($"        {keyword} (this.{field.MemberName} is {mapping.ConcreteTypeFullName})");
                    sb.AppendLine($"            this.{relatedField.MemberName} = ({relatedField.MemberTypeName}){mapping.TypeId};");
                }

                if (field.SecondaryRelatedMemberName != null && field.SecondaryRelationKind == 1)
                {
                    var byteLenField = FindCarrier(field.SecondaryRelatedMemberName);
                    if (byteLenField != null && !byteLenField.IsInherited)
                    {
                        var name = field.MemberName;
                        sb.AppendLine($"        int _polyBits_{name} = 0;");
                        sb.AppendLine($"        if (this.{name} != null)");
                        sb.AppendLine($"            _polyBits_{name} = ((global::BitSerializer.IBitSerializable)this.{name}).GetTotalBitLength();");
                        sb.AppendLine($"        if ((_polyBits_{name} & 7) != 0)");
                        sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidOperation($\"Polymorphic '{name}' serializes to {{_polyBits_{name}}} bits which is not byte-aligned; the secondary [BitFieldRelated(ByteLength)] binding requires the runtime poly type's size to be a whole number of bytes.\");");
                        sb.AppendLine($"        int _polyBytes_{name} = _polyBits_{name} >> 3;");

                        string wireRaw = field.SecondaryValueConverterTypeFullName != null && field.SecondaryValueConverterHasSerialize
                            ? (field.SecondaryValueConverterSerializeHasContext
                                ? $"{field.SecondaryValueConverterTypeFullName}.OnSerializeConvert((object)_polyBytes_{name}, context)"
                                : $"{field.SecondaryValueConverterTypeFullName}.OnSerializeConvert((object)_polyBytes_{name})")
                            : $"_polyBytes_{name}";
                        string wireValue = field.SecondaryValueConverterTypeFullName != null && field.SecondaryValueConverterHasSerialize
                            ? $"global::System.Convert.ToInt64({wireRaw})"
                            : $"(long){wireRaw}";
                        sb.AppendLine($"        long _polyWire_{name} = {wireValue};");
                        if (byteLenField.BitLength < 32)
                        {
                            long maxValue = (1L << byteLenField.BitLength) - 1;
                            sb.AppendLine($"        if (_polyWire_{name} < 0 || _polyWire_{name} > {maxValue})");
                            sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidOperation($\"Polymorphic '{name}' produced wire length {{_polyWire_{name}}} which cannot fit in the {byteLenField.BitLength}-bit byte-length field '{byteLenField.MemberName}'.\");");
                        }
                        else if (byteLenField.BitLength == 32)
                        {
                            string carrierMax = byteLenField.MemberTypeName == "int"
                                ? "(long)int.MaxValue"
                                : "(long)uint.MaxValue";
                            sb.AppendLine($"        if (_polyWire_{name} < 0 || _polyWire_{name} > {carrierMax})");
                            sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidOperation($\"Polymorphic '{name}' produced wire length {{_polyWire_{name}}} which cannot fit in the {byteLenField.MemberName} carrier ({byteLenField.MemberTypeName}).\");");
                        }
                        sb.AppendLine($"        this.{byteLenField.MemberName} = ({byteLenField.MemberTypeName})_polyWire_{name};");
                    }
                }
            }
        }
    }

    private static void EmitLengthFieldStringBackfill(StringBuilder sb, BitFieldModel field, BitFieldModel lenField)
    {
        var name = field.MemberName;
        long lengthMax = field.LengthFieldBitWidth == 32 ? uint.MaxValue : (1L << field.LengthFieldBitWidth) - 1;

        sb.AppendLine($"        int _lfsLen_{name} = global::BitSerializer.BitStringHelper.GetByteCount(this.{name}, {GetBitStringEncodingExpression(field.StringEncodingName)}, {field.LengthFieldMaxBytes});");

        if (field.LengthFieldBitWidth < 32)
        {
            sb.AppendLine($"        if (_lfsLen_{name} > {lengthMax})");
            sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidOperation($\"String '{name}' encoded byte length {{_lfsLen_{name}}} exceeds the maximum ({lengthMax}) representable by the {field.LengthFieldBitWidth}-bit length field '{lenField.MemberName}'.\");");
        }

        sb.AppendLine($"        this.{lenField.MemberName} = ({lenField.MemberTypeName})_lfsLen_{name};");
    }

    private static void EmitNestedByteLengthBackfill(StringBuilder sb, BitFieldModel field, BitFieldModel relatedField)
    {
        var name = field.MemberName;
        bool isStatic = !field.IsPotentiallyDynamic
                        && !field.IsTypeParameter
                        && field.BitLength > 0;

        sb.AppendLine($"        int _nbits_{name} = 0;");
        if (field.IsTypeParameter)
        {
            sb.AppendLine($"        _nbits_{name} = global::BitSerializer.BitSerializerDefaults.GetTotalBitLengthGeneric(this.{name});");
        }
        else if (field.NestedIsReferenceType)
        {
            sb.AppendLine($"        if (this.{name} != null)");
            sb.AppendLine("        {");
            if (isStatic)
                sb.AppendLine($"            _nbits_{name} = {field.BitLength};");
            else
                sb.AppendLine($"            _nbits_{name} = ((global::BitSerializer.IBitSerializable)this.{name}).GetTotalBitLength();");
            sb.AppendLine("        }");
        }
        else
        {
            if (isStatic)
                sb.AppendLine($"        _nbits_{name} = {field.BitLength};");
            else
                sb.AppendLine($"        _nbits_{name} = global::BitSerializer.BitSerializerDefaults.GetTotalBitLengthGeneric(this.{name});");
        }

        sb.AppendLine($"        if ((_nbits_{name} & 7) != 0)");
        sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidOperation($\"Nested '{name}' serializes to {{_nbits_{name}}} bits which is not byte-aligned; RelationKind=ByteLength requires the nested type's runtime size to be a whole number of bytes.\");");
        sb.AppendLine($"        int _nbytes_{name} = _nbits_{name} >> 3;");

        string wireRaw = field.ValueConverterTypeFullName != null && field.ValueConverterHasSerialize
            ? (field.ValueConverterSerializeHasContext
                ? $"{field.ValueConverterTypeFullName}.OnSerializeConvert((object)_nbytes_{name}, context)"
                : $"{field.ValueConverterTypeFullName}.OnSerializeConvert((object)_nbytes_{name})")
            : $"_nbytes_{name}";

        string wireValue = field.ValueConverterTypeFullName != null && field.ValueConverterHasSerialize
            ? $"global::System.Convert.ToInt64({wireRaw})"
            : $"(long){wireRaw}";
        sb.AppendLine($"        long _nwire_{name} = {wireValue};");
        if (relatedField.BitLength < 32)
        {
            long maxValue = (1L << relatedField.BitLength) - 1;
            sb.AppendLine($"        if (_nwire_{name} < 0 || _nwire_{name} > {maxValue})");
            sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidOperation($\"Nested '{name}' produced wire length {{_nwire_{name}}} which cannot fit in the {relatedField.BitLength}-bit field '{relatedField.MemberName}'.\");");
        }
        sb.AppendLine($"        this.{relatedField.MemberName} = ({relatedField.MemberTypeName})_nwire_{name};");
    }

    private static void EmitByteLengthBackfill(StringBuilder sb, BitFieldModel field, BitFieldModel relatedField)
    {
        var name = field.MemberName;
        var lengthProp = field.IsArray ? "Length" : "Count";
        bool elementIsDynamic = field.ListElementHasDynamicLength
                                || field.ListElementIsManualBitSerializable;

        sb.AppendLine($"        int _collBits_{name} = 0;");
        sb.AppendLine($"        if (this.{name} != null)");
        sb.AppendLine("        {");
        if (elementIsDynamic)
        {
            sb.AppendLine($"            for (int _i = 0; _i < this.{name}.{lengthProp}; _i++)");
            if (field.ListElementIsTypeParameter || !field.ListElementIsReferenceType)
                sb.AppendLine($"                _collBits_{name} += global::BitSerializer.BitSerializerDefaults.GetTotalBitLengthGeneric(this.{name}[_i]);");
            else
                sb.AppendLine($"                _collBits_{name} += ((global::BitSerializer.IBitSerializable)this.{name}[_i]).GetTotalBitLength();");
        }
        else
        {
            sb.AppendLine($"            _collBits_{name} = this.{name}.{lengthProp} * {field.ListElementBitLength};");
        }
        sb.AppendLine("        }");

        sb.AppendLine($"        if ((_collBits_{name} & 7) != 0)");
        sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidOperation($\"Collection '{name}' serializes to {{_collBits_{name}}} bits which is not byte-aligned; RelationKind=ByteLength requires a byte-aligned total.\");");
        sb.AppendLine($"        int _collBytes_{name} = _collBits_{name} >> 3;");

        string wireRaw = field.ValueConverterTypeFullName != null && field.ValueConverterHasSerialize
            ? (field.ValueConverterSerializeHasContext
                ? $"{field.ValueConverterTypeFullName}.OnSerializeConvert((object)_collBytes_{name}, context)"
                : $"{field.ValueConverterTypeFullName}.OnSerializeConvert((object)_collBytes_{name})")
            : $"_collBytes_{name}";

        string wireValue = field.ValueConverterTypeFullName != null && field.ValueConverterHasSerialize
            ? $"global::System.Convert.ToInt64({wireRaw})"
            : $"(long){wireRaw}";
        sb.AppendLine($"        long _wire_{name} = {wireValue};");
        if (relatedField.BitLength < 32)
        {
            long maxValue = (1L << relatedField.BitLength) - 1;
            sb.AppendLine($"        if (_wire_{name} < 0 || _wire_{name} > {maxValue})");
            sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidOperation($\"Collection '{name}' produced wire length {{_wire_{name}}} which cannot fit in the {relatedField.BitLength}-bit field '{relatedField.MemberName}'.\");");
        }
        sb.AppendLine($"        this.{relatedField.MemberName} = ({relatedField.MemberTypeName})_wire_{name};");
    }

    public static string EmitRootEntries(TypeModel model, string bitOrder)
    {
        var sb = new StringBuilder(512);
        var newKeyword = model.HasBitSerializableBaseType ? "new " : "";
        bool hasHooks = model.HasSerializeContext || model.HasBeforeSerialize || model.HasAfterSerialize;
        bool staticLen = !model.HasDynamicLength;
        int staticRequiredBytes = (model.TotalBitLength + 7) >> 3;
        string selfRef = (model.IsClass || model.HasExplicitHook) ? "((global::BitSerializer.IBitSerializable)this)" : "this";

        // 1. TrySerialize{bitOrder}
        sb.AppendLine($"    public {newKeyword}global::System.Buffers.OperationStatus TrySerialize{bitOrder}(global::System.Span<byte> destination, out int bytesWritten)");
        sb.AppendLine("    {");
        if (staticLen)
        {
            sb.AppendLine($"        if (destination.Length < {staticRequiredBytes})");
            sb.AppendLine("        {");
            sb.AppendLine("            bytesWritten = 0;");
            sb.AppendLine("            return global::System.Buffers.OperationStatus.DestinationTooSmall;");
            sb.AppendLine("        }");
            if (!hasHooks && model.CanSkipClearOnSerialize)
            {
                sb.AppendLine($"        Serialize{bitOrder}Aligned(destination, 0, null);");
                sb.AppendLine($"        bytesWritten = {staticRequiredBytes};");
                sb.AppendLine("        return global::System.Buffers.OperationStatus.Done;");
            }
            else
            {
                sb.AppendLine($"        var target = destination.Slice(0, {staticRequiredBytes});");
                if (!model.CanSkipClearOnSerialize)
                    sb.AppendLine("        target.Clear();");
                string ctxVar = "null";
                if (model.HasSerializeContext)
                {
                    sb.AppendLine($"        var ctx = {selfRef}.SerializeContext();");
                    ctxVar = "ctx";
                }
                if (model.HasBeforeSerialize)
                    sb.AppendLine($"        {selfRef}.BeforeSerialize({ctxVar}, target);");
                sb.AppendLine($"        int bitsWritten = Serialize{bitOrder}Aligned(target, 0, {ctxVar});");
                if (model.HasAfterSerialize)
                    sb.AppendLine($"        {selfRef}.AfterSerialize({ctxVar}, target);");
                sb.AppendLine($"        bytesWritten = (bitsWritten + 7) >> 3;");
                sb.AppendLine("        return global::System.Buffers.OperationStatus.Done;");
            }
        }
        else
        {
            sb.AppendLine("        int requiredBytes = (GetTotalBitLength() + 7) >> 3;");
            sb.AppendLine("        if (destination.Length < requiredBytes)");
            sb.AppendLine("        {");
            sb.AppendLine("            bytesWritten = 0;");
            sb.AppendLine("            return global::System.Buffers.OperationStatus.DestinationTooSmall;");
            sb.AppendLine("        }");
            sb.AppendLine("        var target = destination.Slice(0, requiredBytes);");
            if (!model.CanSkipClearOnSerialize)
                sb.AppendLine("        target.Clear();");
            string ctxVar = "null";
            if (model.HasSerializeContext)
            {
                sb.AppendLine($"        var ctx = {selfRef}.SerializeContext();");
                ctxVar = "ctx";
            }
            if (model.HasBeforeSerialize)
                sb.AppendLine($"        {selfRef}.BeforeSerialize({ctxVar}, target);");
            sb.AppendLine($"        int bitsWritten = Serialize{bitOrder}Aligned(target, 0, {ctxVar});");
            if (model.HasAfterSerialize)
                sb.AppendLine($"        {selfRef}.AfterSerialize({ctxVar}, target);");
            sb.AppendLine("        if (bitsWritten < 0 || bitsWritten > (long)target.Length * 8)");
            sb.AppendLine("            global::BitSerializer.BitThrowHelper.ThrowInvalidOperation($\"Serializer returned {bitsWritten} bits for a {target.Length}-byte destination.\");");
            sb.AppendLine("        bytesWritten = (bitsWritten + 7) >> 3;");
            sb.AppendLine("        return global::System.Buffers.OperationStatus.Done;");
        }
        sb.AppendLine("    }");
        sb.AppendLine();

        // 2. SerializeSpan{bitOrder} (compatibility API: passes full span to hooks!)
        sb.AppendLine($"    public {newKeyword}void SerializeSpan{bitOrder}(global::System.Span<byte> bytes)");
        sb.AppendLine("    {");
        if (staticLen)
        {
            sb.AppendLine($"        if (bytes.Length < {staticRequiredBytes})");
            sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowArgumentException(\"Destination requires at least {staticRequiredBytes} bytes.\", \"bytes\");");
            if (!model.CanSkipClearOnSerialize)
                sb.AppendLine($"        bytes.Slice(0, {staticRequiredBytes}).Clear();");
        }
        else
        {
            sb.AppendLine("        int requiredBytes = (GetTotalBitLength() + 7) >> 3;");
            sb.AppendLine("        if (bytes.Length < requiredBytes)");
            sb.AppendLine("            global::BitSerializer.BitThrowHelper.ThrowArgumentException($\"Destination requires at least {requiredBytes} bytes.\", \"bytes\");");
            if (!model.CanSkipClearOnSerialize)
                sb.AppendLine("        bytes.Slice(0, requiredBytes).Clear();");
        }
        {
            string ctxVar = "null";
            if (model.HasSerializeContext)
            {
                sb.AppendLine($"        var ctx = {selfRef}.SerializeContext();");
                ctxVar = "ctx";
            }
            if (model.HasBeforeSerialize)
                sb.AppendLine($"        {selfRef}.BeforeSerialize({ctxVar}, bytes);");
            sb.AppendLine($"        Serialize{bitOrder}Aligned(bytes, 0, {ctxVar});");
            if (model.HasAfterSerialize)
                sb.AppendLine($"        {selfRef}.AfterSerialize({ctxVar}, bytes);");
        }
        sb.AppendLine("    }");
        sb.AppendLine();

        // 3. SerializeArray{bitOrder} (allocating API: new byte[] is already zeroed by CLR!)
        sb.AppendLine($"    public {newKeyword}byte[] SerializeArray{bitOrder}()");
        sb.AppendLine("    {");
        if (staticLen)
            sb.AppendLine($"        var bytes = new byte[{staticRequiredBytes}];");
        else
            sb.AppendLine("        var bytes = new byte[(GetTotalBitLength() + 7) >> 3];");
        {
            string ctxVar = "null";
            if (model.HasSerializeContext)
            {
                sb.AppendLine($"        var ctx = {selfRef}.SerializeContext();");
                ctxVar = "ctx";
            }
            if (model.HasBeforeSerialize)
                sb.AppendLine($"        {selfRef}.BeforeSerialize({ctxVar}, bytes);");
            if (staticLen)
            {
                sb.AppendLine($"        Serialize{bitOrder}Aligned(bytes, 0, {ctxVar});");
            }
            else
            {
                sb.AppendLine($"        int bitsWritten = Serialize{bitOrder}Aligned(bytes, 0, {ctxVar});");
                sb.AppendLine("        if (bitsWritten < 0 || bitsWritten > (long)bytes.Length * 8)");
                sb.AppendLine("            global::BitSerializer.BitThrowHelper.ThrowInvalidOperation($\"Serializer returned {bitsWritten} bits for a {bytes.Length}-byte destination.\");");
            }
            if (model.HasAfterSerialize)
                sb.AppendLine($"        {selfRef}.AfterSerialize({ctxVar}, bytes);");
        }
        sb.AppendLine("        return bytes;");
        sb.AppendLine("    }");

        return sb.ToString();
    }

    public static string EmitAlignedMethod(TypeModel model, string bitOrder)
    {
        var helper = bitOrder == "LSB" ? "global::BitSerializer.BitHelperLSB" : "global::BitSerializer.BitHelperMSB";
        var methodName = $"Serialize{bitOrder}";
        var alignedMethodName = $"Serialize{bitOrder}Aligned";
        bool isLsb = bitOrder == "LSB";

        var sb = new StringBuilder(1024);
        var newKeyword = model.HasBitSerializableBaseType ? "new " : "";
        bool shouldInline = !model.HasDynamicLength && !model.HasBitSerializableBaseType
                            && model.Fields.Count <= 6 && model.CrcGroups.Count == 0
                            && model.Fields.All(f => f.IsNumericOrEnum || (f.IsNestedType && !f.IsManualBitSerializable && !f.IsPolymorphic && !f.IsTypeParameter));
        if (shouldInline)
            sb.AppendLine("    [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]");
        sb.AppendLine($"    public {newKeyword}int {alignedMethodName}(global::System.Span<byte> bytes, int byteOffset, object? context)");
        sb.AppendLine("    {");
        sb.AppendLine("        OnSerializing(context);");

        // For static byte-aligned non-derived types, slice once so JIT eliminates all subsequent Span bounds checks!
        bool useFixedSlice = !model.HasDynamicLength
                             && !model.HasBitSerializableBaseType
                             && model.TotalBitLength > 0
                             && (model.TotalBitLength & 7) == 0;
        string targetSpan = "bytes";
        if (useFixedSlice)
        {
            sb.AppendLine($"        var _dst = bytes.Slice(byteOffset, {model.TotalBitLength >> 3});");
            targetSpan = "_dst";
        }

        string? runtimeOffsetVar = null; // in BITS (relative to targetSpan)
        int runtimeStaticEnd = 0;
        bool runtimeIsByteAligned = true;

        if (model.HasBitSerializableBaseType)
        {
            if (model.BaseHasDynamicLength)
            {
                sb.AppendLine($"        int _baseEndBit = (byteOffset << 3) + base.{alignedMethodName}(bytes, byteOffset, context);");
                runtimeOffsetVar = "_baseEndBit";
                runtimeStaticEnd = model.BaseBitLength;
                runtimeIsByteAligned = false;
            }
            else
            {
                sb.AppendLine($"        base.{alignedMethodName}(bytes, byteOffset, context);");
            }
        }

        // Pre-backfill converters
        foreach (var f in model.Fields)
        {
            bool convertsListValue = f.IsList && f.RelationKind != 1;
            if ((convertsListValue || f.IsLengthFieldString)
                && f.ValueConverterTypeFullName != null && f.ValueConverterHasSerialize)
            {
                var ma = $"this.{f.MemberName}";
                var convertCall = BuildSerializeConverterCall(f, ma);
                sb.AppendLine($"        {ma} = ({f.MemberTypeFullName}){convertCall};");
            }
        }

        EmitAutoBackfill(sb, model);

        string baseBitExpr = useFixedSlice ? "0" : "(byteOffset << 3)";
        string baseByteExpr = useFixedSlice ? "0" : "byteOffset";

        for (int idx = 0; idx < model.Fields.Count; idx++)
        {
            var field = model.Fields[idx];
            var memberAccess = $"this.{field.MemberName}";
            var usesRuntimeBitLength = UsesRuntimeBitLength(field);

            // Bit offset expression relative to targetSpan
            string bitOffsetExpr;
            string? byteOffsetExpr = null;
            if (runtimeOffsetVar is null)
            {
                bitOffsetExpr = useFixedSlice ? field.BitStartIndex.ToString() : $"(byteOffset << 3) + {field.BitStartIndex}";
                if ((field.BitStartIndex & 7) == 0)
                {
                    int b = field.BitStartIndex >> 3;
                    byteOffsetExpr = useFixedSlice
                        ? b.ToString()
                        : (b == 0 ? "byteOffset" : $"byteOffset + {b}");
                }
            }
            else
            {
                int diff = field.BitStartIndex - runtimeStaticEnd;
                bitOffsetExpr = diff == 0 ? runtimeOffsetVar : $"{runtimeOffsetVar} + {diff}";
                if (runtimeIsByteAligned && (diff & 7) == 0)
                {
                    int bDiff = diff >> 3;
                    byteOffsetExpr = bDiff == 0 ? $"({runtimeOffsetVar} >> 3)" : $"(({runtimeOffsetVar} >> 3) + {bDiff})";
                }
            }

            // Try bitfield pack group when byte-aligned!
            if (byteOffsetExpr != null
                && TypeAnalyzer.TryMatchPackGroup(model.Fields, idx, model.CrcGroups, out int packEndIdx, out int packBits))
            {
                // Capture dynamic CRC start if first field in pack is FirstIncludeMemberName
                foreach (var crc in model.CrcGroups)
                {
                    if (crc.HasDynamicInclude && crc.FirstIncludeMemberName == field.MemberName)
                        sb.AppendLine($"        int _crcStartBit_{crc.TargetFieldName} = {bitOffsetExpr};");
                }

                EmitPackedGroupSerialize(sb, model.Fields, idx, packEndIdx, packBits, isLsb, targetSpan, byteOffsetExpr);

                var lastPacked = model.Fields[packEndIdx];
                foreach (var crc in model.CrcGroups)
                {
                    if (crc.HasDynamicInclude && crc.LastIncludeMemberName == lastPacked.MemberName)
                        sb.AppendLine($"        int _crcEndBit_{crc.TargetFieldName} = {bitOffsetExpr} + {packBits};");
                }

                idx = packEndIdx;
                continue;
            }

            foreach (var crc in model.CrcGroups)
            {
                if (crc.HasDynamicInclude && crc.FirstIncludeMemberName == field.MemberName)
                    sb.AppendLine($"        int _crcStartBit_{crc.TargetFieldName} = {bitOffsetExpr};");
            }

            if (field.IsCrcResult)
                sb.AppendLine($"        int _crcFieldBitOff_{field.MemberName} = {bitOffsetExpr};");

            string? fieldEndVar = null;
            bool fieldEndsByteAligned = false;

            if (field.IsFixedString)
            {
                EmitSerializeConverter(sb, field, memberAccess);
                EmitFixedStringSerializeAligned(sb, field, targetSpan, memberAccess, bitOffsetExpr, byteOffsetExpr);
                fieldEndsByteAligned = byteOffsetExpr != null;
            }
            else if (field.IsTerminatedString)
            {
                EmitSerializeConverter(sb, field, memberAccess);
                fieldEndVar = $"_bitIndex_{field.MemberName}";
                EmitTerminatedStringSerializeAligned(sb, field, targetSpan, memberAccess, fieldEndVar, bitOffsetExpr, byteOffsetExpr);
                fieldEndsByteAligned = true;
            }
            else if (field.IsLengthPrefixString)
            {
                EmitSerializeConverter(sb, field, memberAccess);
                fieldEndVar = $"_bitIndex_{field.MemberName}";
                EmitLengthPrefixStringSerializeAligned(sb, field, helper, targetSpan, memberAccess, fieldEndVar, bitOffsetExpr, byteOffsetExpr);
                fieldEndsByteAligned = true;
            }
            else if (field.IsLengthFieldString)
            {
                fieldEndVar = $"_bitIndex_{field.MemberName}";
                EmitLengthFieldStringSerializeAligned(sb, field, targetSpan, fieldEndVar, bitOffsetExpr, byteOffsetExpr);
                fieldEndsByteAligned = true;
            }
            else if (field.IsList)
            {
                fieldEndVar = $"_bitIndex_{field.MemberName}";
                fieldEndsByteAligned = EmitListSerializeAligned(sb, field, helper, bitOrder, targetSpan, memberAccess, fieldEndVar, bitOffsetExpr, byteOffsetExpr);
            }
            else if (field.IsPolymorphic)
            {
                EmitSerializeConverter(sb, field, memberAccess);
                if (usesRuntimeBitLength)
                {
                    fieldEndVar = $"_bitIndex_{field.MemberName}";
                    EmitPolymorphicSerializeAligned(sb, field, targetSpan, memberAccess, bitOrder, bitOffsetExpr, byteOffsetExpr, fieldEndVar);
                    fieldEndsByteAligned = false;
                }
                else
                {
                    EmitPolymorphicSerializeAligned(sb, field, targetSpan, memberAccess, bitOrder, bitOffsetExpr, byteOffsetExpr, null);
                    fieldEndsByteAligned = byteOffsetExpr != null && (field.BitLength & 7) == 0;
                }
            }
            else if (field.IsTypeParameter)
            {
                EmitSerializeConverter(sb, field, memberAccess);
                fieldEndVar = $"_bitIndex_{field.MemberName}";
                bool isByteLengthCarrier = field.RelationKind == 1 && field.RelatedMemberName != null;
                if (isByteLengthCarrier)
                {
                    sb.AppendLine($"        int {fieldEndVar} = {bitOffsetExpr};");
                    sb.AppendLine($"        if (typeof({field.MemberTypeName}).IsValueType || {memberAccess} != null)");
                    sb.AppendLine($"            {fieldEndVar} = {bitOffsetExpr} + global::BitSerializer.BitSerializerDefaults.{methodName}Generic({memberAccess}!, {targetSpan}, {bitOffsetExpr}, context);");
                }
                else
                {
                    sb.AppendLine($"        int {fieldEndVar} = {bitOffsetExpr} + global::BitSerializer.BitSerializerDefaults.{methodName}Generic({memberAccess}!, {targetSpan}, {bitOffsetExpr}, context);");
                }
                fieldEndsByteAligned = false;
            }
            else if (field.IsNestedType)
            {
                EmitSerializeConverter(sb, field, memberAccess);
                string ctxArg = "context";
                string ibsExpr = $"(global::BitSerializer.IBitSerializable){memberAccess}";
                bool isByteLengthCarrier = field.RelationKind == 1 && field.RelatedMemberName != null;
                bool emitNullGuard = isByteLengthCarrier && field.NestedIsReferenceType;

                if (usesRuntimeBitLength)
                {
                    fieldEndVar = $"_bitIndex_{field.MemberName}";
                    sb.AppendLine($"        int {fieldEndVar} = {bitOffsetExpr};");
                }

                string indent = "        ";
                if (emitNullGuard)
                {
                    sb.AppendLine($"        if ({memberAccess} != null)");
                    sb.AppendLine("        {");
                    indent = "            ";
                }

                if (field.NestedHasOwnContext)
                {
                    string sliceOff = byteOffsetExpr ?? $"(({bitOffsetExpr}) >> 3)";
                    sb.AppendLine($"{indent}int _nestedByteOff_{field.MemberName} = {sliceOff};");
                    sb.AppendLine($"{indent}var _nestedCtx_{field.MemberName} = ({ibsExpr}).SerializeContext();");
                    sb.AppendLine($"{indent}({ibsExpr}).BeforeSerialize(_nestedCtx_{field.MemberName}, {targetSpan}.Slice(_nestedByteOff_{field.MemberName}));");
                    ctxArg = $"_nestedCtx_{field.MemberName}";
                }

                string callExpr;
                if (field.IsManualBitSerializable)
                    callExpr = $"({ibsExpr}).{methodName}({targetSpan}, {bitOffsetExpr}, {ctxArg})";
                else if (byteOffsetExpr != null)
                    callExpr = $"{memberAccess}.{alignedMethodName}({targetSpan}, {byteOffsetExpr}, {ctxArg})";
                else
                    callExpr = $"{memberAccess}.{methodName}({targetSpan}, {bitOffsetExpr}, {ctxArg})";

                if (usesRuntimeBitLength)
                    sb.AppendLine($"{indent}{fieldEndVar} = {bitOffsetExpr} + {callExpr};");
                else
                    sb.AppendLine($"{indent}{callExpr};");

                if (field.NestedHasOwnContext)
                    sb.AppendLine($"{indent}({ibsExpr}).AfterSerialize(_nestedCtx_{field.MemberName}, {targetSpan}.Slice(_nestedByteOff_{field.MemberName}));");

                if (emitNullGuard)
                    sb.AppendLine("        }");

                fieldEndsByteAligned = false;
            }
            else if (field.IsNumericOrEnum)
            {
                if (!field.IsCrcResult)
                {
                    var fieldHelper = ResolveFieldHelper(helper, field.Endian);
                    EmitPrimitiveSerializeAligned(sb, field, fieldHelper, targetSpan, memberAccess, bitOffsetExpr, byteOffsetExpr);
                }
                fieldEndsByteAligned = byteOffsetExpr != null && (field.BitLength & 7) == 0;
            }

            foreach (var crc in model.CrcGroups)
            {
                if (crc.HasDynamicInclude && crc.LastIncludeMemberName == field.MemberName)
                {
                    string endExpr = usesRuntimeBitLength
                        ? fieldEndVar!
                        : $"{bitOffsetExpr} + {field.BitLength}";
                    sb.AppendLine($"        int _crcEndBit_{crc.TargetFieldName} = {endExpr};");
                }
            }

            if (usesRuntimeBitLength)
            {
                runtimeOffsetVar = fieldEndVar!;
                runtimeStaticEnd = GetStaticFieldEnd(field);
                runtimeIsByteAligned = fieldEndsByteAligned;
            }
        }

        // Emit CRC computation blocks
        EmitCrcBlocks(sb, model, helper, targetSpan, useFixedSlice ? "0" : "byteOffset", baseBitExpr, runtimeOffsetVar, runtimeStaticEnd, isAlignedPath: true);

        if (runtimeOffsetVar is not null)
        {
            string returnExpr = runtimeOffsetVar;
            int trailingBits = model.TotalBitLength - runtimeStaticEnd;
            if (trailingBits > 0)
                returnExpr = $"{runtimeOffsetVar} + {trailingBits}";
            sb.AppendLine(useFixedSlice
                ? $"        return {returnExpr};"
                : $"        return {returnExpr} - (byteOffset << 3);");
        }
        else
        {
            sb.AppendLine($"        return {model.TotalBitLength};");
        }

        sb.AppendLine("    }");
        return sb.ToString();
    }

    private static void EmitPackedGroupSerialize(
        StringBuilder sb, List<BitFieldModel> fields, int startIdx, int endIdx, int packBits,
        bool isLsb, string targetSpan, string byteOffsetExpr)
    {
        int packStartBit = fields[startIdx].BitStartIndex;
        bool useULong = packBits == 64;
        string accType = useULong ? "ulong" : "uint";
        string maskSuffix = useULong ? "UL" : "U";

        var terms = new List<string>(endIdx - startIdx + 1);
        for (int j = startIdx; j <= endIdx; j++)
        {
            var f = fields[j];
            var memberAccess = $"this.{f.MemberName}";
            var typeName = f.IsEnum ? f.EnumUnderlyingTypeName! : f.MemberTypeName;

            string valExpr;
            if (f.HasConstantValue)
            {
                if (f.IsBool)
                {
                    valExpr = f.ConstantValue != 0 ? "1U" : "0U";
                    sb.AppendLine($"        {memberAccess} = {(f.ConstantValue != 0 ? "true" : "false")};");
                }
                else
                {
                    valExpr = $"unchecked(({typeName}){f.ConstantValue}L)";
                    string assignedLiteral = f.IsEnum
                        ? $"({f.MemberTypeFullName})unchecked(({typeName}){f.ConstantValue}L)"
                        : $"unchecked(({f.MemberTypeFullName}){f.ConstantValue}L)";
                    sb.AppendLine($"        {memberAccess} = {assignedLiteral};");
                }
            }
            else if (f.ValueConverterTypeFullName != null && f.ValueConverterHasSerialize)
            {
                var convertCall = BuildSerializeConverterCall(f, memberAccess);
                var wireTypeName = f.ValueConverterWireTypeFullName ?? typeName;
                if (wireTypeName == "bool")
                    valExpr = $"(({convertCall}) ? 1U : 0U)";
                else if (f.IsBool && !f.ValueConverterIsStronglyTyped)
                    valExpr = $"global::System.Convert.ToUInt64({convertCall})";
                else
                    valExpr = $"unchecked(({wireTypeName}){convertCall})";
            }
            else if (f.IsBool)
            {
                valExpr = $"({memberAccess} ? 1U : 0U)";
            }
            else if (f.IsEnum)
            {
                valExpr = $"unchecked(({typeName}){memberAccess})";
            }
            else
            {
                valExpr = memberAccess;
            }

            int relBit = f.BitStartIndex - packStartBit;
            int w = f.BitLength;
            ulong mask = w == 64 ? ulong.MaxValue : (1UL << w) - 1;
            int shift = isLsb ? relBit : (packBits - relBit - w);

            string masked = $"(unchecked(({accType})({valExpr})) & 0x{mask:X}{maskSuffix})";
            string shifted = shift == 0 ? masked : $"({masked} << {shift})";
            terms.Add(shifted);
        }

        string combined = string.Join(" | ", terms);
        if (packBits == 8)
        {
            sb.AppendLine($"        {targetSpan}[{byteOffsetExpr}] = (byte)({combined});");
        }
        else
        {
            string endian = isLsb ? "LittleEndian" : "BigEndian";
            string methodType = packBits == 16 ? "UInt16" : packBits == 32 ? "UInt32" : "UInt64";
            string castType = packBits == 16 ? "ushort" : packBits == 32 ? "uint" : "ulong";
            sb.AppendLine($"        global::System.Buffers.Binary.BinaryPrimitives.Write{methodType}{endian}({targetSpan}.Slice({byteOffsetExpr}), ({castType})({combined}));");
        }
    }

    private static void EmitPrimitiveSerializeAligned(
        StringBuilder sb, BitFieldModel field, string helper, string targetSpan,
        string memberAccess, string bitOffsetExpr, string? byteOffsetExpr)
    {
        var typeName = field.IsEnum ? field.EnumUnderlyingTypeName! : field.MemberTypeName;
        string wireTypeName = field.IsBool ? GetBitWireTypeName(field.BitLength) : typeName;
        string valueExpr;

        if (field.HasConstantValue)
        {
            if (field.IsBool)
            {
                valueExpr = field.ConstantValue != 0 ? $"({wireTypeName})1" : $"({wireTypeName})0";
                EmitAlignedOrBitPrimitiveWrite(sb, field, helper, wireTypeName, targetSpan, bitOffsetExpr, byteOffsetExpr, valueExpr);
                sb.AppendLine($"        {memberAccess} = {(field.ConstantValue != 0 ? "true" : "false")};");
                return;
            }
            valueExpr = $"unchecked(({typeName}){field.ConstantValue}L)";
            string assignedLiteral = field.IsEnum
                ? $"({field.MemberTypeFullName})unchecked(({typeName}){field.ConstantValue}L)"
                : $"unchecked(({field.MemberTypeFullName}){field.ConstantValue}L)";
            EmitAlignedOrBitPrimitiveWrite(sb, field, helper, wireTypeName, targetSpan, bitOffsetExpr, byteOffsetExpr, valueExpr);
            sb.AppendLine($"        {memberAccess} = {assignedLiteral};");
            return;
        }

        if (field.ValueConverterTypeFullName != null && field.ValueConverterHasSerialize)
        {
            var convertCall = BuildSerializeConverterCall(field, memberAccess);
            if (field.ValueConverterIsStronglyTyped)
            {
                var convWire = field.ValueConverterWireTypeFullName ?? wireTypeName;
                if (convWire == "bool")
                {
                    wireTypeName = GetBitWireTypeName(field.BitLength);
                    valueExpr = $"(({convertCall}) ? ({wireTypeName})1 : ({wireTypeName})0)";
                }
                else if (IsFloatingPointTypeName(convWire))
                {
                    wireTypeName = convWire;
                    valueExpr = convertCall;
                }
                else
                {
                    wireTypeName = convWire;
                    valueExpr = $"unchecked(({wireTypeName}){convertCall})";
                }
            }
            else if (field.IsBool)
            {
                valueExpr = $"unchecked(({wireTypeName})global::System.Convert.ToUInt64({convertCall}))";
            }
            else if (field.IsFloatingPoint)
            {
                wireTypeName = field.MemberTypeName;
                valueExpr = $"({field.MemberTypeName}){convertCall}";
            }
            else
            {
                valueExpr = $"unchecked(({wireTypeName}){convertCall})";
            }
        }
        else if (field.IsBool)
        {
            valueExpr = $"({memberAccess} ? ({wireTypeName})1 : ({wireTypeName})0)";
        }
        else if (field.IsEnum)
        {
            valueExpr = $"unchecked(({typeName}){memberAccess})";
        }
        else
        {
            valueExpr = memberAccess;
        }

        EmitAlignedOrBitPrimitiveWrite(sb, field, helper, wireTypeName, targetSpan, bitOffsetExpr, byteOffsetExpr, valueExpr);
    }

    private static void EmitAlignedOrBitPrimitiveWrite(
        StringBuilder sb, BitFieldModel field, string helper, string typeName,
        string targetSpan, string bitOffsetExpr, string? byteOffsetExpr, string valueExpr)
    {
        if (IsFloatingPointTypeName(typeName))
        {
            string endian = helper.Contains("LSB") ? "LittleEndian" : "BigEndian";
            if (byteOffsetExpr != null)
            {
                string binMethod = GetFloatBinaryMethodName(typeName);
                sb.AppendLine($"        global::System.Buffers.Binary.BinaryPrimitives.Write{binMethod}{endian}({targetSpan}.Slice({byteOffsetExpr}), {valueExpr});");
                return;
            }
            string unsignedType = GetFloatUnsignedTypeName(typeName);
            string bitsExpr = GetFloatToBitsExpr(typeName, valueExpr);
            sb.AppendLine($"        {helper}.SetValueLength<{unsignedType}>({targetSpan}, {bitOffsetExpr}, {field.BitLength}, {bitsExpr});");
            return;
        }

        if (byteOffsetExpr != null && (field.BitLength == 8 || field.BitLength == 16 || field.BitLength == 32 || field.BitLength == 64))
        {
            if (field.BitLength == 8)
            {
                sb.AppendLine($"        {targetSpan}[{byteOffsetExpr}] = unchecked((byte)({valueExpr}));");
                return;
            }
            string endian = helper.Contains("LSB") ? "LittleEndian" : "BigEndian";
            string unsignedType = field.BitLength == 16 ? "ushort" : field.BitLength == 32 ? "uint" : "ulong";
            string methodType = field.BitLength == 16 ? "UInt16" : field.BitLength == 32 ? "UInt32" : "UInt64";
            sb.AppendLine($"        global::System.Buffers.Binary.BinaryPrimitives.Write{methodType}{endian}({targetSpan}.Slice({byteOffsetExpr}), unchecked(({unsignedType})({valueExpr})));");
            return;
        }

        sb.AppendLine($"        {helper}.SetValueLength<{typeName}>({targetSpan}, {bitOffsetExpr}, {field.BitLength}, {valueExpr});");
    }

    private static bool EmitListSerializeAligned(
        StringBuilder sb, BitFieldModel field, string helper, string bitOrder, string targetSpan,
        string memberAccess, string bitIndexVar, string bitOffsetExpr, string? byteOffsetExpr)
    {
        int elemBits = field.ListElementBitLength;
        var serializeMethod = $"Serialize{bitOrder}";
        var alignedSerializeMethod = $"Serialize{bitOrder}Aligned";
        bool isLsb = bitOrder == "LSB";
        bool hasCtx = field.ListElementHasOwnContext;
        string ctxArg = hasCtx ? "_elemCtx" : "context";
        var name = field.MemberName;

        // Bulk fast path for byte-aligned primitive arrays/lists!
        if (byteOffsetExpr != null && !field.ListElementIsNested && !field.ListElementIsManualBitSerializable
            && (elemBits == 8 || elemBits == 16 || elemBits == 32 || elemBits == 64))
        {
            int elemBytes = elemBits >> 3;
            string elemFull = field.ListElementTypeFullName!;
            string nativePrimType = field.ListElementIsEnum
                ? field.ListElementEnumUnderlyingTypeName!
                : field.ListElementIsFloatingPoint
                    ? GetFloatUnsignedTypeName(elemFull)
                    : NormalizePrimitiveTypeName(elemFull);
            bool matchesNativeWidth = !field.ListElementIsBool && GetPrimitiveBitWidth(nativePrimType) == elemBits;
            string spanVar = $"_srcSpan_{name}";

            if (field.ConsumeRemaining)
            {
                EmitCollectionReadSpan(sb, field, memberAccess, spanVar);
                sb.AppendLine($"        int _listCount_{name} = {spanVar}.Length;");
                sb.AppendLine($"        if (_listCount_{name} > 0)");
                sb.AppendLine("        {");
                EmitBulkPrimitiveWrite(sb, spanVar, targetSpan, byteOffsetExpr, $"_listCount_{name}", elemBits, elemBytes, elemFull, nativePrimType, matchesNativeWidth, field.ListElementIsBool, isLsb, "            ");
                sb.AppendLine("        }");
                sb.AppendLine($"        int {bitIndexVar} = {bitOffsetExpr} + _listCount_{name} * {elemBits};");
                return true;
            }

            if (field.PadIfShort && field.FixedCount.HasValue)
            {
                int fixedN = field.FixedCount.Value;
                EmitCollectionReadSpan(sb, field, memberAccess, spanVar);
                sb.AppendLine($"        int _copyCount_{name} = {spanVar}.Length < {fixedN} ? {spanVar}.Length : {fixedN};");
                sb.AppendLine($"        if (_copyCount_{name} > 0)");
                sb.AppendLine("        {");
                EmitBulkPrimitiveWrite(sb, $"{spanVar}.Slice(0, _copyCount_{name})", targetSpan, byteOffsetExpr, $"_copyCount_{name}", elemBits, elemBytes, elemFull, nativePrimType, matchesNativeWidth, field.ListElementIsBool, isLsb, "            ");
                sb.AppendLine("        }");
                sb.AppendLine($"        if (_copyCount_{name} < {fixedN})");
                sb.AppendLine($"            {targetSpan}.Slice(({byteOffsetExpr}) + _copyCount_{name} * {elemBytes}, ({fixedN} - _copyCount_{name}) * {elemBytes}).Clear();");
                sb.AppendLine($"        int {bitIndexVar} = {bitOffsetExpr} + {fixedN * elemBits};");
                return true;
            }

            if (field.FixedCount.HasValue)
            {
                int fixedN = field.FixedCount.Value;
                EmitCollectionReadSpan(sb, field, memberAccess, spanVar);
                EmitBulkPrimitiveWrite(sb, $"{spanVar}.Slice(0, {fixedN})", targetSpan, byteOffsetExpr, fixedN.ToString(), elemBits, elemBytes, elemFull, nativePrimType, matchesNativeWidth, field.ListElementIsBool, isLsb, "        ");
                sb.AppendLine($"        int {bitIndexVar} = {bitOffsetExpr} + {fixedN * elemBits};");
                return true;
            }
            else
            {
                EmitCollectionReadSpan(sb, field, memberAccess, spanVar);
                sb.AppendLine($"        int _listCount_{name} = {spanVar}.Length;");
                sb.AppendLine($"        if (_listCount_{name} > 0)");
                sb.AppendLine("        {");
                EmitBulkPrimitiveWrite(sb, spanVar, targetSpan, byteOffsetExpr, $"_listCount_{name}", elemBits, elemBytes, elemFull, nativePrimType, matchesNativeWidth, field.ListElementIsBool, isLsb, "            ");
                sb.AppendLine("        }");
                sb.AppendLine($"        int {bitIndexVar} = {bitOffsetExpr} + _listCount_{name} * {elemBits};");
                return true;
            }
        }

        // Fast path for byte-aligned nested generated [BitSerialize] lists/arrays!
        if (byteOffsetExpr != null && field.ListElementIsNested && !field.ListElementIsManualBitSerializable)
        {
            string spanVar = $"_listSpan_{name}";
            EmitCollectionReadSpan(sb, field, memberAccess, spanVar);
            string ibsElem = $"(global::BitSerializer.IBitSerializable){spanVar}[_i]";

            if (field.FixedCount.HasValue)
            {
                int fixedN = field.FixedCount.Value;
                if (field.ListElementHasDynamicLength)
                {
                    sb.AppendLine($"        int {bitIndexVar} = {bitOffsetExpr};");
                    sb.AppendLine($"        for (int _i = 0; _i < {fixedN}; _i++)");
                    sb.AppendLine("        {");
                    if (hasCtx) EmitSerializeElementContextBefore(sb, ibsElem, bitIndexVar, targetSpan);
                    sb.AppendLine($"            {bitIndexVar} += {spanVar}[_i].{serializeMethod}({targetSpan}, {bitIndexVar}, {ctxArg});");
                    if (hasCtx) EmitSerializeElementContextAfter(sb, ibsElem, targetSpan);
                    sb.AppendLine("        }");
                    return false;
                }
                else if ((elemBits & 7) == 0)
                {
                    int elemBytes = elemBits >> 3;
                    sb.AppendLine($"        for (int _i = 0; _i < {fixedN}; _i++)");
                    sb.AppendLine("        {");
                    string elemByteOff = $"({byteOffsetExpr}) + _i * {elemBytes}";
                    if (hasCtx)
                    {
                        sb.AppendLine($"            int _elemByteOff = {elemByteOff};");
                        sb.AppendLine($"            var _elemCtx = ({ibsElem}).SerializeContext();");
                        sb.AppendLine($"            ({ibsElem}).BeforeSerialize(_elemCtx, {targetSpan}.Slice(_elemByteOff));");
                    }
                    sb.AppendLine($"            {spanVar}[_i].{alignedSerializeMethod}({targetSpan}, {elemByteOff}, {ctxArg});");
                    if (hasCtx)
                        sb.AppendLine($"            ({ibsElem}).AfterSerialize(_elemCtx, {targetSpan}.Slice(_elemByteOff));");
                    sb.AppendLine("        }");
                    sb.AppendLine($"        int {bitIndexVar} = {bitOffsetExpr} + {fixedN * elemBits};");
                    return true;
                }
            }
            else if (!field.ListElementHasDynamicLength && (elemBits & 7) == 0)
            {
                int elemBytes = elemBits >> 3;
                sb.AppendLine($"        int _byteCursor_{name} = {byteOffsetExpr};");
                sb.AppendLine($"        for (int _i = 0; _i < {spanVar}.Length; _i++)");
                sb.AppendLine("        {");
                if (hasCtx)
                {
                    sb.AppendLine($"            var _elemCtx = ({ibsElem}).SerializeContext();");
                    sb.AppendLine($"            ({ibsElem}).BeforeSerialize(_elemCtx, {targetSpan}.Slice(_byteCursor_{name}));");
                }
                sb.AppendLine($"            {spanVar}[_i].{alignedSerializeMethod}({targetSpan}, _byteCursor_{name}, {ctxArg});");
                if (hasCtx)
                    sb.AppendLine($"            ({ibsElem}).AfterSerialize(_elemCtx, {targetSpan}.Slice(_byteCursor_{name}));");
                sb.AppendLine($"            _byteCursor_{name} += {elemBytes};");
                sb.AppendLine("        }");
                sb.AppendLine($"        int {bitIndexVar} = _byteCursor_{name} << 3;");
                return true;
            }
            else if (field.ListElementHasDynamicLength)
            {
                sb.AppendLine($"        int {bitIndexVar} = {bitOffsetExpr};");
                sb.AppendLine($"        for (int _i = 0; _i < {spanVar}.Length; _i++)");
                sb.AppendLine("        {");
                if (hasCtx) EmitSerializeElementContextBefore(sb, ibsElem, bitIndexVar, targetSpan);
                sb.AppendLine($"            {bitIndexVar} += {spanVar}[_i].{serializeMethod}({targetSpan}, {bitIndexVar}, {ctxArg});");
                if (hasCtx) EmitSerializeElementContextAfter(sb, ibsElem, targetSpan);
                sb.AppendLine("        }");
                return false;
            }
        }

        // General fallback (sub-byte elements, manual IBitSerializable, unaligned offset)
        EmitListSerialize(sb, field, helper, memberAccess, bitIndexVar, bitOffsetExpr, targetSpan);
        return false;
    }

    private static void EmitCollectionReadSpan(StringBuilder sb, BitFieldModel field, string memberAccess, string spanVar)
    {
        if (field.IsArray)
            sb.AppendLine($"        var {spanVar} = global::System.MemoryExtensions.AsSpan({memberAccess});");
        else
            sb.AppendLine($"        var {spanVar} = global::System.Runtime.InteropServices.CollectionsMarshal.AsSpan({memberAccess});");
    }

    private static void EmitBulkPrimitiveWrite(
        StringBuilder sb, string srcSpanExpr, string targetSpan, string byteOffsetExpr, string countExpr,
        int elemBits, int elemBytes, string elemFull, string nativePrimType, bool matchesNativeWidth,
        bool isBool, bool isLsb, string indent)
    {
        if (isBool)
        {
            string boolEndian = isLsb ? "LittleEndian" : "BigEndian";
            string boolMethodType = elemBits == 16 ? "UInt16" : elemBits == 32 ? "UInt32" : "UInt64";
            string boolCastType = elemBits == 8 ? "byte" : elemBits == 16 ? "ushort" : elemBits == 32 ? "uint" : "ulong";
            sb.AppendLine($"{indent}var _wSrc = {srcSpanExpr};");
            sb.AppendLine($"{indent}int _wOff = {byteOffsetExpr};");
            sb.AppendLine($"{indent}for (int _i = 0; _i < _wSrc.Length; _i++)");
            sb.AppendLine($"{indent}{{");
            if (elemBits == 8)
                sb.AppendLine($"{indent}    {targetSpan}[_wOff + _i] = _wSrc[_i] ? (byte)1 : (byte)0;");
            else
                sb.AppendLine($"{indent}    global::System.Buffers.Binary.BinaryPrimitives.Write{boolMethodType}{boolEndian}({targetSpan}.Slice(_wOff + _i * {elemBytes}), _wSrc[_i] ? ({boolCastType})1 : ({boolCastType})0);");
            sb.AppendLine($"{indent}}}");
            return;
        }

        if (elemBits == 8 && matchesNativeWidth)
        {
            if (elemFull == "byte" || elemFull == "global::System.Byte")
                sb.AppendLine($"{indent}{srcSpanExpr}.CopyTo({targetSpan}.Slice({byteOffsetExpr}, {countExpr}));");
            else
                sb.AppendLine($"{indent}global::System.Runtime.InteropServices.MemoryMarshal.AsBytes({srcSpanExpr}).CopyTo({targetSpan}.Slice({byteOffsetExpr}, {countExpr}));");
            return;
        }

        if (matchesNativeWidth && (elemBits == 16 || elemBits == 32 || elemBits == 64))
        {
            string dstSlice = $"{targetSpan}.Slice({byteOffsetExpr}, ({countExpr}) * {elemBytes})";
            string cond = isLsb ? "global::System.BitConverter.IsLittleEndian" : "!global::System.BitConverter.IsLittleEndian";
            sb.AppendLine($"{indent}if ({cond})");
            sb.AppendLine($"{indent}{{");
            sb.AppendLine($"{indent}    global::System.Runtime.InteropServices.MemoryMarshal.AsBytes({srcSpanExpr}).CopyTo({dstSlice});");
            sb.AppendLine($"{indent}}}");
            sb.AppendLine($"{indent}else");
            sb.AppendLine($"{indent}{{");
            string srcCast = (elemFull == nativePrimType || NormalizePrimitiveTypeName(elemFull) == nativePrimType)
                ? srcSpanExpr
                : $"global::System.Runtime.InteropServices.MemoryMarshal.Cast<{elemFull}, {nativePrimType}>({srcSpanExpr})";
            sb.AppendLine($"{indent}    global::System.Buffers.Binary.BinaryPrimitives.ReverseEndianness({srcCast}, global::System.Runtime.InteropServices.MemoryMarshal.Cast<byte, {nativePrimType}>({dstSlice}));");
            sb.AppendLine($"{indent}}}");
            return;
        }

        // Narrower wire width than CLR element type (e.g. int[] with [BitField(16)])
        string endian = isLsb ? "LittleEndian" : "BigEndian";
        string methodType = elemBits == 16 ? "UInt16" : elemBits == 32 ? "UInt32" : "UInt64";
        string castType = elemBits == 8 ? "byte" : elemBits == 16 ? "ushort" : elemBits == 32 ? "uint" : "ulong";
        sb.AppendLine($"{indent}var _wSrc = {srcSpanExpr};");
        sb.AppendLine($"{indent}int _wOff = {byteOffsetExpr};");
        sb.AppendLine($"{indent}for (int _i = 0; _i < _wSrc.Length; _i++)");
        sb.AppendLine($"{indent}{{");
        if (elemBits == 8)
            sb.AppendLine($"{indent}    {targetSpan}[_wOff + _i] = unchecked((byte)_wSrc[_i]);");
        else
            sb.AppendLine($"{indent}    global::System.Buffers.Binary.BinaryPrimitives.Write{methodType}{endian}({targetSpan}.Slice(_wOff + _i * {elemBytes}), unchecked(({castType})_wSrc[_i]));");
        sb.AppendLine($"{indent}}}");
    }

    private static void EmitPolymorphicSerializeAligned(
        StringBuilder sb, BitFieldModel field, string targetSpan, string memberAccess,
        string bitOrder, string bitOffsetExpr, string? byteOffsetExpr, string? bitIndexVar)
    {
        var methodName = $"Serialize{bitOrder}";
        var alignedMethodName = $"Serialize{bitOrder}Aligned";
        if (bitIndexVar != null)
            sb.AppendLine($"        int {bitIndexVar} = {bitOffsetExpr};");

        bool first = true;
        foreach (var mapping in field.PolyMappings!)
        {
            var keyword = first ? "if" : "else if";
            first = false;
            sb.AppendLine($"        {keyword} ({memberAccess} is {mapping.ConcreteTypeFullName} _poly_{mapping.TypeId})");
            sb.AppendLine("        {");
            string call = byteOffsetExpr != null
                ? $"_poly_{mapping.TypeId}.{alignedMethodName}({targetSpan}, {byteOffsetExpr}, context)"
                : $"_poly_{mapping.TypeId}.{methodName}({targetSpan}, {bitOffsetExpr}, context)";
            if (bitIndexVar != null)
                sb.AppendLine($"            {bitIndexVar} += {call};");
            else
                sb.AppendLine($"            {call};");
            sb.AppendLine("        }");
        }
        sb.AppendLine("        else");
        sb.AppendLine("        {");
        sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidOperation($\"No polymorphic type mapping found for type '{{({memberAccess})?.GetType().Name}}'\");");
        sb.AppendLine("        }");
    }

    private static void EmitFixedStringSerializeAligned(
        StringBuilder sb, BitFieldModel field, string targetSpan, string memberAccess,
        string bitOffsetExpr, string? byteOffsetExpr)
    {
        int byteLen = field.FixedStringByteLength;
        var name = field.MemberName;
        sb.AppendLine("        {");
        string offExpr;
        if (byteOffsetExpr != null)
        {
            offExpr = byteOffsetExpr;
        }
        else
        {
            sb.AppendLine($"            if ((({bitOffsetExpr}) & 7) != 0)");
            sb.AppendLine($"                global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Fixed string '{name}' requires a byte-aligned absolute bit offset, but got {{({bitOffsetExpr}) & 7}} extra bits past the byte boundary.\");");
            sb.AppendLine($"            int _strByteOffset_{name} = ({bitOffsetExpr}) >> 3;");
            offExpr = $"_strByteOffset_{name}";
        }
        sb.AppendLine($"            var _strDst_{name} = {targetSpan}.Slice({offExpr}, {byteLen});");
        sb.AppendLine($"            int _strLen_{name} = global::BitSerializer.BitStringHelper.Encode({memberAccess}, {GetBitStringEncodingExpression(field.StringEncodingName)}, _strDst_{name}, {byteLen});");
        sb.AppendLine($"            if (_strLen_{name} < {byteLen})");
        if (field.FixedStringPadding == 0)
            sb.AppendLine($"                _strDst_{name}.Slice(_strLen_{name}).Clear();");
        else
            sb.AppendLine($"                _strDst_{name}.Slice(_strLen_{name}).Fill({field.FixedStringPadding});");
        sb.AppendLine("        }");
    }

    private static void EmitTerminatedStringSerializeAligned(
        StringBuilder sb, BitFieldModel field, string targetSpan, string memberAccess,
        string bitIndexVar, string bitOffsetExpr, string? byteOffsetExpr)
    {
        var name = field.MemberName;
        string offVar = $"_strByteOffset_{name}";
        if (byteOffsetExpr != null)
        {
            sb.AppendLine($"        int {offVar} = {byteOffsetExpr};");
        }
        else
        {
            sb.AppendLine($"        if ((({bitOffsetExpr}) & 7) != 0)");
            sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Terminated string '{name}' requires a byte-aligned absolute bit offset, but got {{({bitOffsetExpr}) & 7}} extra bits past the byte boundary.\");");
            sb.AppendLine($"        int {offVar} = ({bitOffsetExpr}) >> 3;");
        }
        sb.AppendLine($"        int _strWriteLen_{name} = global::BitSerializer.BitStringHelper.Encode({memberAccess}, {GetBitStringEncodingExpression(field.StringEncodingName)}, {targetSpan}.Slice({offVar}), stopAtNull: true);");
        sb.AppendLine($"        {targetSpan}[{offVar} + _strWriteLen_{name}] = 0;");
        sb.AppendLine($"        int {bitIndexVar} = ({offVar} + _strWriteLen_{name} + 1) << 3;");
    }

    private static void EmitLengthPrefixStringSerializeAligned(
        StringBuilder sb, BitFieldModel field, string helper, string targetSpan, string memberAccess,
        string bitIndexVar, string bitOffsetExpr, string? byteOffsetExpr)
    {
        var name = field.MemberName;
        int lengthBits = field.LengthPrefixBits;
        int prefixBytes = lengthBits >> 3;
        int maxBytes = field.LengthPrefixMaxBytes;
        long lengthMax = lengthBits == 32 ? uint.MaxValue : (1L << lengthBits) - 1;
        string offVar = $"_strByteOffset_{name}";

        if (byteOffsetExpr != null)
        {
            sb.AppendLine($"        int {offVar} = {byteOffsetExpr};");
        }
        else
        {
            sb.AppendLine($"        if ((({bitOffsetExpr}) & 7) != 0)");
            sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Length-prefix string '{name}' requires a byte-aligned absolute bit offset, but got {{({bitOffsetExpr}) & 7}} extra bits past the byte boundary (the containing type was nested at a non-byte bitOffset).\");");
            sb.AppendLine($"        int {offVar} = ({bitOffsetExpr}) >> 3;");
        }

        // Fast single-pass encode! Only pre-check overflow if string could possibly exceed lengthMax.
        bool canOverflow = lengthBits < 32 && (maxBytes == 0 || maxBytes > lengthMax);
        if (canOverflow)
        {
            long safeCharThreshold = field.StringEncodingName == "ASCII" ? lengthMax : lengthMax / 3;
            sb.AppendLine($"        if ({memberAccess} != null && {memberAccess}.Length > {safeCharThreshold})");
            sb.AppendLine("        {");
            sb.AppendLine($"            int _chkLen_{name} = global::BitSerializer.BitStringHelper.GetByteCount({memberAccess}, {GetBitStringEncodingExpression(field.StringEncodingName)}, {maxBytes});");
            sb.AppendLine($"            if (_chkLen_{name} > {lengthMax})");
            sb.AppendLine($"                global::BitSerializer.BitThrowHelper.ThrowInvalidOperation($\"String '{name}' encoded byte length {{_chkLen_{name}}} exceeds the maximum ({lengthMax}) representable by the {lengthBits}-bit length prefix.\");");
            sb.AppendLine("        }");
        }

        sb.AppendLine($"        int _strLen_{name} = global::BitSerializer.BitStringHelper.Encode({memberAccess}, {GetBitStringEncodingExpression(field.StringEncodingName)}, {targetSpan}.Slice({offVar} + {prefixBytes}), {maxBytes});");
        if (lengthBits == 8)
        {
            sb.AppendLine($"        {targetSpan}[{offVar}] = (byte)_strLen_{name};");
        }
        else
        {
            string endian = helper.Contains("LSB") ? "LittleEndian" : "BigEndian";
            string methodType = lengthBits == 16 ? "UInt16" : "UInt32";
            string castType = lengthBits == 16 ? "ushort" : "uint";
            sb.AppendLine($"        global::System.Buffers.Binary.BinaryPrimitives.Write{methodType}{endian}({targetSpan}.Slice({offVar}), ({castType})_strLen_{name});");
        }
        sb.AppendLine($"        int {bitIndexVar} = ({offVar} + {prefixBytes} + _strLen_{name}) << 3;");
    }

    private static void EmitLengthFieldStringSerializeAligned(
        StringBuilder sb, BitFieldModel field, string targetSpan,
        string bitIndexVar, string bitOffsetExpr, string? byteOffsetExpr)
    {
        var name = field.MemberName;
        string offVar = $"_strByteOffset_{name}";
        if (byteOffsetExpr != null)
        {
            sb.AppendLine($"        int {offVar} = {byteOffsetExpr};");
        }
        else
        {
            sb.AppendLine($"        if ((({bitOffsetExpr}) & 7) != 0)");
            sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Length-field string '{name}' requires a byte-aligned absolute bit offset, but got {{({bitOffsetExpr}) & 7}} extra bits past the byte boundary (the containing type was nested at a non-byte bitOffset).\");");
            sb.AppendLine($"        int {offVar} = ({bitOffsetExpr}) >> 3;");
        }
        sb.AppendLine($"        global::BitSerializer.BitStringHelper.Encode(this.{name}, {GetBitStringEncodingExpression(field.StringEncodingName)}, {targetSpan}.Slice({offVar}, _lfsLen_{name}), {field.LengthFieldMaxBytes});");
        sb.AppendLine($"        int {bitIndexVar} = ({offVar} + _lfsLen_{name}) << 3;");
    }

    public static string EmitMethod(TypeModel model, string bitOrder)
    {
        var helper = bitOrder == "LSB" ? "global::BitSerializer.BitHelperLSB" : "global::BitSerializer.BitHelperMSB";
        var methodName = $"Serialize{bitOrder}";
        var alignedMethodName = $"Serialize{bitOrder}Aligned";

        var sb = new StringBuilder(1024);
        var newKeyword = model.HasBitSerializableBaseType ? "new " : "";
        sb.AppendLine($"    public {newKeyword}int {methodName}(global::System.Span<byte> bytes, int bitOffset, object? context)");
        sb.AppendLine("    {");
        sb.AppendLine($"        if ((bitOffset & 7) == 0)");
        sb.AppendLine($"            return {alignedMethodName}(bytes, bitOffset >> 3, context);");
        sb.AppendLine("        OnSerializing(context);");

        string? runtimeOffsetVar = null;
        int runtimeStaticEnd = 0;

        if (model.HasBitSerializableBaseType)
        {
            if (model.BaseHasDynamicLength)
            {
                sb.AppendLine($"        int _baseEndBit = bitOffset + base.{methodName}(bytes, bitOffset, context);");
                runtimeOffsetVar = "_baseEndBit";
                runtimeStaticEnd = model.BaseBitLength;
            }
            else
            {
                sb.AppendLine($"        base.{methodName}(bytes, bitOffset, context);");
            }
        }

        foreach (var f in model.Fields)
        {
            bool convertsListValue = f.IsList && f.RelationKind != 1;
            if ((convertsListValue || f.IsLengthFieldString)
                && f.ValueConverterTypeFullName != null && f.ValueConverterHasSerialize)
            {
                var ma = $"this.{f.MemberName}";
                var convertCall = BuildSerializeConverterCall(f, ma);
                sb.AppendLine($"        {ma} = ({f.MemberTypeFullName}){convertCall};");
            }
        }

        EmitAutoBackfill(sb, model);

        foreach (var field in model.Fields)
        {
            var memberAccess = $"this.{field.MemberName}";
            var usesRuntimeBitLength = UsesRuntimeBitLength(field);

            string offsetExpr;
            if (runtimeOffsetVar is null)
            {
                offsetExpr = $"bitOffset + {field.BitStartIndex}";
            }
            else
            {
                int diff = field.BitStartIndex - runtimeStaticEnd;
                offsetExpr = diff == 0 ? runtimeOffsetVar : $"{runtimeOffsetVar} + {diff}";
            }

            foreach (var crc in model.CrcGroups)
            {
                if (crc.HasDynamicInclude && crc.FirstIncludeMemberName == field.MemberName)
                    sb.AppendLine($"        int _crcStartBit_{crc.TargetFieldName} = {offsetExpr};");
            }

            if (field.IsCrcResult)
                sb.AppendLine($"        int _crcFieldBitOff_{field.MemberName} = {offsetExpr};");

            string? fieldEndVar = null;

            if (field.IsFixedString)
            {
                EmitSerializeConverter(sb, field, memberAccess);
                EmitFixedStringSerialize(sb, field, helper, memberAccess, offsetExpr);
            }
            else if (field.IsTerminatedString)
            {
                EmitSerializeConverter(sb, field, memberAccess);
                fieldEndVar = $"_bitIndex_{field.MemberName}";
                EmitTerminatedStringSerialize(sb, field, helper, memberAccess, fieldEndVar, offsetExpr);
            }
            else if (field.IsLengthPrefixString)
            {
                EmitSerializeConverter(sb, field, memberAccess);
                fieldEndVar = $"_bitIndex_{field.MemberName}";
                EmitLengthPrefixStringSerialize(sb, field, helper, memberAccess, fieldEndVar, offsetExpr);
            }
            else if (field.IsLengthFieldString)
            {
                fieldEndVar = $"_bitIndex_{field.MemberName}";
                EmitLengthFieldStringSerialize(sb, field, helper, fieldEndVar, offsetExpr);
            }
            else if (field.IsList)
            {
                fieldEndVar = $"_bitIndex_{field.MemberName}";
                EmitListSerialize(sb, field, helper, memberAccess, fieldEndVar, offsetExpr, "bytes");
            }
            else if (field.IsPolymorphic)
            {
                EmitSerializeConverter(sb, field, memberAccess);
                if (usesRuntimeBitLength)
                {
                    fieldEndVar = $"_bitIndex_{field.MemberName}";
                    EmitPolymorphicSerialize(sb, field, helper, memberAccess, bitOrder, offsetExpr, fieldEndVar);
                }
                else
                {
                    EmitPolymorphicSerialize(sb, field, helper, memberAccess, bitOrder, offsetExpr);
                }
            }
            else if (field.IsTypeParameter)
            {
                EmitSerializeConverter(sb, field, memberAccess);
                fieldEndVar = $"_bitIndex_{field.MemberName}";
                bool isByteLengthCarrier = field.RelationKind == 1 && field.RelatedMemberName != null;
                if (isByteLengthCarrier)
                {
                    sb.AppendLine($"        int {fieldEndVar} = {offsetExpr};");
                    sb.AppendLine($"        if (typeof({field.MemberTypeName}).IsValueType || {memberAccess} != null)");
                    sb.AppendLine($"            {fieldEndVar} = {offsetExpr} + global::BitSerializer.BitSerializerDefaults.{methodName}Generic({memberAccess}!, bytes, {offsetExpr}, context);");
                }
                else
                {
                    sb.AppendLine($"        int {fieldEndVar} = {offsetExpr} + global::BitSerializer.BitSerializerDefaults.{methodName}Generic({memberAccess}!, bytes, {offsetExpr}, context);");
                }
            }
            else if (field.IsNestedType)
            {
                EmitSerializeConverter(sb, field, memberAccess);
                string ctxArg = "context";
                string ibsExpr = $"(global::BitSerializer.IBitSerializable){memberAccess}";
                bool isByteLengthCarrier = field.RelationKind == 1 && field.RelatedMemberName != null;
                bool emitNullGuard = isByteLengthCarrier && field.NestedIsReferenceType;

                if (usesRuntimeBitLength)
                {
                    fieldEndVar = $"_bitIndex_{field.MemberName}";
                    sb.AppendLine($"        int {fieldEndVar} = {offsetExpr};");
                }

                string indent = "        ";
                if (emitNullGuard)
                {
                    sb.AppendLine($"        if ({memberAccess} != null)");
                    sb.AppendLine("        {");
                    indent = "            ";
                }

                if (field.NestedHasOwnContext)
                {
                    sb.AppendLine($"{indent}int _nestedBitOff_{field.MemberName} = {offsetExpr};");
                    sb.AppendLine($"{indent}var _nestedCtx_{field.MemberName} = ({ibsExpr}).SerializeContext();");
                    sb.AppendLine($"{indent}({ibsExpr}).BeforeSerialize(_nestedCtx_{field.MemberName}, bytes.Slice(_nestedBitOff_{field.MemberName} >> 3));");
                    ctxArg = $"_nestedCtx_{field.MemberName}";
                }
                string callExpr = field.IsManualBitSerializable
                    ? $"({ibsExpr}).{methodName}(bytes, {offsetExpr}, {ctxArg})"
                    : $"{memberAccess}.{methodName}(bytes, {offsetExpr}, {ctxArg})";

                if (usesRuntimeBitLength)
                    sb.AppendLine($"{indent}{fieldEndVar} = {offsetExpr} + {callExpr};");
                else
                    sb.AppendLine($"{indent}{callExpr};");

                if (field.NestedHasOwnContext)
                    sb.AppendLine($"{indent}({ibsExpr}).AfterSerialize(_nestedCtx_{field.MemberName}, bytes.Slice(_nestedBitOff_{field.MemberName} >> 3));");

                if (emitNullGuard)
                    sb.AppendLine("        }");
            }
            else if (field.IsNumericOrEnum)
            {
                if (!field.IsCrcResult)
                {
                    var fieldHelper = ResolveFieldHelper(helper, field.Endian);
                    EmitPrimitiveSerialize(sb, field, fieldHelper, memberAccess, offsetExpr);
                }
            }

            foreach (var crc in model.CrcGroups)
            {
                if (crc.HasDynamicInclude && crc.LastIncludeMemberName == field.MemberName)
                {
                    string endExpr = usesRuntimeBitLength
                        ? fieldEndVar!
                        : $"{offsetExpr} + {field.BitLength}";
                    sb.AppendLine($"        int _crcEndBit_{crc.TargetFieldName} = {endExpr};");
                }
            }

            if (usesRuntimeBitLength)
            {
                runtimeOffsetVar = fieldEndVar!;
                runtimeStaticEnd = GetStaticFieldEnd(field);
            }
        }

        EmitCrcBlocks(sb, model, helper, "bytes", "(bitOffset >> 3)", "bitOffset", runtimeOffsetVar, runtimeStaticEnd, isAlignedPath: false);

        if (runtimeOffsetVar is not null)
        {
            string returnExpr = runtimeOffsetVar;
            int trailingBits = model.TotalBitLength - runtimeStaticEnd;
            if (trailingBits > 0)
                returnExpr = $"{runtimeOffsetVar} + {trailingBits}";
            sb.AppendLine($"        return {returnExpr} - bitOffset;");
        }
        else
        {
            sb.AppendLine($"        return {model.TotalBitLength};");
        }

        sb.AppendLine("    }");
        return sb.ToString();
    }

    private static void EmitCrcBlocks(
        StringBuilder sb, TypeModel model, string helper, string targetSpan,
        string baseByteExpr, string baseBitExpr, string? runtimeOffsetVar, int runtimeStaticEnd, bool isAlignedPath)
    {
        foreach (var crc in model.CrcGroups)
        {
            var crcField = model.Fields.Find(f => f.MemberName == crc.TargetFieldName);
            if (crcField == null) continue;
            string crcOffsetExpr = $"_crcFieldBitOff_{crcField.MemberName}";
            sb.AppendLine("        {");
            if (crc.IsWholeBuffer)
            {
                string endBitExpr = BuildEndBitExpr(model, baseBitExpr, runtimeOffsetVar, runtimeStaticEnd);
                if (!isAlignedPath)
                {
                    sb.AppendLine($"            if ((bitOffset & 7) != 0)");
                    sb.AppendLine($"                global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"CRC '{crcField.MemberName}' WholeBuffer requires byte-aligned bitOffset; got {{bitOffset}} (bitOffset & 7 = {{bitOffset & 7}}).\");");
                }
                sb.AppendLine($"            int _crcEndBit_{crc.TargetFieldName}_wb = {endBitExpr};");
                sb.AppendLine($"            if ((_crcEndBit_{crc.TargetFieldName}_wb & 7) != 0)");
                sb.AppendLine($"                global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"CRC '{crcField.MemberName}' WholeBuffer requires the type's serialized total bit length to be byte-aligned; got {{_crcEndBit_{crc.TargetFieldName}_wb - ({baseBitExpr})}} bits ({{(_crcEndBit_{crc.TargetFieldName}_wb - ({baseBitExpr})) & 7}} bits past the last byte boundary).\");");
                sb.AppendLine($"            int _crcStart = ({baseByteExpr}) + {crc.SkipHeadBytes};");
                sb.AppendLine($"            int _crcEnd   = (_crcEndBit_{crc.TargetFieldName}_wb >> 3) - {crc.SkipTailBytes};");
                sb.AppendLine($"            if (_crcEnd <= _crcStart)");
                sb.AppendLine($"                global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"CRC '{crcField.MemberName}' WholeBuffer range is empty or negative: SkipHeadBytes ({crc.SkipHeadBytes}) + SkipTailBytes ({crc.SkipTailBytes}) ≥ total written bytes ({{(_crcEndBit_{crc.TargetFieldName}_wb - ({baseBitExpr})) >> 3}}).\");");
            }
            else if (crc.HasDynamicInclude)
            {
                sb.AppendLine($"            if ((_crcStartBit_{crc.TargetFieldName} & 7) != 0 || (_crcEndBit_{crc.TargetFieldName} & 7) != 0)");
                sb.AppendLine($"                global::BitSerializer.BitThrowHelper.ThrowInvalidData(\"CRC include range for '{crcField.MemberName}' is not byte-aligned at runtime (dynamic include field produced a non-integer-byte payload).\");");
                sb.AppendLine($"            int _crcStart = _crcStartBit_{crc.TargetFieldName} >> 3;");
                sb.AppendLine($"            int _crcEnd   = _crcEndBit_{crc.TargetFieldName} >> 3;");
            }
            else
            {
                sb.AppendLine($"            int _crcStart = ({baseByteExpr}) + {crc.IncludeStartByte};");
                sb.AppendLine($"            int _crcEnd   = ({baseByteExpr}) + {crc.IncludeEndByte};");
            }
            if (crc.SupportsStaticCompute)
            {
                sb.AppendLine($"            ulong _crcResult = {crc.AlgorithmTypeFullName}.Compute({targetSpan}.Slice(_crcStart, _crcEnd - _crcStart), {crc.InitialValue}UL);");
            }
            else
            {
                sb.AppendLine($"            var _crcAlgo = new {crc.AlgorithmTypeFullName}();");
                sb.AppendLine($"            _crcAlgo.Reset({crc.InitialValue}UL);");
                sb.AppendLine($"            _crcAlgo.Update({targetSpan}.Slice(_crcStart, _crcEnd - _crcStart));");
                sb.AppendLine("            ulong _crcResult = _crcAlgo.Result;");
            }
            string castType = crcField.IsEnum ? crcField.EnumUnderlyingTypeName! : crcField.MemberTypeName;
            sb.AppendLine($"            {castType} _crcVal = ({castType})_crcResult;");
            var crcHelper = ResolveFieldHelper(helper, crcField.Endian);
            if (isAlignedPath && (crc.CrcFieldBitLength == 8 || crc.CrcFieldBitLength == 16 || crc.CrcFieldBitLength == 32 || crc.CrcFieldBitLength == 64))
            {
                sb.AppendLine($"            if (({crcOffsetExpr} & 7) == 0)");
                if (crc.CrcFieldBitLength == 8)
                {
                    sb.AppendLine($"                {targetSpan}[{crcOffsetExpr} >> 3] = unchecked((byte)_crcVal);");
                }
                else
                {
                    string endian = crcHelper.Contains("LSB") ? "LittleEndian" : "BigEndian";
                    string unsignedType = crc.CrcFieldBitLength == 16 ? "ushort" : crc.CrcFieldBitLength == 32 ? "uint" : "ulong";
                    string methodType = crc.CrcFieldBitLength == 16 ? "UInt16" : crc.CrcFieldBitLength == 32 ? "UInt32" : "UInt64";
                    sb.AppendLine($"                global::System.Buffers.Binary.BinaryPrimitives.Write{methodType}{endian}({targetSpan}.Slice({crcOffsetExpr} >> 3), unchecked(({unsignedType})_crcVal));");
                }
                sb.AppendLine("            else");
                sb.AppendLine($"                {crcHelper}.SetValueLength<{castType}>({targetSpan}, {crcOffsetExpr}, {crc.CrcFieldBitLength}, _crcVal);");
            }
            else
            {
                sb.AppendLine($"            {crcHelper}.SetValueLength<{castType}>({targetSpan}, {crcOffsetExpr}, {crc.CrcFieldBitLength}, _crcVal);");
            }
            if (!crcField.IsEnum)
                sb.AppendLine($"            this.{crcField.MemberName} = _crcVal;");
            else
                sb.AppendLine($"            this.{crcField.MemberName} = ({crcField.MemberTypeFullName})_crcVal;");
            sb.AppendLine("        }");
        }
    }

    private static string BuildEndBitExpr(TypeModel model, string baseBitExpr, string? runtimeOffsetVar, int runtimeStaticEnd)
    {
        if (runtimeOffsetVar is null)
            return baseBitExpr == "0" ? model.TotalBitLength.ToString() : $"({baseBitExpr} + {model.TotalBitLength})";
        int trailingBits = model.TotalBitLength - runtimeStaticEnd;
        return trailingBits > 0 ? $"({runtimeOffsetVar} + {trailingBits})" : runtimeOffsetVar;
    }

    public static string EmitDelegationMethod(TypeModel model, string bitOrder)
    {
        var methodName = $"Serialize{bitOrder}";
        var newKeyword = model.HasBitSerializableBaseType ? "new " : "";
        return $"    public {newKeyword}int {methodName}(global::System.Span<byte> bytes, int bitOffset) => {methodName}(bytes, bitOffset, null);\n";
    }

    private static void EmitPrimitiveSerialize(StringBuilder sb, BitFieldModel field, string helper, string memberAccess, string offsetExpr)
    {
        var typeName = field.IsEnum ? field.EnumUnderlyingTypeName! : field.MemberTypeName;
        string wireTypeName = field.IsBool ? GetBitWireTypeName(field.BitLength) : typeName;

        if (field.HasConstantValue)
        {
            if (field.IsBool)
            {
                string boolLiteral = field.ConstantValue != 0 ? $"({wireTypeName})1" : $"({wireTypeName})0";
                EmitPrimitiveWrite(sb, field, helper, wireTypeName, offsetExpr, boolLiteral);
                sb.AppendLine($"        {memberAccess} = {(field.ConstantValue != 0 ? "true" : "false")};");
                return;
            }
            string literal = $"unchecked(({typeName}){field.ConstantValue}L)";
            EmitPrimitiveWrite(sb, field, helper, typeName, offsetExpr, literal);
            string assignedLiteral = field.IsEnum
                ? $"({field.MemberTypeFullName})unchecked(({typeName}){field.ConstantValue}L)"
                : $"unchecked(({field.MemberTypeFullName}){field.ConstantValue}L)";
            sb.AppendLine($"        {memberAccess} = {assignedLiteral};");
            return;
        }

        if (field.ValueConverterTypeFullName != null && field.ValueConverterHasSerialize)
        {
            var convertCall = BuildSerializeConverterCall(field, memberAccess);
            if (field.ValueConverterIsStronglyTyped)
            {
                var convWire = field.ValueConverterWireTypeFullName ?? wireTypeName;
                if (convWire == "bool")
                {
                    wireTypeName = GetBitWireTypeName(field.BitLength);
                    EmitPrimitiveWrite(sb, field, helper, wireTypeName, offsetExpr, $"(({convertCall}) ? ({wireTypeName})1 : ({wireTypeName})0)");
                }
                else if (IsFloatingPointTypeName(convWire))
                {
                    EmitPrimitiveWrite(sb, field, helper, convWire, offsetExpr, convertCall);
                }
                else
                {
                    EmitPrimitiveWrite(sb, field, helper, convWire, offsetExpr, $"unchecked(({convWire}){convertCall})");
                }
            }
            else if (field.IsBool)
            {
                EmitPrimitiveWrite(sb, field, helper, wireTypeName, offsetExpr, $"unchecked(({wireTypeName})global::System.Convert.ToUInt64({convertCall}))");
            }
            else if (field.IsFloatingPoint)
            {
                EmitPrimitiveWrite(sb, field, helper, field.MemberTypeName, offsetExpr, $"({field.MemberTypeName}){convertCall}");
            }
            else
            {
                EmitPrimitiveWrite(sb, field, helper, wireTypeName, offsetExpr, $"unchecked(({wireTypeName}){convertCall})");
            }
        }
        else if (field.IsBool)
        {
            EmitPrimitiveWrite(sb, field, helper, wireTypeName, offsetExpr, $"({memberAccess} ? ({wireTypeName})1 : ({wireTypeName})0)");
        }
        else if (field.IsEnum)
        {
            EmitPrimitiveWrite(sb, field, helper, typeName, offsetExpr, $"unchecked(({typeName}){memberAccess})");
        }
        else
        {
            EmitPrimitiveWrite(sb, field, helper, typeName, offsetExpr, memberAccess);
        }
    }

    private static void EmitPrimitiveWrite(StringBuilder sb, BitFieldModel field, string helper, string typeName, string offsetExpr, string valueExpr)
    {
        if (IsFloatingPointTypeName(typeName))
        {
            string floatUnsigned = GetFloatUnsignedTypeName(typeName);
            string floatBits = GetFloatToBitsExpr(typeName, valueExpr);
            if ((field.BitStartIndex & 7) != 0)
            {
                sb.AppendLine($"        {helper}.SetValueLength<{floatUnsigned}>(bytes, {offsetExpr}, {field.BitLength}, {floatBits});");
                return;
            }
            string floatEndian = helper.Contains("LSB") ? "LittleEndian" : "BigEndian";
            string binMethod = GetFloatBinaryMethodName(typeName);
            sb.AppendLine($"        if ((({offsetExpr}) & 7) == 0)");
            sb.AppendLine($"            global::System.Buffers.Binary.BinaryPrimitives.Write{binMethod}{floatEndian}(bytes.Slice(({offsetExpr}) >> 3), {valueExpr});");
            sb.AppendLine("        else");
            sb.AppendLine($"            {helper}.SetValueLength<{floatUnsigned}>(bytes, {offsetExpr}, {field.BitLength}, {floatBits});");
            return;
        }

        if ((field.BitStartIndex & 7) != 0 || (field.BitLength != 8 && field.BitLength != 16 && field.BitLength != 32 && field.BitLength != 64))
        {
            sb.AppendLine($"        {helper}.SetValueLength<{typeName}>(bytes, {offsetExpr}, {field.BitLength}, {valueExpr});");
            return;
        }

        string byteOffset = $"({offsetExpr}) >> 3";
        sb.AppendLine($"        if ((({offsetExpr}) & 7) == 0)");
        sb.AppendLine("        {");
        if (field.BitLength == 8)
        {
            sb.AppendLine($"            bytes[{byteOffset}] = unchecked((byte)({valueExpr}));");
            sb.AppendLine("        }");
            sb.AppendLine("        else");
            sb.AppendLine($"            {helper}.SetValueLength<{typeName}>(bytes, {offsetExpr}, {field.BitLength}, {valueExpr});");
            return;
        }

        string endian = helper.Contains("LSB") ? "LittleEndian" : "BigEndian";
        string unsignedType = field.BitLength == 16 ? "ushort" : field.BitLength == 32 ? "uint" : "ulong";
        string methodType = field.BitLength == 16 ? "UInt16" : field.BitLength == 32 ? "UInt32" : "UInt64";
        sb.AppendLine($"            global::System.Buffers.Binary.BinaryPrimitives.Write{methodType}{endian}(bytes.Slice({byteOffset}), unchecked(({unsignedType})({valueExpr})));");
        sb.AppendLine("        }");
        sb.AppendLine("        else");
        sb.AppendLine($"            {helper}.SetValueLength<{typeName}>(bytes, {offsetExpr}, {field.BitLength}, {valueExpr});");
    }

    private static void EmitListElementBitWrite(StringBuilder sb, BitFieldModel field, string helper, string targetSpan, string bitPosExpr, string valueExpr, string indent = "            ")
    {
        int elemBits = field.ListElementBitLength;
        if (field.ListElementIsBool)
        {
            string wireType = GetBitWireTypeName(elemBits);
            sb.AppendLine($"{indent}{helper}.SetValueLength<{wireType}>({targetSpan}, {bitPosExpr}, {elemBits}, ({valueExpr}) ? ({wireType})1 : ({wireType})0);");
        }
        else if (field.ListElementIsFloatingPoint)
        {
            string unsignedType = GetFloatUnsignedTypeName(field.ListElementTypeFullName!);
            string bitsExpr = GetFloatToBitsExpr(field.ListElementTypeFullName!, valueExpr);
            sb.AppendLine($"{indent}{helper}.SetValueLength<{unsignedType}>({targetSpan}, {bitPosExpr}, {elemBits}, {bitsExpr});");
        }
        else
        {
            sb.AppendLine($"{indent}{helper}.SetValueLength<{field.ListElementTypeFullName}>({targetSpan}, {bitPosExpr}, {elemBits}, {valueExpr});");
        }
    }

    private static void EmitListSerialize(StringBuilder sb, BitFieldModel field, string helper, string memberAccess, string bitIndexVar, string offsetExpr, string targetSpan)
    {
        int elemBits = field.ListElementBitLength;
        var serializeMethod = GetSerializeMethodFromHelper(helper);
        bool hasCtx = field.ListElementHasOwnContext;
        string ctxArg = hasCtx ? "_elemCtx" : "context";
        var ibsElem = $"(global::BitSerializer.IBitSerializable){memberAccess}[_i]";

        if (field.ConsumeRemaining)
        {
            var lenProp = field.IsArray ? "Length" : "Count";
            sb.AppendLine($"        int {bitIndexVar} = {offsetExpr};");
            sb.AppendLine($"        int _listCount_{field.MemberName} = {memberAccess}?.{lenProp} ?? 0;");
            sb.AppendLine($"        for (int _i = 0; _i < _listCount_{field.MemberName}; _i++)");
            sb.AppendLine("        {");
            EmitListElementBitWrite(sb, field, helper, targetSpan, bitIndexVar, $"{memberAccess}[_i]");
            sb.AppendLine($"            {bitIndexVar} += {elemBits};");
            sb.AppendLine("        }");
            return;
        }

        if (field.PadIfShort && field.FixedCount.HasValue)
        {
            var lenProp = field.IsArray ? "Length" : "Count";
            sb.AppendLine($"        int _padLen_{field.MemberName} = {memberAccess}?.{lenProp} ?? 0;");
            sb.AppendLine($"        for (int _i = 0; _i < {field.FixedCount.Value}; _i++)");
            sb.AppendLine("        {");
            sb.AppendLine($"            {field.ListElementTypeFullName} _padVal_{field.MemberName} = _i < _padLen_{field.MemberName} ? {memberAccess}[_i] : default({field.ListElementTypeFullName});");
            EmitListElementBitWrite(sb, field, helper, targetSpan, $"{offsetExpr} + _i * {elemBits}", $"_padVal_{field.MemberName}");
            sb.AppendLine("        }");
            sb.AppendLine($"        int {bitIndexVar} = {offsetExpr} + {field.FixedCount.Value * elemBits};");
            return;
        }

        if (field.ListElementIsManualBitSerializable)
        {
            if (field.FixedCount.HasValue && elemBits > 0)
            {
                sb.AppendLine($"        for (int _i = 0; _i < {field.FixedCount.Value}; _i++)");
                sb.AppendLine("        {");
                if (hasCtx) EmitSerializeElementContextBefore(sb, ibsElem, $"{offsetExpr} + _i * {elemBits}", targetSpan);
                if (field.ListElementIsTypeParameter)
                    sb.AppendLine($"            global::BitSerializer.BitSerializerDefaults.{serializeMethod}Generic({memberAccess}[_i], {targetSpan}, {offsetExpr} + _i * {elemBits}, {ctxArg});");
                else
                    sb.AppendLine($"            ({ibsElem}).{serializeMethod}({targetSpan}, {offsetExpr} + _i * {elemBits}, {ctxArg});");
                if (hasCtx) EmitSerializeElementContextAfter(sb, ibsElem, targetSpan);
                sb.AppendLine("        }");
                sb.AppendLine($"        int {bitIndexVar} = {offsetExpr} + {field.FixedCount.Value * elemBits};");
            }
            else
            {
                string countExpr;
                if (field.FixedCount.HasValue)
                {
                    countExpr = field.FixedCount.Value.ToString();
                }
                else
                {
                    var lenProp = field.IsArray ? "Length" : "Count";
                    countExpr = $"_listCount_{field.MemberName}";
                    sb.AppendLine($"        int {countExpr} = {memberAccess}?.{lenProp} ?? 0;");
                }
                sb.AppendLine($"        int {bitIndexVar} = {offsetExpr};");
                sb.AppendLine($"        for (int _i = 0; _i < {countExpr}; _i++)");
                sb.AppendLine("        {");
                if (hasCtx) EmitSerializeElementContextBefore(sb, ibsElem, bitIndexVar, targetSpan);
                if (field.ListElementIsTypeParameter)
                    sb.AppendLine($"            {bitIndexVar} += global::BitSerializer.BitSerializerDefaults.{serializeMethod}Generic({memberAccess}[_i], {targetSpan}, {bitIndexVar}, {ctxArg});");
                else
                    sb.AppendLine($"            {bitIndexVar} += ({ibsElem}).{serializeMethod}({targetSpan}, {bitIndexVar}, {ctxArg});");
                if (hasCtx) EmitSerializeElementContextAfter(sb, ibsElem, targetSpan);
                sb.AppendLine("        }");
            }
        }
        else if (field.FixedCount.HasValue)
        {
            if (field.ListElementHasDynamicLength)
            {
                sb.AppendLine($"        int {bitIndexVar} = {offsetExpr};");
                sb.AppendLine($"        for (int _i = 0; _i < {field.FixedCount.Value}; _i++)");
                sb.AppendLine("        {");
                if (hasCtx) EmitSerializeElementContextBefore(sb, ibsElem, bitIndexVar, targetSpan);
                sb.AppendLine($"            {bitIndexVar} += {memberAccess}[_i].{serializeMethod}({targetSpan}, {bitIndexVar}, {ctxArg});");
                if (hasCtx) EmitSerializeElementContextAfter(sb, ibsElem, targetSpan);
                sb.AppendLine("        }");
            }
            else
            {
                sb.AppendLine($"        for (int _i = 0; _i < {field.FixedCount.Value}; _i++)");
                sb.AppendLine("        {");
                if (field.ListElementIsNested)
                {
                    if (hasCtx) EmitSerializeElementContextBefore(sb, ibsElem, $"{offsetExpr} + _i * {elemBits}", targetSpan);
                    sb.AppendLine($"            {memberAccess}[_i].{serializeMethod}({targetSpan}, {offsetExpr} + _i * {elemBits}, {ctxArg});");
                    if (hasCtx) EmitSerializeElementContextAfter(sb, ibsElem, targetSpan);
                }
                else
                {
                    EmitListElementBitWrite(sb, field, helper, targetSpan, $"{offsetExpr} + _i * {elemBits}", $"{memberAccess}[_i]");
                }
                sb.AppendLine("        }");
                sb.AppendLine($"        int {bitIndexVar} = {offsetExpr} + {field.FixedCount.Value * elemBits};");
            }
        }
        else
        {
            var _dynLenProp = field.IsArray ? "Length" : "Count";
            sb.AppendLine($"        int {bitIndexVar} = {offsetExpr};");
            sb.AppendLine($"        int _listCount_{field.MemberName} = {memberAccess}?.{_dynLenProp} ?? 0;");
            sb.AppendLine($"        for (int _i = 0; _i < _listCount_{field.MemberName}; _i++)");
            sb.AppendLine("        {");
            if (field.ListElementHasDynamicLength)
            {
                if (hasCtx) EmitSerializeElementContextBefore(sb, ibsElem, bitIndexVar, targetSpan);
                sb.AppendLine($"            {bitIndexVar} += {memberAccess}[_i].{serializeMethod}({targetSpan}, {bitIndexVar}, {ctxArg});");
                if (hasCtx) EmitSerializeElementContextAfter(sb, ibsElem, targetSpan);
            }
            else if (field.ListElementIsNested)
            {
                if (hasCtx) EmitSerializeElementContextBefore(sb, ibsElem, bitIndexVar, targetSpan);
                sb.AppendLine($"            {memberAccess}[_i].{serializeMethod}({targetSpan}, {bitIndexVar}, {ctxArg});");
                if (hasCtx) EmitSerializeElementContextAfter(sb, ibsElem, targetSpan);
                sb.AppendLine($"            {bitIndexVar} += {elemBits};");
            }
            else
            {
                EmitListElementBitWrite(sb, field, helper, targetSpan, bitIndexVar, $"{memberAccess}[_i]");
                sb.AppendLine($"            {bitIndexVar} += {elemBits};");
            }
            sb.AppendLine("        }");
        }
    }

    private static void EmitSerializeElementContextBefore(StringBuilder sb, string elemIbsExpr, string elemBitOffsetExpr, string targetSpan = "bytes", string indent = "            ")
    {
        sb.AppendLine($"{indent}int _elemBitOff = {elemBitOffsetExpr};");
        sb.AppendLine($"{indent}var _elemCtx = ({elemIbsExpr}).SerializeContext();");
        sb.AppendLine($"{indent}({elemIbsExpr}).BeforeSerialize(_elemCtx, {targetSpan}.Slice(_elemBitOff >> 3));");
    }

    private static void EmitSerializeElementContextAfter(StringBuilder sb, string elemIbsExpr, string targetSpan = "bytes", string indent = "            ")
    {
        sb.AppendLine($"{indent}({elemIbsExpr}).AfterSerialize(_elemCtx, {targetSpan}.Slice(_elemBitOff >> 3));");
    }

    private static void EmitPolymorphicSerialize(StringBuilder sb, BitFieldModel field, string helper, string memberAccess, string bitOrder, string offsetExpr, string? bitIndexVar = null)
    {
        var methodName = $"Serialize{bitOrder}";
        if (bitIndexVar != null)
            sb.AppendLine($"        int {bitIndexVar} = {offsetExpr};");

        bool first = true;
        foreach (var mapping in field.PolyMappings!)
        {
            var keyword = first ? "if" : "else if";
            first = false;
            sb.AppendLine($"        {keyword} ({memberAccess} is {mapping.ConcreteTypeFullName} _poly_{mapping.TypeId})");
            sb.AppendLine("        {");
            if (bitIndexVar != null)
                sb.AppendLine($"            {bitIndexVar} += _poly_{mapping.TypeId}.{methodName}(bytes, {offsetExpr}, context);");
            else
                sb.AppendLine($"            _poly_{mapping.TypeId}.{methodName}(bytes, {offsetExpr}, context);");
            sb.AppendLine("        }");
        }
        sb.AppendLine("        else");
        sb.AppendLine("        {");
        sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidOperation($\"No polymorphic type mapping found for type '{{({memberAccess})?.GetType().Name}}'\");");
        sb.AppendLine("        }");
    }

    private static string GetSerializeMethodFromHelper(string helper)
        => helper.Contains("LSB") ? "SerializeLSB" : "SerializeMSB";

    private static void EmitFixedStringSerialize(StringBuilder sb, BitFieldModel field, string helper, string memberAccess, string offsetExpr)
    {
        int byteLen = field.FixedStringByteLength;
        var name = field.MemberName;

        sb.AppendLine("        {");
        sb.AppendLine($"            if ((({offsetExpr}) & 7) != 0)");
        sb.AppendLine($"                global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Fixed string '{name}' requires a byte-aligned absolute bit offset, but got {{({offsetExpr}) & 7}} extra bits past the byte boundary.\");");
        sb.AppendLine($"            int _strByteOffset_{name} = ({offsetExpr}) >> 3;");
        sb.AppendLine($"            var _strDst_{name} = bytes.Slice(_strByteOffset_{name}, {byteLen});");
        sb.AppendLine($"            int _strLen_{name} = global::BitSerializer.BitStringHelper.Encode({memberAccess}, {GetBitStringEncodingExpression(field.StringEncodingName)}, _strDst_{name}, {byteLen});");
        sb.AppendLine($"            if (_strLen_{name} < {byteLen})");
        if (field.FixedStringPadding == 0)
            sb.AppendLine($"                _strDst_{name}.Slice(_strLen_{name}).Clear();");
        else
            sb.AppendLine($"                _strDst_{name}.Slice(_strLen_{name}).Fill({field.FixedStringPadding});");
        sb.AppendLine("        }");
    }

    private static void EmitTerminatedStringSerialize(StringBuilder sb, BitFieldModel field, string helper, string memberAccess, string bitIndexVar, string offsetExpr)
    {
        var name = field.MemberName;

        sb.AppendLine($"        if ((({offsetExpr}) & 7) != 0)");
        sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Terminated string '{name}' requires a byte-aligned absolute bit offset, but got {{({offsetExpr}) & 7}} extra bits past the byte boundary.\");");
        sb.AppendLine($"        int _strByteOffset_{name} = ({offsetExpr}) >> 3;");
        sb.AppendLine($"        int _strWriteLen_{name} = global::BitSerializer.BitStringHelper.Encode({memberAccess}, {GetBitStringEncodingExpression(field.StringEncodingName)}, bytes.Slice(_strByteOffset_{name}), stopAtNull: true);");
        sb.AppendLine($"        bytes[_strByteOffset_{name} + _strWriteLen_{name}] = 0;");
        sb.AppendLine($"        int {bitIndexVar} = {offsetExpr} + (_strWriteLen_{name} + 1) * 8;");
    }

    private static void EmitLengthPrefixStringSerialize(StringBuilder sb, BitFieldModel field, string helper, string memberAccess, string bitIndexVar, string offsetExpr)
    {
        var name = field.MemberName;
        int lengthBits = field.LengthPrefixBits;
        int maxBytes = field.LengthPrefixMaxBytes;
        long lengthMax = lengthBits == 32 ? uint.MaxValue : (1L << lengthBits) - 1;

        sb.AppendLine($"        if ((({offsetExpr}) & 7) != 0)");
        sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Length-prefix string '{name}' requires a byte-aligned absolute bit offset, but got {{({offsetExpr}) & 7}} extra bits past the byte boundary (the containing type was nested at a non-byte bitOffset).\");");

        sb.AppendLine($"        int _strLen_{name} = global::BitSerializer.BitStringHelper.GetByteCount({memberAccess}, {GetBitStringEncodingExpression(field.StringEncodingName)}, {maxBytes});");

        if (lengthBits < 32)
        {
            sb.AppendLine($"        if (_strLen_{name} > {lengthMax})");
            sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidOperation($\"String '{name}' encoded byte length {{_strLen_{name}}} exceeds the maximum ({lengthMax}) representable by the {lengthBits}-bit length prefix.\");");
        }

        string lenType = lengthBits == 8 ? "byte" : lengthBits == 16 ? "ushort" : "uint";
        sb.AppendLine($"        {helper}.SetValueLength<{lenType}>(bytes, {offsetExpr}, {lengthBits}, ({lenType})_strLen_{name});");
        sb.AppendLine($"        global::BitSerializer.BitStringHelper.Encode({memberAccess}, {GetBitStringEncodingExpression(field.StringEncodingName)}, bytes.Slice((({offsetExpr}) + {lengthBits}) >> 3, _strLen_{name}), {maxBytes});");
        sb.AppendLine($"        int {bitIndexVar} = {offsetExpr} + {lengthBits} + _strLen_{name} * 8;");
    }

    private static void EmitLengthFieldStringSerialize(StringBuilder sb, BitFieldModel field, string helper, string bitIndexVar, string offsetExpr)
    {
        var name = field.MemberName;

        sb.AppendLine($"        if ((({offsetExpr}) & 7) != 0)");
        sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Length-field string '{name}' requires a byte-aligned absolute bit offset, but got {{({offsetExpr}) & 7}} extra bits past the byte boundary (the containing type was nested at a non-byte bitOffset).\");");

        sb.AppendLine($"        global::BitSerializer.BitStringHelper.Encode(this.{name}, {GetBitStringEncodingExpression(field.StringEncodingName)}, bytes.Slice(({offsetExpr}) >> 3, _lfsLen_{name}), {field.LengthFieldMaxBytes});");
        sb.AppendLine($"        int {bitIndexVar} = {offsetExpr} + _lfsLen_{name} * 8;");
    }

    private static string GetBitStringEncodingExpression(string encodingName)
        => encodingName == "UTF8"
            ? "global::BitSerializer.BitStringEncoding.UTF8"
            : "global::BitSerializer.BitStringEncoding.ASCII";

    private static void EmitSerializeConverter(StringBuilder sb, BitFieldModel field, string memberAccess)
    {
        if (field.ValueConverterTypeFullName == null || !field.ValueConverterHasSerialize) return;
        var convertCall = BuildSerializeConverterCall(field, memberAccess);
        sb.AppendLine($"        {memberAccess} = ({field.MemberTypeFullName}){convertCall};");
    }

    private static string BuildSerializeConverterCall(BitFieldModel field, string valueExpression)
        => field.ValueConverterIsStronglyTyped
            ? field.ValueConverterIsContextTyped
                ? $"{field.ValueConverterTypeFullName}.OnSerializeConvert({valueExpression}, ({field.ValueConverterContextTypeFullName})context!)"
                : $"{field.ValueConverterTypeFullName}.OnSerializeConvert({valueExpression})"
            : field.ValueConverterSerializeHasContext
                ? $"{field.ValueConverterTypeFullName}.OnSerializeConvert((object){valueExpression}, context)"
                : $"{field.ValueConverterTypeFullName}.OnSerializeConvert((object){valueExpression})";

    private static string ResolveFieldHelper(string outerHelper, int fieldEndian)
    {
        return fieldEndian switch
        {
            1 => "global::BitSerializer.BitHelperMSB",
            2 => "global::BitSerializer.BitHelperLSB",
            _ => outerHelper,
        };
    }

    internal static string NormalizePrimitiveTypeName(string typeName) => typeName switch
    {
        "global::System.Boolean" => "bool",
        "global::System.Byte" => "byte",
        "global::System.SByte" => "sbyte",
        "global::System.Int16" => "short",
        "global::System.UInt16" => "ushort",
        "global::System.Int32" => "int",
        "global::System.UInt32" => "uint",
        "global::System.Int64" => "long",
        "global::System.UInt64" => "ulong",
        "global::System.Single" => "float",
        "global::System.Double" => "double",
        "global::System.Half" => "global::System.Half",
        _ => typeName,
    };

    internal static int GetPrimitiveBitWidth(string primType) => primType switch
    {
        "byte" or "sbyte" => 8,
        "short" or "ushort" or "Half" or "global::System.Half" => 16,
        "int" or "uint" or "float" or "global::System.Single" => 32,
        "long" or "ulong" or "double" or "global::System.Double" => 64,
        _ => 0,
    };

    internal static string GetBitWireTypeName(int bitLength) => bitLength switch
    {
        <= 8 => "byte",
        <= 16 => "ushort",
        <= 32 => "uint",
        _ => "ulong",
    };

    internal static bool IsFloatingPointTypeName(string typeName) => typeName switch
    {
        "float" or "global::System.Single" or "double" or "global::System.Double" or "Half" or "global::System.Half" => true,
        _ => false,
    };

    internal static string GetFloatBinaryMethodName(string typeName) => typeName switch
    {
        "Half" or "global::System.Half" => "Half",
        "float" or "global::System.Single" => "Single",
        "double" or "global::System.Double" => "Double",
        _ => throw new System.InvalidOperationException($"Unsupported floating-point type: {typeName}"),
    };

    internal static string GetFloatUnsignedTypeName(string typeName) => typeName switch
    {
        "Half" or "global::System.Half" => "ushort",
        "float" or "global::System.Single" => "uint",
        "double" or "global::System.Double" => "ulong",
        _ => throw new System.InvalidOperationException($"Unsupported floating-point type: {typeName}"),
    };

    internal static string GetFloatToBitsExpr(string typeName, string valueExpr) => typeName switch
    {
        "Half" or "global::System.Half" => $"global::System.BitConverter.HalfToUInt16Bits({valueExpr})",
        "float" or "global::System.Single" => $"global::System.BitConverter.SingleToUInt32Bits({valueExpr})",
        "double" or "global::System.Double" => $"global::System.BitConverter.DoubleToUInt64Bits({valueExpr})",
        _ => throw new System.InvalidOperationException($"Unsupported floating-point type: {typeName}"),
    };

    internal static string GetBitsToFloatExpr(string typeName, string bitsExpr) => typeName switch
    {
        "Half" or "global::System.Half" => $"global::System.BitConverter.UInt16BitsToHalf({bitsExpr})",
        "float" or "global::System.Single" => $"global::System.BitConverter.UInt32BitsToSingle({bitsExpr})",
        "double" or "global::System.Double" => $"global::System.BitConverter.UInt64BitsToDouble({bitsExpr})",
        _ => throw new System.InvalidOperationException($"Unsupported floating-point type: {typeName}"),
    };

    private static bool UsesRuntimeBitLength(BitFieldModel field)
    {
        return field.IsTypeParameter
               || field.IsPotentiallyDynamic
               || field.IsTerminatedString
               || field.IsLengthPrefixString
               || field.IsLengthFieldString
               || (field.RelationKind == 1 && field.RelatedMemberName != null
                   && (field.IsNestedType || field.IsTypeParameter))
               || (field.IsList && !field.FixedCount.HasValue)
               || (field.IsList && field.ListElementIsManualBitSerializable && field.ListElementBitLength == 0)
               || (field.IsList && field.ListElementHasDynamicLength);
    }

    private static int GetStaticFieldEnd(BitFieldModel field)
    {
        if (field.IsTerminatedString || field.IsLengthPrefixString || field.IsLengthFieldString)
            return field.BitStartIndex;
        if (field.IsList)
            return field.BitStartIndex + (field.FixedCount ?? 0) * field.ListElementBitLength;
        return field.BitStartIndex + field.BitLength;
    }
}
