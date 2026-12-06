#nullable enable

using System.Buffers;
using System.Runtime.CompilerServices;

namespace BitSerializer;

public static class BitSerializerMSB
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetRequiredByteCount<T>(T obj) where T : IBitSerializable
        => (obj.GetTotalBitLength() + 7) >> 3;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static OperationStatus TrySerialize<T>(T obj, Span<byte> destination, out int bytesWritten)
        where T : IBitSerializable
    {
        if (BitSerializerDefaults.IsGeneratedOrReferenceType<T>())
            return obj.TrySerializeMSB(destination, out bytesWritten);

        return BitSerializerDefaults.TrySerializeStructMSB(ref obj, destination, out bytesWritten);
    }

    /// <summary>
    /// Deserializes into an existing value. A non-success status may leave it partially updated.
    /// Use the allocating Deserialize API when transactional replacement is required.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static OperationStatus TryDeserialize<T>(ReadOnlySpan<byte> source, ref T value, out int bytesConsumed)
        where T : IBitSerializable
    {
        if (BitSerializerDefaults.IsGeneratedOrReferenceType<T>())
            return value.TryDeserializeMSB(source, out bytesConsumed);

        return BitSerializerDefaults.TryDeserializeStructMSB(source, ref value, out bytesConsumed);
    }

    /// <summary>
    /// Deserializes into a reusable object graph. A non-success status may leave it partially updated.
    /// Use the allocating Deserialize API when transactional replacement is required.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static OperationStatus TryDeserializeInto<T>(ReadOnlySpan<byte> source, T destination, out int bytesConsumed)
        where T : class, IBitSerializable
    {
        ArgumentNullException.ThrowIfNull(destination);
        return destination.TryDeserializeMSB(source, out bytesConsumed);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T Deserialize<T>(ReadOnlySpan<byte> bytes) where T : IBitSerializable, new()
    {
        if (BitSerializerDefaults.IsGeneratedOrReferenceType<T>())
        {
            var result = new T();
            result.DeserializeRootMSB(bytes);
            return result;
        }

        return BitSerializerDefaults.DeserializeStructMSB<T>(bytes);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T Deserialize<T>(byte[] bytes) where T : IBitSerializable, new()
        => Deserialize<T>((ReadOnlySpan<byte>)bytes);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static object Deserialize(ReadOnlySpan<byte> bytes, Type type)
        => BitSerializerRegistry.DeserializeMSB(bytes, type);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static object Deserialize(byte[] bytes, Type type)
        => Deserialize((ReadOnlySpan<byte>)bytes, type);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[] Serialize<T>(T obj) where T : IBitSerializable
    {
        if (BitSerializerDefaults.IsGeneratedOrReferenceType<T>())
            return obj.SerializeArrayMSB();

        return BitSerializerDefaults.SerializeStructArrayMSB(ref obj);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Serialize<T>(T obj, Span<byte> bytes) where T : IBitSerializable
    {
        if (BitSerializerDefaults.IsGeneratedOrReferenceType<T>())
        {
            obj.SerializeSpanMSB(bytes);
            return;
        }

        BitSerializerDefaults.SerializeStructSpanMSB(ref obj, bytes);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[] Serialize(object obj, Type type)
        => BitSerializerRegistry.SerializeMSB(obj, type);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Serialize(object obj, Type type, Span<byte> bytes)
        => BitSerializerRegistry.SerializeMSB(obj, type, bytes);
}
