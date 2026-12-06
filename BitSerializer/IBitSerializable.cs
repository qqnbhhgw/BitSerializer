#nullable enable

using System.Buffers;
using System.Runtime.CompilerServices;

namespace BitSerializer;

public interface IBitSerializable
{
    int SerializeLSB(Span<byte> bytes, int bitOffset);
    int SerializeMSB(Span<byte> bytes, int bitOffset);
    int DeserializeLSB(ReadOnlySpan<byte> bytes, int bitOffset);
    int DeserializeMSB(ReadOnlySpan<byte> bytes, int bitOffset);
    int GetTotalBitLength();
    int SerializeLSB(Span<byte> bytes, int bitOffset, object? context) => SerializeLSB(bytes, bitOffset);
    int SerializeMSB(Span<byte> bytes, int bitOffset, object? context) => SerializeMSB(bytes, bitOffset);
    int DeserializeLSB(ReadOnlySpan<byte> bytes, int bitOffset, object? context) => DeserializeLSB(bytes, bitOffset);
    int DeserializeMSB(ReadOnlySpan<byte> bytes, int bitOffset, object? context) => DeserializeMSB(bytes, bitOffset);
    int DeserializeLSBInto(ReadOnlySpan<byte> bytes, int bitOffset, object? context, bool reuseOnly)
        => DeserializeLSB(bytes, bitOffset, context);
    int DeserializeMSBInto(ReadOnlySpan<byte> bytes, int bitOffset, object? context, bool reuseOnly)
        => DeserializeMSB(bytes, bitOffset, context);

    /// <summary>
    /// Single-dispatch fast entry points overridden by source-generated [BitSerialize] types.
    /// Manual IBitSerializable implementations inherit these default implementations automatically.
    /// </summary>
    OperationStatus TrySerializeLSB(Span<byte> destination, out int bytesWritten)
        => BitSerializerDefaults.TrySerializeLSB(this, destination, out bytesWritten);

    OperationStatus TrySerializeMSB(Span<byte> destination, out int bytesWritten)
        => BitSerializerDefaults.TrySerializeMSB(this, destination, out bytesWritten);

    void SerializeSpanLSB(Span<byte> destination)
        => BitSerializerDefaults.SerializeSpanLSB(this, destination);

    void SerializeSpanMSB(Span<byte> destination)
        => BitSerializerDefaults.SerializeSpanMSB(this, destination);

    byte[] SerializeArrayLSB()
        => BitSerializerDefaults.SerializeArrayLSB(this);

    byte[] SerializeArrayMSB()
        => BitSerializerDefaults.SerializeArrayMSB(this);

    OperationStatus TryDeserializeLSBInto(ReadOnlySpan<byte> source, int bitOffset, object? context, bool reuseOnly, out int bitsConsumed)
        => BitSerializerDefaults.TryDeserializeLSBInto(this, source, bitOffset, context, reuseOnly, out bitsConsumed);

    OperationStatus TryDeserializeMSBInto(ReadOnlySpan<byte> source, int bitOffset, object? context, bool reuseOnly, out int bitsConsumed)
        => BitSerializerDefaults.TryDeserializeMSBInto(this, source, bitOffset, context, reuseOnly, out bitsConsumed);

    OperationStatus TryDeserializeLSB(ReadOnlySpan<byte> source, out int bytesConsumed)
        => BitSerializerDefaults.TryDeserializeLSB(this, source, out bytesConsumed);

    OperationStatus TryDeserializeMSB(ReadOnlySpan<byte> source, out int bytesConsumed)
        => BitSerializerDefaults.TryDeserializeMSB(this, source, out bytesConsumed);

    void DeserializeRootLSB(ReadOnlySpan<byte> source)
        => BitSerializerDefaults.DeserializeRootLSB(this, source);

    void DeserializeRootMSB(ReadOnlySpan<byte> source)
        => BitSerializerDefaults.DeserializeRootMSB(this, source);

    /// <summary>
    /// 返回序列化上下文对象，传递给嵌套类型的序列化方法和值转换器。
    /// 上下文仅用于辅助序列化逻辑（如值转换），不应改变总位长度。
    /// </summary>
    object? SerializeContext() => null;

    /// <summary>
    /// 序列化前回调。不应改变总位长度。
    /// </summary>
    void BeforeSerialize(object? serializeContext, Span<byte> afterSerializedBytes)
    {
    }

    /// <summary>
    /// 序列化后回调。不应改变总位长度。
    /// </summary>
    void AfterSerialize(object? serializeContext, Span<byte> afterSerializedBytes)
    {
    }

