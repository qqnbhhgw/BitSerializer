using System.Collections.Generic;
using System.Linq;
using System.Text;
using BitSerializer.Generator.Analysis;
using BitSerializer.Generator.Models;

namespace BitSerializer.Generator.Emitters;

internal static class DeserializerEmitter
{
    public static string EmitMethod(TypeModel model, string bitOrder)
        => EmitBitMethod(model, bitOrder, false);

    public static string EmitIntoMethod(TypeModel model, string bitOrder)
        => EmitBitMethod(model, bitOrder, true);

    public static string EmitTryIntoMethod(TypeModel model, string bitOrder)
    {
        var sb = new StringBuilder(384);
        var newKeyword = model.HasBitSerializableBaseType ? "new " : "";
        sb.AppendLine($"    public {newKeyword}global::System.Buffers.OperationStatus TryDeserialize{bitOrder}Into(global::System.ReadOnlySpan<byte> bytes, int bitOffset, object? context, bool reuseOnly, out int bitsConsumed)");
        sb.AppendLine("    {");
        sb.AppendLine($"        if ((bitOffset & 7) == 0)");
        sb.AppendLine($"            return TryDeserialize{bitOrder}IntoAligned(bytes, bitOffset >> 3, context, reuseOnly, out bitsConsumed);");
        sb.AppendLine("        bitsConsumed = 0;");
        sb.AppendLine("        try");
        sb.AppendLine("        {");
        sb.AppendLine($"            bitsConsumed = Deserialize{bitOrder}Into(bytes, bitOffset, context, reuseOnly);");
        sb.AppendLine("            return global::System.Buffers.OperationStatus.Done;");
        sb.AppendLine("        }");
        sb.AppendLine("        catch (global::BitSerializer.BitSerializationCapacityException)");
        sb.AppendLine("        {");
        sb.AppendLine("            return global::System.Buffers.OperationStatus.DestinationTooSmall;");
        sb.AppendLine("        }");
        sb.AppendLine("        catch (global::BitSerializer.BitSerializationNeedMoreDataException)");
        sb.AppendLine("        {");
        sb.AppendLine("            return global::System.Buffers.OperationStatus.NeedMoreData;");
        sb.AppendLine("        }");
        sb.AppendLine("        catch (global::System.IO.InvalidDataException)");
        sb.AppendLine("        {");
        sb.AppendLine("            return global::System.Buffers.OperationStatus.InvalidData;");
        sb.AppendLine("        }");
        sb.AppendLine("    }");
        return sb.ToString();
    }

    public static string EmitRootEntries(TypeModel model, string bitOrder)
    {
        var sb = new StringBuilder(512);
        var newKeyword = model.HasBitSerializableBaseType ? "new " : "";
        string selfRef = (model.IsClass || model.HasExplicitHook) ? "((global::BitSerializer.IBitSerializable)this)" : "this";
        bool canHoistRoot = CanHoistStaticBounds(model);
        int staticRequiredBytes = (model.TotalBitLength + 7) >> 3;

        // 1. TryDeserialize{bitOrder}(ReadOnlySpan<byte> source, out int bytesConsumed)
        sb.AppendLine($"    public {newKeyword}global::System.Buffers.OperationStatus TryDeserialize{bitOrder}(global::System.ReadOnlySpan<byte> source, out int bytesConsumed)");
        sb.AppendLine("    {");
        string ctxVar = "null";
        if (model.HasDeserializeContext)
        {
            sb.AppendLine($"        var ctx = {selfRef}.DeserializeContext();");
            ctxVar = "ctx";
        }
        if (model.HasBeforeDeserialize)
            sb.AppendLine($"        {selfRef}.BeforeDeserialize({ctxVar}, source);");
        sb.AppendLine($"        var status = TryDeserialize{bitOrder}IntoAligned(source, 0, {ctxVar}, true, out int bitsConsumed);");
        sb.AppendLine("        if (status != global::System.Buffers.OperationStatus.Done)");
        sb.AppendLine("        {");
        sb.AppendLine("            bytesConsumed = 0;");
        sb.AppendLine("            return status;");
        sb.AppendLine("        }");
        if (!canHoistRoot)
        {
            sb.AppendLine("        if (bitsConsumed > (long)source.Length * 8)");
            sb.AppendLine("        {");
            sb.AppendLine("            bytesConsumed = 0;");
            sb.AppendLine("            return global::System.Buffers.OperationStatus.NeedMoreData;");
            sb.AppendLine("        }");
        }
        if (model.HasAfterDeserialize)
            sb.AppendLine($"        {selfRef}.AfterDeserialize({ctxVar}, source);");
        sb.AppendLine("        bytesConsumed = (bitsConsumed + 7) >> 3;");
        sb.AppendLine("        return global::System.Buffers.OperationStatus.Done;");
        sb.AppendLine("    }");
        sb.AppendLine();

        // 2. DeserializeRoot{bitOrder}(ReadOnlySpan<byte> source)
        sb.AppendLine($"    public {newKeyword}void DeserializeRoot{bitOrder}(global::System.ReadOnlySpan<byte> bytes)");
        sb.AppendLine("    {");
        string rCtxVar = "null";
        if (model.HasDeserializeContext)
        {
            sb.AppendLine($"        var ctx = {selfRef}.DeserializeContext();");
            rCtxVar = "ctx";
        }
        if (model.HasBeforeDeserialize)
            sb.AppendLine($"        {selfRef}.BeforeDeserialize({rCtxVar}, bytes);");
        if (canHoistRoot)
        {
            sb.AppendLine($"        if (bytes.Length < {staticRequiredBytes})");
            sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidData(\"Input buffer requires at least {staticRequiredBytes} bytes.\");");
            sb.AppendLine($"        Deserialize{bitOrder}Aligned(bytes, 0, {rCtxVar});");
        }
        else
        {
            sb.AppendLine("        try");
            sb.AppendLine("        {");
            sb.AppendLine($"            Deserialize{bitOrder}Aligned(bytes, 0, {rCtxVar});");
            sb.AppendLine("        }");
            sb.AppendLine("        catch (global::BitSerializer.BitSerializationNeedMoreDataException exception)");
            sb.AppendLine("        {");
            sb.AppendLine("            throw new global::System.IO.InvalidDataException(exception.Message, exception);");
            sb.AppendLine("        }");
        }
        if (model.HasAfterDeserialize)
            sb.AppendLine($"        {selfRef}.AfterDeserialize({rCtxVar}, bytes);");
        sb.AppendLine("    }");

        return sb.ToString();
    }

    public static string EmitAlignedMethod(TypeModel model, string bitOrder, bool tryIntoMode)
    {
        var helper = bitOrder == "LSB" ? "global::BitSerializer.BitHelperLSB" : "global::BitSerializer.BitHelperMSB";
        var deserializeMethod = $"Deserialize{bitOrder}";
        var alignedMethodName = tryIntoMode ? $"TryDeserialize{bitOrder}IntoAligned" : $"Deserialize{bitOrder}Aligned";
        bool isLsb = bitOrder == "LSB";

        var sb = new StringBuilder(1024);
        var newKeyword = model.HasBitSerializableBaseType ? "new " : "";
        bool terminalPadIfShort = model.Fields.Count > 0 && model.Fields[model.Fields.Count - 1].PadIfShort;

        bool shouldInline = !model.HasDynamicLength && !model.HasBitSerializableBaseType
                            && model.Fields.Count <= 6 && model.CrcGroups.Count == 0
                            && model.Fields.All(f => f.IsNumericOrEnum || (f.IsNestedType && !f.IsManualBitSerializable && !f.IsPolymorphic && !f.IsTypeParameter));
        if (shouldInline)
            sb.AppendLine("    [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]");

        if (tryIntoMode)
            sb.AppendLine($"    public {newKeyword}global::System.Buffers.OperationStatus {alignedMethodName}(global::System.ReadOnlySpan<byte> bytes, int byteOffset, object? context, bool reuseOnly, out int bitsConsumed)");
        else
            sb.AppendLine($"    public {newKeyword}int {alignedMethodName}(global::System.ReadOnlySpan<byte> bytes, int byteOffset, object? context)");

        sb.AppendLine("    {");
        sb.AppendLine("        OnDeserializing(context);");

        bool canHoist = CanHoistStaticBounds(model);
        string srcSpan = "bytes";
        if (canHoist)
        {
            int totalBytes = model.TotalBitLength >> 3;
            sb.AppendLine($"        if ((ulong)(uint)byteOffset + {totalBytes} > (ulong)(uint)bytes.Length)");
            EmitFail(sb, tryIntoMode, FailKind.NeedMoreData, $"\"Input buffer requires {totalBytes} bytes.\"", "            ");
            sb.AppendLine($"        var _src = bytes.Slice(byteOffset, {totalBytes});");
            srcSpan = "_src";
        }

        var referencedFieldNames = ComputeReferencedFieldNames(model);
        var emittedWireLocals = new HashSet<string>();

        string? runtimeOffsetVar = null; // in BITS relative to srcSpan
        int runtimeStaticEnd = 0;
        bool runtimeIsByteAligned = true;

        if (model.HasBitSerializableBaseType)
        {
            if (tryIntoMode)
            {
                sb.AppendLine($"        var _baseStatus = base.{alignedMethodName}(bytes, byteOffset, context, reuseOnly, out int _baseBits);");
                sb.AppendLine("        if (_baseStatus != global::System.Buffers.OperationStatus.Done) { bitsConsumed = 0; return _baseStatus; }");
                if (model.BaseHasDynamicLength)
                {
                    sb.AppendLine("        int _baseEndBit = (byteOffset << 3) + _baseBits;");
                    runtimeOffsetVar = "_baseEndBit";
                    runtimeStaticEnd = model.BaseBitLength;
                    runtimeIsByteAligned = false;
                }
            }
            else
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
        }

        string baseBitExpr = canHoist ? "0" : "(byteOffset << 3)";
        string baseByteExpr = canHoist ? "0" : "byteOffset";

        for (int idx = 0; idx < model.Fields.Count; idx++)
        {
            var field = model.Fields[idx];
            var memberAccess = $"this.{field.MemberName}";
            var usesRuntimeBitLength = UsesRuntimeBitLength(field);

            string bitOffsetExpr;
            string? byteOffsetExpr = null;
            if (runtimeOffsetVar is null)
            {
                bitOffsetExpr = canHoist ? field.BitStartIndex.ToString() : $"(byteOffset << 3) + {field.BitStartIndex}";
                if ((field.BitStartIndex & 7) == 0)
                {
                    int b = field.BitStartIndex >> 3;
                    byteOffsetExpr = canHoist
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

            // Try bitfield pack group unpack when byte-aligned!
            if (byteOffsetExpr != null
                && TypeAnalyzer.TryMatchPackGroup(model.Fields, idx, model.CrcGroups, out int packEndIdx, out int packBits))
            {
                foreach (var crc in model.CrcGroups)
                {
                    if (crc.HasDynamicInclude && crc.ValidateOnDeserialize && crc.FirstIncludeMemberName == field.MemberName)
                        sb.AppendLine($"        int _crcStartBit_{crc.TargetFieldName} = {bitOffsetExpr};");
                }

                EmitPackedGroupDeserialize(sb, model.Fields, idx, packEndIdx, packBits, isLsb, srcSpan, byteOffsetExpr, canHoist, tryIntoMode, referencedFieldNames, emittedWireLocals);

                var lastPacked = model.Fields[packEndIdx];
                foreach (var crc in model.CrcGroups)
                {
                    if (crc.HasDynamicInclude && crc.ValidateOnDeserialize && crc.LastIncludeMemberName == lastPacked.MemberName)
                        sb.AppendLine($"        int _crcEndBit_{crc.TargetFieldName} = {bitOffsetExpr} + {packBits};");
                }

                idx = packEndIdx;
                continue;
            }

            foreach (var crc in model.CrcGroups)
            {
                if (crc.HasDynamicInclude && crc.ValidateOnDeserialize && crc.FirstIncludeMemberName == field.MemberName)
                    sb.AppendLine($"        int _crcStartBit_{crc.TargetFieldName} = {bitOffsetExpr};");
            }

            string? fieldEndVar = null;
            bool fieldEndsByteAligned = false;

            if (field.IsFixedString)
            {
                EmitFixedStringDeserializeAligned(sb, field, srcSpan, memberAccess, bitOffsetExpr, byteOffsetExpr, canHoist, tryIntoMode);
                EmitDeserializeConverter(sb, field, memberAccess);
                fieldEndsByteAligned = byteOffsetExpr != null;
            }
            else if (field.IsTerminatedString)
            {
                fieldEndVar = $"_bitIndex_{field.MemberName}";
                EmitTerminatedStringDeserializeAligned(sb, field, srcSpan, memberAccess, fieldEndVar, bitOffsetExpr, byteOffsetExpr, tryIntoMode);
                EmitDeserializeConverter(sb, field, memberAccess);
                fieldEndsByteAligned = true;
            }
            else if (field.IsLengthPrefixString)
            {
                fieldEndVar = $"_bitIndex_{field.MemberName}";
                EmitLengthPrefixStringDeserializeAligned(sb, field, helper, srcSpan, memberAccess, fieldEndVar, bitOffsetExpr, byteOffsetExpr, tryIntoMode);
                EmitDeserializeConverter(sb, field, memberAccess);
                fieldEndsByteAligned = true;
            }
            else if (field.IsLengthFieldString)
            {
                fieldEndVar = $"_bitIndex_{field.MemberName}";
                EmitLengthFieldStringDeserializeAligned(sb, field, srcSpan, memberAccess, fieldEndVar, bitOffsetExpr, byteOffsetExpr, emittedWireLocals, tryIntoMode);
                EmitDeserializeConverter(sb, field, memberAccess);
                fieldEndsByteAligned = true;
            }
            else if (field.IsList)
            {
                fieldEndVar = $"_bitIndex_{field.MemberName}";
                fieldEndsByteAligned = EmitListDeserializeAligned(sb, field, helper, bitOrder, srcSpan, memberAccess, fieldEndVar, bitOffsetExpr, byteOffsetExpr, canHoist, emittedWireLocals, tryIntoMode);
                EmitDeserializeConverter(sb, field, memberAccess);
            }
            else if (field.IsPolymorphic)
            {
                if (usesRuntimeBitLength)
                {
                    fieldEndVar = $"_bitIndex_{field.MemberName}";
                    EmitPolymorphicDeserializeAligned(sb, field, srcSpan, memberAccess, bitOrder, bitOffsetExpr, byteOffsetExpr, fieldEndVar, emittedWireLocals, tryIntoMode);
                    fieldEndsByteAligned = false;
                }
                else
                {
                    EmitPolymorphicDeserializeAligned(sb, field, srcSpan, memberAccess, bitOrder, bitOffsetExpr, byteOffsetExpr, null, emittedWireLocals, tryIntoMode);
                    fieldEndsByteAligned = byteOffsetExpr != null && (field.BitLength & 7) == 0;
                }
                EmitDeserializeConverter(sb, field, memberAccess);
            }
            else if (field.IsTypeParameter)
            {
                EmitTypeParameterDeserializeAligned(sb, field, srcSpan, memberAccess, bitOrder, bitOffsetExpr, out fieldEndVar, emittedWireLocals, tryIntoMode);
                EmitDeserializeConverter(sb, field, memberAccess);
                fieldEndsByteAligned = false;
            }
            else if (field.IsNestedType)
            {
                EmitNestedDeserializeAligned(sb, field, srcSpan, memberAccess, bitOrder, bitOffsetExpr, byteOffsetExpr, usesRuntimeBitLength, out fieldEndVar, emittedWireLocals, tryIntoMode);
                EmitDeserializeConverter(sb, field, memberAccess);
                fieldEndsByteAligned = false;
            }
            else if (field.IsNumericOrEnum)
            {
                var fieldHelper = ResolveFieldHelper(helper, field.Endian);
                EmitPrimitiveDeserializeAligned(sb, field, fieldHelper, srcSpan, memberAccess, bitOffsetExpr, byteOffsetExpr, canHoist, tryIntoMode, referencedFieldNames);
                fieldEndsByteAligned = byteOffsetExpr != null && (field.BitLength & 7) == 0;
            }

            if (field.IsNumericOrEnum && referencedFieldNames.Contains(field.MemberName))
                emittedWireLocals.Add(field.MemberName);

            foreach (var crc in model.CrcGroups)
            {
                if (crc.HasDynamicInclude && crc.ValidateOnDeserialize && crc.LastIncludeMemberName == field.MemberName)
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

        // Emit CRC validation blocks
        foreach (var crc in model.CrcGroups)
        {
            if (!crc.ValidateOnDeserialize) continue;
            var crcField = model.Fields.Find(f => f.MemberName == crc.TargetFieldName);
            if (crcField == null) continue;
            sb.AppendLine("        {");
            if (crc.IsWholeBuffer)
            {
                string endBitExpr = BuildEndBitExpr(model, baseBitExpr, runtimeOffsetVar, runtimeStaticEnd);
                sb.AppendLine($"            int _crcEndBit_{crc.TargetFieldName}_wb = {endBitExpr};");
                sb.AppendLine($"            if ((_crcEndBit_{crc.TargetFieldName}_wb & 7) != 0)");
                EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"CRC '{crcField.MemberName}' WholeBuffer requires the type's read total bit length to be byte-aligned on Deserialize; got {{_crcEndBit_{crc.TargetFieldName}_wb - ({baseBitExpr})}} bits ({{(_crcEndBit_{crc.TargetFieldName}_wb - ({baseBitExpr})) & 7}} bits past the last byte boundary).\"", "                ");
                sb.AppendLine($"            int _crcStart = ({baseByteExpr}) + {crc.SkipHeadBytes};");
                sb.AppendLine($"            int _crcEnd   = (_crcEndBit_{crc.TargetFieldName}_wb >> 3) - {crc.SkipTailBytes};");
                sb.AppendLine($"            if (_crcEnd <= _crcStart)");
                EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"CRC '{crcField.MemberName}' WholeBuffer range is empty or negative on Deserialize: SkipHeadBytes ({crc.SkipHeadBytes}) + SkipTailBytes ({crc.SkipTailBytes}) ≥ total read bytes ({{(_crcEndBit_{crc.TargetFieldName}_wb - ({baseBitExpr})) >> 3}}).\"", "                ");
            }
            else if (crc.HasDynamicInclude)
            {
                sb.AppendLine($"            if ((_crcStartBit_{crc.TargetFieldName} & 7) != 0 || (_crcEndBit_{crc.TargetFieldName} & 7) != 0)");
                EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"\"CRC include range for '{crcField.MemberName}' is not byte-aligned at runtime on Deserialize (dynamic include field produced a non-integer-byte payload).\"", "                ");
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
                sb.AppendLine($"            ulong _crcResult = {crc.AlgorithmTypeFullName}.Compute({srcSpan}.Slice(_crcStart, _crcEnd - _crcStart), {crc.InitialValue}UL);");
            }
            else
            {
                sb.AppendLine($"            var _crcAlgo = new {crc.AlgorithmTypeFullName}();");
                sb.AppendLine($"            _crcAlgo.Reset({crc.InitialValue}UL);");
                sb.AppendLine($"            _crcAlgo.Update({srcSpan}.Slice(_crcStart, _crcEnd - _crcStart));");
                sb.AppendLine("            ulong _crcResult = _crcAlgo.Result;");
            }
            string castType = crcField.IsEnum ? crcField.EnumUnderlyingTypeName! : crcField.MemberTypeName;
            sb.AppendLine($"            {castType} _crcExpected = ({castType})_crcResult;");
            string actualExpr = crcField.IsEnum
                ? $"({castType})this.{crcField.MemberName}"
                : $"this.{crcField.MemberName}";
            sb.AppendLine($"            if ({actualExpr} != _crcExpected)");
            EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"CRC mismatch on '{crcField.MemberName}': expected 0x{{_crcExpected:X}} but read 0x{{{actualExpr}:X}}\"", "                ");
            sb.AppendLine("        }");
        }

        string finalConsumedExpr;
        if (runtimeOffsetVar is not null)
        {
            string returnExpr = runtimeOffsetVar;
            int trailingBits = model.TotalBitLength - runtimeStaticEnd;
            if (trailingBits > 0)
                returnExpr = $"{runtimeOffsetVar} + {trailingBits}";
            finalConsumedExpr = canHoist ? returnExpr : $"{returnExpr} - (byteOffset << 3)";
            if (terminalPadIfShort)
                finalConsumedExpr = $"global::System.Math.Min({finalConsumedExpr}, global::System.Math.Max(0, (bytes.Length - byteOffset) << 3))";
        }
        else
        {
            finalConsumedExpr = model.TotalBitLength.ToString();
            if (terminalPadIfShort)
                finalConsumedExpr = $"global::System.Math.Min({finalConsumedExpr}, global::System.Math.Max(0, (bytes.Length - byteOffset) << 3))";
        }

        if (tryIntoMode)
        {
            sb.AppendLine($"        bitsConsumed = {finalConsumedExpr};");
            sb.AppendLine("        return global::System.Buffers.OperationStatus.Done;");
        }
        else
        {
            sb.AppendLine($"        return {finalConsumedExpr};");
        }

        sb.AppendLine("    }");
        return sb.ToString();
    }

    private enum FailKind { NeedMoreData, InvalidData, Capacity }

    private static void EmitFail(StringBuilder sb, bool tryIntoMode, FailKind kind, string messageExpr, string indent, string? capacityMember = null, string? capacityCount = null, string? capacityReason = null)
    {
        if (tryIntoMode)
        {
            string status = kind switch
            {
                FailKind.NeedMoreData => "NeedMoreData",
                FailKind.Capacity => "DestinationTooSmall",
                _ => "InvalidData"
            };
            sb.AppendLine($"{indent}{{ bitsConsumed = 0; return global::System.Buffers.OperationStatus.{status}; }}");
        }
        else
        {
            switch (kind)
            {
                case FailKind.NeedMoreData:
                    sb.AppendLine($"{indent}global::BitSerializer.BitThrowHelper.ThrowNeedMoreData({messageExpr});");
                    break;
                case FailKind.Capacity:
                    if (capacityReason != null)
                        sb.AppendLine($"{indent}global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{capacityMember}\", {capacityCount}, {capacityReason});");
                    else
                        sb.AppendLine($"{indent}global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{capacityMember}\", {capacityCount});");
                    break;
                default:
                    sb.AppendLine($"{indent}global::BitSerializer.BitThrowHelper.ThrowInvalidData({messageExpr});");
                    break;
            }
        }
    }

    private static bool CanHoistStaticBounds(TypeModel model)
    {
        if (model.HasDynamicLength || model.HasBitSerializableBaseType)
            return false;
        if (model.TotalBitLength <= 0 || (model.TotalBitLength & 7) != 0)
            return false;
        if (model.Fields.Count > 0 && model.Fields[model.Fields.Count - 1].PadIfShort)
            return false;
        foreach (var f in model.Fields)
        {
            if (f.PadIfShort || f.ConsumeRemaining)
                return false;
            if (f.HasConstantValue && f.ConstantValueVerify)
                return false;
            if (f.ValueConverterTypeFullName != null && f.ValueConverterHasDeserialize)
                return false;
            if (f.NestedHasOwnContext || f.ListElementHasOwnContext)
                return false;
            if (f.IsManualBitSerializable || f.ListElementIsManualBitSerializable || f.IsTypeParameter || f.IsPolymorphic)
                return false;
        }
        return true;
    }

