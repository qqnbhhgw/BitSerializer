#nullable enable

using System.Buffers;
using System.Runtime.CompilerServices;

namespace BitSerializer;

public static class BitSerializerLSB
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetRequiredByteCount<T>(T obj) where T : IBitSerializable
        => (obj.GetTotalBitLength() + 7) >> 3;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static OperationStatus TrySerialize<T>(T obj, Span<byte> destination, out int bytesWritten)
        where T : IBitSerializable
    {
        if (BitSerializerDefaults.IsGeneratedOrReferenceType<T>())
            return obj.TrySerializeLSB(destination, out bytesWritten);

        return BitSerializerDefaults.TrySerializeStructLSB(ref obj, destination, out bytesWritten);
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
            return value.TryDeserializeLSB(source, out bytesConsumed);

        return BitSerializerDefaults.TryDeserializeStructLSB(source, ref value, out bytesConsumed);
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
        return destination.TryDeserializeLSB(source, out bytesConsumed);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T Deserialize<T>(ReadOnlySpan<byte> bytes) where T : IBitSerializable, new()
    {
        if (BitSerializerDefaults.IsGeneratedOrReferenceType<T>())
        {
            var result = new T();
            result.DeserializeRootLSB(bytes);
            return result;
        }

        return BitSerializerDefaults.DeserializeStructLSB<T>(bytes);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T Deserialize<T>(byte[] bytes) where T : IBitSerializable, new()
        => Deserialize<T>((ReadOnlySpan<byte>)bytes);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static object Deserialize(ReadOnlySpan<byte> bytes, Type type)
        => BitSerializerRegistry.DeserializeLSB(bytes, type);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static object Deserialize(byte[] bytes, Type type)
        => Deserialize((ReadOnlySpan<byte>)bytes, type);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[] Serialize<T>(T obj) where T : IBitSerializable
    {
        if (BitSerializerDefaults.IsGeneratedOrReferenceType<T>())
            return obj.SerializeArrayLSB();

        return BitSerializerDefaults.SerializeStructArrayLSB(ref obj);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Serialize<T>(T obj, Span<byte> bytes) where T : IBitSerializable
    {
        if (BitSerializerDefaults.IsGeneratedOrReferenceType<T>())
        {
            obj.SerializeSpanLSB(bytes);
            return;
        }

        BitSerializerDefaults.SerializeStructSpanLSB(ref obj, bytes);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[] Serialize(object obj, Type type)
        => BitSerializerRegistry.SerializeLSB(obj, type);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Serialize(object obj, Type type, Span<byte> bytes)
        => BitSerializerRegistry.SerializeLSB(obj, type, bytes);
}