    /// <summary>
    /// 返回反序列化上下文对象，传递给嵌套类型的反序列化方法和值转换器。
    /// 上下文仅用于辅助反序列化逻辑（如值转换），不应改变总位长度。
    /// </summary>
    object? DeserializeContext() => null;

    /// <summary>
    /// 反序列化前回调。不应改变总位长度。
    /// </summary>
    void BeforeDeserialize(object? deserializeContext, ReadOnlySpan<byte> bytes)
    {
    }

    /// <summary>
    /// 反序列化后回调。不应改变总位长度。
    /// </summary>
    void AfterDeserialize(object? deserializeContext, ReadOnlySpan<byte> bytes)
    {
    }
}

/// <summary>
/// Marker interface implemented by source-generated [BitSerialize] types.
/// </summary>
[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
public interface IBitSerializableGenerated : IBitSerializable
{
}

[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
public static class BitSerializerDefaults
{
    public static OperationStatus TrySerializeLSB(IBitSerializable obj, Span<byte> destination, out int bytesWritten)
    {
        int requiredBytes = (obj.GetTotalBitLength() + 7) >> 3;
        bytesWritten = 0;
        if (destination.Length < requiredBytes)
            return OperationStatus.DestinationTooSmall;

        var target = destination[..requiredBytes];
        target.Clear();
        var ctx = obj.SerializeContext();
        obj.BeforeSerialize(ctx, target);
        int bitsWritten = obj.SerializeLSB(target, 0, ctx);
        obj.AfterSerialize(ctx, target);
        if (bitsWritten < 0 || bitsWritten > (long)target.Length * 8)
            BitThrowHelper.ThrowInvalidOperation($"Serializer returned {bitsWritten} bits for a {target.Length}-byte destination.");
        bytesWritten = (bitsWritten + 7) >> 3;
        return OperationStatus.Done;
    }

    public static OperationStatus TrySerializeMSB(IBitSerializable obj, Span<byte> destination, out int bytesWritten)
    {
        int requiredBytes = (obj.GetTotalBitLength() + 7) >> 3;
        bytesWritten = 0;
        if (destination.Length < requiredBytes)
            return OperationStatus.DestinationTooSmall;

        var target = destination[..requiredBytes];
        target.Clear();
        var ctx = obj.SerializeContext();
        obj.BeforeSerialize(ctx, target);
        int bitsWritten = obj.SerializeMSB(target, 0, ctx);
        obj.AfterSerialize(ctx, target);
        if (bitsWritten < 0 || bitsWritten > (long)target.Length * 8)
            BitThrowHelper.ThrowInvalidOperation($"Serializer returned {bitsWritten} bits for a {target.Length}-byte destination.");
        bytesWritten = (bitsWritten + 7) >> 3;
        return OperationStatus.Done;
    }

    public static void SerializeSpanLSB(IBitSerializable obj, Span<byte> bytes)
    {
        int requiredBytes = (obj.GetTotalBitLength() + 7) >> 3;
        if (bytes.Length < requiredBytes)
            BitThrowHelper.ThrowArgumentException($"Destination requires at least {requiredBytes} bytes.", nameof(bytes));
        bytes[..requiredBytes].Clear();
        var ctx = obj.SerializeContext();
        obj.BeforeSerialize(ctx, bytes);
        obj.SerializeLSB(bytes, 0, ctx);
        obj.AfterSerialize(ctx, bytes);
    }

    public static void SerializeSpanMSB(IBitSerializable obj, Span<byte> bytes)
    {
        int requiredBytes = (obj.GetTotalBitLength() + 7) >> 3;
        if (bytes.Length < requiredBytes)
            BitThrowHelper.ThrowArgumentException($"Destination requires at least {requiredBytes} bytes.", nameof(bytes));
        bytes[..requiredBytes].Clear();
        var ctx = obj.SerializeContext();
        obj.BeforeSerialize(ctx, bytes);
        obj.SerializeMSB(bytes, 0, ctx);
        obj.AfterSerialize(ctx, bytes);
    }

    public static byte[] SerializeArrayLSB(IBitSerializable obj)
    {
        int requiredBytes = (obj.GetTotalBitLength() + 7) >> 3;
        var bytes = new byte[requiredBytes];
        var ctx = obj.SerializeContext();
        obj.BeforeSerialize(ctx, bytes);
        int bitsWritten = obj.SerializeLSB(bytes, 0, ctx);
        obj.AfterSerialize(ctx, bytes);
        if (bitsWritten < 0 || bitsWritten > (long)bytes.Length * 8)
            BitThrowHelper.ThrowInvalidOperation($"Serializer returned {bitsWritten} bits for a {bytes.Length}-byte destination.");
        return bytes;
    }

    public static byte[] SerializeArrayMSB(IBitSerializable obj)
    {
        int requiredBytes = (obj.GetTotalBitLength() + 7) >> 3;
        var bytes = new byte[requiredBytes];
        var ctx = obj.SerializeContext();
        obj.BeforeSerialize(ctx, bytes);
        int bitsWritten = obj.SerializeMSB(bytes, 0, ctx);
        obj.AfterSerialize(ctx, bytes);
        if (bitsWritten < 0 || bitsWritten > (long)bytes.Length * 8)
            BitThrowHelper.ThrowInvalidOperation($"Serializer returned {bitsWritten} bits for a {bytes.Length}-byte destination.");
        return bytes;
    }

    public static OperationStatus TryDeserializeLSBInto(IBitSerializable obj, ReadOnlySpan<byte> source, int bitOffset, object? context, bool reuseOnly, out int bitsConsumed)
    {
        bitsConsumed = 0;
        try
        {
            bitsConsumed = obj.DeserializeLSBInto(source, bitOffset, context, reuseOnly);
            return OperationStatus.Done;
        }
        catch (BitSerializationCapacityException)
        {
            return OperationStatus.DestinationTooSmall;
        }
        catch (BitSerializationNeedMoreDataException)
        {
            return OperationStatus.NeedMoreData;
        }
        catch (System.IO.InvalidDataException)
        {
            return OperationStatus.InvalidData;
        }
    }

    public static OperationStatus TryDeserializeMSBInto(IBitSerializable obj, ReadOnlySpan<byte> source, int bitOffset, object? context, bool reuseOnly, out int bitsConsumed)
    {
        bitsConsumed = 0;
        try
        {
            bitsConsumed = obj.DeserializeMSBInto(source, bitOffset, context, reuseOnly);
            return OperationStatus.Done;
        }
        catch (BitSerializationCapacityException)
        {
            return OperationStatus.DestinationTooSmall;
        }
        catch (BitSerializationNeedMoreDataException)
        {
            return OperationStatus.NeedMoreData;
        }
        catch (System.IO.InvalidDataException)
        {
            return OperationStatus.InvalidData;
        }
    }

    public static OperationStatus TryDeserializeLSB(IBitSerializable obj, ReadOnlySpan<byte> source, out int bytesConsumed)
    {
        bytesConsumed = 0;
        var ctx = obj.DeserializeContext();
        obj.BeforeDeserialize(ctx, source);
        var status = obj.TryDeserializeLSBInto(source, 0, ctx, true, out int bitsConsumed);
        if (status != OperationStatus.Done)
            return status;
        if (bitsConsumed > (long)source.Length * 8)
            return OperationStatus.NeedMoreData;
        obj.AfterDeserialize(ctx, source);
        bytesConsumed = (bitsConsumed + 7) >> 3;
        return OperationStatus.Done;
    }

    public static OperationStatus TryDeserializeMSB(IBitSerializable obj, ReadOnlySpan<byte> source, out int bytesConsumed)
    {
        bytesConsumed = 0;
        var ctx = obj.DeserializeContext();
        obj.BeforeDeserialize(ctx, source);
        var status = obj.TryDeserializeMSBInto(source, 0, ctx, true, out int bitsConsumed);
        if (status != OperationStatus.Done)
            return status;
        if (bitsConsumed > (long)source.Length * 8)
            return OperationStatus.NeedMoreData;
        obj.AfterDeserialize(ctx, source);
        bytesConsumed = (bitsConsumed + 7) >> 3;
        return OperationStatus.Done;
    }

    public static void DeserializeRootLSB(IBitSerializable obj, ReadOnlySpan<byte> bytes)
    {
        var ctx = obj.DeserializeContext();
        obj.BeforeDeserialize(ctx, bytes);
        try
        {
            obj.DeserializeLSB(bytes, 0, ctx);
        }
        catch (BitSerializationNeedMoreDataException exception)
        {
            throw new System.IO.InvalidDataException(exception.Message, exception);
        }
        obj.AfterDeserialize(ctx, bytes);
    }

    public static void DeserializeRootMSB(IBitSerializable obj, ReadOnlySpan<byte> bytes)
    {
        var ctx = obj.DeserializeContext();
        obj.BeforeDeserialize(ctx, bytes);
        try
        {
            obj.DeserializeMSB(bytes, 0, ctx);
        }
        catch (BitSerializationNeedMoreDataException exception)
        {
            throw new System.IO.InvalidDataException(exception.Message, exception);
        }
        obj.AfterDeserialize(ctx, bytes);
    }

    private static class ManualStructTraits<T> where T : IBitSerializable
    {
        internal static readonly bool IsGenerated = typeof(IBitSerializableGenerated).IsAssignableFrom(typeof(T));
        internal static readonly bool OverridesSerializeContext;
        internal static readonly bool OverridesBeforeSerialize;
        internal static readonly bool OverridesAfterSerialize;
        internal static readonly bool OverridesTrySerializeLsb;
        internal static readonly bool OverridesTrySerializeMsb;
        internal static readonly bool OverridesSerializeSpanLsb;
        internal static readonly bool OverridesSerializeSpanMsb;
        internal static readonly bool OverridesSerializeArrayLsb;
        internal static readonly bool OverridesSerializeArrayMsb;
        internal static readonly bool OverridesDeserializeContext;
        internal static readonly bool OverridesBeforeDeserialize;
        internal static readonly bool OverridesAfterDeserialize;
        internal static readonly bool OverridesSerializeLsbCtx;
        internal static readonly bool OverridesSerializeMsbCtx;
        internal static readonly bool OverridesDeserializeLsbCtx;
        internal static readonly bool OverridesDeserializeMsbCtx;
        internal static readonly bool OverridesDeserializeLsbInto;
        internal static readonly bool OverridesDeserializeMsbInto;
        internal static readonly bool OverridesTryDeserializeLsbInto;
        internal static readonly bool OverridesTryDeserializeMsbInto;

        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage(
            "Trimming", "IL2070",
            Justification = "T is constrained to IBitSerializable; interface mapping methods for IBitSerializable are preserved.")]
        static ManualStructTraits()
        {
            if (!typeof(T).IsValueType)
                return;

            var map = typeof(T).GetInterfaceMap(typeof(IBitSerializable));
            for (int i = 0; i < map.InterfaceMethods.Length; i++)
            {
                var ifaceMethod = map.InterfaceMethods[i];
                var targetMethod = map.TargetMethods[i];
                if (targetMethod.DeclaringType == typeof(IBitSerializable))
                    continue;

                int paramCount = ifaceMethod.GetParameters().Length;
                switch (ifaceMethod.Name)
                {
                    case nameof(IBitSerializable.SerializeContext) when paramCount == 0:
                        OverridesSerializeContext = true;
                        break;
                    case nameof(IBitSerializable.BeforeSerialize) when paramCount == 2:
                        OverridesBeforeSerialize = true;
                        break;
                    case nameof(IBitSerializable.AfterSerialize) when paramCount == 2:
                        OverridesAfterSerialize = true;
                        break;
                    case nameof(IBitSerializable.TrySerializeLSB) when paramCount == 2:
                        OverridesTrySerializeLsb = true;
                        break;
                    case nameof(IBitSerializable.TrySerializeMSB) when paramCount == 2:
                        OverridesTrySerializeMsb = true;
                        break;
                    case nameof(IBitSerializable.SerializeSpanLSB) when paramCount == 1:
                        OverridesSerializeSpanLsb = true;
                        break;
                    case nameof(IBitSerializable.SerializeSpanMSB) when paramCount == 1:
                        OverridesSerializeSpanMsb = true;
                        break;
                    case nameof(IBitSerializable.SerializeArrayLSB) when paramCount == 0:
                        OverridesSerializeArrayLsb = true;
                        break;
                    case nameof(IBitSerializable.SerializeArrayMSB) when paramCount == 0:
                        OverridesSerializeArrayMsb = true;
                        break;
                    case nameof(IBitSerializable.DeserializeContext) when paramCount == 0:
                        OverridesDeserializeContext = true;
                        break;
                    case nameof(IBitSerializable.BeforeDeserialize) when paramCount == 2:
                        OverridesBeforeDeserialize = true;
                        break;
                    case nameof(IBitSerializable.AfterDeserialize) when paramCount == 2:
                        OverridesAfterDeserialize = true;
                        break;
                    case nameof(IBitSerializable.SerializeLSB) when paramCount == 3:
                        OverridesSerializeLsbCtx = true;
                        break;
                    case nameof(IBitSerializable.SerializeMSB) when paramCount == 3:
                        OverridesSerializeMsbCtx = true;
                        break;
                    case nameof(IBitSerializable.DeserializeLSB) when paramCount == 3:
                        OverridesDeserializeLsbCtx = true;
                        break;
                    case nameof(IBitSerializable.DeserializeMSB) when paramCount == 3:
                        OverridesDeserializeMsbCtx = true;
                        break;
                    case nameof(IBitSerializable.DeserializeLSBInto) when paramCount == 4:
                        OverridesDeserializeLsbInto = true;
                        break;
                    case nameof(IBitSerializable.DeserializeMSBInto) when paramCount == 4:
                        OverridesDeserializeMsbInto = true;
                        break;
                    case nameof(IBitSerializable.TryDeserializeLSBInto) when paramCount == 5:
                        OverridesTryDeserializeLsbInto = true;
                        break;
                    case nameof(IBitSerializable.TryDeserializeMSBInto) when paramCount == 5:
                        OverridesTryDeserializeMsbInto = true;
                        break;
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool IsGeneratedOrReferenceType<T>() where T : IBitSerializable
        => !typeof(T).IsValueType || ManualStructTraits<T>.IsGenerated;

    internal static OperationStatus TrySerializeStructLSB<T>(ref T obj, Span<byte> destination, out int bytesWritten)
        where T : IBitSerializable
    {
        if (ManualStructTraits<T>.OverridesTrySerializeLsb)
            return obj.TrySerializeLSB(destination, out bytesWritten);

        int requiredBytes = (obj.GetTotalBitLength() + 7) >> 3;
        bytesWritten = 0;
        if (destination.Length < requiredBytes)
            return OperationStatus.DestinationTooSmall;

        var target = destination[..requiredBytes];
        target.Clear();
        object? ctx = ManualStructTraits<T>.OverridesSerializeContext ? obj.SerializeContext() : null;
        if (ManualStructTraits<T>.OverridesBeforeSerialize)
            obj.BeforeSerialize(ctx, target);
        int bitsWritten = ManualStructTraits<T>.OverridesSerializeLsbCtx
            ? obj.SerializeLSB(target, 0, ctx)
            : obj.SerializeLSB(target, 0);
        if (ManualStructTraits<T>.OverridesAfterSerialize)
            obj.AfterSerialize(ctx, target);
        if (bitsWritten < 0 || bitsWritten > (long)target.Length * 8)
            BitThrowHelper.ThrowInvalidOperation($"Serializer returned {bitsWritten} bits for a {target.Length}-byte destination.");
        bytesWritten = (bitsWritten + 7) >> 3;
        return OperationStatus.Done;
    }

    internal static OperationStatus TrySerializeStructMSB<T>(ref T obj, Span<byte> destination, out int bytesWritten)
        where T : IBitSerializable
    {
        if (ManualStructTraits<T>.OverridesTrySerializeMsb)
            return obj.TrySerializeMSB(destination, out bytesWritten);

        int requiredBytes = (obj.GetTotalBitLength() + 7) >> 3;
        bytesWritten = 0;
        if (destination.Length < requiredBytes)
            return OperationStatus.DestinationTooSmall;

        var target = destination[..requiredBytes];
        target.Clear();
        object? ctx = ManualStructTraits<T>.OverridesSerializeContext ? obj.SerializeContext() : null;
        if (ManualStructTraits<T>.OverridesBeforeSerialize)
            obj.BeforeSerialize(ctx, target);
        int bitsWritten = ManualStructTraits<T>.OverridesSerializeMsbCtx
            ? obj.SerializeMSB(target, 0, ctx)
            : obj.SerializeMSB(target, 0);
        if (ManualStructTraits<T>.OverridesAfterSerialize)
            obj.AfterSerialize(ctx, target);
        if (bitsWritten < 0 || bitsWritten > (long)target.Length * 8)
            BitThrowHelper.ThrowInvalidOperation($"Serializer returned {bitsWritten} bits for a {target.Length}-byte destination.");
        bytesWritten = (bitsWritten + 7) >> 3;
        return OperationStatus.Done;
    }

    internal static void SerializeStructSpanLSB<T>(ref T obj, Span<byte> bytes)
        where T : IBitSerializable
    {
        if (ManualStructTraits<T>.OverridesSerializeSpanLsb)
        {
            obj.SerializeSpanLSB(bytes);
            return;
        }

        int requiredBytes = (obj.GetTotalBitLength() + 7) >> 3;
        if (bytes.Length < requiredBytes)
            BitThrowHelper.ThrowArgumentException($"Destination requires at least {requiredBytes} bytes.", nameof(bytes));
        bytes[..requiredBytes].Clear();
        object? ctx = ManualStructTraits<T>.OverridesSerializeContext ? obj.SerializeContext() : null;
        if (ManualStructTraits<T>.OverridesBeforeSerialize)
            obj.BeforeSerialize(ctx, bytes);
        if (ManualStructTraits<T>.OverridesSerializeLsbCtx)
            obj.SerializeLSB(bytes, 0, ctx);
        else
            obj.SerializeLSB(bytes, 0);
        if (ManualStructTraits<T>.OverridesAfterSerialize)
            obj.AfterSerialize(ctx, bytes);
    }

    internal static void SerializeStructSpanMSB<T>(ref T obj, Span<byte> bytes)
        where T : IBitSerializable
    {
        if (ManualStructTraits<T>.OverridesSerializeSpanMsb)
        {
            obj.SerializeSpanMSB(bytes);
            return;
        }

        int requiredBytes = (obj.GetTotalBitLength() + 7) >> 3;
        if (bytes.Length < requiredBytes)
            BitThrowHelper.ThrowArgumentException($"Destination requires at least {requiredBytes} bytes.", nameof(bytes));
        bytes[..requiredBytes].Clear();
        object? ctx = ManualStructTraits<T>.OverridesSerializeContext ? obj.SerializeContext() : null;
        if (ManualStructTraits<T>.OverridesBeforeSerialize)
            obj.BeforeSerialize(ctx, bytes);
        if (ManualStructTraits<T>.OverridesSerializeMsbCtx)
            obj.SerializeMSB(bytes, 0, ctx);
        else
            obj.SerializeMSB(bytes, 0);
        if (ManualStructTraits<T>.OverridesAfterSerialize)
            obj.AfterSerialize(ctx, bytes);
    }

    internal static byte[] SerializeStructArrayLSB<T>(ref T obj)
        where T : IBitSerializable
    {
        if (ManualStructTraits<T>.OverridesSerializeArrayLsb)
            return obj.SerializeArrayLSB();

        int requiredBytes = (obj.GetTotalBitLength() + 7) >> 3;
        var bytes = new byte[requiredBytes];
        object? ctx = ManualStructTraits<T>.OverridesSerializeContext ? obj.SerializeContext() : null;
        if (ManualStructTraits<T>.OverridesBeforeSerialize)
            obj.BeforeSerialize(ctx, bytes);
        int bitsWritten = ManualStructTraits<T>.OverridesSerializeLsbCtx
            ? obj.SerializeLSB(bytes, 0, ctx)
            : obj.SerializeLSB(bytes, 0);
        if (ManualStructTraits<T>.OverridesAfterSerialize)
            obj.AfterSerialize(ctx, bytes);
        if (bitsWritten < 0 || bitsWritten > (long)bytes.Length * 8)
            BitThrowHelper.ThrowInvalidOperation($"Serializer returned {bitsWritten} bits for a {bytes.Length}-byte destination.");
        return bytes;
    }

    internal static byte[] SerializeStructArrayMSB<T>(ref T obj)
        where T : IBitSerializable
    {
        if (ManualStructTraits<T>.OverridesSerializeArrayMsb)
            return obj.SerializeArrayMSB();

        int requiredBytes = (obj.GetTotalBitLength() + 7) >> 3;
        var bytes = new byte[requiredBytes];
        object? ctx = ManualStructTraits<T>.OverridesSerializeContext ? obj.SerializeContext() : null;
        if (ManualStructTraits<T>.OverridesBeforeSerialize)
            obj.BeforeSerialize(ctx, bytes);
        int bitsWritten = ManualStructTraits<T>.OverridesSerializeMsbCtx
            ? obj.SerializeMSB(bytes, 0, ctx)
            : obj.SerializeMSB(bytes, 0);
        if (ManualStructTraits<T>.OverridesAfterSerialize)
            obj.AfterSerialize(ctx, bytes);
        if (bitsWritten < 0 || bitsWritten > (long)bytes.Length * 8)
            BitThrowHelper.ThrowInvalidOperation($"Serializer returned {bitsWritten} bits for a {bytes.Length}-byte destination.");
        return bytes;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetTotalBitLengthGeneric<T>(in T? value) where T : IBitSerializable
    {
        if (!typeof(T).IsValueType && value is null)
            return 0;
        return value!.GetTotalBitLength();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int SerializeLSBGeneric<T>(in T value, Span<byte> bytes, int bitOffset, object? context) where T : IBitSerializable
    {
        if (!typeof(T).IsValueType || ManualStructTraits<T>.OverridesSerializeLsbCtx)
            return value.SerializeLSB(bytes, bitOffset, context);
        return value.SerializeLSB(bytes, bitOffset);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int SerializeMSBGeneric<T>(in T value, Span<byte> bytes, int bitOffset, object? context) where T : IBitSerializable
    {
        if (!typeof(T).IsValueType || ManualStructTraits<T>.OverridesSerializeMsbCtx)
            return value.SerializeMSB(bytes, bitOffset, context);
        return value.SerializeMSB(bytes, bitOffset);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int DeserializeLSBGeneric<T>(ref T value, ReadOnlySpan<byte> bytes, int bitOffset, object? context) where T : IBitSerializable
    {
        if (!typeof(T).IsValueType || ManualStructTraits<T>.OverridesDeserializeLsbCtx)
            return value.DeserializeLSB(bytes, bitOffset, context);
        return value.DeserializeLSB(bytes, bitOffset);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int DeserializeMSBGeneric<T>(ref T value, ReadOnlySpan<byte> bytes, int bitOffset, object? context) where T : IBitSerializable
    {
        if (!typeof(T).IsValueType || ManualStructTraits<T>.OverridesDeserializeMsbCtx)
            return value.DeserializeMSB(bytes, bitOffset, context);
        return value.DeserializeMSB(bytes, bitOffset);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int DeserializeLSBIntoGeneric<T>(ref T value, ReadOnlySpan<byte> bytes, int bitOffset, object? context, bool reuseOnly) where T : IBitSerializable
    {
        if (!typeof(T).IsValueType || ManualStructTraits<T>.OverridesDeserializeLsbInto)
            return value.DeserializeLSBInto(bytes, bitOffset, context, reuseOnly);
        if (ManualStructTraits<T>.OverridesDeserializeLsbCtx)
            return value.DeserializeLSB(bytes, bitOffset, context);
        return value.DeserializeLSB(bytes, bitOffset);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int DeserializeMSBIntoGeneric<T>(ref T value, ReadOnlySpan<byte> bytes, int bitOffset, object? context, bool reuseOnly) where T : IBitSerializable
    {
        if (!typeof(T).IsValueType || ManualStructTraits<T>.OverridesDeserializeMsbInto)
            return value.DeserializeMSBInto(bytes, bitOffset, context, reuseOnly);
        if (ManualStructTraits<T>.OverridesDeserializeMsbCtx)
            return value.DeserializeMSB(bytes, bitOffset, context);
        return value.DeserializeMSB(bytes, bitOffset);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static OperationStatus TryDeserializeLSBIntoGeneric<T>(ref T value, ReadOnlySpan<byte> source, int bitOffset, object? context, bool reuseOnly, out int bitsConsumed) where T : IBitSerializable
    {
        if (!typeof(T).IsValueType || ManualStructTraits<T>.OverridesTryDeserializeLsbInto)
            return value.TryDeserializeLSBInto(source, bitOffset, context, reuseOnly, out bitsConsumed);
        return TryDeserializeStructLSBIntoSlow(ref value, source, bitOffset, context, reuseOnly, out bitsConsumed);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static OperationStatus TryDeserializeMSBIntoGeneric<T>(ref T value, ReadOnlySpan<byte> source, int bitOffset, object? context, bool reuseOnly, out int bitsConsumed) where T : IBitSerializable
    {
        if (!typeof(T).IsValueType || ManualStructTraits<T>.OverridesTryDeserializeMsbInto)
            return value.TryDeserializeMSBInto(source, bitOffset, context, reuseOnly, out bitsConsumed);
        return TryDeserializeStructMSBIntoSlow(ref value, source, bitOffset, context, reuseOnly, out bitsConsumed);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static OperationStatus TryDeserializeStructLSBIntoSlow<T>(ref T value, ReadOnlySpan<byte> source, int bitOffset, object? context, bool reuseOnly, out int bitsConsumed) where T : IBitSerializable
    {
        bitsConsumed = 0;
        try
        {
            bitsConsumed = DeserializeLSBIntoGeneric(ref value, source, bitOffset, context, reuseOnly);
            return OperationStatus.Done;
        }
        catch (BitSerializationCapacityException)
        {
            return OperationStatus.DestinationTooSmall;
        }
        catch (BitSerializationNeedMoreDataException)
        {
            return OperationStatus.NeedMoreData;
        }
        catch (System.IO.InvalidDataException)
        {
            return OperationStatus.InvalidData;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static OperationStatus TryDeserializeStructMSBIntoSlow<T>(ref T value, ReadOnlySpan<byte> source, int bitOffset, object? context, bool reuseOnly, out int bitsConsumed) where T : IBitSerializable
    {
        bitsConsumed = 0;
        try
        {
            bitsConsumed = DeserializeMSBIntoGeneric(ref value, source, bitOffset, context, reuseOnly);
            return OperationStatus.Done;
        }
        catch (BitSerializationCapacityException)
        {
            return OperationStatus.DestinationTooSmall;
        }
        catch (BitSerializationNeedMoreDataException)
        {
            return OperationStatus.NeedMoreData;
        }
        catch (System.IO.InvalidDataException)
        {
            return OperationStatus.InvalidData;
        }
    }

    internal static OperationStatus TryDeserializeStructLSB<T>(ReadOnlySpan<byte> source, ref T value, out int bytesConsumed)
        where T : IBitSerializable
    {
        bytesConsumed = 0;
        object? ctx = ManualStructTraits<T>.OverridesDeserializeContext ? value.DeserializeContext() : null;
        if (ManualStructTraits<T>.OverridesBeforeDeserialize)
            value.BeforeDeserialize(ctx, source);
        int bitsConsumed;
        try
        {
            if (ManualStructTraits<T>.OverridesDeserializeLsbInto)
                bitsConsumed = value.DeserializeLSBInto(source, 0, ctx, true);
            else if (ManualStructTraits<T>.OverridesDeserializeLsbCtx)
                bitsConsumed = value.DeserializeLSB(source, 0, ctx);
            else
                bitsConsumed = value.DeserializeLSB(source, 0);
        }
        catch (BitSerializationCapacityException)
        {
            return OperationStatus.DestinationTooSmall;
        }
        catch (BitSerializationNeedMoreDataException)
        {
            return OperationStatus.NeedMoreData;
        }
        catch (System.IO.InvalidDataException)
        {
            return OperationStatus.InvalidData;
        }
        if (bitsConsumed > (long)source.Length * 8)
            return OperationStatus.NeedMoreData;
        if (ManualStructTraits<T>.OverridesAfterDeserialize)
            value.AfterDeserialize(ctx, source);
        bytesConsumed = (bitsConsumed + 7) >> 3;
        return OperationStatus.Done;
    }

    internal static OperationStatus TryDeserializeStructMSB<T>(ReadOnlySpan<byte> source, ref T value, out int bytesConsumed)
        where T : IBitSerializable
    {
        bytesConsumed = 0;
        object? ctx = ManualStructTraits<T>.OverridesDeserializeContext ? value.DeserializeContext() : null;
        if (ManualStructTraits<T>.OverridesBeforeDeserialize)
            value.BeforeDeserialize(ctx, source);
        int bitsConsumed;
        try
        {
            if (ManualStructTraits<T>.OverridesDeserializeMsbInto)
                bitsConsumed = value.DeserializeMSBInto(source, 0, ctx, true);
            else if (ManualStructTraits<T>.OverridesDeserializeMsbCtx)
                bitsConsumed = value.DeserializeMSB(source, 0, ctx);
            else
                bitsConsumed = value.DeserializeMSB(source, 0);
        }
        catch (BitSerializationCapacityException)
        {
            return OperationStatus.DestinationTooSmall;
        }
        catch (BitSerializationNeedMoreDataException)
        {
            return OperationStatus.NeedMoreData;
        }
        catch (System.IO.InvalidDataException)
        {
            return OperationStatus.InvalidData;
        }
        if (bitsConsumed > (long)source.Length * 8)
            return OperationStatus.NeedMoreData;
        if (ManualStructTraits<T>.OverridesAfterDeserialize)
            value.AfterDeserialize(ctx, source);
        bytesConsumed = (bitsConsumed + 7) >> 3;
        return OperationStatus.Done;
    }

    internal static T DeserializeStructLSB<T>(ReadOnlySpan<byte> bytes) where T : IBitSerializable, new()
    {
        var result = new T();
        object? ctx = ManualStructTraits<T>.OverridesDeserializeContext ? result.DeserializeContext() : null;
        if (ManualStructTraits<T>.OverridesBeforeDeserialize)
            result.BeforeDeserialize(ctx, bytes);
        try
        {
            if (ManualStructTraits<T>.OverridesDeserializeLsbCtx)
                result.DeserializeLSB(bytes, 0, ctx);
            else
                result.DeserializeLSB(bytes, 0);
        }
        catch (BitSerializationNeedMoreDataException exception)
        {
            throw new System.IO.InvalidDataException(exception.Message, exception);
        }
        if (ManualStructTraits<T>.OverridesAfterDeserialize)
            result.AfterDeserialize(ctx, bytes);
        return result;
    }

    internal static T DeserializeStructMSB<T>(ReadOnlySpan<byte> bytes) where T : IBitSerializable, new()
    {
        var result = new T();
        object? ctx = ManualStructTraits<T>.OverridesDeserializeContext ? result.DeserializeContext() : null;
        if (ManualStructTraits<T>.OverridesBeforeDeserialize)
            result.BeforeDeserialize(ctx, bytes);
        try
        {
            if (ManualStructTraits<T>.OverridesDeserializeMsbCtx)
                result.DeserializeMSB(bytes, 0, ctx);
            else
                result.DeserializeMSB(bytes, 0);
        }
        catch (BitSerializationNeedMoreDataException exception)
        {
            throw new System.IO.InvalidDataException(exception.Message, exception);
        }
        if (ManualStructTraits<T>.OverridesAfterDeserialize)
            result.AfterDeserialize(ctx, bytes);
        return result;
    }
}