    private static void EmitPackedGroupDeserialize(
        StringBuilder sb, List<BitFieldModel> fields, int startIdx, int endIdx, int packBits,
        bool isLsb, string srcSpan, string byteOffsetExpr, bool boundsAlreadyChecked,
        bool tryIntoMode, HashSet<string> referencedFieldNames, HashSet<string> emittedWireLocals)
    {
        int packBytes = packBits >> 3;
        int packStartBit = fields[startIdx].BitStartIndex;
        string rawVar = $"_pack_{fields[startIdx].MemberName}";

        if (!boundsAlreadyChecked)
        {
            sb.AppendLine($"        if ((ulong)(uint)({byteOffsetExpr}) + {packBytes} > (ulong)(uint){srcSpan}.Length)");
            EmitFail(sb, tryIntoMode, FailKind.NeedMoreData, $"\"Field '{fields[startIdx].MemberName}' requires {packBytes} bytes.\"", "            ");
        }

        bool useULong = packBits == 64;
        string maskSuffix = useULong ? "UL" : "U";
        if (packBits == 8)
        {
            sb.AppendLine($"        uint {rawVar} = {srcSpan}[{byteOffsetExpr}];");
        }
        else
        {
            string endian = isLsb ? "LittleEndian" : "BigEndian";
            string methodType = packBits == 16 ? "UInt16" : packBits == 32 ? "UInt32" : "UInt64";
            string varType = useULong ? "ulong" : "uint";
            sb.AppendLine($"        {varType} {rawVar} = global::System.Buffers.Binary.BinaryPrimitives.Read{methodType}{endian}({srcSpan}.Slice({byteOffsetExpr}));");
        }

        for (int j = startIdx; j <= endIdx; j++)
        {
            var f = fields[j];
            var memberAccess = $"this.{f.MemberName}";
            var typeName = f.IsEnum ? f.EnumUnderlyingTypeName! : f.MemberTypeName;
            int relBit = f.BitStartIndex - packStartBit;
            int w = f.BitLength;
            ulong mask = w == 64 ? ulong.MaxValue : (1UL << w) - 1;
            int shift = isLsb ? relBit : (packBits - relBit - w);

            string shifted = shift == 0 ? rawVar : $"({rawVar} >> {shift})";
            bool topBitsAlreadyZero = !isLsb && relBit == 0 && (packBits == 8 || packBits == 16 || packBits == 32 || packBits == 64);
            string extracted = (topBitsAlreadyZero || w == packBits)
                ? shifted
                : $"({shifted} & 0x{mask:X}{maskSuffix})";

            bool cacheWire = referencedFieldNames.Contains(f.MemberName);
            string wireLocal = $"_wire_{f.MemberName}";

            if (f.HasConstantValue)
            {
                if (f.IsBool)
                {
                    string expectedBool = f.ConstantValue != 0 ? "true" : "false";
                    sb.AppendLine($"        bool _fixedVal_{f.MemberName} = ({extracted}) != 0;");
                    if (f.ConstantValueVerify)
                    {
                        sb.AppendLine($"        if (_fixedVal_{f.MemberName} != {expectedBool})");
                        EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Field '{f.MemberName}' expected pinned constant {expectedBool} but read {{_fixedVal_{f.MemberName}}}\"", "            ");
                    }
                    sb.AppendLine($"        {memberAccess} = _fixedVal_{f.MemberName};");
                    if (cacheWire)
                        sb.AppendLine($"        var {wireLocal} = _fixedVal_{f.MemberName};");
                }
                else
                {
                    string expected = $"unchecked(({typeName}){f.ConstantValue}L)";
                    sb.AppendLine($"        {typeName} _fixedVal_{f.MemberName} = unchecked(({typeName}){extracted});");
                    if (f.ConstantValueVerify)
                    {
                        sb.AppendLine($"        if (_fixedVal_{f.MemberName} != {expected})");
                        EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Field '{f.MemberName}' expected pinned constant 0x{{({expected}):X}} but read 0x{{_fixedVal_{f.MemberName}:X}}\"", "            ");
                    }
                    string assignExpr = f.IsEnum ? $"({f.MemberTypeFullName})_fixedVal_{f.MemberName}" : $"_fixedVal_{f.MemberName}";
                    sb.AppendLine($"        {memberAccess} = {assignExpr};");
                    if (cacheWire)
                        sb.AppendLine($"        var {wireLocal} = {assignExpr};");
                }
            }
            else
            {
                string valueExpr;
                if (f.ValueConverterTypeFullName != null && f.ValueConverterHasDeserialize)
                {
                    var wireT = f.ValueConverterWireTypeFullName ?? typeName;
                    var typedRaw = wireT == "bool" ? $"(({extracted}) != 0)" : $"unchecked(({wireT}){extracted})";
                    var objRaw = f.IsBool ? $"(object)(({extracted}) != 0)" : $"(object)unchecked(({typeName}){extracted})";
                    var convertCall = f.ValueConverterIsStronglyTyped
                        ? f.ValueConverterIsContextTyped
                            ? $"{f.ValueConverterTypeFullName}.OnDeserializeConvert({typedRaw}, ({f.ValueConverterContextTypeFullName})context!)"
                            : $"{f.ValueConverterTypeFullName}.OnDeserializeConvert({typedRaw})"
                        : f.ValueConverterDeserializeHasContext
                            ? $"{f.ValueConverterTypeFullName}.OnDeserializeConvert({objRaw}, context)"
                            : $"{f.ValueConverterTypeFullName}.OnDeserializeConvert({objRaw})";
                    var castType = f.IsEnum ? f.MemberTypeFullName : typeName;
                    valueExpr = $"({castType}){convertCall}";
                }
                else if (f.IsBool)
                {
                    valueExpr = $"(({extracted}) != 0)";
                }
                else if (f.IsEnum)
                {
                    valueExpr = $"({f.MemberTypeFullName})unchecked(({typeName}){extracted})";
                }
                else
                {
                    valueExpr = $"unchecked(({typeName}){extracted})";
                }

                if (cacheWire)
                {
                    sb.AppendLine($"        var {wireLocal} = {valueExpr};");
                    sb.AppendLine($"        {memberAccess} = {wireLocal};");
                }
                else
                {
                    sb.AppendLine($"        {memberAccess} = {valueExpr};");
                }
            }

