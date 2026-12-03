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

    internal static OperationStatus TryDeserializeStructLSB<T>(ReadOnlySpan<byte> source, ref T value, out int bytesConsumed)
        where T : IBitSerializable
    {
        bytesConsumed = 0;
        var ctx = value.DeserializeContext();
        value.BeforeDeserialize(ctx, source);
        int bitsConsumed;
        try
        {
            bitsConsumed = value.DeserializeLSBInto(source, 0, ctx, true);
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
        value.AfterDeserialize(ctx, source);
        bytesConsumed = (bitsConsumed + 7) >> 3;
        return OperationStatus.Done;
    }

    internal static OperationStatus TryDeserializeStructMSB<T>(ReadOnlySpan<byte> source, ref T value, out int bytesConsumed)
        where T : IBitSerializable
    {
        bytesConsumed = 0;
        var ctx = value.DeserializeContext();
        value.BeforeDeserialize(ctx, source);
        int bitsConsumed;
        try
        {
            bitsConsumed = value.DeserializeMSBInto(source, 0, ctx, true);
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
        value.AfterDeserialize(ctx, source);
        bytesConsumed = (bitsConsumed + 7) >> 3;
        return OperationStatus.Done;
    }

    internal static T DeserializeStructLSB<T>(ReadOnlySpan<byte> bytes) where T : IBitSerializable, new()
    {
        var result = new T();
        var ctx = result.DeserializeContext();
        result.BeforeDeserialize(ctx, bytes);
        try
        {
            result.DeserializeLSB(bytes, 0, ctx);
        }
        catch (BitSerializationNeedMoreDataException exception)
        {
            throw new System.IO.InvalidDataException(exception.Message, exception);
        }
        result.AfterDeserialize(ctx, bytes);
        return result;
    }

    internal static T DeserializeStructMSB<T>(ReadOnlySpan<byte> bytes) where T : IBitSerializable, new()
    {
        var result = new T();
        var ctx = result.DeserializeContext();
        result.BeforeDeserialize(ctx, bytes);
        try
        {
            result.DeserializeMSB(bytes, 0, ctx);
        }
        catch (BitSerializationNeedMoreDataException exception)
        {
            throw new System.IO.InvalidDataException(exception.Message, exception);
        }
        result.AfterDeserialize(ctx, bytes);
        return result;
    }
}
