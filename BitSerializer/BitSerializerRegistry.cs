using System.Collections.Concurrent;

namespace BitSerializer;

internal interface ITypeSerializer
{
    object Deserialize(ReadOnlySpan<byte> bytes, bool isMSB);
    void Serialize(object obj, Span<byte> bytes, bool isMSB);
    byte[] SerializeToArray(object obj, bool isMSB);
    int GetBitLength(object obj);
}

internal sealed class TypeSerializer<T> : ITypeSerializer where T : IBitSerializable, new()
{
    public object Deserialize(ReadOnlySpan<byte> bytes, bool isMSB)
        => isMSB ? BitSerializerMSB.Deserialize<T>(bytes) : BitSerializerLSB.Deserialize<T>(bytes);

    public void Serialize(object obj, Span<byte> bytes, bool isMSB)
    {
        if (isMSB)
            BitSerializerMSB.Serialize((T)obj, bytes);
        else
            BitSerializerLSB.Serialize((T)obj, bytes);
    }

    public byte[] SerializeToArray(object obj, bool isMSB)
        => isMSB ? BitSerializerMSB.Serialize((T)obj) : BitSerializerLSB.Serialize((T)obj);

    public int GetBitLength(object obj) => ((T)obj).GetTotalBitLength();
}

public static class BitSerializerRegistry
{
    private static readonly ConcurrentDictionary<Type, ITypeSerializer> Serializers = new();

    public static void Register<T>() where T : IBitSerializable, new()
    {
        Serializers[typeof(T)] = new TypeSerializer<T>();
    }

    internal static object DeserializeLSB(ReadOnlySpan<byte> bytes, Type type)
        => GetSerializer(type).Deserialize(bytes, false);

    internal static object DeserializeMSB(ReadOnlySpan<byte> bytes, Type type)
        => GetSerializer(type).Deserialize(bytes, true);

    internal static byte[] SerializeLSB(object obj, Type type)
        => GetSerializer(type).SerializeToArray(obj, false);

    internal static byte[] SerializeMSB(object obj, Type type)
        => GetSerializer(type).SerializeToArray(obj, true);

    internal static void SerializeLSB(object obj, Type type, Span<byte> bytes)
        => GetSerializer(type).Serialize(obj, bytes, false);

    internal static void SerializeMSB(object obj, Type type, Span<byte> bytes)
        => GetSerializer(type).Serialize(obj, bytes, true);

    private static ITypeSerializer GetSerializer(Type type)
    {
        if (!Serializers.TryGetValue(type, out var serializer))
            BitThrowHelper.ThrowInvalidOperation($"Type '{type.Name}' is not registered. Add [BitSerialize] attribute.");
        return serializer;
    }
}