            if (cacheWire)
                emittedWireLocals.Add(f.MemberName);
        }
    }

    private static void EmitPrimitiveDeserializeAligned(
        StringBuilder sb, BitFieldModel field, string helper, string srcSpan,
        string memberAccess, string bitOffsetExpr, string? byteOffsetExpr,
        bool boundsAlreadyChecked, bool tryIntoMode, HashSet<string> referencedFieldNames)
    {
        var typeName = field.IsEnum ? field.EnumUnderlyingTypeName! : field.MemberTypeName;
        bool cacheWire = referencedFieldNames.Contains(field.MemberName);
        string wireLocal = $"_wire_{field.MemberName}";
        bool isAlignedPrimitive = byteOffsetExpr != null && (field.BitLength == 8 || field.BitLength == 16 || field.BitLength == 32 || field.BitLength == 64);

        if (!boundsAlreadyChecked)
        {
            if (isAlignedPrimitive)
            {
                int byteWidth = field.BitLength >> 3;
                sb.AppendLine($"        if ((ulong)(uint)({byteOffsetExpr}) + {byteWidth} > (ulong)(uint){srcSpan}.Length)");
                EmitFail(sb, tryIntoMode, FailKind.NeedMoreData, $"\"Field '{field.MemberName}' requires {field.BitLength} bits.\"", "            ");
            }
            else
            {
                sb.AppendLine($"        if ((long)({bitOffsetExpr}) + {field.BitLength} > (long){srcSpan}.Length * 8)");
                EmitFail(sb, tryIntoMode, FailKind.NeedMoreData, $"\"Field '{field.MemberName}' requires {field.BitLength} bits.\"", "            ");
            }
        }

        string ReadRaw(string targetType)
        {
            if (targetType == "bool")
            {
                string wireT = SerializerEmitter.GetBitWireTypeName(field.BitLength);
                return $"({ReadRaw(wireT)} != 0)";
            }
            if (SerializerEmitter.IsFloatingPointTypeName(targetType))
            {
                string floatEndian = helper.Contains("LSB") ? "LittleEndian" : "BigEndian";
                if (byteOffsetExpr != null)
                {
                    string binMethod = SerializerEmitter.GetFloatBinaryMethodName(targetType);
                    return $"global::System.Buffers.Binary.BinaryPrimitives.Read{binMethod}{floatEndian}({srcSpan}.Slice({byteOffsetExpr}))";
                }
                string unsignedT = SerializerEmitter.GetFloatUnsignedTypeName(targetType);
                return SerializerEmitter.GetBitsToFloatExpr(targetType, $"{helper}.ValueLength<{unsignedT}>({srcSpan}, {bitOffsetExpr}, {field.BitLength})");
            }
            if (isAlignedPrimitive)
            {
                if (field.BitLength == 8)
                    return $"unchecked(({targetType}){srcSpan}[{byteOffsetExpr}])";
                string endian = helper.Contains("LSB") ? "LittleEndian" : "BigEndian";
                string methodType = field.BitLength == 16 ? "UInt16" : field.BitLength == 32 ? "UInt32" : "UInt64";
                return $"unchecked(({targetType})global::System.Buffers.Binary.BinaryPrimitives.Read{methodType}{endian}({srcSpan}.Slice({byteOffsetExpr})))";
            }
            return $"{helper}.ValueLength<{targetType}>({srcSpan}, {bitOffsetExpr}, {field.BitLength})";
        }

        if (field.HasConstantValue)
        {
            string name = field.MemberName;
            if (field.IsBool)
            {
                string expectedBool = field.ConstantValue != 0 ? "true" : "false";
                sb.AppendLine($"        bool _fixedVal_{name} = {ReadRaw("bool")};");
                if (field.ConstantValueVerify)
                {
                    sb.AppendLine($"        if (_fixedVal_{name} != {expectedBool})");
                    EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Field '{name}' expected pinned constant {expectedBool} but read {{_fixedVal_{name}}}\"", "            ");
                }
                sb.AppendLine($"        {memberAccess} = _fixedVal_{name};");
                if (cacheWire)
                    sb.AppendLine($"        var {wireLocal} = _fixedVal_{name};");
                return;
            }
            string expected = $"unchecked(({typeName}){field.ConstantValue}L)";
            sb.AppendLine($"        {typeName} _fixedVal_{name} = {ReadRaw(typeName)};");
            if (field.ConstantValueVerify)
            {
                sb.AppendLine($"        if (_fixedVal_{name} != {expected})");
                EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Field '{name}' expected pinned constant 0x{{({expected}):X}} but read 0x{{_fixedVal_{name}:X}}\"", "            ");
            }
            string assignExpr = field.IsEnum ? $"({field.MemberTypeFullName})_fixedVal_{name}" : $"_fixedVal_{name}";
            sb.AppendLine($"        {memberAccess} = {assignExpr};");
            if (cacheWire)
                sb.AppendLine($"        var {wireLocal} = {assignExpr};");
            return;
        }

        string valueExpr;
        if (field.ValueConverterTypeFullName != null && field.ValueConverterHasDeserialize)
        {
            var typedRawValue = ReadRaw(field.ValueConverterWireTypeFullName ?? typeName);
            var rawValue = $"(object){ReadRaw(typeName)}";
            var convertCall = field.ValueConverterIsStronglyTyped
                ? field.ValueConverterIsContextTyped
                    ? $"{field.ValueConverterTypeFullName}.OnDeserializeConvert({typedRawValue}, ({field.ValueConverterContextTypeFullName})context!)"
                    : $"{field.ValueConverterTypeFullName}.OnDeserializeConvert({typedRawValue})"
                : field.ValueConverterDeserializeHasContext
                    ? $"{field.ValueConverterTypeFullName}.OnDeserializeConvert({rawValue}, context)"
                    : $"{field.ValueConverterTypeFullName}.OnDeserializeConvert({rawValue})";
            var castType = field.IsEnum ? field.MemberTypeFullName : typeName;
            valueExpr = $"({castType}){convertCall}";
        }
        else if (field.IsEnum)
        {
            valueExpr = $"({field.MemberTypeFullName}){ReadRaw(typeName)}";
        }
        else
        {
            valueExpr = ReadRaw(typeName);
        }

        if (cacheWire)
        {
            sb.AppendLine($"        var {wireLocal} = {valueExpr};");
            sb.AppendLine($"        {memberAccess} = {wireLocal};");
        }
        else
        {
            sb.AppendLine($"        {memberAccess} = {valueExpr};");
        }
    }

    private static bool EmitListDeserializeAligned(
        StringBuilder sb, BitFieldModel field, string helper, string bitOrder, string srcSpan,
        string memberAccess, string bitIndexVar, string bitOffsetExpr, string? byteOffsetExpr,
        bool boundsAlreadyChecked, HashSet<string> emittedWireLocals, bool tryIntoMode)
    {
        int elemBits = field.ListElementBitLength;
        var deserializeMethod = $"Deserialize{bitOrder}";
        var alignedMethod = tryIntoMode ? $"TryDeserialize{bitOrder}IntoAligned" : $"Deserialize{bitOrder}Aligned";
        var elemTypeFullName = field.ListElementTypeFullName!;
        bool hasCtx = field.ListElementHasOwnContext;
        string ctxArg = hasCtx ? "_elemCtx" : "context";
        bool isLsb = bitOrder == "LSB";
        var name = field.MemberName;

        // 1. RelationKind = ByteLength
        if (field.RelationKind == 1 && !field.ConsumeRemaining && !field.FixedCount.HasValue && field.RelatedMemberName != null)
        {
            return EmitListDeserializeByteLengthAligned(sb, field, helper, bitOrder, srcSpan, memberAccess, bitIndexVar, bitOffsetExpr, byteOffsetExpr, elemBits, elemTypeFullName, hasCtx, ctxArg, deserializeMethod, alignedMethod, emittedWireLocals, tryIntoMode);
        }

        // 2. Bulk fast path for byte-aligned primitive arrays/lists!
        if (byteOffsetExpr != null && !field.ListElementIsNested && !field.ListElementIsManualBitSerializable
            && (elemBits == 8 || elemBits == 16 || elemBits == 32 || elemBits == 64))
        {
            int elemBytes = elemBits >> 3;
            string nativePrimType = field.ListElementIsEnum
                ? field.ListElementEnumUnderlyingTypeName!
                : field.ListElementIsFloatingPoint
                    ? SerializerEmitter.GetFloatUnsignedTypeName(elemTypeFullName)
                    : SerializerEmitter.NormalizePrimitiveTypeName(elemTypeFullName);
            bool matchesNativeWidth = !field.ListElementIsBool && SerializerEmitter.GetPrimitiveBitWidth(nativePrimType) == elemBits;

            if (field.ConsumeRemaining)
            {
                sb.AppendLine($"        int _crByteStart_{name} = {byteOffsetExpr};");
                sb.AppendLine($"        int _crRemBytes_{name} = {srcSpan}.Length - _crByteStart_{name};");
                sb.AppendLine(elemBytes == 1
                    ? $"        int _crCount_{name} = _crRemBytes_{name} > 0 ? _crRemBytes_{name} : 0;"
                    : $"        int _crCount_{name} = _crRemBytes_{name} > 0 ? _crRemBytes_{name} / {elemBytes} : 0;");
                EmitPrimitiveBulkCollectionDeserialize(sb, field, srcSpan, memberAccess, elemTypeFullName, nativePrimType, matchesNativeWidth, elemBits, elemBytes, $"_crByteStart_{name}", $"_crCount_{name}", isLsb, boundsAlreadyChecked: true, tryIntoMode);
                sb.AppendLine($"        int {bitIndexVar} = (_crByteStart_{name} + _crCount_{name} * {elemBytes}) << 3;");
                return true;
            }

            if (field.PadIfShort && field.FixedCount.HasValue)
            {
                int fixedN = field.FixedCount.Value;
                sb.AppendLine($"        int _pfsByteStart_{name} = {byteOffsetExpr};");
                sb.AppendLine($"        int _pfsRemBytes_{name} = {srcSpan}.Length - _pfsByteStart_{name};");
                sb.AppendLine(elemBytes == 1
                    ? $"        int _pfsAvail_{name} = _pfsRemBytes_{name} > 0 ? _pfsRemBytes_{name} : 0;"
                    : $"        int _pfsAvail_{name} = _pfsRemBytes_{name} > 0 ? _pfsRemBytes_{name} / {elemBytes} : 0;");
                sb.AppendLine($"        if (_pfsAvail_{name} > {fixedN}) _pfsAvail_{name} = {fixedN};");
                EmitPrimitiveCollectionPrepareSpan(sb, field, memberAccess, elemTypeFullName, fixedN.ToString(), $"_dstSpan_{name}", tryIntoMode);
                sb.AppendLine($"        if (_pfsAvail_{name} > 0)");
                sb.AppendLine("        {");
                EmitBulkPrimitiveReadIntoSpan(sb, srcSpan, $"_pfsByteStart_{name}", $"_dstSpan_{name}.Slice(0, _pfsAvail_{name})", $"_pfsAvail_{name}", elemBits, elemBytes, elemTypeFullName, nativePrimType, matchesNativeWidth, field.ListElementIsBool, isLsb, "            ");
                sb.AppendLine("        }");
                sb.AppendLine($"        if (_pfsAvail_{name} < {fixedN}) _dstSpan_{name}.Slice(_pfsAvail_{name}, {fixedN} - _pfsAvail_{name}).Clear();");
                if (tryIntoMode && field.IsArray)
                    sb.AppendLine($"        if ({memberAccess}.Length > {fixedN}) global::System.Array.Clear({memberAccess}, {fixedN}, {memberAccess}.Length - {fixedN});");
                sb.AppendLine($"        int {bitIndexVar} = (_pfsByteStart_{name} + {fixedN * elemBytes}) << 3;");
                return true;
            }

            if (field.FixedCount.HasValue)
            {
                int fixedN = field.FixedCount.Value;
                EmitPrimitiveBulkCollectionDeserialize(sb, field, srcSpan, memberAccess, elemTypeFullName, nativePrimType, matchesNativeWidth, elemBits, elemBytes, byteOffsetExpr, fixedN.ToString(), isLsb, boundsAlreadyChecked, tryIntoMode);
                sb.AppendLine($"        int {bitIndexVar} = {bitOffsetExpr} + {fixedN * elemBits};");
                return true;
            }
            else
            {
                sb.AppendLine($"        int _listCount_{name} = (int)({ReadFieldExpr(emittedWireLocals, field.RelatedMemberName!)});");
                sb.AppendLine($"        if (_listCount_{name} < 0)");
                EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"\"Negative list count for '{name}'.\"", "            ");
                EmitPrimitiveBulkCollectionDeserialize(sb, field, srcSpan, memberAccess, elemTypeFullName, nativePrimType, matchesNativeWidth, elemBits, elemBytes, byteOffsetExpr, $"_listCount_{name}", isLsb, boundsAlreadyChecked: false, tryIntoMode);
                sb.AppendLine($"        int {bitIndexVar} = {bitOffsetExpr} + _listCount_{name} * {elemBits};");
                return true;
            }
        }

        // 3. Nested generated [BitSerialize] list/array in byte-aligned path!
        if (byteOffsetExpr != null && field.ListElementIsNested && !field.ListElementIsManualBitSerializable
            && (field.ListElementHasDynamicLength || (elemBits & 7) == 0))
        {
            string countExpr;
            if (field.FixedCount.HasValue)
            {
                countExpr = field.FixedCount.Value.ToString();
            }
            else
            {
                countExpr = $"_listCount_{name}";
                sb.AppendLine($"        int {countExpr} = (int)({ReadFieldExpr(emittedWireLocals, field.RelatedMemberName!)});");
                sb.AppendLine($"        if ({countExpr} < 0)");
                EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"\"Negative list count for '{name}'.\"", "            ");
            }

            EmitCollectionPreparationAligned(sb, field, memberAccess, elemTypeFullName, countExpr, tryIntoMode);

            if (field.ListElementHasDynamicLength)
            {
                sb.AppendLine($"        int {bitIndexVar} = {bitOffsetExpr};");
                if (tryIntoMode && field.ListElementIsReferenceType && !field.IsArray)
                    sb.AppendLine($"        var _listSpan_{name} = global::System.Runtime.InteropServices.CollectionsMarshal.AsSpan({memberAccess});");
                sb.AppendLine($"        for (int _i = 0; _i < {countExpr}; _i++)");
                sb.AppendLine("        {");
                EmitNestedElementCreationAligned(sb, field, memberAccess, elemTypeFullName, tryIntoMode, !field.IsArray ? $"_listSpan_{name}" : null);
                if (hasCtx) EmitDeserializeElementContextBefore(sb, $"(global::BitSerializer.IBitSerializable)_elem", bitIndexVar, srcSpan);
                if (tryIntoMode)
                {
                    sb.AppendLine($"            var _st_{name} = _elem.TryDeserialize{bitOrder}Into({srcSpan}, {bitIndexVar}, {ctxArg}, reuseOnly, out int _eBits_{name});");
                    sb.AppendLine($"            if (_st_{name} != global::System.Buffers.OperationStatus.Done) {{ bitsConsumed = 0; return _st_{name}; }}");
                    sb.AppendLine($"            {bitIndexVar} += _eBits_{name};");
                }
                else
                {
                    sb.AppendLine($"            {bitIndexVar} += _elem.{deserializeMethod}({srcSpan}, {bitIndexVar}, {ctxArg});");
                }
                if (hasCtx) EmitDeserializeElementContextAfter(sb, $"(global::BitSerializer.IBitSerializable)_elem", srcSpan);
                if (!(tryIntoMode && field.ListElementIsReferenceType))
                    sb.AppendLine(field.IsArray ? $"            {memberAccess}[_i] = _elem;" : $"            {memberAccess}.Add(_elem);");
                sb.AppendLine("        }");
                EmitCollectionFinalization(sb, field, memberAccess, countExpr, tryIntoMode);
                return false;
            }
            else if ((elemBits & 7) == 0)
            {
                int elemBytes = elemBits >> 3;
                if (tryIntoMode && field.ListElementIsReferenceType && !field.IsArray)
                    sb.AppendLine($"        var _listSpan_{name} = global::System.Runtime.InteropServices.CollectionsMarshal.AsSpan({memberAccess});");
                sb.AppendLine($"        int _byteCursor_{name} = {byteOffsetExpr};");
                sb.AppendLine($"        for (int _i = 0; _i < {countExpr}; _i++)");
                sb.AppendLine("        {");
                EmitNestedElementCreationAligned(sb, field, memberAccess, elemTypeFullName, tryIntoMode, !field.IsArray ? $"_listSpan_{name}" : null);
                if (hasCtx)
                {
                    sb.AppendLine($"            var _elemCtx = ((global::BitSerializer.IBitSerializable)_elem).DeserializeContext();");
                    sb.AppendLine($"            ((global::BitSerializer.IBitSerializable)_elem).BeforeDeserialize(_elemCtx, {srcSpan}.Slice(_byteCursor_{name}));");
                }
                if (tryIntoMode)
                {
                    sb.AppendLine($"            var _st_{name} = _elem.{alignedMethod}({srcSpan}, _byteCursor_{name}, {ctxArg}, reuseOnly, out _);");
                    sb.AppendLine($"            if (_st_{name} != global::System.Buffers.OperationStatus.Done) {{ bitsConsumed = 0; return _st_{name}; }}");
                }
                else
                {
                    sb.AppendLine($"            _elem.{alignedMethod}({srcSpan}, _byteCursor_{name}, {ctxArg});");
                }
                if (hasCtx)
                    sb.AppendLine($"            ((global::BitSerializer.IBitSerializable)_elem).AfterDeserialize(_elemCtx, {srcSpan}.Slice(_byteCursor_{name}));");
                if (!(tryIntoMode && field.ListElementIsReferenceType))
                    sb.AppendLine(field.IsArray ? $"            {memberAccess}[_i] = _elem;" : $"            {memberAccess}.Add(_elem);");
                sb.AppendLine($"            _byteCursor_{name} += {elemBytes};");
                sb.AppendLine("        }");
                sb.AppendLine($"        int {bitIndexVar} = _byteCursor_{name} << 3;");
                EmitCollectionFinalization(sb, field, memberAccess, countExpr, tryIntoMode);
                return true;
            }
        }

        // 4. General fallback (manual elements, sub-byte elements, unaligned offset)
        EmitListDeserializeGeneralAligned(sb, field, helper, bitOrder, srcSpan, memberAccess, bitIndexVar, bitOffsetExpr, emittedWireLocals, tryIntoMode);
        return false;
    }

    private static void EmitPrimitiveCollectionPrepareSpan(
        StringBuilder sb, BitFieldModel field, string memberAccess, string elemTypeFullName,
        string countExpr, string dstSpanVar, bool tryIntoMode)
    {
        if (!tryIntoMode)
        {
            if (field.IsArray)
            {
                sb.AppendLine($"        var _arr_{field.MemberName} = new {elemTypeFullName}[{countExpr}];");
                sb.AppendLine($"        {memberAccess} = _arr_{field.MemberName};");
                sb.AppendLine($"        var {dstSpanVar} = global::System.MemoryExtensions.AsSpan(_arr_{field.MemberName});");
            }
            else
            {
                sb.AppendLine($"        var _list_{field.MemberName} = new global::System.Collections.Generic.List<{elemTypeFullName}>({countExpr});");
                sb.AppendLine($"        global::System.Runtime.InteropServices.CollectionsMarshal.SetCount(_list_{field.MemberName}, {countExpr});");
                sb.AppendLine($"        {memberAccess} = _list_{field.MemberName};");
                sb.AppendLine($"        var {dstSpanVar} = global::System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_list_{field.MemberName});");
            }
            return;
        }

        if (field.IsArray)
        {
            sb.AppendLine($"        if ({memberAccess} == null || {memberAccess}.Length < {countExpr})");
            EmitFail(sb, true, FailKind.Capacity, "\"\"", "            ", field.MemberName, countExpr, "\"has insufficient array length\"");
            sb.AppendLine($"        var {dstSpanVar} = global::System.MemoryExtensions.AsSpan({memberAccess}, 0, {countExpr});");
        }
        else
        {
            sb.AppendLine($"        if ({memberAccess} == null || {memberAccess}.Capacity < {countExpr})");
            EmitFail(sb, true, FailKind.Capacity, "\"\"", "            ", field.MemberName, countExpr, "\"has insufficient list capacity\"");
            sb.AppendLine($"        global::System.Runtime.InteropServices.CollectionsMarshal.SetCount({memberAccess}, {countExpr});");
            sb.AppendLine($"        var {dstSpanVar} = global::System.Runtime.InteropServices.CollectionsMarshal.AsSpan({memberAccess});");
        }
    }

    private static void EmitPrimitiveBulkCollectionDeserialize(
        StringBuilder sb, BitFieldModel field, string srcSpan, string memberAccess,
        string elemTypeFullName, string nativePrimType, bool matchesNativeWidth,
        int elemBits, int elemBytes, string byteOffsetExpr, string countExpr,
        bool isLsb, bool boundsAlreadyChecked, bool tryIntoMode)
    {
        var name = field.MemberName;
        if (!boundsAlreadyChecked)
        {
            sb.AppendLine($"        if ((ulong)(uint)({byteOffsetExpr}) + (ulong)(uint)({countExpr}) * {elemBytes} > (ulong)(uint){srcSpan}.Length)");
            EmitFail(sb, tryIntoMode, FailKind.NeedMoreData, $"\"Collection '{name}' exceeds available data.\"", "            ");
        }

        string dstSpanVar = $"_dstSpan_{name}";
        EmitPrimitiveCollectionPrepareSpan(sb, field, memberAccess, elemTypeFullName, countExpr, dstSpanVar, tryIntoMode);
        sb.AppendLine($"        if ({countExpr} > 0)");
        sb.AppendLine("        {");
        EmitBulkPrimitiveReadIntoSpan(sb, srcSpan, byteOffsetExpr, dstSpanVar, countExpr, elemBits, elemBytes, elemTypeFullName, nativePrimType, matchesNativeWidth, field.ListElementIsBool, isLsb, "            ");
        sb.AppendLine("        }");
        if (tryIntoMode && field.IsArray)
            sb.AppendLine($"        if ({memberAccess}.Length > {countExpr}) global::System.Array.Clear({memberAccess}, {countExpr}, {memberAccess}.Length - ({countExpr}));");
    }

    private static void EmitBulkPrimitiveReadIntoSpan(
        StringBuilder sb, string srcSpan, string byteOffsetExpr, string dstSpanExpr, string countExpr,
        int elemBits, int elemBytes, string elemFull, string nativePrimType, bool matchesNativeWidth,
        bool isBool, bool isLsb, string indent)
    {
        if (isBool)
        {
            string boolEndian = isLsb ? "LittleEndian" : "BigEndian";
            string boolMethodType = elemBits == 16 ? "UInt16" : elemBits == 32 ? "UInt32" : "UInt64";
            sb.AppendLine($"{indent}var _rDst = {dstSpanExpr};");
            sb.AppendLine($"{indent}int _rOff = {byteOffsetExpr};");
            sb.AppendLine($"{indent}for (int _i = 0; _i < _rDst.Length; _i++)");
            sb.AppendLine($"{indent}{{");
            if (elemBits == 8)
                sb.AppendLine($"{indent}    _rDst[_i] = {srcSpan}[_rOff + _i] != 0;");
            else
                sb.AppendLine($"{indent}    _rDst[_i] = global::System.Buffers.Binary.BinaryPrimitives.Read{boolMethodType}{boolEndian}({srcSpan}.Slice(_rOff + _i * {elemBytes})) != 0;");
            sb.AppendLine($"{indent}}}");
            return;
        }

        if (elemBits == 8 && matchesNativeWidth)
        {
            if (elemFull == "byte" || elemFull == "global::System.Byte")
                sb.AppendLine($"{indent}{srcSpan}.Slice({byteOffsetExpr}, {countExpr}).CopyTo({dstSpanExpr});");
            else
                sb.AppendLine($"{indent}{srcSpan}.Slice({byteOffsetExpr}, {countExpr}).CopyTo(global::System.Runtime.InteropServices.MemoryMarshal.AsBytes({dstSpanExpr}));");
            return;
        }

        if (matchesNativeWidth && (elemBits == 16 || elemBits == 32 || elemBits == 64))
        {
            string srcSlice = $"{srcSpan}.Slice({byteOffsetExpr}, ({countExpr}) * {elemBytes})";
            string cond = isLsb ? "global::System.BitConverter.IsLittleEndian" : "!global::System.BitConverter.IsLittleEndian";
            sb.AppendLine($"{indent}if ({cond})");
            sb.AppendLine($"{indent}{{");
            sb.AppendLine($"{indent}    {srcSlice}.CopyTo(global::System.Runtime.InteropServices.MemoryMarshal.AsBytes({dstSpanExpr}));");
            sb.AppendLine($"{indent}}}");
            sb.AppendLine($"{indent}else");
            sb.AppendLine($"{indent}{{");
            string dstCast = (elemFull == nativePrimType || SerializerEmitter.NormalizePrimitiveTypeName(elemFull) == nativePrimType)
                ? dstSpanExpr
                : $"global::System.Runtime.InteropServices.MemoryMarshal.Cast<{elemFull}, {nativePrimType}>({dstSpanExpr})";
            sb.AppendLine($"{indent}    global::System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(global::System.Runtime.InteropServices.MemoryMarshal.Cast<byte, {nativePrimType}>({srcSlice}), {dstCast});");
            sb.AppendLine($"{indent}}}");
            return;
        }

        // Narrower wire width than CLR element type
        string endian = isLsb ? "LittleEndian" : "BigEndian";
        string methodType = elemBits == 16 ? "UInt16" : elemBits == 32 ? "UInt32" : "UInt64";
        sb.AppendLine($"{indent}var _rDst = {dstSpanExpr};");
        sb.AppendLine($"{indent}int _rOff = {byteOffsetExpr};");
        sb.AppendLine($"{indent}for (int _i = 0; _i < _rDst.Length; _i++)");
        sb.AppendLine($"{indent}{{");
        if (elemBits == 8)
            sb.AppendLine($"{indent}    _rDst[_i] = unchecked(({elemFull}){srcSpan}[_rOff + _i]);");
        else
            sb.AppendLine($"{indent}    _rDst[_i] = unchecked(({elemFull})global::System.Buffers.Binary.BinaryPrimitives.Read{methodType}{endian}({srcSpan}.Slice(_rOff + _i * {elemBytes})));");
        sb.AppendLine($"{indent}}}");
    }

    private static bool EmitListDeserializeByteLengthAligned(
        StringBuilder sb, BitFieldModel field, string helper, string bitOrder, string srcSpan,
        string memberAccess, string bitIndexVar, string bitOffsetExpr, string? byteOffsetExpr,
        int elemBits, string elemTypeFullName, bool hasCtx, string ctxArg,
        string deserializeMethod, string alignedMethod,
        HashSet<string> emittedWireLocals, bool tryIntoMode)
    {
        var name = field.MemberName;
        bool isLsb = bitOrder == "LSB";

        string wireExpr = ReadFieldExpr(emittedWireLocals, field.RelatedMemberName!);
        string budgetExpr = field.ValueConverterTypeFullName != null && field.ValueConverterHasDeserialize
            ? (field.ValueConverterDeserializeHasContext
                ? $"global::System.Convert.ToInt32({field.ValueConverterTypeFullName}.OnDeserializeConvert((object){wireExpr}, context))"
                : $"global::System.Convert.ToInt32({field.ValueConverterTypeFullName}.OnDeserializeConvert((object){wireExpr}))")
            : $"(int){wireExpr}";

        sb.AppendLine($"        int _budgetBytes_{name} = {budgetExpr};");
        sb.AppendLine($"        if (_budgetBytes_{name} < 0)");
        EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Byte-length budget for '{name}' is negative ({{_budgetBytes_{name}}}).\"", "            ");
        sb.AppendLine($"        int _endBit_{name} = {bitOffsetExpr} + _budgetBytes_{name} * 8;");
        sb.AppendLine($"        if ((long)_endBit_{name} > (long){srcSpan}.Length * 8)");
        EmitFail(sb, tryIntoMode, FailKind.NeedMoreData, $"$\"Byte-length budget for '{name}' ({{_budgetBytes_{name}}} bytes) exceeds the remaining data ({{{srcSpan}.Length - (({bitOffsetExpr}) >> 3)}} bytes).\"", "            ");

        // Primitive element byte-length fast path
        if (!field.ListElementIsNested && !field.ListElementIsManualBitSerializable)
        {
            sb.AppendLine($"        if ((_budgetBytes_{name} * 8) % {elemBits} != 0)");
            EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Byte-length budget for '{name}' ({{_budgetBytes_{name}}} bytes) is not a multiple of the {elemBits}-bit element size.\"", "            ");
            sb.AppendLine($"        int _elemCount_{name} = (_budgetBytes_{name} * 8) / {elemBits};");
            if (byteOffsetExpr != null && (elemBits == 8 || elemBits == 16 || elemBits == 32 || elemBits == 64))
            {
                int elemBytes = elemBits >> 3;
                string nativePrimType = field.ListElementIsEnum
                    ? field.ListElementEnumUnderlyingTypeName!
                    : field.ListElementIsFloatingPoint
                        ? SerializerEmitter.GetFloatUnsignedTypeName(elemTypeFullName)
                        : SerializerEmitter.NormalizePrimitiveTypeName(elemTypeFullName);
                bool matchesNativeWidth = !field.ListElementIsBool && SerializerEmitter.GetPrimitiveBitWidth(nativePrimType) == elemBits;
                EmitPrimitiveBulkCollectionDeserialize(sb, field, srcSpan, memberAccess, elemTypeFullName, nativePrimType, matchesNativeWidth, elemBits, elemBytes, byteOffsetExpr, $"_elemCount_{name}", isLsb, boundsAlreadyChecked: true, tryIntoMode);
                sb.AppendLine($"        int {bitIndexVar} = _endBit_{name};");
                return true;
            }
            sb.AppendLine($"        int {bitIndexVar} = {bitOffsetExpr};");
            EmitCollectionPreparationAligned(sb, field, memberAccess, elemTypeFullName, $"_elemCount_{name}", tryIntoMode);
            sb.AppendLine($"        for (int _i = 0; _i < _elemCount_{name}; _i++)");
            sb.AppendLine("        {");
            string elemRead = BuildListElementBitRead(field, helper, srcSpan, bitIndexVar);
            sb.AppendLine(field.IsArray
                ? $"            {memberAccess}[_i] = {elemRead};"
                : $"            {memberAccess}.Add({elemRead});");
            sb.AppendLine($"            {bitIndexVar} += {elemBits};");
            sb.AppendLine("        }");
            EmitCollectionFinalization(sb, field, memberAccess, $"_elemCount_{name}", tryIntoMode);
            return false;
        }

        // Nested / manual-IBitSerializable element loop
        bool manualElem = field.ListElementIsManualBitSerializable;
        bool nestedDynamicElem = field.ListElementHasDynamicLength;
        bool isArray = field.IsArray;
        string collector = isArray ? $"_buf_{name}" : memberAccess;
        sb.AppendLine($"        int {bitIndexVar} = {bitOffsetExpr};");

        if (isArray && !tryIntoMode)
            sb.AppendLine($"        var {collector} = new global::System.Collections.Generic.List<{elemTypeFullName}>();");
        else if (isArray)
        {
            sb.AppendLine($"        if ({memberAccess} == null)");
            EmitFail(sb, true, FailKind.Capacity, "\"\"", "            ", name, "1");
            sb.AppendLine($"        int _arrayIndex_{name} = 0;");
        }
        else
        {
            if (!tryIntoMode)
            {
                sb.AppendLine($"        {memberAccess} = new global::System.Collections.Generic.List<{elemTypeFullName}>();");
            }
            else if (field.ListElementIsTypeParameter)
            {
                sb.AppendLine($"        if ({memberAccess} == null)");
                EmitFail(sb, true, FailKind.Capacity, "\"\"", "            ", name, "1");
                sb.AppendLine($"        int _listIndex_{name} = 0;");
                sb.AppendLine($"        if (typeof({elemTypeFullName}).IsValueType) {memberAccess}.Clear();");
            }
            else if (field.ListElementIsReferenceType)
            {
                sb.AppendLine($"        if ({memberAccess} == null)");
                EmitFail(sb, true, FailKind.Capacity, "\"\"", "            ", name, "1");
                sb.AppendLine($"        var _listSpan_{name} = global::System.Runtime.InteropServices.CollectionsMarshal.AsSpan({memberAccess});");
                sb.AppendLine($"        int _listIndex_{name} = 0;");
            }
            else
            {
                EmitCollectionPreparationAligned(sb, field, memberAccess, elemTypeFullName, "0", true);
            }
        }

        sb.AppendLine($"        while ({bitIndexVar} < _endBit_{name})");
        sb.AppendLine("        {");

        if (field.ListElementIsTypeParameter)
        {
            if (tryIntoMode)
            {
                string indexExpr = isArray ? $"_arrayIndex_{name}" : $"_listIndex_{name}";
                string lengthExpr = isArray ? $"{memberAccess}.Length" : $"{memberAccess}.Count";
                string accessExpr = $"{memberAccess}[{indexExpr}]";
                sb.AppendLine($"            {elemTypeFullName} _elem;");
                sb.AppendLine($"            if (!typeof({elemTypeFullName}).IsValueType)");
                sb.AppendLine("            {");
                sb.AppendLine($"                if ({indexExpr} >= {lengthExpr})");
                EmitFail(sb, true, FailKind.Capacity, "\"\"", "                    ", name, $"{indexExpr} + 1");
                sb.AppendLine($"                _elem = {accessExpr};");
                sb.AppendLine("                if (_elem == null)");
                EmitFail(sb, true, FailKind.Capacity, "\"\"", "                    ", name, $"{indexExpr} + 1");
                sb.AppendLine("            }");
                sb.AppendLine("            else");
                sb.AppendLine("            {");
                sb.AppendLine($"                _elem = new {elemTypeFullName}();");
                sb.AppendLine("            }");
                sb.AppendLine($"            var _st_{name} = global::BitSerializer.BitSerializerDefaults.TryDeserialize{bitOrder}IntoGeneric(ref _elem, {srcSpan}, {bitIndexVar}, {ctxArg}, reuseOnly, out int _consumed_{name});");
                sb.AppendLine($"            if (_st_{name} != global::System.Buffers.OperationStatus.Done) {{ bitsConsumed = 0; return _st_{name}; }}");
            }
            else
            {
                sb.AppendLine($"            {elemTypeFullName} _elem = new {elemTypeFullName}();");
                sb.AppendLine($"            int _consumed_{name} = global::BitSerializer.BitSerializerDefaults.{deserializeMethod}Generic(ref _elem, {srcSpan}, {bitIndexVar}, {ctxArg});");
            }

            sb.AppendLine($"            if (_consumed_{name} <= 0)");
            EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Element at offset {{{bitIndexVar}}} in '{name}' reported 0 consumed bits; byte-length budget loop cannot advance (element type may be zero-sized or its Deserialize returned a non-positive value).\"", "                ");
            sb.AppendLine($"            if ({bitIndexVar} + _consumed_{name} > _endBit_{name})");
            EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Element at offset {{{bitIndexVar}}} in '{name}' overruns the {{_budgetBytes_{name}}}-byte budget.\"", "                ");
            sb.AppendLine($"            {bitIndexVar} += _consumed_{name};");

            if (tryIntoMode)
            {
                string indexExpr = isArray ? $"_arrayIndex_{name}" : $"_listIndex_{name}";
                sb.AppendLine($"            if (!typeof({elemTypeFullName}).IsValueType)");
                sb.AppendLine($"                {indexExpr}++;");
                sb.AppendLine("            else");
                sb.AppendLine("            {");
                if (isArray)
                {
                    sb.AppendLine($"                if (_arrayIndex_{name} >= {memberAccess}.Length)");
                    EmitFail(sb, true, FailKind.Capacity, "\"\"", "                    ", name, $"_arrayIndex_{name} + 1");
                    sb.AppendLine($"                {memberAccess}[_arrayIndex_{name}++] = _elem;");
                }
                else
                {
                    sb.AppendLine($"                if ({memberAccess}.Count >= {memberAccess}.Capacity)");
                    EmitFail(sb, true, FailKind.Capacity, "\"\"", "                    ", name, $"{memberAccess}.Count + 1");
                    sb.AppendLine($"                {memberAccess}.Add(_elem);");
                }
                sb.AppendLine("            }");
            }
            else if (isArray)
                sb.AppendLine($"            {collector}.Add(_elem);");
            else
                sb.AppendLine($"            {memberAccess}.Add(_elem);");
        }
        else if (manualElem)
        {
            if (tryIntoMode && field.ListElementIsReferenceType)
            {
                string indexExpr = isArray ? $"_arrayIndex_{name}" : $"_listIndex_{name}";
                string lengthExpr = isArray ? $"{memberAccess}.Length" : $"_listSpan_{name}.Length";
                string accessExpr = isArray ? $"{memberAccess}[{indexExpr}]" : $"_listSpan_{name}[{indexExpr}]";
                sb.AppendLine($"            if ({indexExpr} >= {lengthExpr})");
                EmitFail(sb, true, FailKind.Capacity, "\"\"", "                ", name, $"{indexExpr} + 1");
                sb.AppendLine($"            global::BitSerializer.IBitSerializable _elem = (global::BitSerializer.IBitSerializable){accessExpr};");
                sb.AppendLine("            if (_elem == null)");
                EmitFail(sb, true, FailKind.Capacity, "\"\"", "                ", name, $"{indexExpr} + 1");
            }
            else
            {
                sb.AppendLine($"            global::BitSerializer.IBitSerializable _elem = new {elemTypeFullName}();");
            }

            if (hasCtx) EmitDeserializeElementContextBefore(sb, "_elem", bitIndexVar, srcSpan);

            if (tryIntoMode && field.ListElementIsReferenceType)
            {
                sb.AppendLine($"            var _st_{name} = _elem.TryDeserialize{bitOrder}Into({srcSpan}, {bitIndexVar}, {ctxArg}, reuseOnly, out int _consumed_{name});");
                sb.AppendLine($"            if (_st_{name} != global::System.Buffers.OperationStatus.Done) {{ bitsConsumed = 0; return _st_{name}; }}");
            }
            else if (tryIntoMode)
            {
                sb.AppendLine($"            var _st_{name} = _elem.TryDeserialize{bitOrder}Into({srcSpan}, {bitIndexVar}, {ctxArg}, false, out int _consumed_{name});");
                sb.AppendLine($"            if (_st_{name} != global::System.Buffers.OperationStatus.Done) {{ bitsConsumed = 0; return _st_{name}; }}");
            }
            else
            {
                sb.AppendLine($"            int _consumed_{name} = _elem.{deserializeMethod}({srcSpan}, {bitIndexVar}, {ctxArg});");
            }

            sb.AppendLine($"            if (_consumed_{name} <= 0)");
            EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Element at offset {{{bitIndexVar}}} in '{name}' reported 0 consumed bits; byte-length budget loop cannot advance (element type may be zero-sized or its Deserialize returned a non-positive value).\"", "                ");
            sb.AppendLine($"            if ({bitIndexVar} + _consumed_{name} > _endBit_{name})");
            EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Element at offset {{{bitIndexVar}}} in '{name}' overruns the {{_budgetBytes_{name}}}-byte budget.\"", "                ");
            sb.AppendLine($"            {bitIndexVar} += _consumed_{name};");
            if (hasCtx) EmitDeserializeElementContextAfter(sb, "_elem", srcSpan);

            if (tryIntoMode && field.ListElementIsReferenceType)
                sb.AppendLine(isArray ? $"            _arrayIndex_{name}++;" : $"            _listIndex_{name}++;");
            else if (isArray && tryIntoMode)
            {
                sb.AppendLine($"            if (_arrayIndex_{name} >= {memberAccess}.Length)");
                EmitFail(sb, true, FailKind.Capacity, "\"\"", "                ", name, $"_arrayIndex_{name} + 1");
                sb.AppendLine($"            {memberAccess}[_arrayIndex_{name}++] = ({elemTypeFullName})_elem;");
            }
            else if (isArray)
                sb.AppendLine($"            {collector}.Add(({elemTypeFullName})_elem);");
            else
                sb.AppendLine($"            {memberAccess}.Add(({elemTypeFullName})_elem);");
        }
        else
        {
            if (tryIntoMode && field.ListElementIsReferenceType)
            {
                string indexExpr = isArray ? $"_arrayIndex_{name}" : $"_listIndex_{name}";
                string lengthExpr = isArray ? $"{memberAccess}.Length" : $"_listSpan_{name}.Length";
                string accessExpr = isArray ? $"{memberAccess}[{indexExpr}]" : $"_listSpan_{name}[{indexExpr}]";
                sb.AppendLine($"            if ({indexExpr} >= {lengthExpr})");
                EmitFail(sb, true, FailKind.Capacity, "\"\"", "                ", name, $"{indexExpr} + 1");
                sb.AppendLine($"            var _elem = {accessExpr};");
                sb.AppendLine("            if (_elem == null)");
                EmitFail(sb, true, FailKind.Capacity, "\"\"", "                ", name, $"{indexExpr} + 1");
            }
            else
            {
                sb.AppendLine($"            var _elem = new {elemTypeFullName}();");
            }

            if (hasCtx) EmitDeserializeElementContextBefore(sb, $"(global::BitSerializer.IBitSerializable)_elem", bitIndexVar, srcSpan);

            if (nestedDynamicElem)
            {
                if (tryIntoMode)
                {
                    sb.AppendLine($"            var _st_{name} = _elem.TryDeserialize{bitOrder}Into({srcSpan}, {bitIndexVar}, {ctxArg}, reuseOnly, out int _consumed_{name});");
                    sb.AppendLine($"            if (_st_{name} != global::System.Buffers.OperationStatus.Done) {{ bitsConsumed = 0; return _st_{name}; }}");
                }
                else
                {
                    sb.AppendLine($"            int _consumed_{name} = _elem.{deserializeMethod}({srcSpan}, {bitIndexVar}, {ctxArg});");
                }
                sb.AppendLine($"            if (_consumed_{name} <= 0)");
                EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Element at offset {{{bitIndexVar}}} in '{name}' reported 0 consumed bits; byte-length budget loop cannot advance.\"", "                ");
                sb.AppendLine($"            if ({bitIndexVar} + _consumed_{name} > _endBit_{name})");
                EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Element at offset {{{bitIndexVar}}} in '{name}' overruns the {{_budgetBytes_{name}}}-byte budget.\"", "                ");
                sb.AppendLine($"            {bitIndexVar} += _consumed_{name};");
            }
            else
            {
                sb.AppendLine($"            if ({bitIndexVar} + {elemBits} > _endBit_{name})");
                EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Element at offset {{{bitIndexVar}}} in '{name}' overruns the {{_budgetBytes_{name}}}-byte budget.\"", "                ");
                if (byteOffsetExpr != null && (elemBits & 7) == 0)
                {
                    if (tryIntoMode)
                    {
                        sb.AppendLine($"            var _st_{name} = _elem.{alignedMethod}({srcSpan}, {bitIndexVar} >> 3, {ctxArg}, reuseOnly, out _);");
                        sb.AppendLine($"            if (_st_{name} != global::System.Buffers.OperationStatus.Done) {{ bitsConsumed = 0; return _st_{name}; }}");
                    }
                    else
                    {
                        sb.AppendLine($"            _elem.{alignedMethod}({srcSpan}, {bitIndexVar} >> 3, {ctxArg});");
                    }
                }
                else
                {
                    if (tryIntoMode)
                    {
                        sb.AppendLine($"            var _st_{name} = _elem.TryDeserialize{bitOrder}Into({srcSpan}, {bitIndexVar}, {ctxArg}, reuseOnly, out _);");
                        sb.AppendLine($"            if (_st_{name} != global::System.Buffers.OperationStatus.Done) {{ bitsConsumed = 0; return _st_{name}; }}");
                    }
                    else
                    {
                        sb.AppendLine($"            _elem.{deserializeMethod}({srcSpan}, {bitIndexVar}, {ctxArg});");
                    }
                }
                sb.AppendLine($"            {bitIndexVar} += {elemBits};");
            }

            if (hasCtx) EmitDeserializeElementContextAfter(sb, $"(global::BitSerializer.IBitSerializable)_elem", srcSpan);

            if (tryIntoMode && field.ListElementIsReferenceType)
                sb.AppendLine(isArray ? $"            _arrayIndex_{name}++;" : $"            _listIndex_{name}++;");
            else if (isArray && tryIntoMode)
            {
                sb.AppendLine($"            if (_arrayIndex_{name} >= {memberAccess}.Length)");
                EmitFail(sb, true, FailKind.Capacity, "\"\"", "                ", name, $"_arrayIndex_{name} + 1");
                sb.AppendLine($"            {memberAccess}[_arrayIndex_{name}++] = _elem;");
            }
            else if (isArray)
                sb.AppendLine($"            {collector}.Add(_elem);");
            else
                sb.AppendLine($"            {memberAccess}.Add(_elem);");
        }

        sb.AppendLine("        }");
        sb.AppendLine($"        if ({bitIndexVar} != _endBit_{name})");
        EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Byte-length budget for '{name}' left {{_endBit_{name} - {bitIndexVar}}} bit(s) of unread data.\"", "            ");

        if (tryIntoMode && (isArray || field.ListElementIsReferenceType || field.ListElementIsTypeParameter))
        {
            string countExpr = isArray ? $"_arrayIndex_{name}" : $"_listIndex_{name}";
            EmitCollectionFinalization(sb, field, memberAccess, countExpr, true);
        }

        if (isArray && !tryIntoMode)
            sb.AppendLine($"        {memberAccess} = {collector}.ToArray();");

        return byteOffsetExpr != null;
    }

    private static void EmitListDeserializeGeneralAligned(
        StringBuilder sb, BitFieldModel field, string helper, string bitOrder, string srcSpan,
        string memberAccess, string bitIndexVar, string bitOffsetExpr,
        HashSet<string> emittedWireLocals, bool tryIntoMode)
    {
        int elemBits = field.ListElementBitLength;
        var deserializeMethod = $"Deserialize{bitOrder}";
        var elemTypeFullName = field.ListElementTypeFullName!;
        bool hasCtx = field.ListElementHasOwnContext;
        string ctxArg = hasCtx ? "_elemCtx" : "context";
        var name = field.MemberName;

        if (field.ConsumeRemaining)
        {
            sb.AppendLine($"        int _crStart_{name} = {bitOffsetExpr};");
            sb.AppendLine($"        int _crRemainBits_{name} = {srcSpan}.Length * 8 - _crStart_{name};");
            sb.AppendLine($"        int _crCount_{name} = _crRemainBits_{name} > 0 ? _crRemainBits_{name} / {elemBits} : 0;");
            EmitCollectionPreparationAligned(sb, field, memberAccess, elemTypeFullName, $"_crCount_{name}", tryIntoMode);
            sb.AppendLine($"        int {bitIndexVar} = _crStart_{name};");
            sb.AppendLine($"        for (int _i = 0; _i < _crCount_{name}; _i++)");
            sb.AppendLine("        {");
            string crRead = BuildListElementBitRead(field, helper, srcSpan, bitIndexVar);
            sb.AppendLine(field.IsArray
                ? $"            {memberAccess}[_i] = {crRead};"
                : $"            {memberAccess}.Add({crRead});");
            sb.AppendLine($"            {bitIndexVar} += {elemBits};");
            sb.AppendLine("        }");
            EmitCollectionFinalization(sb, field, memberAccess, $"_crCount_{name}", tryIntoMode);
            return;
        }

        if (field.PadIfShort && field.FixedCount.HasValue)
        {
            sb.AppendLine($"        int _pfsAvailBits_{name} = {srcSpan}.Length * 8 - ({bitOffsetExpr});");
            sb.AppendLine($"        int _pfsAvailElems_{name} = _pfsAvailBits_{name} > 0 ? _pfsAvailBits_{name} / {elemBits} : 0;");
            sb.AppendLine($"        if (_pfsAvailElems_{name} > {field.FixedCount.Value}) _pfsAvailElems_{name} = {field.FixedCount.Value};");
            EmitCollectionPreparationAligned(sb, field, memberAccess, elemTypeFullName, field.FixedCount.Value.ToString(), tryIntoMode);
            if (!field.IsArray)
                sb.AppendLine($"        for (int _i = 0; _i < {field.FixedCount.Value}; _i++) {memberAccess}.Add(default({elemTypeFullName}));");
            sb.AppendLine($"        for (int _i = 0; _i < _pfsAvailElems_{name}; _i++)");
            sb.AppendLine($"            {memberAccess}[_i] = {BuildListElementBitRead(field, helper, srcSpan, $"{bitOffsetExpr} + _i * {elemBits}")};");
            sb.AppendLine($"        int {bitIndexVar} = {bitOffsetExpr} + {field.FixedCount.Value * elemBits};");
            EmitCollectionFinalization(sb, field, memberAccess, field.FixedCount.Value.ToString(), tryIntoMode);
            return;
        }

        string countExpr;
        if (field.FixedCount.HasValue)
        {
            countExpr = field.FixedCount.Value.ToString();
        }
        else
        {
            countExpr = $"_listCount_{name}";
            sb.AppendLine($"        int {countExpr} = (int)({ReadFieldExpr(emittedWireLocals, field.RelatedMemberName!)});");
            sb.AppendLine($"        if ({countExpr} < 0)");
            EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"\"Negative list count for '{name}'.\"", "            ");
        }
        EmitCollectionPreparationAligned(sb, field, memberAccess, elemTypeFullName, countExpr, tryIntoMode);
        sb.AppendLine($"        int {bitIndexVar} = {bitOffsetExpr};");
        if (!field.ListElementIsNested && !field.ListElementIsManualBitSerializable)
        {
            sb.AppendLine($"        if ((long){bitIndexVar} + (long){countExpr} * {elemBits} > (long){srcSpan}.Length * 8)");
            EmitFail(sb, tryIntoMode, FailKind.NeedMoreData, $"\"Collection '{name}' exceeds available data.\"", "            ");
        }
        sb.AppendLine($"        for (int _i = 0; _i < {countExpr}; _i++)");
        sb.AppendLine("        {");
        if (field.ListElementIsTypeParameter)
        {
            bool fixedStride = field.FixedCount.HasValue && elemBits > 0;
            if (tryIntoMode)
            {
                sb.AppendLine($"            {elemTypeFullName} _elem;");
                sb.AppendLine($"            if (!typeof({elemTypeFullName}).IsValueType)");
                sb.AppendLine("            {");
                sb.AppendLine($"                _elem = {memberAccess}[_i];");
                sb.AppendLine("                if (_elem == null)");
                EmitFail(sb, true, FailKind.Capacity, "\"\"", "                    ", name, "_i + 1");
                sb.AppendLine("            }");
                sb.AppendLine("            else");
                sb.AppendLine("            {");
                sb.AppendLine($"                _elem = new {elemTypeFullName}();");
                sb.AppendLine("            }");
                sb.AppendLine($"            var _st_{name} = global::BitSerializer.BitSerializerDefaults.TryDeserialize{bitOrder}IntoGeneric(ref _elem, {srcSpan}, {bitIndexVar}, {ctxArg}, reuseOnly, out int _eBits_{name});");
                sb.AppendLine($"            if (_st_{name} != global::System.Buffers.OperationStatus.Done) {{ bitsConsumed = 0; return _st_{name}; }}");
                sb.AppendLine(fixedStride ? $"            {bitIndexVar} += {elemBits};" : $"            {bitIndexVar} += _eBits_{name};");
                sb.AppendLine($"            if (typeof({elemTypeFullName}).IsValueType)");
                sb.AppendLine(field.IsArray ? $"                {memberAccess}[_i] = _elem;" : $"                {memberAccess}.Add(_elem);");
            }
            else
            {
                sb.AppendLine($"            {elemTypeFullName} _elem = new {elemTypeFullName}();");
                sb.AppendLine(fixedStride
                    ? $"            global::BitSerializer.BitSerializerDefaults.{deserializeMethod}Generic(ref _elem, {srcSpan}, {bitIndexVar}, {ctxArg}); {bitIndexVar} += {elemBits};"
                    : $"            {bitIndexVar} += global::BitSerializer.BitSerializerDefaults.{deserializeMethod}Generic(ref _elem, {srcSpan}, {bitIndexVar}, {ctxArg});");
                sb.AppendLine(field.IsArray ? $"            {memberAccess}[_i] = _elem;" : $"            {memberAccess}.Add(_elem);");
            }
        }
        else if (field.ListElementIsManualBitSerializable)
        {
            EmitManualElementCreationAligned(sb, field, memberAccess, elemTypeFullName, tryIntoMode);
            if (hasCtx) EmitDeserializeElementContextBefore(sb, "_elem", bitIndexVar, srcSpan);
            bool fixedStride = field.FixedCount.HasValue && elemBits > 0;
            if (tryIntoMode && field.ListElementIsReferenceType)
            {
                sb.AppendLine($"            var _st_{name} = _elem.TryDeserialize{bitOrder}Into({srcSpan}, {bitIndexVar}, {ctxArg}, reuseOnly, out int _eBits_{name});");
                sb.AppendLine($"            if (_st_{name} != global::System.Buffers.OperationStatus.Done) {{ bitsConsumed = 0; return _st_{name}; }}");
                sb.AppendLine(fixedStride ? $"            {bitIndexVar} += {elemBits};" : $"            {bitIndexVar} += _eBits_{name};");
            }
            else if (tryIntoMode)
            {
                sb.AppendLine($"            var _st_{name} = _elem.TryDeserialize{bitOrder}Into({srcSpan}, {bitIndexVar}, {ctxArg}, false, out int _eBits_{name});");
                sb.AppendLine($"            if (_st_{name} != global::System.Buffers.OperationStatus.Done) {{ bitsConsumed = 0; return _st_{name}; }}");
                sb.AppendLine(fixedStride ? $"            {bitIndexVar} += {elemBits};" : $"            {bitIndexVar} += _eBits_{name};");
            }
            else
            {
                sb.AppendLine(fixedStride
                    ? $"            _elem.{deserializeMethod}({srcSpan}, {bitIndexVar}, {ctxArg}); {bitIndexVar} += {elemBits};"
                    : $"            {bitIndexVar} += _elem.{deserializeMethod}({srcSpan}, {bitIndexVar}, {ctxArg});");
            }
            if (hasCtx) EmitDeserializeElementContextAfter(sb, "_elem", srcSpan);
            if (!(tryIntoMode && field.ListElementIsReferenceType))
                sb.AppendLine(field.IsArray ? $"            {memberAccess}[_i] = ({elemTypeFullName})_elem;" : $"            {memberAccess}.Add(({elemTypeFullName})_elem);");
        }
        else if (field.ListElementIsNested)
        {
            EmitNestedElementCreationAligned(sb, field, memberAccess, elemTypeFullName, tryIntoMode, null);
            if (hasCtx) EmitDeserializeElementContextBefore(sb, "(global::BitSerializer.IBitSerializable)_elem", bitIndexVar, srcSpan);
            if (tryIntoMode)
            {
                sb.AppendLine($"            var _st_{name} = _elem.TryDeserialize{bitOrder}Into({srcSpan}, {bitIndexVar}, {ctxArg}, reuseOnly, out int _eBits_{name});");
                sb.AppendLine($"            if (_st_{name} != global::System.Buffers.OperationStatus.Done) {{ bitsConsumed = 0; return _st_{name}; }}");
                sb.AppendLine(field.ListElementHasDynamicLength ? $"            {bitIndexVar} += _eBits_{name};" : $"            {bitIndexVar} += {elemBits};");
            }
            else
            {
                sb.AppendLine(field.ListElementHasDynamicLength
                    ? $"            {bitIndexVar} += _elem.{deserializeMethod}({srcSpan}, {bitIndexVar}, {ctxArg});"
                    : $"            _elem.{deserializeMethod}({srcSpan}, {bitIndexVar}, {ctxArg}); {bitIndexVar} += {elemBits};");
            }
            if (hasCtx) EmitDeserializeElementContextAfter(sb, "(global::BitSerializer.IBitSerializable)_elem", srcSpan);
            if (!(tryIntoMode && field.ListElementIsReferenceType))
                sb.AppendLine(field.IsArray ? $"            {memberAccess}[_i] = _elem;" : $"            {memberAccess}.Add(_elem);");
        }
        else
        {
            string elemRead = BuildListElementBitRead(field, helper, srcSpan, bitIndexVar);
            sb.AppendLine(field.IsArray
                ? $"            {memberAccess}[_i] = {elemRead};"
                : $"            {memberAccess}.Add({elemRead});");
            sb.AppendLine($"            {bitIndexVar} += {elemBits};");
        }
        sb.AppendLine("        }");
        EmitCollectionFinalization(sb, field, memberAccess, countExpr, tryIntoMode);
    }

    private static void EmitCollectionPreparationAligned(StringBuilder sb, BitFieldModel field, string memberAccess, string elementType, string countExpr, bool tryIntoMode)
    {
        if (!tryIntoMode)
        {
            if (field.IsArray)
                sb.AppendLine($"        {memberAccess} = new {elementType}[{countExpr}];");
            else
                sb.AppendLine($"        {memberAccess} = new global::System.Collections.Generic.List<{elementType}>({countExpr});");
            return;
        }

        if (field.IsArray)
        {
            sb.AppendLine($"        if ({memberAccess} == null || {memberAccess}.Length < {countExpr})");
            EmitFail(sb, true, FailKind.Capacity, "\"\"", "            ", field.MemberName, countExpr, "\"has insufficient array length\"");
        }
        else if (field.ListElementIsTypeParameter)
        {
            sb.AppendLine($"        if (!typeof({elementType}).IsValueType)");
            sb.AppendLine("        {");
            sb.AppendLine($"            if ({memberAccess} == null || {memberAccess}.Count < {countExpr})");
            EmitFail(sb, true, FailKind.Capacity, "\"\"", "                ", field.MemberName, countExpr);
            sb.AppendLine("        }");
            sb.AppendLine("        else");
            sb.AppendLine("        {");
            sb.AppendLine($"            if ({memberAccess} == null || {memberAccess}.Capacity < {countExpr})");
            EmitFail(sb, true, FailKind.Capacity, "\"\"", "                ", field.MemberName, countExpr);
            sb.AppendLine($"            {memberAccess}.Clear();");
            sb.AppendLine("        }");
        }
        else
        {
            string capacityProperty = field.ListElementIsNested && field.ListElementIsReferenceType ? "Count" : "Capacity";
            sb.AppendLine($"        if ({memberAccess} == null || {memberAccess}.{capacityProperty} < {countExpr})");
            EmitFail(sb, true, FailKind.Capacity, "\"\"", "            ", field.MemberName, countExpr);
            if (!(field.ListElementIsNested && field.ListElementIsReferenceType))
                sb.AppendLine($"        {memberAccess}.Clear();");
        }
    }

    private static void EmitNestedElementCreationAligned(StringBuilder sb, BitFieldModel field, string memberAccess, string elementType, bool tryIntoMode, string? spanVar)
    {
        if (tryIntoMode && field.ListElementIsReferenceType)
        {
            string access = spanVar != null ? $"{spanVar}[_i]" : $"{memberAccess}[_i]";
            sb.AppendLine($"            var _elem = {access};");
            sb.AppendLine("            if (_elem == null)");
            EmitFail(sb, true, FailKind.Capacity, "\"\"", "                ", field.MemberName, "_i + 1");
        }
        else
        {
            sb.AppendLine($"            var _elem = new {elementType}();");
        }
    }

    private static void EmitManualElementCreationAligned(StringBuilder sb, BitFieldModel field, string memberAccess, string elementType, bool tryIntoMode)
    {
        if (tryIntoMode && field.ListElementIsReferenceType)
        {
            sb.AppendLine($"            global::BitSerializer.IBitSerializable _elem = (global::BitSerializer.IBitSerializable){memberAccess}[_i];");
            sb.AppendLine("            if (_elem == null)");
            EmitFail(sb, true, FailKind.Capacity, "\"\"", "                ", field.MemberName, "_i + 1");
        }
        else
        {
            sb.AppendLine($"            global::BitSerializer.IBitSerializable _elem = new {elementType}();");
        }
    }

    private static void EmitTypeParameterDeserializeAligned(
        StringBuilder sb, BitFieldModel field, string srcSpan, string memberAccess,
        string bitOrder, string bitOffsetExpr, out string fieldEndVar,
        HashSet<string> emittedWireLocals, bool tryIntoMode)
    {
        var name = field.MemberName;
        fieldEndVar = $"_bitIndex_{name}";
        var deserializeMethod = $"Deserialize{bitOrder}";
        var localVar = $"_tp_{name}";

        if (field.RelationKind == 1 && field.RelatedMemberName != null)
        {
            EmitNestedByteLengthSetupAligned(sb, field, srcSpan, bitOffsetExpr, emittedWireLocals, tryIntoMode);
            sb.AppendLine($"        int _ncons_{name} = 0;");
            sb.AppendLine($"        if (_nbudgetBytes_{name} == 0) {{ {memberAccess} = default!; }}");
            sb.AppendLine("        else");
            sb.AppendLine("        {");
            if (tryIntoMode)
            {
                sb.AppendLine($"            if (!typeof({field.MemberTypeName}).IsValueType && {memberAccess} == null)");
                EmitFail(sb, true, FailKind.Capacity, "\"\"", "                ", name, "1");
                sb.AppendLine($"            {field.MemberTypeName} {localVar} = {memberAccess}!;");
                sb.AppendLine($"            var _st_{name} = global::BitSerializer.BitSerializerDefaults.TryDeserialize{bitOrder}IntoGeneric(ref {localVar}, {srcSpan}, {bitOffsetExpr}, context, reuseOnly, out _ncons_{name});");
                sb.AppendLine($"            if (_st_{name} != global::System.Buffers.OperationStatus.Done) {{ bitsConsumed = 0; return _st_{name}; }}");
            }
            else
            {
                sb.AppendLine($"            {field.MemberTypeName} {localVar} = new {field.MemberTypeName}();");
                sb.AppendLine($"            _ncons_{name} = global::BitSerializer.BitSerializerDefaults.{deserializeMethod}Generic(ref {localVar}, {srcSpan}, {bitOffsetExpr}, context);");
            }
            sb.AppendLine($"            {memberAccess} = {localVar};");
            sb.AppendLine("        }");
            EmitNestedByteLengthVerifyAligned(sb, field, fieldEndVar, bitOffsetExpr, tryIntoMode);
        }
        else
        {
            if (tryIntoMode)
            {
                sb.AppendLine($"        if (!typeof({field.MemberTypeName}).IsValueType && {memberAccess} == null)");
                EmitFail(sb, true, FailKind.Capacity, "\"\"", "            ", name, "1");
                sb.AppendLine($"        {field.MemberTypeName} {localVar} = {memberAccess}!;");
                sb.AppendLine($"        var _st_{name} = global::BitSerializer.BitSerializerDefaults.TryDeserialize{bitOrder}IntoGeneric(ref {localVar}, {srcSpan}, {bitOffsetExpr}, context, reuseOnly, out int _tpBits_{name});");
                sb.AppendLine($"        if (_st_{name} != global::System.Buffers.OperationStatus.Done) {{ bitsConsumed = 0; return _st_{name}; }}");
                sb.AppendLine($"        {memberAccess} = {localVar};");
                sb.AppendLine($"        int {fieldEndVar} = {bitOffsetExpr} + _tpBits_{name};");
            }
            else
            {
                sb.AppendLine($"        {field.MemberTypeName} {localVar} = new {field.MemberTypeName}();");
                sb.AppendLine($"        int {fieldEndVar} = {bitOffsetExpr} + global::BitSerializer.BitSerializerDefaults.{deserializeMethod}Generic(ref {localVar}, {srcSpan}, {bitOffsetExpr}, context);");
                sb.AppendLine($"        {memberAccess} = {localVar};");
            }
        }
    }

    private static void EmitNestedDeserializeAligned(
        StringBuilder sb, BitFieldModel field, string srcSpan, string memberAccess,
        string bitOrder, string bitOffsetExpr, string? byteOffsetExpr,
        bool usesRuntimeBitLength, out string? fieldEndVar,
        HashSet<string> emittedWireLocals, bool tryIntoMode)
    {
        var name = field.MemberName;
        var deserializeMethod = $"Deserialize{bitOrder}";
        var alignedMethod = tryIntoMode ? $"TryDeserialize{bitOrder}IntoAligned" : $"Deserialize{bitOrder}Aligned";
        fieldEndVar = null;

        if (field.IsManualBitSerializable)
        {
            var localVar = $"_nested_{name}";
            if (tryIntoMode)
            {
                if (field.NestedIsReferenceType && !(field.RelationKind == 1 && field.RelatedMemberName != null))
                {
                    sb.AppendLine($"        if ({memberAccess} == null)");
                    EmitFail(sb, true, FailKind.Capacity, "\"\"", "            ", name, "1");
                }
                sb.AppendLine($"        global::BitSerializer.IBitSerializable? {localVar} = (global::BitSerializer.IBitSerializable?){memberAccess};");
            }
            else
            {
                sb.AppendLine($"        global::BitSerializer.IBitSerializable {localVar} = new {field.MemberTypeFullName}();");
            }

            string ctxArg = "context";
            bool manualByteLengthWithContext = field.NestedHasOwnContext && field.RelationKind == 1 && field.RelatedMemberName != null;
            if (field.NestedHasOwnContext && !manualByteLengthWithContext)
            {
                string sliceOff = byteOffsetExpr ?? $"(({bitOffsetExpr}) >> 3)";
                sb.AppendLine($"        int _nestedByteOff_{name} = {sliceOff};");
                sb.AppendLine($"        var _nestedCtx_{name} = {localVar}!.DeserializeContext();");
                sb.AppendLine($"        {localVar}.BeforeDeserialize(_nestedCtx_{name}, {srcSpan}.Slice(_nestedByteOff_{name}));");
                ctxArg = $"_nestedCtx_{name}";
            }

            if (field.RelationKind == 1 && field.RelatedMemberName != null)
            {
                fieldEndVar = $"_bitIndex_{name}";
                EmitNestedByteLengthSetupAligned(sb, field, srcSpan, bitOffsetExpr, emittedWireLocals, tryIntoMode);
                sb.AppendLine($"        int _ncons_{name} = 0;");
                sb.AppendLine($"        if (_nbudgetBytes_{name} > 0)");
                sb.AppendLine("        {");
                if (tryIntoMode && field.NestedIsReferenceType)
                {
                    sb.AppendLine($"            if ({localVar} == null)");
                    EmitFail(sb, true, FailKind.Capacity, "\"\"", "                ", name, "1");
                }
                if (manualByteLengthWithContext)
                {
                    ctxArg = $"_nestedCtx_{name}";
                    string sliceOff = byteOffsetExpr ?? $"(({bitOffsetExpr}) >> 3)";
                    sb.AppendLine($"            int _nestedByteOff_{name} = {sliceOff};");
                    sb.AppendLine($"            var {ctxArg} = {localVar}!.DeserializeContext();");
                    sb.AppendLine($"            {localVar}.BeforeDeserialize({ctxArg}, {srcSpan}.Slice(_nestedByteOff_{name}));");
                }
                if (tryIntoMode)
                {
                    sb.AppendLine($"            var _st_{name} = {localVar}!.TryDeserialize{bitOrder}Into({srcSpan}, {bitOffsetExpr}, {ctxArg}, reuseOnly, out _ncons_{name});");
                    sb.AppendLine($"            if (_st_{name} != global::System.Buffers.OperationStatus.Done) {{ bitsConsumed = 0; return _st_{name}; }}");
                }
                else
                {
                    sb.AppendLine($"            _ncons_{name} = {localVar}!.{deserializeMethod}({srcSpan}, {bitOffsetExpr}, {ctxArg});");
                }
                if (manualByteLengthWithContext)
                    sb.AppendLine($"            {localVar}.AfterDeserialize({ctxArg}, {srcSpan}.Slice(_nestedByteOff_{name}));");
                sb.AppendLine("        }");
                EmitNestedByteLengthVerifyAligned(sb, field, fieldEndVar, bitOffsetExpr, tryIntoMode);
                if (field.NestedIsReferenceType)
                    sb.AppendLine($"        if (_nbudgetBytes_{name} == 0) {memberAccess} = null; else {memberAccess} = ({field.MemberTypeFullName}){localVar}!;");
                else
                    sb.AppendLine($"        {memberAccess} = ({field.MemberTypeFullName}){localVar}!;");
                return;
            }
            else if (usesRuntimeBitLength)
            {
                fieldEndVar = $"_bitIndex_{name}";
                if (tryIntoMode)
                {
                    sb.AppendLine($"        var _st_{name} = {localVar}!.TryDeserialize{bitOrder}Into({srcSpan}, {bitOffsetExpr}, {ctxArg}, reuseOnly, out int _mBits_{name});");
                    sb.AppendLine($"        if (_st_{name} != global::System.Buffers.OperationStatus.Done) {{ bitsConsumed = 0; return _st_{name}; }}");
                    sb.AppendLine($"        int {fieldEndVar} = {bitOffsetExpr} + _mBits_{name};");
                }
                else
                {
                    sb.AppendLine($"        int {fieldEndVar} = {bitOffsetExpr} + {localVar}!.{deserializeMethod}({srcSpan}, {bitOffsetExpr}, {ctxArg});");
                }
            }
            else
            {
                if (tryIntoMode)
                {
                    sb.AppendLine($"        var _st_{name} = {localVar}!.TryDeserialize{bitOrder}Into({srcSpan}, {bitOffsetExpr}, {ctxArg}, reuseOnly, out _);");
                    sb.AppendLine($"        if (_st_{name} != global::System.Buffers.OperationStatus.Done) {{ bitsConsumed = 0; return _st_{name}; }}");
                }
                else
                {
                    sb.AppendLine($"        {localVar}!.{deserializeMethod}({srcSpan}, {bitOffsetExpr}, {ctxArg});");
                }
            }

            if (field.NestedHasOwnContext && !manualByteLengthWithContext)
                sb.AppendLine($"        {localVar}!.AfterDeserialize(_nestedCtx_{name}, {srcSpan}.Slice(_nestedByteOff_{name}));");
            sb.AppendLine($"        {memberAccess} = ({field.MemberTypeFullName}){localVar}!;");
            return;
        }

        // Generated [BitSerialize] nested type!
        string targetExpr = memberAccess;
        if (!field.NestedIsReferenceType)
        {
            targetExpr = $"_nval_{name}";
            sb.AppendLine($"        var {targetExpr} = {(tryIntoMode ? memberAccess : $"new {field.MemberTypeFullName}()")};");
        }
        else if (tryIntoMode && !(field.RelationKind == 1 && field.RelatedMemberName != null))
        {
            sb.AppendLine($"        if ({memberAccess} == null)");
            sb.AppendLine("        {");
            sb.AppendLine("            if (reuseOnly) { bitsConsumed = 0; return global::System.Buffers.OperationStatus.DestinationTooSmall; }");
            sb.AppendLine($"            {memberAccess} = new {field.MemberTypeFullName}();");
            sb.AppendLine("        }");
        }
        else if (!tryIntoMode)
        {
            sb.AppendLine($"        {memberAccess} = new {field.MemberTypeFullName}();");
        }

        string nCtxArg = "context";
        string ibsExpr = $"(global::BitSerializer.IBitSerializable){targetExpr}";
        bool nestedByteLengthWithContext = field.NestedHasOwnContext && field.RelationKind == 1 && field.RelatedMemberName != null;
        if (nestedByteLengthWithContext)
            nCtxArg = $"_nestedCtx_{name}";
        if (field.NestedHasOwnContext && !nestedByteLengthWithContext)
        {
            string sliceOff = byteOffsetExpr ?? $"(({bitOffsetExpr}) >> 3)";
            sb.AppendLine($"        int _nestedByteOff_{name} = {sliceOff};");
            sb.AppendLine($"        var _nestedCtx_{name} = ({ibsExpr}).DeserializeContext();");
            sb.AppendLine($"        ({ibsExpr}).BeforeDeserialize(_nestedCtx_{name}, {srcSpan}.Slice(_nestedByteOff_{name}));");
            nCtxArg = $"_nestedCtx_{name}";
        }

        if (field.RelationKind == 1 && field.RelatedMemberName != null)
        {
            fieldEndVar = $"_bitIndex_{name}";
            EmitNestedByteLengthSetupAligned(sb, field, srcSpan, bitOffsetExpr, emittedWireLocals, tryIntoMode);
            sb.AppendLine($"        int _ncons_{name} = 0;");
            if (field.NestedIsReferenceType)
            {
                sb.AppendLine($"        if (_nbudgetBytes_{name} == 0) {{ {memberAccess} = null; }}");
                sb.AppendLine("        else");
                sb.AppendLine("        {");
                if (tryIntoMode)
                {
                    sb.AppendLine($"            if ({memberAccess} == null)");
                    EmitFail(sb, true, FailKind.Capacity, "\"\"", "                ", name, "1");
                }
                if (nestedByteLengthWithContext)
                {
                    string sliceOff = byteOffsetExpr ?? $"(({bitOffsetExpr}) >> 3)";
                    sb.AppendLine($"            int _nestedByteOff_{name} = {sliceOff};");
                    sb.AppendLine($"            var _nestedCtx_{name} = ({ibsExpr}).DeserializeContext();");
                    sb.AppendLine($"            ({ibsExpr}).BeforeDeserialize(_nestedCtx_{name}, {srcSpan}.Slice(_nestedByteOff_{name}));");
                }
                EmitNestedGeneratedCall(sb, targetExpr, alignedMethod, deserializeMethod, bitOrder, srcSpan, bitOffsetExpr, byteOffsetExpr, nCtxArg, $"_ncons_{name}", tryIntoMode, "            ");
                if (nestedByteLengthWithContext)
                    sb.AppendLine($"            ({ibsExpr}).AfterDeserialize(_nestedCtx_{name}, {srcSpan}.Slice(_nestedByteOff_{name}));");
                sb.AppendLine("        }");
            }
            else
            {
                if (nestedByteLengthWithContext)
                {
                    string sliceOff = byteOffsetExpr ?? $"(({bitOffsetExpr}) >> 3)";
                    sb.AppendLine($"        int _nestedByteOff_{name} = {sliceOff};");
                    sb.AppendLine($"        var _nestedCtx_{name} = ({ibsExpr}).DeserializeContext();");
                    sb.AppendLine($"        ({ibsExpr}).BeforeDeserialize(_nestedCtx_{name}, {srcSpan}.Slice(_nestedByteOff_{name}));");
                }
                EmitNestedGeneratedCall(sb, targetExpr, alignedMethod, deserializeMethod, bitOrder, srcSpan, bitOffsetExpr, byteOffsetExpr, nCtxArg, $"_ncons_{name}", tryIntoMode, "        ");
                if (nestedByteLengthWithContext)
                    sb.AppendLine($"        ({ibsExpr}).AfterDeserialize(_nestedCtx_{name}, {srcSpan}.Slice(_nestedByteOff_{name}));");
            }
            EmitNestedByteLengthVerifyAligned(sb, field, fieldEndVar, bitOffsetExpr, tryIntoMode);
        }
        else if (usesRuntimeBitLength)
        {
            fieldEndVar = $"_bitIndex_{name}";
            if (tryIntoMode)
                sb.AppendLine($"        int _nBits_{name};");
            EmitNestedGeneratedCall(sb, targetExpr, alignedMethod, deserializeMethod, bitOrder, srcSpan, bitOffsetExpr, byteOffsetExpr, nCtxArg, tryIntoMode ? $"_nBits_{name}" : $"int _nBits_{name}", tryIntoMode, "        ");
            sb.AppendLine($"        int {fieldEndVar} = {bitOffsetExpr} + _nBits_{name};");
        }
        else
        {
            EmitNestedGeneratedCall(sb, targetExpr, alignedMethod, deserializeMethod, bitOrder, srcSpan, bitOffsetExpr, byteOffsetExpr, nCtxArg, null, tryIntoMode, "        ");
        }

        if (field.NestedHasOwnContext && !nestedByteLengthWithContext)
            sb.AppendLine($"        ({ibsExpr}).AfterDeserialize(_nestedCtx_{name}, {srcSpan}.Slice(_nestedByteOff_{name}));");

        if (!field.NestedIsReferenceType)
            sb.AppendLine($"        {memberAccess} = {targetExpr};");
    }

    private static void EmitNestedGeneratedCall(
        StringBuilder sb, string memberAccess, string alignedMethod, string deserializeMethod, string bitOrder,
        string srcSpan, string bitOffsetExpr, string? byteOffsetExpr, string ctxArg,
        string? assignBitsTo, bool tryIntoMode, string indent, bool declareVar = false)
    {
        if (tryIntoMode)
        {
            string outArg = assignBitsTo != null ? $"out {assignBitsTo}" : "out _";
            string call = byteOffsetExpr != null
                ? $"{memberAccess}.{alignedMethod}({srcSpan}, {byteOffsetExpr}, {ctxArg}, reuseOnly, {outArg})"
                : $"{memberAccess}.TryDeserialize{bitOrder}Into({srcSpan}, {bitOffsetExpr}, {ctxArg}, reuseOnly, {outArg})";
            sb.AppendLine($"{indent}{{ var _nst = {call}; if (_nst != global::System.Buffers.OperationStatus.Done) {{ bitsConsumed = 0; return _nst; }} }}");
        }
        else
        {
            string call = byteOffsetExpr != null
                ? $"{memberAccess}.{alignedMethod}({srcSpan}, {byteOffsetExpr}, {ctxArg})"
                : $"{memberAccess}.{deserializeMethod}({srcSpan}, {bitOffsetExpr}, {ctxArg})";
            if (assignBitsTo != null)
                sb.AppendLine($"{indent}{assignBitsTo} = {call};");
            else
                sb.AppendLine($"{indent}{call};");
        }
    }

    private static void EmitNestedByteLengthSetupAligned(StringBuilder sb, BitFieldModel field, string srcSpan, string bitOffsetExpr, HashSet<string> emittedWireLocals, bool tryIntoMode)
    {
        var name = field.MemberName;
        sb.AppendLine($"        long _nwireRaw_{name} = global::System.Convert.ToInt64({ReadFieldExpr(emittedWireLocals, field.RelatedMemberName!)});");
        string bytesExpr = field.ValueConverterTypeFullName != null && field.ValueConverterHasDeserialize
            ? (field.ValueConverterDeserializeHasContext
                ? $"global::System.Convert.ToInt64({field.ValueConverterTypeFullName}.OnDeserializeConvert((object)_nwireRaw_{name}, context))"
                : $"global::System.Convert.ToInt64({field.ValueConverterTypeFullName}.OnDeserializeConvert((object)_nwireRaw_{name}))")
            : $"_nwireRaw_{name}";
        sb.AppendLine($"        long _nbudgetBytes_{name} = {bytesExpr};");
        sb.AppendLine($"        long _nbudgetRemBits_{name} = (long){srcSpan}.Length * 8 - ({bitOffsetExpr});");
        sb.AppendLine($"        if (_nbudgetBytes_{name} < 0)");
        EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Nested '{name}' has a negative byte budget ({{_nbudgetBytes_{name}}}) from field '{field.RelatedMemberName}'.\"", "            ");
        sb.AppendLine($"        if (_nbudgetBytes_{name} > _nbudgetRemBits_{name} / 8)");
        EmitFail(sb, tryIntoMode, FailKind.NeedMoreData, $"$\"Nested '{name}' declares {{_nbudgetBytes_{name}}} bytes (from field '{field.RelatedMemberName}'), but only {{_nbudgetRemBits_{name} / 8}} bytes remain in the buffer.\"", "            ");
    }

    private static void EmitNestedByteLengthVerifyAligned(StringBuilder sb, BitFieldModel field, string bitIndexVar, string bitOffsetExpr, bool tryIntoMode)
    {
        var name = field.MemberName;
        sb.AppendLine($"        if ((long)_ncons_{name} != _nbudgetBytes_{name} * 8)");
        EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Nested '{name}' consumed {{_ncons_{name}}} bits but the length field '{field.RelatedMemberName}' declared {{_nbudgetBytes_{name} * 8}} bits. The nested type's serialized layout must match the declared byte budget exactly.\"", "            ");
        sb.AppendLine($"        int {bitIndexVar} = {bitOffsetExpr} + _ncons_{name};");
    }

    private static void EmitPolymorphicDeserializeAligned(
        StringBuilder sb, BitFieldModel field, string srcSpan, string memberAccess,
        string bitOrder, string bitOffsetExpr, string? byteOffsetExpr, string? bitIndexVar,
        HashSet<string> emittedWireLocals, bool tryIntoMode)
    {
        var deserializeMethod = $"Deserialize{bitOrder}";
        var alignedMethod = tryIntoMode ? $"TryDeserialize{bitOrder}IntoAligned" : $"Deserialize{bitOrder}Aligned";

        if (bitIndexVar != null)
            sb.AppendLine($"        int {bitIndexVar} = {bitOffsetExpr};");

        string discriminatorExpr = ReadFieldExpr(emittedWireLocals, field.RelatedMemberName!);
        sb.AppendLine($"        switch ((int)({discriminatorExpr}))");
        sb.AppendLine("        {");
        foreach (var mapping in field.PolyMappings!)
        {
            sb.AppendLine($"            case {mapping.TypeId}:");
            sb.AppendLine("            {");
            if (tryIntoMode)
            {
                sb.AppendLine($"                if ({memberAccess} is not {mapping.ConcreteTypeFullName} _poly)");
                sb.AppendLine("                {");
                sb.AppendLine("                    if (reuseOnly) { bitsConsumed = 0; return global::System.Buffers.OperationStatus.DestinationTooSmall; }");
                sb.AppendLine($"                    _poly = new {mapping.ConcreteTypeFullName}();");
                sb.AppendLine("                }");
                string outArg = bitIndexVar != null ? "out int _polyConsumed" : "out _";
                string call = byteOffsetExpr != null
                    ? $"_poly.{alignedMethod}({srcSpan}, {byteOffsetExpr}, context, reuseOnly, {outArg})"
                    : $"_poly.TryDeserialize{bitOrder}Into({srcSpan}, {bitOffsetExpr}, context, reuseOnly, {outArg})";
                sb.AppendLine($"                var _pst = {call};");
                sb.AppendLine("                if (_pst != global::System.Buffers.OperationStatus.Done) { bitsConsumed = 0; return _pst; }");
                if (bitIndexVar != null)
                    sb.AppendLine($"                {bitIndexVar} += _polyConsumed;");
            }
            else
            {
                sb.AppendLine($"                var _poly = new {mapping.ConcreteTypeFullName}();");
                string call = byteOffsetExpr != null
                    ? $"_poly.{alignedMethod}({srcSpan}, {byteOffsetExpr}, context)"
                    : $"_poly.{deserializeMethod}({srcSpan}, {bitOffsetExpr}, context)";
                if (bitIndexVar != null)
                    sb.AppendLine($"                {bitIndexVar} += {call};");
                else
                    sb.AppendLine($"                {call};");
            }
            sb.AppendLine($"                {memberAccess} = _poly;");
            sb.AppendLine("                break;");
            sb.AppendLine("            }");
        }
        sb.AppendLine("            default:");
        EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"No polymorphic type mapping found for discriminator value '{{(int)({discriminatorExpr})}}'\"", "                ");
        if (!tryIntoMode)
            sb.AppendLine("                break;");
        sb.AppendLine("        }");

        if (field.SecondaryRelatedMemberName != null && field.SecondaryRelationKind == 1 && bitIndexVar != null)
        {
            var name = field.MemberName;
            string carrierExpr = ReadFieldExpr(emittedWireLocals, field.SecondaryRelatedMemberName);
            string byteLenExpr = field.SecondaryRelatedFieldTypeName != null
                ? $"(long)({UnsignedTwinOf(field.SecondaryRelatedFieldTypeName)})({carrierExpr})"
                : $"(long)({carrierExpr})";
            sb.AppendLine($"        long _polyWire_{name} = {byteLenExpr};");
            string bytesExpr = field.SecondaryValueConverterTypeFullName != null && field.SecondaryValueConverterHasDeserialize
                ? (field.SecondaryValueConverterDeserializeHasContext
                    ? $"global::System.Convert.ToInt64({field.SecondaryValueConverterTypeFullName}.OnDeserializeConvert((object)_polyWire_{name}, context))"
                    : $"global::System.Convert.ToInt64({field.SecondaryValueConverterTypeFullName}.OnDeserializeConvert((object)_polyWire_{name}))")
                : $"_polyWire_{name}";
            sb.AppendLine($"        long _polyDeclaredBits_{name} = ({bytesExpr}) * 8;");
            sb.AppendLine($"        if (({bitIndexVar} - ({bitOffsetExpr})) != _polyDeclaredBits_{name})");
            EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Polymorphic '{name}' deserialized {{({bitIndexVar} - ({bitOffsetExpr}))}} bits but the byte-length field '{field.SecondaryRelatedMemberName}' declared {{_polyDeclaredBits_{name}}} bits. The wire payload size does not match the declared byte budget.\"", "            ");
        }
    }

    private static void EmitFixedStringDeserializeAligned(
        StringBuilder sb, BitFieldModel field, string srcSpan, string memberAccess,
        string bitOffsetExpr, string? byteOffsetExpr, bool boundsAlreadyChecked, bool tryIntoMode)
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
            EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Fixed string '{name}' requires a byte-aligned absolute bit offset on Deserialize, but got {{({bitOffsetExpr}) & 7}} extra bits past the byte boundary.\"", "                ");
            sb.AppendLine($"            int _strByteOffset_{name} = ({bitOffsetExpr}) >> 3;");
            offExpr = $"_strByteOffset_{name}";
        }
        if (!boundsAlreadyChecked)
        {
            sb.AppendLine($"            if ((ulong)(uint)({offExpr}) + {byteLen} > (ulong)(uint){srcSpan}.Length)");
            EmitFail(sb, tryIntoMode, FailKind.NeedMoreData, $"\"Fixed string '{name}' is shorter than its {byteLen}-byte field.\"", "                ");
        }
        sb.AppendLine($"            var _strBytes_{name} = global::System.MemoryExtensions.TrimEnd({srcSpan}.Slice({offExpr}, {byteLen}), (byte){field.FixedStringPadding});");
        sb.AppendLine($"            {memberAccess} = global::BitSerializer.BitStringHelper.Decode(_strBytes_{name}, {GetBitStringEncodingExpression(field.StringEncodingName)});");
        sb.AppendLine("        }");
    }

    private static void EmitTerminatedStringDeserializeAligned(
        StringBuilder sb, BitFieldModel field, string srcSpan, string memberAccess,
        string bitIndexVar, string bitOffsetExpr, string? byteOffsetExpr, bool tryIntoMode)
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
            EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Terminated string '{name}' requires a byte-aligned absolute bit offset on Deserialize, but got {{({bitOffsetExpr}) & 7}} extra bits past the byte boundary.\"", "            ");
            sb.AppendLine($"        int {offVar} = ({bitOffsetExpr}) >> 3;");
        }
        sb.AppendLine($"        if ((uint){offVar} > (uint){srcSpan}.Length)");
        EmitFail(sb, tryIntoMode, FailKind.NeedMoreData, $"\"Terminated string '{name}' starts beyond the available data.\"", "            ");
        sb.AppendLine($"        int _strTerminator_{name} = global::System.MemoryExtensions.IndexOf({srcSpan}.Slice({offVar}), (byte)0);");
        sb.AppendLine($"        if (_strTerminator_{name} < 0)");
        EmitFail(sb, tryIntoMode, FailKind.NeedMoreData, $"\"Terminated string '{name}' has no terminator.\"", "            ");
        sb.AppendLine($"        {memberAccess} = global::BitSerializer.BitStringHelper.Decode({srcSpan}.Slice({offVar}, _strTerminator_{name}), {GetBitStringEncodingExpression(field.StringEncodingName)});");
        sb.AppendLine($"        int {bitIndexVar} = ({offVar} + _strTerminator_{name} + 1) << 3;");
    }

    private static void EmitLengthPrefixStringDeserializeAligned(
        StringBuilder sb, BitFieldModel field, string helper, string srcSpan, string memberAccess,
        string bitIndexVar, string bitOffsetExpr, string? byteOffsetExpr, bool tryIntoMode)
    {
        var name = field.MemberName;
        int lengthBits = field.LengthPrefixBits;
        int prefixBytes = lengthBits >> 3;
        string offVar = $"_strByteOffset_{name}";

        if (byteOffsetExpr != null)
        {
            sb.AppendLine($"        int {offVar} = {byteOffsetExpr};");
        }
        else
        {
            sb.AppendLine($"        if ((({bitOffsetExpr}) & 7) != 0)");
            EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Length-prefix string '{name}' requires a byte-aligned absolute bit offset on Deserialize, but got {{({bitOffsetExpr}) & 7}} extra bits past the byte boundary.\"", "            ");
            sb.AppendLine($"        int {offVar} = ({bitOffsetExpr}) >> 3;");
        }
        sb.AppendLine($"        if ((ulong)(uint){offVar} + {prefixBytes} > (ulong)(uint){srcSpan}.Length)");
        EmitFail(sb, tryIntoMode, FailKind.NeedMoreData, $"\"Length-prefix string '{name}' is missing its {lengthBits}-bit prefix.\"", "            ");

        if (lengthBits == 8)
            sb.AppendLine($"        long _strLenRaw_{name} = {srcSpan}[{offVar}];");
        else
        {
            string endian = helper.Contains("LSB") ? "LittleEndian" : "BigEndian";
            string methodType = lengthBits == 16 ? "UInt16" : "UInt32";
            sb.AppendLine($"        long _strLenRaw_{name} = global::System.Buffers.Binary.BinaryPrimitives.Read{methodType}{endian}({srcSpan}.Slice({offVar}));");
        }

        sb.AppendLine($"        long _strRemBytes_{name} = (long){srcSpan}.Length - ({offVar} + {prefixBytes});");
        sb.AppendLine($"        if (_strLenRaw_{name} > _strRemBytes_{name})");
        EmitFail(sb, tryIntoMode, FailKind.NeedMoreData, $"$\"Length-prefix string '{name}' declares {{_strLenRaw_{name}}} bytes, but only {{(global::System.Math.Max(0, _strRemBytes_{name}))}} bytes remain in the buffer after the {lengthBits}-bit length prefix.\"", "            ");
        if (field.LengthPrefixMaxBytes > 0)
        {
            sb.AppendLine($"        if (_strLenRaw_{name} > {field.LengthPrefixMaxBytes})");
            EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Length-prefix string '{name}' declares {{_strLenRaw_{name}}} bytes, exceeding the declared MaxBytes = {field.LengthPrefixMaxBytes} cap.\"", "            ");
        }
        sb.AppendLine($"        int _strLen_{name} = (int)_strLenRaw_{name};");
        sb.AppendLine($"        {memberAccess} = global::BitSerializer.BitStringHelper.Decode({srcSpan}.Slice({offVar} + {prefixBytes}, _strLen_{name}), {GetBitStringEncodingExpression(field.StringEncodingName)});");
        sb.AppendLine($"        int {bitIndexVar} = ({offVar} + {prefixBytes} + _strLen_{name}) << 3;");
    }

    private static void EmitLengthFieldStringDeserializeAligned(
        StringBuilder sb, BitFieldModel field, string srcSpan, string memberAccess,
        string bitIndexVar, string bitOffsetExpr, string? byteOffsetExpr,
        HashSet<string> emittedWireLocals, bool tryIntoMode)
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
            EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Length-field string '{name}' requires a byte-aligned absolute bit offset on Deserialize, but got {{({bitOffsetExpr}) & 7}} extra bits past the byte boundary.\"", "            ");
            sb.AppendLine($"        int {offVar} = ({bitOffsetExpr}) >> 3;");
        }

        string unsignedTwin = UnsignedTwinOf(field.LengthFieldTypeName);
        sb.AppendLine($"        long _lfsLenRaw_{name} = (long)({unsignedTwin})({ReadFieldExpr(emittedWireLocals, field.LengthFieldMemberName!)});");
        sb.AppendLine($"        long _lfsRemBytes_{name} = (long){srcSpan}.Length - {offVar};");
        sb.AppendLine($"        if (_lfsLenRaw_{name} > _lfsRemBytes_{name})");
        EmitFail(sb, tryIntoMode, FailKind.NeedMoreData, $"$\"Length-field string '{name}' declares {{_lfsLenRaw_{name}}} bytes (from field '{field.LengthFieldMemberName}'), but only {{(global::System.Math.Max(0, _lfsRemBytes_{name}))}} bytes remain in the buffer.\"", "            ");
        if (field.LengthFieldMaxBytes > 0)
        {
            sb.AppendLine($"        if (_lfsLenRaw_{name} > {field.LengthFieldMaxBytes})");
            EmitFail(sb, tryIntoMode, FailKind.InvalidData, $"$\"Length-field string '{name}' declares {{_lfsLenRaw_{name}}} bytes, exceeding the declared MaxBytes = {field.LengthFieldMaxBytes} cap.\"", "            ");
        }
        sb.AppendLine($"        int _lfsLen_{name} = (int)_lfsLenRaw_{name};");
        sb.AppendLine($"        {memberAccess} = global::BitSerializer.BitStringHelper.Decode({srcSpan}.Slice({offVar}, _lfsLen_{name}), {GetBitStringEncodingExpression(field.StringEncodingName)});");
        sb.AppendLine($"        int {bitIndexVar} = ({offVar} + _lfsLen_{name}) << 3;");
    }

    // =========================================================================
    // Bit-offset general methods (for non-byte-aligned bitOffset & throwing Into)
    // =========================================================================

    private static string EmitBitMethod(TypeModel model, string bitOrder, bool reuseExisting)
    {
        var helper = bitOrder == "LSB" ? "global::BitSerializer.BitHelperLSB" : "global::BitSerializer.BitHelperMSB";
        var deserializeMethod = $"Deserialize{bitOrder}";
        var methodName = reuseExisting ? $"Deserialize{bitOrder}Into" : deserializeMethod;

        var sb = new StringBuilder(1024);
        var newKeyword = model.HasBitSerializableBaseType ? "new " : "";
        string reuseParameter = reuseExisting ? ", bool reuseOnly" : "";
        bool terminalPadIfShort = model.Fields.Count > 0 && model.Fields[model.Fields.Count - 1].PadIfShort;
        sb.AppendLine($"    public {newKeyword}int {methodName}(global::System.ReadOnlySpan<byte> bytes, int bitOffset, object? context{reuseParameter})");
        sb.AppendLine("    {");
        if (!reuseExisting)
        {
            sb.AppendLine($"        if ((bitOffset & 7) == 0)");
            sb.AppendLine($"            return Deserialize{bitOrder}Aligned(bytes, bitOffset >> 3, context);");
        }
        sb.AppendLine("        OnDeserializing(context);");

        var referencedFieldNames = ComputeReferencedFieldNames(model);
        var emittedWireLocals = new HashSet<string>();

        string? runtimeOffsetVar = null;
        int runtimeStaticEnd = 0;

        if (model.HasBitSerializableBaseType)
        {
            if (model.BaseHasDynamicLength)
            {
                string baseArgs = reuseExisting ? "bytes, bitOffset, context, reuseOnly" : "bytes, bitOffset, context";
                sb.AppendLine($"        int _baseEndBit = bitOffset + base.{methodName}({baseArgs});");
                runtimeOffsetVar = "_baseEndBit";
                runtimeStaticEnd = model.BaseBitLength;
            }
            else
            {
                string baseArgs = reuseExisting ? "bytes, bitOffset, context, reuseOnly" : "bytes, bitOffset, context";
                sb.AppendLine($"        base.{methodName}({baseArgs});");
            }
        }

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
                if (crc.HasDynamicInclude && crc.ValidateOnDeserialize && crc.FirstIncludeMemberName == field.MemberName)
                    sb.AppendLine($"        int _crcStartBit_{crc.TargetFieldName} = {offsetExpr};");
            }

            string? fieldEndVar = null;

            if (field.IsFixedString)
            {
                EmitFixedStringDeserialize(sb, field, helper, memberAccess, offsetExpr);
                EmitDeserializeConverter(sb, field, memberAccess);
            }
            else if (field.IsTerminatedString)
            {
                fieldEndVar = $"_bitIndex_{field.MemberName}";
                EmitTerminatedStringDeserialize(sb, field, helper, memberAccess, fieldEndVar, offsetExpr);
                EmitDeserializeConverter(sb, field, memberAccess);
            }
            else if (field.IsLengthPrefixString)
            {
                fieldEndVar = $"_bitIndex_{field.MemberName}";
                EmitLengthPrefixStringDeserialize(sb, field, helper, memberAccess, fieldEndVar, offsetExpr);
                EmitDeserializeConverter(sb, field, memberAccess);
            }
            else if (field.IsLengthFieldString)
            {
                fieldEndVar = $"_bitIndex_{field.MemberName}";
                EmitLengthFieldStringDeserialize(sb, field, helper, memberAccess, fieldEndVar, offsetExpr, emittedWireLocals);
                EmitDeserializeConverter(sb, field, memberAccess);
            }
            else if (field.IsList)
            {
                fieldEndVar = $"_bitIndex_{field.MemberName}";
                EmitListDeserialize(sb, field, helper, memberAccess, fieldEndVar, bitOrder, offsetExpr, emittedWireLocals, reuseExisting);
                EmitDeserializeConverter(sb, field, memberAccess);
            }
            else if (field.IsPolymorphic)
            {
                if (usesRuntimeBitLength)
                {
                    fieldEndVar = $"_bitIndex_{field.MemberName}";
                    EmitPolymorphicDeserialize(sb, field, helper, memberAccess, bitOrder, offsetExpr, fieldEndVar, emittedWireLocals, reuseExisting);
                }
                else
                {
                    EmitPolymorphicDeserialize(sb, field, helper, memberAccess, bitOrder, offsetExpr, null, emittedWireLocals, reuseExisting);
                }
                EmitDeserializeConverter(sb, field, memberAccess);
            }
            else if (field.IsTypeParameter)
            {
                var name = field.MemberName;
                var localVar = $"_tp_{name}";
                fieldEndVar = $"_bitIndex_{name}";
                if (field.RelationKind == 1 && field.RelatedMemberName != null)
                {
                    EmitNestedByteLengthSetup(sb, field, offsetExpr, emittedWireLocals);
                    sb.AppendLine($"        int _ncons_{name} = 0;");
                    sb.AppendLine($"        if (_nbudgetBytes_{name} == 0) {{ {memberAccess} = default!; }}");
                    sb.AppendLine("        else");
                    sb.AppendLine("        {");
                    if (reuseExisting)
                    {
                        sb.AppendLine($"            if (!typeof({field.MemberTypeName}).IsValueType && {memberAccess} == null) global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{name}\", 1);");
                        sb.AppendLine($"            {field.MemberTypeName} {localVar} = {memberAccess}!;");
                        sb.AppendLine($"            _ncons_{name} = global::BitSerializer.BitSerializerDefaults.{deserializeMethod}IntoGeneric(ref {localVar}, bytes, {offsetExpr}, context, reuseOnly);");
                    }
                    else
                    {
                        sb.AppendLine($"            {field.MemberTypeName} {localVar} = new {field.MemberTypeName}();");
                        sb.AppendLine($"            _ncons_{name} = global::BitSerializer.BitSerializerDefaults.{deserializeMethod}Generic(ref {localVar}, bytes, {offsetExpr}, context);");
                    }
                    sb.AppendLine($"            {memberAccess} = {localVar};");
                    sb.AppendLine("        }");
                    EmitNestedByteLengthVerify(sb, field, fieldEndVar, offsetExpr);
                }
                else
                {
                    if (reuseExisting)
                    {
                        sb.AppendLine($"        if (!typeof({field.MemberTypeName}).IsValueType && {memberAccess} == null)");
                        sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{name}\", 1);");
                        sb.AppendLine($"        {field.MemberTypeName} {localVar} = {memberAccess}!;");
                        sb.AppendLine($"        int {fieldEndVar} = {offsetExpr} + global::BitSerializer.BitSerializerDefaults.{deserializeMethod}IntoGeneric(ref {localVar}, bytes, {offsetExpr}, context, reuseOnly);");
                    }
                    else
                    {
                        sb.AppendLine($"        {field.MemberTypeName} {localVar} = new {field.MemberTypeName}();");
                        sb.AppendLine($"        int {fieldEndVar} = {offsetExpr} + global::BitSerializer.BitSerializerDefaults.{deserializeMethod}Generic(ref {localVar}, bytes, {offsetExpr}, context);");
                    }
                    sb.AppendLine($"        {memberAccess} = {localVar};");
                }
                EmitDeserializeConverter(sb, field, memberAccess);
            }
            else if (field.IsNestedType)
            {
                if (field.IsManualBitSerializable)
                {
                    var localVar = $"_nested_{field.MemberName}";
                    if (reuseExisting)
                    {
                        if (field.NestedIsReferenceType && !(field.RelationKind == 1 && field.RelatedMemberName != null))
                        {
                            sb.AppendLine($"        if ({memberAccess} == null)");
                            sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{field.MemberName}\", 1);");
                        }
                        sb.AppendLine($"        global::BitSerializer.IBitSerializable? {localVar} = (global::BitSerializer.IBitSerializable?){memberAccess};");
                    }
                    else
                    {
                        sb.AppendLine($"        global::BitSerializer.IBitSerializable {localVar} = new {field.MemberTypeFullName}();");
                    }
                    string ctxArg = "context";
                    bool manualByteLengthWithContext = field.NestedHasOwnContext
                        && field.RelationKind == 1 && field.RelatedMemberName != null;
                    if (field.NestedHasOwnContext && !manualByteLengthWithContext)
                    {
                        sb.AppendLine($"        int _nestedBitOff_{field.MemberName} = {offsetExpr};");
                        sb.AppendLine($"        var _nestedCtx_{field.MemberName} = {localVar}!.DeserializeContext();");
                        sb.AppendLine($"        {localVar}.BeforeDeserialize(_nestedCtx_{field.MemberName}, bytes.Slice(_nestedBitOff_{field.MemberName} >> 3));");
                        ctxArg = $"_nestedCtx_{field.MemberName}";
                    }
                    if (field.RelationKind == 1 && field.RelatedMemberName != null)
                    {
                        fieldEndVar = $"_bitIndex_{field.MemberName}";
                        EmitNestedByteLengthReadInterface(sb, field, fieldEndVar, offsetExpr, deserializeMethod, localVar, ctxArg, emittedWireLocals, reuseExisting, manualByteLengthWithContext);
                    }
                    else if (usesRuntimeBitLength)
                    {
                        fieldEndVar = $"_bitIndex_{field.MemberName}";
                        string call = reuseExisting
                            ? $"{localVar}!.{deserializeMethod}Into(bytes, {offsetExpr}, {ctxArg}, reuseOnly)"
                            : $"{localVar}!.{deserializeMethod}(bytes, {offsetExpr}, {ctxArg})";
                        sb.AppendLine($"        int {fieldEndVar} = {offsetExpr} + {call};");
                    }
                    else
                    {
                        string call = reuseExisting
                            ? $"{localVar}!.{deserializeMethod}Into(bytes, {offsetExpr}, {ctxArg}, reuseOnly)"
                            : $"{localVar}!.{deserializeMethod}(bytes, {offsetExpr}, {ctxArg})";
                        sb.AppendLine($"        {call};");
                    }
                    if (field.NestedHasOwnContext && !manualByteLengthWithContext)
                    {
                        sb.AppendLine($"        {localVar}!.AfterDeserialize(_nestedCtx_{field.MemberName}, bytes.Slice(_nestedBitOff_{field.MemberName} >> 3));");
                    }
                    sb.AppendLine($"        {memberAccess} = ({field.MemberTypeFullName}){localVar}!;");
                }
                else
                {
                    string targetExpr = memberAccess;
                    if (!field.NestedIsReferenceType)
                    {
                        targetExpr = $"_nval_{field.MemberName}";
                        sb.AppendLine($"        var {targetExpr} = {(reuseExisting ? memberAccess : $"new {field.MemberTypeFullName}()")};");
                    }
                    else if (reuseExisting && !(field.RelationKind == 1 && field.RelatedMemberName != null))
                    {
                        sb.AppendLine($"        if ({memberAccess} == null)");
                        sb.AppendLine("        {");
                        sb.AppendLine($"            if (reuseOnly) global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{field.MemberName}\", 1);");
                        sb.AppendLine($"            {memberAccess} = new {field.MemberTypeFullName}();");
                        sb.AppendLine("        }");
                    }
                    else if (!reuseExisting)
                    {
                        sb.AppendLine($"        {memberAccess} = new {field.MemberTypeFullName}();");
                    }
                    string ctxArg = "context";
                    string ibsExpr = $"(global::BitSerializer.IBitSerializable){targetExpr}";
                    bool nestedByteLengthWithContext = field.NestedHasOwnContext
                        && field.RelationKind == 1 && field.RelatedMemberName != null;
                    if (nestedByteLengthWithContext)
                        ctxArg = $"_nestedCtx_{field.MemberName}";
                    if (field.NestedHasOwnContext && !nestedByteLengthWithContext)
                    {
                        sb.AppendLine($"        int _nestedBitOff_{field.MemberName} = {offsetExpr};");
                        sb.AppendLine($"        var _nestedCtx_{field.MemberName} = ({ibsExpr}).DeserializeContext();");
                        sb.AppendLine($"        ({ibsExpr}).BeforeDeserialize(_nestedCtx_{field.MemberName}, bytes.Slice(_nestedBitOff_{field.MemberName} >> 3));");
                        ctxArg = $"_nestedCtx_{field.MemberName}";
                    }
                    string callExpr = reuseExisting
                        ? $"{targetExpr}.{deserializeMethod}Into(bytes, {offsetExpr}, {ctxArg}, reuseOnly)"
                        : $"{targetExpr}.{deserializeMethod}(bytes, {offsetExpr}, {ctxArg})";

                    if (field.RelationKind == 1 && field.RelatedMemberName != null)
                    {
                        fieldEndVar = $"_bitIndex_{field.MemberName}";
                        EmitNestedByteLengthRead(sb, field, helper, targetExpr, fieldEndVar, offsetExpr, deserializeMethod, callExpr, emittedWireLocals, reuseExisting, nestedByteLengthWithContext);
                    }
                    else if (usesRuntimeBitLength)
                    {
                        fieldEndVar = $"_bitIndex_{field.MemberName}";
                        sb.AppendLine($"        int {fieldEndVar} = {offsetExpr} + {callExpr};");
                    }
                    else
                    {
                        sb.AppendLine($"        {callExpr};");
                    }
                    if (field.NestedHasOwnContext && !nestedByteLengthWithContext)
                    {
                        sb.AppendLine($"        ({ibsExpr}).AfterDeserialize(_nestedCtx_{field.MemberName}, bytes.Slice(_nestedBitOff_{field.MemberName} >> 3));");
                    }
                    if (!field.NestedIsReferenceType)
                    {
                        sb.AppendLine($"        {memberAccess} = {targetExpr};");
                    }
                }
                EmitDeserializeConverter(sb, field, memberAccess);
            }
            else if (field.IsNumericOrEnum)
            {
                var fieldHelper = ResolveFieldHelper(helper, field.Endian);
                EmitPrimitiveDeserialize(sb, field, fieldHelper, memberAccess, offsetExpr, referencedFieldNames);
            }

            if (field.IsNumericOrEnum && referencedFieldNames.Contains(field.MemberName))
                emittedWireLocals.Add(field.MemberName);

            foreach (var crc in model.CrcGroups)
            {
                if (crc.HasDynamicInclude && crc.ValidateOnDeserialize && crc.LastIncludeMemberName == field.MemberName)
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

        foreach (var crc in model.CrcGroups)
        {
            if (!crc.ValidateOnDeserialize) continue;
            var crcField = model.Fields.Find(f => f.MemberName == crc.TargetFieldName);
            if (crcField == null) continue;
            sb.AppendLine("        {");
            if (crc.IsWholeBuffer)
            {
                string endBitExpr = BuildEndBitExpr(model, "bitOffset", runtimeOffsetVar, runtimeStaticEnd);
                sb.AppendLine($"            if ((bitOffset & 7) != 0)");
                sb.AppendLine($"                global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"CRC '{crcField.MemberName}' WholeBuffer requires byte-aligned bitOffset on Deserialize; got {{bitOffset}} (bitOffset & 7 = {{bitOffset & 7}}).\");");
                sb.AppendLine($"            int _crcEndBit_{crc.TargetFieldName}_wb = {endBitExpr};");
                sb.AppendLine($"            if ((_crcEndBit_{crc.TargetFieldName}_wb & 7) != 0)");
                sb.AppendLine($"                global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"CRC '{crcField.MemberName}' WholeBuffer requires the type's read total bit length to be byte-aligned on Deserialize; got {{_crcEndBit_{crc.TargetFieldName}_wb - bitOffset}} bits ({{(_crcEndBit_{crc.TargetFieldName}_wb - bitOffset) & 7}} bits past the last byte boundary).\");");
                sb.AppendLine($"            int _crcStart = (bitOffset >> 3) + {crc.SkipHeadBytes};");
                sb.AppendLine($"            int _crcEnd   = (_crcEndBit_{crc.TargetFieldName}_wb >> 3) - {crc.SkipTailBytes};");
                sb.AppendLine($"            if (_crcEnd <= _crcStart)");
                sb.AppendLine($"                global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"CRC '{crcField.MemberName}' WholeBuffer range is empty or negative on Deserialize: SkipHeadBytes ({crc.SkipHeadBytes}) + SkipTailBytes ({crc.SkipTailBytes}) ≥ total read bytes ({{(_crcEndBit_{crc.TargetFieldName}_wb - bitOffset) >> 3}}).\");");
            }
            else if (crc.HasDynamicInclude)
            {
                sb.AppendLine($"            if ((_crcStartBit_{crc.TargetFieldName} & 7) != 0 || (_crcEndBit_{crc.TargetFieldName} & 7) != 0)");
                sb.AppendLine($"                global::BitSerializer.BitThrowHelper.ThrowInvalidData(\"CRC include range for '{crcField.MemberName}' is not byte-aligned at runtime on Deserialize (dynamic include field produced a non-integer-byte payload).\");");
                sb.AppendLine($"            int _crcStart = _crcStartBit_{crc.TargetFieldName} >> 3;");
                sb.AppendLine($"            int _crcEnd   = _crcEndBit_{crc.TargetFieldName} >> 3;");
            }
            else
            {
                sb.AppendLine($"            int _crcStart = (bitOffset >> 3) + {crc.IncludeStartByte};");
                sb.AppendLine($"            int _crcEnd   = (bitOffset >> 3) + {crc.IncludeEndByte};");
            }
            if (crc.SupportsStaticCompute)
            {
                sb.AppendLine($"            ulong _crcResult = {crc.AlgorithmTypeFullName}.Compute(bytes.Slice(_crcStart, _crcEnd - _crcStart), {crc.InitialValue}UL);");
            }
            else
            {
                sb.AppendLine($"            var _crcAlgo = new {crc.AlgorithmTypeFullName}();");
                sb.AppendLine($"            _crcAlgo.Reset({crc.InitialValue}UL);");
                sb.AppendLine("            _crcAlgo.Update(bytes.Slice(_crcStart, _crcEnd - _crcStart));");
                sb.AppendLine("            ulong _crcResult = _crcAlgo.Result;");
            }
            string castType = crcField.IsEnum ? crcField.EnumUnderlyingTypeName! : crcField.MemberTypeName;
            sb.AppendLine($"            {castType} _crcExpected = ({castType})_crcResult;");
            string actualExpr = crcField.IsEnum
                ? $"({castType})this.{crcField.MemberName}"
                : $"this.{crcField.MemberName}";
            sb.AppendLine($"            if ({actualExpr} != _crcExpected)");
            sb.AppendLine($"                global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"CRC mismatch on '{crcField.MemberName}': expected 0x{{_crcExpected:X}} but read 0x{{{actualExpr}:X}}\");");
            sb.AppendLine("        }");
        }

        if (runtimeOffsetVar is not null)
        {
            string returnExpr = runtimeOffsetVar;
            int trailingBits = model.TotalBitLength - runtimeStaticEnd;
            if (trailingBits > 0)
                returnExpr = $"{runtimeOffsetVar} + {trailingBits}";
            string consumedExpr = $"{returnExpr} - bitOffset";
            if (terminalPadIfShort)
                consumedExpr = $"global::System.Math.Min({consumedExpr}, global::System.Math.Max(0, bytes.Length * 8 - bitOffset))";
            sb.AppendLine($"        return {consumedExpr};");
        }
        else
        {
            string consumedExpr = model.TotalBitLength.ToString();
            if (terminalPadIfShort)
                consumedExpr = $"global::System.Math.Min({consumedExpr}, global::System.Math.Max(0, bytes.Length * 8 - bitOffset))";
            sb.AppendLine($"        return {consumedExpr};");
        }

        sb.AppendLine("    }");
        return sb.ToString();
    }

    public static string EmitDelegationMethod(TypeModel model, string bitOrder)
    {
        var methodName = $"Deserialize{bitOrder}";
        var newKeyword = model.HasBitSerializableBaseType ? "new " : "";
        return $"    public {newKeyword}int {methodName}(global::System.ReadOnlySpan<byte> bytes, int bitOffset) => {methodName}(bytes, bitOffset, null);\n";
    }

    private static void EmitPrimitiveDeserialize(StringBuilder sb, BitFieldModel field, string helper, string memberAccess, string offsetExpr, HashSet<string>? referencedFieldNames = null)
    {
        var typeName = field.IsEnum ? field.EnumUnderlyingTypeName! : field.MemberTypeName;
        bool cacheWire = referencedFieldNames != null && referencedFieldNames.Contains(field.MemberName);
        string wireLocal = $"_wire_{field.MemberName}";

        if (field.HasConstantValue)
        {
            string name = field.MemberName;
            if (field.IsBool)
            {
                string expectedBool = field.ConstantValue != 0 ? "true" : "false";
                sb.AppendLine($"        bool _fixedVal_{name} = {BuildPrimitiveRead(field, helper, "bool", offsetExpr)};");
                if (field.ConstantValueVerify)
                {
                    sb.AppendLine($"        if (_fixedVal_{name} != {expectedBool})");
                    sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Field '{name}' expected pinned constant {expectedBool} but read {{_fixedVal_{name}}}\");");
                }
                sb.AppendLine($"        {memberAccess} = _fixedVal_{name};");
                if (cacheWire)
                    sb.AppendLine($"        var {wireLocal} = _fixedVal_{name};");
                return;
            }
            string expected = $"unchecked(({typeName}){field.ConstantValue}L)";
            sb.AppendLine($"        {typeName} _fixedVal_{name} = {BuildPrimitiveRead(field, helper, typeName, offsetExpr)};");
            if (field.ConstantValueVerify)
            {
                sb.AppendLine($"        if (_fixedVal_{name} != {expected})");
                sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Field '{name}' expected pinned constant 0x{{({expected}):X}} but read 0x{{_fixedVal_{name}:X}}\");");
            }
            string assignExpr = field.IsEnum
                ? $"({field.MemberTypeFullName})_fixedVal_{name}"
                : $"_fixedVal_{name}";
            sb.AppendLine($"        {memberAccess} = {assignExpr};");
            if (cacheWire)
                sb.AppendLine($"        var {wireLocal} = {assignExpr};");
            return;
        }

        string valueExpr;
        if (field.ValueConverterTypeFullName != null && field.ValueConverterHasDeserialize)
        {
            var typedRawValue = BuildPrimitiveRead(field, helper, field.ValueConverterWireTypeFullName ?? typeName, offsetExpr);
            var rawValue = $"(object){BuildPrimitiveRead(field, helper, typeName, offsetExpr)}";
            var convertCall = field.ValueConverterIsStronglyTyped
                ? field.ValueConverterIsContextTyped
                    ? $"{field.ValueConverterTypeFullName}.OnDeserializeConvert({typedRawValue}, ({field.ValueConverterContextTypeFullName})context!)"
                    : $"{field.ValueConverterTypeFullName}.OnDeserializeConvert({typedRawValue})"
                : field.ValueConverterDeserializeHasContext
                    ? $"{field.ValueConverterTypeFullName}.OnDeserializeConvert({rawValue}, context)"
                    : $"{field.ValueConverterTypeFullName}.OnDeserializeConvert({rawValue})";
            var castType = field.IsEnum ? field.MemberTypeFullName : typeName;
            valueExpr = $"({castType}){convertCall}";
        }
        else if (field.IsEnum)
        {
            valueExpr = $"({field.MemberTypeFullName}){BuildPrimitiveRead(field, helper, typeName, offsetExpr)}";
        }
        else
        {
            valueExpr = BuildPrimitiveRead(field, helper, typeName, offsetExpr);
        }

        if (cacheWire)
        {
            sb.AppendLine($"        var {wireLocal} = {valueExpr};");
            sb.AppendLine($"        {memberAccess} = {wireLocal};");
        }
        else
        {
            sb.AppendLine($"        {memberAccess} = {valueExpr};");
        }
    }

    private static HashSet<string> ComputeReferencedFieldNames(TypeModel model)
    {
        var set = new HashSet<string>();
        foreach (var f in model.Fields)
        {
            if (f.RelatedMemberName != null
                && (f.IsList || f.IsPolymorphic || f.IsNestedType || f.IsTypeParameter))
            {
                set.Add(f.RelatedMemberName);
            }
            if (f.SecondaryRelatedMemberName != null)
            {
                set.Add(f.SecondaryRelatedMemberName);
            }
            if (f.IsLengthFieldString && f.LengthFieldMemberName != null)
            {
                set.Add(f.LengthFieldMemberName);
            }
        }
        return set;
    }

    private static string ReadFieldExpr(HashSet<string>? emittedWireLocals, string memberName)
    {
        return emittedWireLocals != null && emittedWireLocals.Contains(memberName)
            ? $"_wire_{memberName}"
            : $"this.{memberName}";
    }

    private static string UnsignedTwinOf(string typeName) => typeName switch
    {
        "sbyte" => "byte",
        "short" => "ushort",
        "int" => "uint",
        "long" => "ulong",
        _ => typeName,
    };

    private static void EmitListDeserialize(StringBuilder sb, BitFieldModel field, string helper, string memberAccess, string bitIndexVar, string bitOrder, string offsetExpr, HashSet<string>? emittedWireLocals = null, bool reuseExisting = false)
    {
        int elemBits = field.ListElementBitLength;
        var deserializeMethod = $"Deserialize{bitOrder}";
        var elemTypeFullName = field.ListElementTypeFullName!;
        bool hasCtx = field.ListElementHasOwnContext;
        string ctxArg = hasCtx ? "_elemCtx" : "context";
        var ibsElem = $"(global::BitSerializer.IBitSerializable)_elem";

        if (field.RelationKind == 1 && !field.ConsumeRemaining && !field.FixedCount.HasValue && field.RelatedMemberName != null)
        {
            EmitListDeserializeByteLength(sb, field, helper, memberAccess, bitIndexVar, offsetExpr,
                elemBits, elemTypeFullName, hasCtx, ctxArg, deserializeMethod, emittedWireLocals, reuseExisting);
            return;
        }

        if (field.ConsumeRemaining)
        {
            sb.AppendLine($"        int _crStart_{field.MemberName} = {offsetExpr};");
            sb.AppendLine($"        int _crRemainBits_{field.MemberName} = bytes.Length * 8 - _crStart_{field.MemberName};");
            sb.AppendLine($"        int _crCount_{field.MemberName} = _crRemainBits_{field.MemberName} > 0 ? _crRemainBits_{field.MemberName} / {elemBits} : 0;");
            EmitCollectionPreparation(sb, field, memberAccess, elemTypeFullName, $"_crCount_{field.MemberName}", reuseExisting);
            sb.AppendLine($"        int {bitIndexVar} = _crStart_{field.MemberName};");
            sb.AppendLine($"        for (int _i = 0; _i < _crCount_{field.MemberName}; _i++)");
            sb.AppendLine("        {");
            string crRead = BuildListElementBitRead(field, helper, "bytes", bitIndexVar);
            sb.AppendLine(field.IsArray
                ? $"            {memberAccess}[_i] = {crRead};"
                : $"            {memberAccess}.Add({crRead});");
            sb.AppendLine($"            {bitIndexVar} += {elemBits};");
            sb.AppendLine("        }");
            EmitCollectionFinalization(sb, field, memberAccess, $"_crCount_{field.MemberName}", reuseExisting);
            return;
        }

        if (field.PadIfShort && field.FixedCount.HasValue)
        {
            sb.AppendLine($"        int _pfsAvailBits_{field.MemberName} = bytes.Length * 8 - ({offsetExpr});");
            sb.AppendLine($"        int _pfsAvailElems_{field.MemberName} = _pfsAvailBits_{field.MemberName} > 0 ? _pfsAvailBits_{field.MemberName} / {elemBits} : 0;");
            sb.AppendLine($"        if (_pfsAvailElems_{field.MemberName} > {field.FixedCount.Value}) _pfsAvailElems_{field.MemberName} = {field.FixedCount.Value};");
            EmitCollectionPreparation(sb, field, memberAccess, elemTypeFullName, field.FixedCount.Value.ToString(), reuseExisting);
            if (!field.IsArray)
                sb.AppendLine($"        for (int _i = 0; _i < {field.FixedCount.Value}; _i++) {memberAccess}.Add(default({elemTypeFullName}));");
            sb.AppendLine($"        for (int _i = 0; _i < _pfsAvailElems_{field.MemberName}; _i++)");
            sb.AppendLine($"            {memberAccess}[_i] = {BuildListElementBitRead(field, helper, "bytes", $"{offsetExpr} + _i * {elemBits}")};");
            sb.AppendLine($"        int {bitIndexVar} = {offsetExpr} + {field.FixedCount.Value * elemBits};");
            EmitCollectionFinalization(sb, field, memberAccess, field.FixedCount.Value.ToString(), reuseExisting);
            return;
        }

        if (field.ListElementIsTypeParameter)
        {
            bool fixedStride = field.FixedCount.HasValue && elemBits > 0;
            string countExpr;
            if (field.FixedCount.HasValue)
            {
                countExpr = field.FixedCount.Value.ToString();
                EmitCollectionPreparation(sb, field, memberAccess, elemTypeFullName, countExpr, reuseExisting);
            }
            else
            {
                countExpr = $"_listCount_{field.MemberName}";
                sb.AppendLine($"        int {countExpr} = (int)({ReadFieldExpr(emittedWireLocals, field.RelatedMemberName!)});");
                EmitCollectionPreparation(sb, field, memberAccess, elemTypeFullName, countExpr, reuseExisting);
            }
            if (!fixedStride)
                sb.AppendLine($"        int {bitIndexVar} = {offsetExpr};");
            sb.AppendLine($"        for (int _i = 0; _i < {countExpr}; _i++)");
            sb.AppendLine("        {");
            string posExpr = fixedStride ? $"{offsetExpr} + _i * {elemBits}" : bitIndexVar;
            if (reuseExisting)
            {
                sb.AppendLine($"            {elemTypeFullName} _elem;");
                sb.AppendLine($"            if (!typeof({elemTypeFullName}).IsValueType)");
                sb.AppendLine("            {");
                sb.AppendLine($"                _elem = {memberAccess}[_i];");
                sb.AppendLine($"                if (_elem == null) global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{field.MemberName}\", _i + 1, $\"contains a null reusable element at index {{_i}}\");");
                sb.AppendLine("            }");
                sb.AppendLine("            else");
                sb.AppendLine("            {");
                sb.AppendLine($"                _elem = new {elemTypeFullName}();");
                sb.AppendLine("            }");
                string call = $"global::BitSerializer.BitSerializerDefaults.{deserializeMethod}IntoGeneric(ref _elem, bytes, {posExpr}, {ctxArg}, reuseOnly)";
                sb.AppendLine(fixedStride ? $"            {call};" : $"            {bitIndexVar} += {call};");
                sb.AppendLine($"            if (typeof({elemTypeFullName}).IsValueType)");
                sb.AppendLine(field.IsArray ? $"                {memberAccess}[_i] = _elem;" : $"                {memberAccess}.Add(_elem);");
            }
            else
            {
                sb.AppendLine($"            {elemTypeFullName} _elem = new {elemTypeFullName}();");
                string call = $"global::BitSerializer.BitSerializerDefaults.{deserializeMethod}Generic(ref _elem, bytes, {posExpr}, {ctxArg})";
                sb.AppendLine(fixedStride ? $"            {call};" : $"            {bitIndexVar} += {call};");
                sb.AppendLine(field.IsArray ? $"            {memberAccess}[_i] = _elem;" : $"            {memberAccess}.Add(_elem);");
            }
            sb.AppendLine("        }");
            if (fixedStride)
                sb.AppendLine($"        int {bitIndexVar} = {offsetExpr} + {field.FixedCount!.Value * elemBits};");
        }
        else if (field.ListElementIsManualBitSerializable)
        {
            if (field.FixedCount.HasValue && elemBits > 0)
            {
                EmitCollectionPreparation(sb, field, memberAccess, elemTypeFullName, field.FixedCount.Value.ToString(), reuseExisting);
                sb.AppendLine($"        for (int _i = 0; _i < {field.FixedCount.Value}; _i++)");
                sb.AppendLine("        {");
                EmitManualElementCreation(sb, field, memberAccess, elemTypeFullName, reuseExisting);
                if (hasCtx) EmitDeserializeElementContextBefore(sb, "_elem", $"{offsetExpr} + _i * {elemBits}");
                string call = reuseExisting && field.ListElementIsReferenceType
                    ? $"_elem.{deserializeMethod}Into(bytes, {offsetExpr} + _i * {elemBits}, {ctxArg}, reuseOnly)"
                    : $"_elem.{deserializeMethod}(bytes, {offsetExpr} + _i * {elemBits}, {ctxArg})";
                sb.AppendLine($"            {call};");
                if (hasCtx) EmitDeserializeElementContextAfter(sb, "_elem");
                if (!(reuseExisting && field.ListElementIsReferenceType))
                    sb.AppendLine(field.IsArray ? $"            {memberAccess}[_i] = ({elemTypeFullName})_elem;" : $"            {memberAccess}.Add(({elemTypeFullName})_elem);");
                sb.AppendLine("        }");
                sb.AppendLine($"        int {bitIndexVar} = {offsetExpr} + {field.FixedCount.Value * elemBits};");
            }
            else
            {
                string countExpr;
                if (field.FixedCount.HasValue)
                {
                    countExpr = field.FixedCount.Value.ToString();
                    EmitCollectionPreparation(sb, field, memberAccess, elemTypeFullName, field.FixedCount.Value.ToString(), reuseExisting);
                }
                else
                {
                    countExpr = $"_listCount_{field.MemberName}";
                    sb.AppendLine($"        int {countExpr} = (int)({ReadFieldExpr(emittedWireLocals, field.RelatedMemberName!)});");
                    EmitCollectionPreparation(sb, field, memberAccess, elemTypeFullName, countExpr, reuseExisting);
                }
                sb.AppendLine($"        int {bitIndexVar} = {offsetExpr};");
                sb.AppendLine($"        for (int _i = 0; _i < {countExpr}; _i++)");
                sb.AppendLine("        {");
                EmitManualElementCreation(sb, field, memberAccess, elemTypeFullName, reuseExisting);
                if (hasCtx) EmitDeserializeElementContextBefore(sb, "_elem", bitIndexVar);
                string call = reuseExisting && field.ListElementIsReferenceType
                    ? $"_elem.{deserializeMethod}Into(bytes, {bitIndexVar}, {ctxArg}, reuseOnly)"
                    : $"_elem.{deserializeMethod}(bytes, {bitIndexVar}, {ctxArg})";
                sb.AppendLine($"            {bitIndexVar} += {call};");
                if (hasCtx) EmitDeserializeElementContextAfter(sb, "_elem");
                if (!(reuseExisting && field.ListElementIsReferenceType))
                    sb.AppendLine(field.IsArray ? $"            {memberAccess}[_i] = ({elemTypeFullName})_elem;" : $"            {memberAccess}.Add(({elemTypeFullName})_elem);");
                sb.AppendLine("        }");
            }
        }
        else if (field.FixedCount.HasValue)
        {
            EmitCollectionPreparation(sb, field, memberAccess, elemTypeFullName, field.FixedCount.Value.ToString(), reuseExisting);
            if (field.ListElementHasDynamicLength)
            {
                sb.AppendLine($"        int {bitIndexVar} = {offsetExpr};");
                sb.AppendLine($"        for (int _i = 0; _i < {field.FixedCount.Value}; _i++)");
                sb.AppendLine("        {");
                EmitNestedElementCreation(sb, field, memberAccess, elemTypeFullName, reuseExisting);
                if (hasCtx) EmitDeserializeElementContextBefore(sb, ibsElem, bitIndexVar);
                string call = reuseExisting && field.ListElementIsReferenceType
                    ? $"_elem.{deserializeMethod}Into(bytes, {bitIndexVar}, {ctxArg}, reuseOnly)"
                    : $"_elem.{deserializeMethod}(bytes, {bitIndexVar}, {ctxArg})";
                sb.AppendLine($"            {bitIndexVar} += {call};");
                if (hasCtx) EmitDeserializeElementContextAfter(sb, ibsElem);
                if (!(reuseExisting && field.ListElementIsReferenceType))
                    sb.AppendLine(field.IsArray ? $"            {memberAccess}[_i] = _elem;" : $"            {memberAccess}.Add(_elem);");
                sb.AppendLine("        }");
            }
            else
            {
                sb.AppendLine($"        for (int _i = 0; _i < {field.FixedCount.Value}; _i++)");
                sb.AppendLine("        {");
                if (field.ListElementIsNested)
                {
                    EmitNestedElementCreation(sb, field, memberAccess, elemTypeFullName, reuseExisting);
                    if (hasCtx) EmitDeserializeElementContextBefore(sb, ibsElem, $"{offsetExpr} + _i * {elemBits}");
                    string call = reuseExisting && field.ListElementIsReferenceType
                        ? $"_elem.{deserializeMethod}Into(bytes, {offsetExpr} + _i * {elemBits}, {ctxArg}, reuseOnly)"
                        : $"_elem.{deserializeMethod}(bytes, {offsetExpr} + _i * {elemBits}, {ctxArg})";
                    sb.AppendLine($"            {call};");
                    if (hasCtx) EmitDeserializeElementContextAfter(sb, ibsElem);
                    if (!(reuseExisting && field.ListElementIsReferenceType))
                        sb.AppendLine(field.IsArray ? $"            {memberAccess}[_i] = _elem;" : $"            {memberAccess}.Add(_elem);");
                }
                else
                {
                    string elemRead = BuildListElementBitRead(field, helper, "bytes", $"{offsetExpr} + _i * {elemBits}");
                    sb.AppendLine(field.IsArray
                        ? $"            {memberAccess}[_i] = {elemRead};"
                        : $"            {memberAccess}.Add({elemRead});");
                }
                sb.AppendLine("        }");
                sb.AppendLine($"        int {bitIndexVar} = {offsetExpr} + {field.FixedCount.Value * elemBits};");
            }
        }
        else
        {
            sb.AppendLine($"        int _listCount_{field.MemberName} = (int)({ReadFieldExpr(emittedWireLocals, field.RelatedMemberName!)});");
            EmitCollectionPreparation(sb, field, memberAccess, elemTypeFullName, $"_listCount_{field.MemberName}", reuseExisting);
            sb.AppendLine($"        int {bitIndexVar} = {offsetExpr};");
            sb.AppendLine($"        for (int _i = 0; _i < _listCount_{field.MemberName}; _i++)");
            sb.AppendLine("        {");
            if (field.ListElementHasDynamicLength)
            {
                EmitNestedElementCreation(sb, field, memberAccess, elemTypeFullName, reuseExisting);
                if (hasCtx) EmitDeserializeElementContextBefore(sb, ibsElem, bitIndexVar);
                string call = reuseExisting && field.ListElementIsReferenceType
                    ? $"_elem.{deserializeMethod}Into(bytes, {bitIndexVar}, {ctxArg}, reuseOnly)"
                    : $"_elem.{deserializeMethod}(bytes, {bitIndexVar}, {ctxArg})";
                sb.AppendLine($"            {bitIndexVar} += {call};");
                if (hasCtx) EmitDeserializeElementContextAfter(sb, ibsElem);
                if (!(reuseExisting && field.ListElementIsReferenceType))
                    sb.AppendLine(field.IsArray ? $"            {memberAccess}[_i] = _elem;" : $"            {memberAccess}.Add(_elem);");
            }
            else if (field.ListElementIsNested)
            {
                EmitNestedElementCreation(sb, field, memberAccess, elemTypeFullName, reuseExisting);
                if (hasCtx) EmitDeserializeElementContextBefore(sb, ibsElem, bitIndexVar);
                string call = reuseExisting && field.ListElementIsReferenceType
                    ? $"_elem.{deserializeMethod}Into(bytes, {bitIndexVar}, {ctxArg}, reuseOnly)"
                    : $"_elem.{deserializeMethod}(bytes, {bitIndexVar}, {ctxArg})";
                sb.AppendLine($"            {call};");
                if (hasCtx) EmitDeserializeElementContextAfter(sb, ibsElem);
                if (!(reuseExisting && field.ListElementIsReferenceType))
                    sb.AppendLine(field.IsArray ? $"            {memberAccess}[_i] = _elem;" : $"            {memberAccess}.Add(_elem);");
                sb.AppendLine($"            {bitIndexVar} += {elemBits};");
            }
            else
            {
                string elemRead = BuildListElementBitRead(field, helper, "bytes", bitIndexVar);
                sb.AppendLine(field.IsArray
                    ? $"            {memberAccess}[_i] = {elemRead};"
                    : $"            {memberAccess}.Add({elemRead});");
                sb.AppendLine($"            {bitIndexVar} += {elemBits};");
            }
            sb.AppendLine("        }");
        }

        string finalCountExpr = field.FixedCount.HasValue
            ? field.FixedCount.Value.ToString()
            : $"_listCount_{field.MemberName}";
        EmitCollectionFinalization(sb, field, memberAccess, finalCountExpr, reuseExisting);
    }

    private static void EmitListDeserializeByteLength(
        StringBuilder sb, BitFieldModel field, string helper, string memberAccess,
        string bitIndexVar, string offsetExpr,
        int elemBits, string elemTypeFullName, bool hasCtx, string ctxArg, string deserializeMethod,
        HashSet<string>? emittedWireLocals = null, bool reuseExisting = false)
    {
        var name = field.MemberName;
        var ibsElem = $"(global::BitSerializer.IBitSerializable)_elem";

        string wireExpr = ReadFieldExpr(emittedWireLocals, field.RelatedMemberName!);
        string budgetExpr = field.ValueConverterTypeFullName != null && field.ValueConverterHasDeserialize
            ? (field.ValueConverterDeserializeHasContext
                ? $"global::System.Convert.ToInt32({field.ValueConverterTypeFullName}.OnDeserializeConvert((object){wireExpr}, context))"
                : $"global::System.Convert.ToInt32({field.ValueConverterTypeFullName}.OnDeserializeConvert((object){wireExpr}))")
            : $"(int){wireExpr}";

        sb.AppendLine($"        int _budgetBytes_{name} = {budgetExpr};");
        sb.AppendLine($"        if (_budgetBytes_{name} < 0) global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Byte-length budget for '{name}' is negative ({{_budgetBytes_{name}}}).\");");
        sb.AppendLine($"        int _endBit_{name} = {offsetExpr} + _budgetBytes_{name} * 8;");
        sb.AppendLine($"        if (_endBit_{name} > bytes.Length * 8) global::BitSerializer.BitThrowHelper.ThrowNeedMoreData($\"Byte-length budget for '{name}' ({{_budgetBytes_{name}}} bytes) exceeds the remaining data ({{bytes.Length - (({offsetExpr}) >> 3)}} bytes).\");");
        sb.AppendLine($"        int {bitIndexVar} = {offsetExpr};");

        if (!field.ListElementIsNested && !field.ListElementIsManualBitSerializable)
        {
            sb.AppendLine($"        if ((_budgetBytes_{name} * 8) % {elemBits} != 0) global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Byte-length budget for '{name}' ({{_budgetBytes_{name}}} bytes) is not a multiple of the {elemBits}-bit element size.\");");
            sb.AppendLine($"        int _elemCount_{name} = (_budgetBytes_{name} * 8) / {elemBits};");
            EmitCollectionPreparation(sb, field, memberAccess, elemTypeFullName, $"_elemCount_{name}", reuseExisting);
            sb.AppendLine($"        for (int _i = 0; _i < _elemCount_{name}; _i++)");
            sb.AppendLine("        {");
            string elemRead = BuildListElementBitRead(field, helper, "bytes", bitIndexVar);
            sb.AppendLine(field.IsArray
                ? $"            {memberAccess}[_i] = {elemRead};"
                : $"            {memberAccess}.Add({elemRead});");
            sb.AppendLine($"            {bitIndexVar} += {elemBits};");
            sb.AppendLine("        }");
            EmitCollectionFinalization(sb, field, memberAccess, $"_elemCount_{name}", reuseExisting);
            return;
        }

        bool manualElem = field.ListElementIsManualBitSerializable;
        bool nestedDynamicElem = field.ListElementHasDynamicLength;
        bool isArray = field.IsArray;
        string collector = isArray ? $"_buf_{name}" : memberAccess;

        if (isArray && !reuseExisting)
            sb.AppendLine($"        var {collector} = new global::System.Collections.Generic.List<{elemTypeFullName}>();");
        else if (isArray)
        {
            sb.AppendLine($"        if ({memberAccess} == null) global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{name}\", 1);");
            sb.AppendLine($"        int _arrayIndex_{name} = 0;");
        }
        else
        {
            if (!reuseExisting)
                sb.AppendLine($"        {memberAccess} = new global::System.Collections.Generic.List<{elemTypeFullName}>();");
            else if (field.ListElementIsTypeParameter)
            {
                sb.AppendLine($"        if ({memberAccess} == null) global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{name}\", 1);");
                sb.AppendLine($"        int _listIndex_{name} = 0;");
                sb.AppendLine($"        if (typeof({elemTypeFullName}).IsValueType) {memberAccess}.Clear();");
            }
            else if (field.ListElementIsReferenceType)
            {
                sb.AppendLine($"        if ({memberAccess} == null) global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{name}\", 1);");
                sb.AppendLine($"        int _listIndex_{name} = 0;");
            }
            else
                EmitCollectionPreparation(sb, field, memberAccess, elemTypeFullName, "0", true);
        }

        sb.AppendLine($"        while ({bitIndexVar} < _endBit_{name})");
        sb.AppendLine("        {");

        if (field.ListElementIsTypeParameter)
        {
            if (reuseExisting)
            {
                string indexExpr = isArray ? $"_arrayIndex_{name}" : $"_listIndex_{name}";
                string lengthExpr = isArray ? $"{memberAccess}.Length" : $"{memberAccess}.Count";
                string sizeReason = isArray ? "has insufficient array length" : "has insufficient list count";
                sb.AppendLine($"            {elemTypeFullName} _elem;");
                sb.AppendLine($"            if (!typeof({elemTypeFullName}).IsValueType)");
                sb.AppendLine("            {");
                sb.AppendLine($"                if ({indexExpr} >= {lengthExpr}) global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{name}\", {indexExpr} + 1, \"{sizeReason}\");");
                sb.AppendLine($"                _elem = {memberAccess}[{indexExpr}];");
                sb.AppendLine($"                if (_elem == null) global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{name}\", {indexExpr} + 1, $\"contains a null reusable element at index {{{indexExpr}}}\");");
                sb.AppendLine("            }");
                sb.AppendLine("            else");
                sb.AppendLine("            {");
                sb.AppendLine($"                _elem = new {elemTypeFullName}();");
                sb.AppendLine("            }");
                sb.AppendLine($"            int _consumed_{name} = global::BitSerializer.BitSerializerDefaults.{deserializeMethod}IntoGeneric(ref _elem, bytes, {bitIndexVar}, {ctxArg}, reuseOnly);");
            }
            else
            {
                sb.AppendLine($"            {elemTypeFullName} _elem = new {elemTypeFullName}();");
                sb.AppendLine($"            int _consumed_{name} = global::BitSerializer.BitSerializerDefaults.{deserializeMethod}Generic(ref _elem, bytes, {bitIndexVar}, {ctxArg});");
            }

            sb.AppendLine($"            if (_consumed_{name} <= 0) global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Element at offset {{{bitIndexVar}}} in '{name}' reported 0 consumed bits; byte-length budget loop cannot advance (element type may be zero-sized or its Deserialize returned a non-positive value).\");");
            sb.AppendLine($"            if ({bitIndexVar} + _consumed_{name} > _endBit_{name}) global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Element at offset {{{bitIndexVar}}} in '{name}' overruns the {{_budgetBytes_{name}}}-byte budget.\");");
            sb.AppendLine($"            {bitIndexVar} += _consumed_{name};");

            if (reuseExisting)
            {
                string indexExpr = isArray ? $"_arrayIndex_{name}" : $"_listIndex_{name}";
                sb.AppendLine($"            if (!typeof({elemTypeFullName}).IsValueType)");
                sb.AppendLine($"                {indexExpr}++;");
                sb.AppendLine("            else");
                sb.AppendLine("            {");
                if (isArray)
                {
                    sb.AppendLine($"                if (_arrayIndex_{name} >= {memberAccess}.Length) global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{name}\", _arrayIndex_{name} + 1, \"has insufficient array length\");");
                    sb.AppendLine($"                {memberAccess}[_arrayIndex_{name}++] = _elem;");
                }
                else
                {
                    sb.AppendLine($"                if ({memberAccess}.Count >= {memberAccess}.Capacity) global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{name}\", {memberAccess}.Count + 1, \"has insufficient list capacity\");");
                    sb.AppendLine($"                {memberAccess}.Add(_elem);");
                }
                sb.AppendLine("            }");
            }
            else if (isArray)
                sb.AppendLine($"            {collector}.Add(_elem);");
            else
                sb.AppendLine($"            {memberAccess}.Add(_elem);");
        }
        else if (manualElem)
        {
            if (reuseExisting && field.ListElementIsReferenceType)
            {
                string indexExpr = isArray ? $"_arrayIndex_{name}" : $"_listIndex_{name}";
                string lengthExpr = isArray ? $"{memberAccess}.Length" : $"{memberAccess}.Count";
                string sizeReason = isArray ? "has insufficient array length" : "has insufficient list count";
                sb.AppendLine($"            if ({indexExpr} >= {lengthExpr}) global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{name}\", {indexExpr} + 1, \"{sizeReason}\");");
                sb.AppendLine($"            global::BitSerializer.IBitSerializable _elem = (global::BitSerializer.IBitSerializable){memberAccess}[{indexExpr}];");
                sb.AppendLine($"            if (_elem == null) global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{name}\", {indexExpr} + 1, $\"contains a null reusable element at index {{{indexExpr}}}\");");
            }
            else
                sb.AppendLine($"            global::BitSerializer.IBitSerializable _elem = new {elemTypeFullName}();");

            if (hasCtx) EmitDeserializeElementContextBefore(sb, "_elem", bitIndexVar);
            string manualCall = reuseExisting && field.ListElementIsReferenceType
                ? $"_elem.{deserializeMethod}Into(bytes, {bitIndexVar}, {ctxArg}, reuseOnly)"
                : $"_elem.{deserializeMethod}(bytes, {bitIndexVar}, {ctxArg})";
            sb.AppendLine($"            int _consumed_{name} = {manualCall};");
            sb.AppendLine($"            if (_consumed_{name} <= 0) global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Element at offset {{{bitIndexVar}}} in '{name}' reported 0 consumed bits; byte-length budget loop cannot advance (element type may be zero-sized or its Deserialize returned a non-positive value).\");");
            sb.AppendLine($"            if ({bitIndexVar} + _consumed_{name} > _endBit_{name}) global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Element at offset {{{bitIndexVar}}} in '{name}' overruns the {{_budgetBytes_{name}}}-byte budget.\");");
            sb.AppendLine($"            {bitIndexVar} += _consumed_{name};");
            if (hasCtx) EmitDeserializeElementContextAfter(sb, "_elem");

            if (reuseExisting && field.ListElementIsReferenceType)
                sb.AppendLine(isArray ? $"            _arrayIndex_{name}++;" : $"            _listIndex_{name}++;");
            else if (isArray && reuseExisting)
            {
                sb.AppendLine($"            if (_arrayIndex_{name} >= {memberAccess}.Length) global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{name}\", _arrayIndex_{name} + 1, \"has insufficient array length\");");
                sb.AppendLine($"            {memberAccess}[_arrayIndex_{name}++] = ({elemTypeFullName})_elem;");
            }
            else if (isArray)
                sb.AppendLine($"            {collector}.Add(({elemTypeFullName})_elem);");
            else
                sb.AppendLine($"            {memberAccess}.Add(({elemTypeFullName})_elem);");
        }
        else
        {
            if (reuseExisting && field.ListElementIsReferenceType)
            {
                string indexExpr = isArray ? $"_arrayIndex_{name}" : $"_listIndex_{name}";
                string lengthExpr = isArray ? $"{memberAccess}.Length" : $"{memberAccess}.Count";
                string sizeReason = isArray ? "has insufficient array length" : "has insufficient list count";
                sb.AppendLine($"            if ({indexExpr} >= {lengthExpr}) global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{name}\", {indexExpr} + 1, \"{sizeReason}\");");
                sb.AppendLine($"            var _elem = {memberAccess}[{indexExpr}];");
                sb.AppendLine($"            if (_elem == null) global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{name}\", {indexExpr} + 1, $\"contains a null reusable element at index {{{indexExpr}}}\");");
            }
            else
                sb.AppendLine($"            var _elem = new {elemTypeFullName}();");

            if (hasCtx) EmitDeserializeElementContextBefore(sb, ibsElem, bitIndexVar);

            if (nestedDynamicElem)
            {
                string call = reuseExisting && field.ListElementIsReferenceType
                    ? $"_elem.{deserializeMethod}Into(bytes, {bitIndexVar}, {ctxArg}, reuseOnly)"
                    : $"_elem.{deserializeMethod}(bytes, {bitIndexVar}, {ctxArg})";
                sb.AppendLine($"            int _consumed_{name} = {call};");
                sb.AppendLine($"            if (_consumed_{name} <= 0) global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Element at offset {{{bitIndexVar}}} in '{name}' reported 0 consumed bits; byte-length budget loop cannot advance.\");");
                sb.AppendLine($"            if ({bitIndexVar} + _consumed_{name} > _endBit_{name}) global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Element at offset {{{bitIndexVar}}} in '{name}' overruns the {{_budgetBytes_{name}}}-byte budget.\");");
                sb.AppendLine($"            {bitIndexVar} += _consumed_{name};");
            }
            else
            {
                sb.AppendLine($"            if ({bitIndexVar} + {elemBits} > _endBit_{name}) global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Element at offset {{{bitIndexVar}}} in '{name}' overruns the {{_budgetBytes_{name}}}-byte budget.\");");
                string call = reuseExisting && field.ListElementIsReferenceType
                    ? $"_elem.{deserializeMethod}Into(bytes, {bitIndexVar}, {ctxArg}, reuseOnly)"
                    : $"_elem.{deserializeMethod}(bytes, {bitIndexVar}, {ctxArg})";
                sb.AppendLine($"            {call};");
                sb.AppendLine($"            {bitIndexVar} += {elemBits};");
            }

            if (hasCtx) EmitDeserializeElementContextAfter(sb, ibsElem);

            if (reuseExisting && field.ListElementIsReferenceType)
                sb.AppendLine(isArray ? $"            _arrayIndex_{name}++;" : $"            _listIndex_{name}++;");
            else if (isArray && reuseExisting)
            {
                sb.AppendLine($"            if (_arrayIndex_{name} >= {memberAccess}.Length) global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{name}\", _arrayIndex_{name} + 1, \"has insufficient array length\");");
                sb.AppendLine($"            {memberAccess}[_arrayIndex_{name}++] = _elem;");
            }
            else if (isArray)
                sb.AppendLine($"            {collector}.Add(_elem);");
            else
                sb.AppendLine($"            {memberAccess}.Add(_elem);");
        }

        sb.AppendLine("        }");
        sb.AppendLine($"        if ({bitIndexVar} != _endBit_{name}) global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Byte-length budget for '{name}' left {{_endBit_{name} - {bitIndexVar}}} bit(s) of unread data.\");");

        if (reuseExisting && (isArray || field.ListElementIsReferenceType || field.ListElementIsTypeParameter))
        {
            string countExpr = isArray ? $"_arrayIndex_{name}" : $"_listIndex_{name}";
            EmitCollectionFinalization(sb, field, memberAccess, countExpr, true);
        }

        if (isArray && !reuseExisting)
            sb.AppendLine($"        {memberAccess} = {collector}.ToArray();");
    }

    private static string BuildListElementBitRead(BitFieldModel field, string helper, string srcSpan, string bitPosExpr)
    {
        int elemBits = field.ListElementBitLength;
        if (field.ListElementIsBool)
        {
            string wireT = SerializerEmitter.GetBitWireTypeName(elemBits);
            return $"({helper}.ValueLength<{wireT}>({srcSpan}, {bitPosExpr}, {elemBits}) != 0)";
        }
        if (field.ListElementIsFloatingPoint)
        {
            string unsignedT = SerializerEmitter.GetFloatUnsignedTypeName(field.ListElementTypeFullName!);
            return SerializerEmitter.GetBitsToFloatExpr(field.ListElementTypeFullName!, $"{helper}.ValueLength<{unsignedT}>({srcSpan}, {bitPosExpr}, {elemBits})");
        }
        return $"{helper}.ValueLength<{field.ListElementTypeFullName}>({srcSpan}, {bitPosExpr}, {elemBits})";
    }

    private static string BuildPrimitiveRead(BitFieldModel field, string helper, string typeName, string offsetExpr)
    {
        if (typeName == "bool")
        {
            string wireT = SerializerEmitter.GetBitWireTypeName(field.BitLength);
            return $"({BuildPrimitiveRead(field, helper, wireT, offsetExpr)} != 0)";
        }

        string requiredEnd = $"({offsetExpr}) + {field.BitLength}";
        string insufficient = $"{requiredEnd} > bytes.Length * 8";
        string needMore = $"throw new global::BitSerializer.BitSerializationNeedMoreDataException(\"Field '{field.MemberName}' requires {field.BitLength} bits.\")";

        if (SerializerEmitter.IsFloatingPointTypeName(typeName))
        {
            string unsignedT = SerializerEmitter.GetFloatUnsignedTypeName(typeName);
            string bitRead = SerializerEmitter.GetBitsToFloatExpr(typeName, $"{helper}.ValueLength<{unsignedT}>(bytes, {offsetExpr}, {field.BitLength})");
            if ((field.BitStartIndex & 7) != 0)
                return $"({insufficient} ? {needMore} : {bitRead})";
            string floatEndian = helper.Contains("LSB") ? "LittleEndian" : "BigEndian";
            string binMethod = SerializerEmitter.GetFloatBinaryMethodName(typeName);
            return $"({insufficient} ? {needMore} : ((({offsetExpr}) & 7) == 0 ? global::System.Buffers.Binary.BinaryPrimitives.Read{binMethod}{floatEndian}(bytes.Slice(({offsetExpr}) >> 3)) : {bitRead}))";
        }

        if ((field.BitStartIndex & 7) != 0 || (field.BitLength != 8 && field.BitLength != 16 && field.BitLength != 32 && field.BitLength != 64))
            return $"({insufficient} ? {needMore} : {helper}.ValueLength<{typeName}>(bytes, {offsetExpr}, {field.BitLength}))";

        string byteOffset = $"({offsetExpr}) >> 3";
        if (field.BitLength == 8)
            return $"({insufficient} ? {needMore} : ((({offsetExpr}) & 7) == 0 ? unchecked(({typeName})bytes[{byteOffset}]) : {helper}.ValueLength<{typeName}>(bytes, {offsetExpr}, {field.BitLength})))";

        string endian = helper.Contains("LSB") ? "LittleEndian" : "BigEndian";
        string methodType = field.BitLength == 16 ? "UInt16" : field.BitLength == 32 ? "UInt32" : "UInt64";
        return $"({insufficient} ? {needMore} : ((({offsetExpr}) & 7) == 0 ? unchecked(({typeName})global::System.Buffers.Binary.BinaryPrimitives.Read{methodType}{endian}(bytes.Slice({byteOffset}))) : {helper}.ValueLength<{typeName}>(bytes, {offsetExpr}, {field.BitLength})))";
    }

    private static void EmitCollectionPreparation(StringBuilder sb, BitFieldModel field, string memberAccess, string elementType, string countExpr, bool reuseExisting)
    {
        if (!reuseExisting)
        {
            if (field.IsArray)
                sb.AppendLine($"        {memberAccess} = new {elementType}[{countExpr}];");
            else
                sb.AppendLine($"        {memberAccess} = new global::System.Collections.Generic.List<{elementType}>({countExpr});");
            return;
        }

        if (field.IsArray)
        {
            sb.AppendLine($"        if ({memberAccess} == null || {memberAccess}.Length < {countExpr})");
            sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{field.MemberName}\", {countExpr}, \"has insufficient array length\");");
        }
        else if (field.ListElementIsTypeParameter)
        {
            sb.AppendLine($"        if (!typeof({elementType}).IsValueType)");
            sb.AppendLine("        {");
            sb.AppendLine($"            if ({memberAccess} == null || {memberAccess}.Count < {countExpr})");
            sb.AppendLine($"                global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{field.MemberName}\", {countExpr}, \"has insufficient list count\");");
            sb.AppendLine("        }");
            sb.AppendLine("        else");
            sb.AppendLine("        {");
            sb.AppendLine($"            if ({memberAccess} == null || {memberAccess}.Capacity < {countExpr})");
            sb.AppendLine($"                global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{field.MemberName}\", {countExpr}, \"has insufficient list capacity\");");
            sb.AppendLine($"            {memberAccess}.Clear();");
            sb.AppendLine("        }");
        }
        else
        {
            string capacityProperty = field.ListElementIsNested && field.ListElementIsReferenceType ? "Count" : "Capacity";
            sb.AppendLine($"        if ({memberAccess} == null || {memberAccess}.{capacityProperty} < {countExpr})");
            string reason = capacityProperty == "Count" ? "has insufficient list count" : "has insufficient list capacity";
            sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{field.MemberName}\", {countExpr}, \"{reason}\");");
            if (!(field.ListElementIsNested && field.ListElementIsReferenceType))
                sb.AppendLine($"        {memberAccess}.Clear();");
        }
    }

    private static void EmitCollectionFinalization(StringBuilder sb, BitFieldModel field, string memberAccess, string countExpr, bool reuseExisting)
    {
        if (!reuseExisting)
            return;

        if (field.IsArray)
            sb.AppendLine($"        if ({memberAccess}.Length > {countExpr}) global::System.Array.Clear({memberAccess}, {countExpr}, {memberAccess}.Length - ({countExpr}));");
        else if (field.ListElementIsTypeParameter)
            sb.AppendLine($"        if (!typeof({field.ListElementTypeFullName}).IsValueType && {memberAccess}.Count > {countExpr}) {memberAccess}.RemoveRange({countExpr}, {memberAccess}.Count - ({countExpr}));");
        else if (field.ListElementIsReferenceType)
            sb.AppendLine($"        if ({memberAccess}.Count > {countExpr}) {memberAccess}.RemoveRange({countExpr}, {memberAccess}.Count - ({countExpr}));");
    }

    private static void EmitNestedElementCreation(StringBuilder sb, BitFieldModel field, string memberAccess, string elementType, bool reuseExisting)
    {
        if (reuseExisting && field.ListElementIsReferenceType)
        {
            sb.AppendLine($"            var _elem = {memberAccess}[_i];");
            sb.AppendLine($"            if (_elem == null) global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{field.MemberName}\", _i + 1, $\"contains a null reusable element at index {{_i}}\");");
        }
        else
        {
            sb.AppendLine($"            var _elem = new {elementType}();");
        }
    }

    private static void EmitManualElementCreation(StringBuilder sb, BitFieldModel field, string memberAccess, string elementType, bool reuseExisting)
    {
        if (reuseExisting && field.ListElementIsReferenceType)
        {
            sb.AppendLine($"            global::BitSerializer.IBitSerializable _elem = (global::BitSerializer.IBitSerializable){memberAccess}[_i];");
            sb.AppendLine($"            if (_elem == null) global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{field.MemberName}\", _i + 1, $\"contains a null reusable element at index {{_i}}\");");
        }
        else
            sb.AppendLine($"            global::BitSerializer.IBitSerializable _elem = new {elementType}();");
    }

    private static void EmitDeserializeElementContextBefore(StringBuilder sb, string elemIbsExpr, string elemBitOffsetExpr, string srcSpan = "bytes", string indent = "            ")
    {
        sb.AppendLine($"{indent}int _elemBitOff = {elemBitOffsetExpr};");
        sb.AppendLine($"{indent}var _elemCtx = ({elemIbsExpr}).DeserializeContext();");
        sb.AppendLine($"{indent}({elemIbsExpr}).BeforeDeserialize(_elemCtx, {srcSpan}.Slice(_elemBitOff >> 3));");
    }

    private static void EmitDeserializeElementContextAfter(StringBuilder sb, string elemIbsExpr, string srcSpan = "bytes", string indent = "            ")
    {
        sb.AppendLine($"{indent}({elemIbsExpr}).AfterDeserialize(_elemCtx, {srcSpan}.Slice(_elemBitOff >> 3));");
    }

    private static void EmitPolymorphicDeserialize(StringBuilder sb, BitFieldModel field, string helper, string memberAccess, string bitOrder, string offsetExpr, string? bitIndexVar = null, HashSet<string>? emittedWireLocals = null, bool reuseExisting = false)
    {
        var deserializeMethod = $"Deserialize{bitOrder}";

        if (bitIndexVar != null)
            sb.AppendLine($"        int {bitIndexVar} = {offsetExpr};");

        string discriminatorExpr = ReadFieldExpr(emittedWireLocals, field.RelatedMemberName!);
        sb.AppendLine($"        switch ((int)({discriminatorExpr}))");
        sb.AppendLine("        {");
        foreach (var mapping in field.PolyMappings!)
        {
            sb.AppendLine($"            case {mapping.TypeId}:");
            sb.AppendLine("            {");
            if (reuseExisting)
            {
                sb.AppendLine($"                if ({memberAccess} is not {mapping.ConcreteTypeFullName} _poly)");
                sb.AppendLine("                {");
                sb.AppendLine($"                    if (reuseOnly) global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{field.MemberName}\", 1);");
                sb.AppendLine($"                    _poly = new {mapping.ConcreteTypeFullName}();");
                sb.AppendLine("                }");
            }
            else
                sb.AppendLine($"                var _poly = new {mapping.ConcreteTypeFullName}();");

            string call = reuseExisting
                ? $"_poly.{deserializeMethod}Into(bytes, {offsetExpr}, context, reuseOnly)"
                : $"_poly.{deserializeMethod}(bytes, {offsetExpr}, context)";
            if (bitIndexVar != null)
                sb.AppendLine($"                {bitIndexVar} += {call};");
            else
                sb.AppendLine($"                {call};");
            sb.AppendLine($"                {memberAccess} = _poly;");
            sb.AppendLine("                break;");
            sb.AppendLine("            }");
        }
        sb.AppendLine("            default:");
        sb.AppendLine($"                global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"No polymorphic type mapping found for discriminator value '{{(int)({discriminatorExpr})}}'\");");
        sb.AppendLine("                break;");
        sb.AppendLine("        }");

        if (field.SecondaryRelatedMemberName != null && field.SecondaryRelationKind == 1 && bitIndexVar != null)
        {
            var name = field.MemberName;
            string carrierExpr = ReadFieldExpr(emittedWireLocals, field.SecondaryRelatedMemberName);
            string byteLenExpr = field.SecondaryRelatedFieldTypeName != null
                ? $"(long)({UnsignedTwinOf(field.SecondaryRelatedFieldTypeName)})({carrierExpr})"
                : $"(long)({carrierExpr})";
            sb.AppendLine($"        long _polyWire_{name} = {byteLenExpr};");
            string bytesExpr = field.SecondaryValueConverterTypeFullName != null && field.SecondaryValueConverterHasDeserialize
                ? (field.SecondaryValueConverterDeserializeHasContext
                    ? $"global::System.Convert.ToInt64({field.SecondaryValueConverterTypeFullName}.OnDeserializeConvert((object)_polyWire_{name}, context))"
                    : $"global::System.Convert.ToInt64({field.SecondaryValueConverterTypeFullName}.OnDeserializeConvert((object)_polyWire_{name}))")
                : $"_polyWire_{name}";
            sb.AppendLine($"        long _polyDeclaredBits_{name} = ({bytesExpr}) * 8;");
            sb.AppendLine($"        if (({bitIndexVar} - ({offsetExpr})) != _polyDeclaredBits_{name})");
            sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Polymorphic '{name}' deserialized {{({bitIndexVar} - ({offsetExpr}))}} bits but the byte-length field '{field.SecondaryRelatedMemberName}' declared {{_polyDeclaredBits_{name}}} bits. The wire payload size does not match the declared byte budget.\");");
        }
    }

    private static void EmitFixedStringDeserialize(StringBuilder sb, BitFieldModel field, string helper, string memberAccess, string offsetExpr)
    {
        int byteLen = field.FixedStringByteLength;
        var name = field.MemberName;

        sb.AppendLine("        {");
        sb.AppendLine($"            if ((({offsetExpr}) & 7) != 0)");
        sb.AppendLine($"                global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Fixed string '{name}' requires a byte-aligned absolute bit offset on Deserialize, but got {{({offsetExpr}) & 7}} extra bits past the byte boundary.\");");
        sb.AppendLine($"            if (({offsetExpr}) + {byteLen * 8} > bytes.Length * 8) global::BitSerializer.BitThrowHelper.ThrowNeedMoreData(\"Fixed string '{name}' is shorter than its {byteLen}-byte field.\");");
        sb.AppendLine($"            var _strBytes_{name} = global::System.MemoryExtensions.TrimEnd(bytes.Slice(({offsetExpr}) >> 3, {byteLen}), (byte){field.FixedStringPadding});");
        sb.AppendLine($"            {memberAccess} = global::BitSerializer.BitStringHelper.Decode(_strBytes_{name}, {GetBitStringEncodingExpression(field.StringEncodingName)});");
        sb.AppendLine("        }");
    }

    private static void EmitTerminatedStringDeserialize(StringBuilder sb, BitFieldModel field, string helper, string memberAccess, string bitIndexVar, string offsetExpr)
    {
        var name = field.MemberName;

        sb.AppendLine($"        if ((({offsetExpr}) & 7) != 0)");
        sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Terminated string '{name}' requires a byte-aligned absolute bit offset on Deserialize, but got {{({offsetExpr}) & 7}} extra bits past the byte boundary.\");");
        sb.AppendLine($"        int _strByteOffset_{name} = ({offsetExpr}) >> 3;");
        sb.AppendLine($"        if (_strByteOffset_{name} > bytes.Length) global::BitSerializer.BitThrowHelper.ThrowNeedMoreData(\"Terminated string '{name}' starts beyond the available data.\");");
        sb.AppendLine($"        int _strTerminator_{name} = global::System.MemoryExtensions.IndexOf(bytes.Slice(_strByteOffset_{name}), (byte)0);");
        sb.AppendLine($"        if (_strTerminator_{name} < 0) global::BitSerializer.BitThrowHelper.ThrowNeedMoreData(\"Terminated string '{name}' has no terminator.\");");
        sb.AppendLine($"        {memberAccess} = global::BitSerializer.BitStringHelper.Decode(bytes.Slice(_strByteOffset_{name}, _strTerminator_{name}), {GetBitStringEncodingExpression(field.StringEncodingName)});");
        sb.AppendLine($"        int {bitIndexVar} = {offsetExpr} + (_strTerminator_{name} + 1) * 8;");
    }

    private static void EmitLengthPrefixStringDeserialize(StringBuilder sb, BitFieldModel field, string helper, string memberAccess, string bitIndexVar, string offsetExpr)
    {
        var name = field.MemberName;
        int lengthBits = field.LengthPrefixBits;
        string lenType = lengthBits == 8 ? "byte" : lengthBits == 16 ? "ushort" : "uint";

        sb.AppendLine($"        if ((({offsetExpr}) & 7) != 0)");
        sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Length-prefix string '{name}' requires a byte-aligned absolute bit offset on Deserialize, but got {{({offsetExpr}) & 7}} extra bits past the byte boundary.\");");

        sb.AppendLine($"        if (({offsetExpr}) + {lengthBits} > bytes.Length * 8) global::BitSerializer.BitThrowHelper.ThrowNeedMoreData(\"Length-prefix string '{name}' is missing its {lengthBits}-bit prefix.\");");
        sb.AppendLine($"        long _strLenRaw_{name} = (long){helper}.ValueLength<{lenType}>(bytes, {offsetExpr}, {lengthBits});");
        sb.AppendLine($"        long _strRemBits_{name} = (long)bytes.Length * 8 - ({offsetExpr} + {lengthBits});");
        sb.AppendLine($"        if (_strLenRaw_{name} * 8 > _strRemBits_{name})");
        sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowNeedMoreData($\"Length-prefix string '{name}' declares {{_strLenRaw_{name}}} bytes, but only {{(global::System.Math.Max(0, _strRemBits_{name} / 8))}} bytes remain in the buffer after the {lengthBits}-bit length prefix.\");");
        if (field.LengthPrefixMaxBytes > 0)
        {
            sb.AppendLine($"        if (_strLenRaw_{name} > {field.LengthPrefixMaxBytes})");
            sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Length-prefix string '{name}' declares {{_strLenRaw_{name}}} bytes, exceeding the declared MaxBytes = {field.LengthPrefixMaxBytes} cap.\");");
        }
        sb.AppendLine($"        int _strLen_{name} = (int)_strLenRaw_{name};");
        sb.AppendLine($"        {memberAccess} = global::BitSerializer.BitStringHelper.Decode(bytes.Slice((({offsetExpr}) + {lengthBits}) >> 3, _strLen_{name}), {GetBitStringEncodingExpression(field.StringEncodingName)});");
        sb.AppendLine($"        int {bitIndexVar} = {offsetExpr} + {lengthBits} + _strLen_{name} * 8;");
    }

    private static void EmitNestedByteLengthRead(StringBuilder sb, BitFieldModel field, string helper, string memberAccess, string bitIndexVar, string offsetExpr, string methodName, string nestedCallExpr, HashSet<string>? emittedWireLocals = null, bool reuseExisting = false, bool hasOwnContext = false)
    {
        EmitNestedByteLengthSetup(sb, field, offsetExpr, emittedWireLocals);
        sb.AppendLine($"        int _ncons_{field.MemberName} = 0;");
        if (field.NestedIsReferenceType)
        {
            sb.AppendLine($"        if (_nbudgetBytes_{field.MemberName} == 0) {{ {memberAccess} = null; }}");
            sb.AppendLine("        else");
            sb.AppendLine("        {");
            if (reuseExisting)
                sb.AppendLine($"            if ({memberAccess} == null) global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{field.MemberName}\", 1);");
            if (hasOwnContext)
            {
                sb.AppendLine($"            int _nestedBitOff_{field.MemberName} = {offsetExpr};");
                sb.AppendLine($"            var _nestedCtx_{field.MemberName} = ((global::BitSerializer.IBitSerializable){memberAccess}).DeserializeContext();");
                sb.AppendLine($"            ((global::BitSerializer.IBitSerializable){memberAccess}).BeforeDeserialize(_nestedCtx_{field.MemberName}, bytes.Slice(_nestedBitOff_{field.MemberName} >> 3));");
            }
            sb.AppendLine($"            _ncons_{field.MemberName} = {nestedCallExpr};");
            if (hasOwnContext)
                sb.AppendLine($"            ((global::BitSerializer.IBitSerializable){memberAccess}).AfterDeserialize(_nestedCtx_{field.MemberName}, bytes.Slice(_nestedBitOff_{field.MemberName} >> 3));");
            sb.AppendLine("        }");
        }
        else
        {
            if (hasOwnContext)
            {
                sb.AppendLine($"        int _nestedBitOff_{field.MemberName} = {offsetExpr};");
                sb.AppendLine($"        var _nestedCtx_{field.MemberName} = ((global::BitSerializer.IBitSerializable){memberAccess}).DeserializeContext();");
                sb.AppendLine($"        ((global::BitSerializer.IBitSerializable){memberAccess}).BeforeDeserialize(_nestedCtx_{field.MemberName}, bytes.Slice(_nestedBitOff_{field.MemberName} >> 3));");
            }
            sb.AppendLine($"        _ncons_{field.MemberName} = {nestedCallExpr};");
            if (hasOwnContext)
                sb.AppendLine($"        ((global::BitSerializer.IBitSerializable){memberAccess}).AfterDeserialize(_nestedCtx_{field.MemberName}, bytes.Slice(_nestedBitOff_{field.MemberName} >> 3));");
        }
        EmitNestedByteLengthVerify(sb, field, bitIndexVar, offsetExpr);
    }

    private static void EmitNestedByteLengthReadInterface(StringBuilder sb, BitFieldModel field, string bitIndexVar, string offsetExpr, string methodName, string interfaceLocal, string ctxArg, HashSet<string>? emittedWireLocals = null, bool reuseExisting = false, bool hasOwnContext = false)
    {
        EmitNestedByteLengthSetup(sb, field, offsetExpr, emittedWireLocals);
        sb.AppendLine($"        int _ncons_{field.MemberName} = 0;");
        sb.AppendLine($"        if (_nbudgetBytes_{field.MemberName} > 0)");
        sb.AppendLine("        {");
        if (reuseExisting)
            sb.AppendLine($"            if ({interfaceLocal} == null) global::BitSerializer.BitThrowHelper.ThrowCapacity(\"{field.MemberName}\", 1);");
        if (hasOwnContext)
        {
            ctxArg = $"_nestedCtx_{field.MemberName}";
            sb.AppendLine($"            int _nestedBitOff_{field.MemberName} = {offsetExpr};");
            sb.AppendLine($"            var {ctxArg} = {interfaceLocal}!.DeserializeContext();");
            sb.AppendLine($"            {interfaceLocal}.BeforeDeserialize({ctxArg}, bytes.Slice(_nestedBitOff_{field.MemberName} >> 3));");
        }
        string call = reuseExisting
            ? $"{interfaceLocal}!.{methodName}Into(bytes, {offsetExpr}, {ctxArg}, reuseOnly)"
            : $"{interfaceLocal}!.{methodName}(bytes, {offsetExpr}, {ctxArg})";
        sb.AppendLine($"            _ncons_{field.MemberName} = {call};");
        if (hasOwnContext)
            sb.AppendLine($"            {interfaceLocal}.AfterDeserialize({ctxArg}, bytes.Slice(_nestedBitOff_{field.MemberName} >> 3));");
        sb.AppendLine("        }");
        EmitNestedByteLengthVerify(sb, field, bitIndexVar, offsetExpr);
    }

    private static void EmitNestedByteLengthSetup(StringBuilder sb, BitFieldModel field, string offsetExpr, HashSet<string>? emittedWireLocals = null)
    {
        var name = field.MemberName;
        sb.AppendLine($"        long _nwireRaw_{name} = global::System.Convert.ToInt64({ReadFieldExpr(emittedWireLocals, field.RelatedMemberName!)});");
        string bytesExpr = field.ValueConverterTypeFullName != null && field.ValueConverterHasDeserialize
            ? (field.ValueConverterDeserializeHasContext
                ? $"global::System.Convert.ToInt64({field.ValueConverterTypeFullName}.OnDeserializeConvert((object)_nwireRaw_{name}, context))"
                : $"global::System.Convert.ToInt64({field.ValueConverterTypeFullName}.OnDeserializeConvert((object)_nwireRaw_{name}))")
            : $"_nwireRaw_{name}";
        sb.AppendLine($"        long _nbudgetBytes_{name} = {bytesExpr};");
        sb.AppendLine($"        long _nbudgetRemBits_{name} = (long)bytes.Length * 8 - ({offsetExpr});");
        sb.AppendLine($"        if (_nbudgetBytes_{name} < 0)");
        sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Nested '{name}' has a negative byte budget ({{_nbudgetBytes_{name}}}) from field '{field.RelatedMemberName}'.\");");
        sb.AppendLine($"        if (_nbudgetBytes_{name} > _nbudgetRemBits_{name} / 8)");
        sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowNeedMoreData($\"Nested '{name}' declares {{_nbudgetBytes_{name}}} bytes (from field '{field.RelatedMemberName}'), but only {{_nbudgetRemBits_{name} / 8}} bytes remain in the buffer.\");");
    }

    private static void EmitNestedByteLengthVerify(StringBuilder sb, BitFieldModel field, string bitIndexVar, string offsetExpr)
    {
        var name = field.MemberName;
        sb.AppendLine($"        if ((long)_ncons_{name} != _nbudgetBytes_{name} * 8)");
        sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Nested '{name}' consumed {{_ncons_{name}}} bits but the length field '{field.RelatedMemberName}' declared {{_nbudgetBytes_{name} * 8}} bits. The nested type's serialized layout must match the declared byte budget exactly.\");");
        sb.AppendLine($"        int {bitIndexVar} = {offsetExpr} + _ncons_{name};");
    }

    private static void EmitLengthFieldStringDeserialize(StringBuilder sb, BitFieldModel field, string helper, string memberAccess, string bitIndexVar, string offsetExpr, HashSet<string>? emittedWireLocals = null)
    {
        var name = field.MemberName;

        sb.AppendLine($"        if ((({offsetExpr}) & 7) != 0)");
        sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Length-field string '{name}' requires a byte-aligned absolute bit offset on Deserialize, but got {{({offsetExpr}) & 7}} extra bits past the byte boundary.\");");

        string unsignedTwin = UnsignedTwinOf(field.LengthFieldTypeName);
        sb.AppendLine($"        long _lfsLenRaw_{name} = (long)({unsignedTwin})({ReadFieldExpr(emittedWireLocals, field.LengthFieldMemberName!)});");
        sb.AppendLine($"        long _lfsRemBits_{name} = (long)bytes.Length * 8 - ({offsetExpr});");
        sb.AppendLine($"        if (_lfsLenRaw_{name} * 8 > _lfsRemBits_{name})");
        sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowNeedMoreData($\"Length-field string '{name}' declares {{_lfsLenRaw_{name}}} bytes (from field '{field.LengthFieldMemberName}'), but only {{(global::System.Math.Max(0, _lfsRemBits_{name} / 8))}} bytes remain in the buffer.\");");

        if (field.LengthFieldMaxBytes > 0)
        {
            sb.AppendLine($"        if (_lfsLenRaw_{name} > {field.LengthFieldMaxBytes})");
            sb.AppendLine($"            global::BitSerializer.BitThrowHelper.ThrowInvalidData($\"Length-field string '{name}' declares {{_lfsLenRaw_{name}}} bytes, exceeding the declared MaxBytes = {field.LengthFieldMaxBytes} cap.\");");
        }

        sb.AppendLine($"        int _lfsLen_{name} = (int)_lfsLenRaw_{name};");
        sb.AppendLine($"        {memberAccess} = global::BitSerializer.BitStringHelper.Decode(bytes.Slice(({offsetExpr}) >> 3, _lfsLen_{name}), {GetBitStringEncodingExpression(field.StringEncodingName)});");
        sb.AppendLine($"        int {bitIndexVar} = {offsetExpr} + _lfsLen_{name} * 8;");
    }

    private static string GetBitStringEncodingExpression(string encodingName)
        => encodingName == "UTF8"
            ? "global::BitSerializer.BitStringEncoding.UTF8"
            : "global::BitSerializer.BitStringEncoding.ASCII";

    private static void EmitDeserializeConverter(StringBuilder sb, BitFieldModel field, string memberAccess)
    {
        if (field.ValueConverterTypeFullName == null || !field.ValueConverterHasDeserialize) return;
        if (field.IsList && field.RelationKind == 1) return;
        var convertCall = field.ValueConverterIsStronglyTyped
            ? field.ValueConverterIsContextTyped
                ? $"{field.ValueConverterTypeFullName}.OnDeserializeConvert({memberAccess}, ({field.ValueConverterContextTypeFullName})context!)"
                : $"{field.ValueConverterTypeFullName}.OnDeserializeConvert({memberAccess})"
            : field.ValueConverterDeserializeHasContext
                ? $"{field.ValueConverterTypeFullName}.OnDeserializeConvert((object){memberAccess}, context)"
                : $"{field.ValueConverterTypeFullName}.OnDeserializeConvert((object){memberAccess})";
        sb.AppendLine($"        {memberAccess} = ({field.MemberTypeFullName}){convertCall};");
    }

    private static string BuildEndBitExpr(TypeModel model, string baseBitExpr, string? runtimeOffsetVar, int runtimeStaticEnd)
    {
        if (runtimeOffsetVar is null)
            return baseBitExpr == "0" ? model.TotalBitLength.ToString() : $"({baseBitExpr} + {model.TotalBitLength})";
        int trailingBits = model.TotalBitLength - runtimeStaticEnd;
        return trailingBits > 0 ? $"({runtimeOffsetVar} + {trailingBits})" : runtimeOffsetVar;
    }

    private static string ResolveFieldHelper(string outerHelper, int fieldEndian)
    {
        return fieldEndian switch
        {
            1 => "global::BitSerializer.BitHelperMSB",
            2 => "global::BitSerializer.BitHelperLSB",
            _ => outerHelper,
        };
    }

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
