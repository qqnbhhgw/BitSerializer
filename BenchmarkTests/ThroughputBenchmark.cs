using System.Buffers;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Jobs;
using BitSerializer;
using BitSerializer.CrcAlgorithms;

namespace BenchmarkTests;

[BitSerialize]
public partial class BulkByteArrayData
{
    [BitField(8)] public byte Header { get; set; } = 0x7E;

    [BitField, BitFieldCount(256)]
    public byte[] Payload { get; set; } = new byte[256];

    [BitField(8)] public byte Footer { get; set; } = 0xCF;
}

[BitSerialize]
public partial class BulkUShortArrayData
{
    [BitField(16)] public ushort Count { get; set; } = 128;

    [BitField, BitFieldRelated(nameof(Count))]
    public ushort[] Samples { get; set; } = new ushort[128];
}

[BitSerialize]
public partial class LargeCrcCcittFrame
{
    [BitField(8)] public byte Sync { get; set; } = 0x7E;

    [BitField, BitFieldCount(256)]
    public byte[] Payload { get; set; } = new byte[256];

    [BitField(16), BitCrc(typeof(CrcCcitt), WholeBuffer = true, SkipHeadBytes = 1, SkipTailBytes = 2)]
    public ushort Crc { get; set; }
}

[BitSerialize]
public partial class LargeCrc32Frame
{
    [BitField(8)] public byte Sync { get; set; } = 0x7E;

    [BitField, BitFieldCount(1024)]
    public byte[] Payload { get; set; } = new byte[1024];

    [BitField(32), BitCrc(typeof(Crc32), WholeBuffer = true, SkipHeadBytes = 1, SkipTailBytes = 4)]
    public uint Crc { get; set; }
}

[BitSerialize]
public partial class HighPerformanceUtf8StringData
{
    [BitFixedString(32, Encoding = BitStringEncoding.UTF8)]
    public string Fixed { get; set; } = "BitSerializer 高性能序列化";

    [BitTerminatedString(Encoding = BitStringEncoding.UTF8)]
    public string Terminated { get; set; } = "zero-allocation UTF8 协议";

    [BitLengthPrefixString(8, Encoding = BitStringEncoding.UTF8, MaxBytes = 32)]
    public string LengthPrefixed { get; set; } = "站点名称-Beijing-01";
}

#if NET10_0
[SimpleJob(RuntimeMoniker.Net10_0, warmupCount: 3, iterationCount: 8)]
#else
[SimpleJob(RuntimeMoniker.Net80, warmupCount: 3, iterationCount: 8)]
#endif
[MemoryDiagnoser]
public class ThroughputBenchmark
{
    private readonly BulkByteArrayData _byteSrc = new();
    private readonly BulkByteArrayData _byteDst = new();
    private readonly byte[] _byteBuf = new byte[258];

    private readonly BulkUShortArrayData _ushortSrc = new();
    private readonly BulkUShortArrayData _ushortDst = new();
    private readonly byte[] _ushortMsbBuf = new byte[258];
    private readonly byte[] _ushortLsbBuf = new byte[258];

    private readonly LargeCrcCcittFrame _crc16Frame = new();
    private readonly byte[] _crc16Buf = new byte[259];

    private readonly LargeCrc32Frame _crc32Frame = new();
    private readonly byte[] _crc32Buf = new byte[1029];

    private readonly HighPerformanceUtf8StringData _utf8Data = new();
    private readonly byte[] _utf8Buf = new byte[128];

    private readonly SerializeBenchmarkData _shortDst = new()
    {
        Sensor = new SensorReading(),
        SensorArray = new List<SensorReading> { new(), new() }
    };
    private readonly byte[] _truncatedBuf = new byte[10]; // needs 25 bytes

    [GlobalSetup]
    public void Setup()
    {
        for (int i = 0; i < _byteSrc.Payload.Length; i++)
            _byteSrc.Payload[i] = (byte)(i * 31);
        for (int i = 0; i < _ushortSrc.Samples.Length; i++)
            _ushortSrc.Samples[i] = (ushort)(i * 257);
        for (int i = 0; i < _crc16Frame.Payload.Length; i++)
            _crc16Frame.Payload[i] = (byte)(i * 17);
        for (int i = 0; i < _crc32Frame.Payload.Length; i++)
            _crc32Frame.Payload[i] = (byte)(i * 13);

        BitSerializerMSB.TrySerialize(_byteSrc, _byteBuf, out _);
        BitSerializerMSB.TrySerialize(_ushortSrc, _ushortMsbBuf, out _);
        BitSerializerLSB.TrySerialize(_ushortSrc, _ushortLsbBuf, out _);
    }

    [Benchmark]
    public OperationStatus ByteArray256_TrySer()
        => BitSerializerMSB.TrySerialize(_byteSrc, _byteBuf, out _);

    [Benchmark]
    public OperationStatus ByteArray256_TryDeInto()
        => BitSerializerMSB.TryDeserializeInto(_byteBuf, _byteDst, out _);

    [Benchmark]
    public OperationStatus UShortArray128_TrySer_MSB()
        => BitSerializerMSB.TrySerialize(_ushortSrc, _ushortMsbBuf, out _);

    [Benchmark]
    public OperationStatus UShortArray128_TryDeInto_MSB()
        => BitSerializerMSB.TryDeserializeInto(_ushortMsbBuf, _ushortDst, out _);

    [Benchmark]
    public OperationStatus UShortArray128_TrySer_LSB()
        => BitSerializerLSB.TrySerialize(_ushortSrc, _ushortLsbBuf, out _);

    [Benchmark]
    public OperationStatus UShortArray128_TryDeInto_LSB()
        => BitSerializerLSB.TryDeserializeInto(_ushortLsbBuf, _ushortDst, out _);

    [Benchmark]
    public OperationStatus CrcCcitt256_TrySer()
        => BitSerializerMSB.TrySerialize(_crc16Frame, _crc16Buf, out _);

    [Benchmark]
    public OperationStatus Crc32_1024_TrySer()
        => BitSerializerMSB.TrySerialize(_crc32Frame, _crc32Buf, out _);

    [Benchmark]
    public OperationStatus Utf8Strings_TrySer()
        => BitSerializerMSB.TrySerialize(_utf8Data, _utf8Buf, out _);

    [Benchmark]
    public OperationStatus NeedMoreData_TryDeInto()
        => BitSerializerMSB.TryDeserializeInto(_truncatedBuf, _shortDst, out _);
}
