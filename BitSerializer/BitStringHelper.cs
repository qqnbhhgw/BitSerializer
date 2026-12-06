#nullable enable

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Unicode;

namespace BitSerializer;

public static class BitStringHelper
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetByteCount(string? value, BitStringEncoding encoding, int maxBytes = 0, bool stopAtNull = false)
    {
        if (string.IsNullOrEmpty(value))
            return 0;

        ReadOnlySpan<char> chars = GetChars(value, stopAtNull);
        if (chars.IsEmpty)
            return 0;

        if (encoding == BitStringEncoding.ASCII)
            return maxBytes > 0 && chars.Length > maxBytes ? maxBytes : chars.Length;

        int byteCount = Encoding.UTF8.GetByteCount(chars);
        if (maxBytes <= 0 || byteCount <= maxBytes)
            return byteCount;

        return GetTruncatedUtf8ByteCount(chars, maxBytes);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Encode(string? value, BitStringEncoding encoding, Span<byte> destination, int maxBytes = 0, bool stopAtNull = false)
    {
        if (string.IsNullOrEmpty(value))
            return 0;

        ReadOnlySpan<char> chars = GetChars(value, stopAtNull);
        if (chars.IsEmpty)
            return 0;

        int byteLimit = maxBytes > 0 ? Math.Min(maxBytes, destination.Length) : destination.Length;
        if (byteLimit <= 0)
            return 0;

        if (encoding == BitStringEncoding.ASCII)
        {
            int asciiCharCount = Math.Min(chars.Length, byteLimit);
            return Encoding.ASCII.GetBytes(chars[..asciiCharCount], destination);
        }

        // Fast single-pass path: max UTF-8 length is 3 bytes per UTF-16 char.
        if ((long)chars.Length * 3 <= byteLimit)
            return Encoding.UTF8.GetBytes(chars, destination);

        // Single-pass SIMD UTF-8 encoding with clean scalar-boundary truncation (no binary search).
        // With replaceInvalidSequences: true, Utf8.FromUtf16 only returns Done or DestinationTooSmall.
        var target = destination[..byteLimit];
        Utf8.FromUtf16(chars, target, out _, out int bytesWritten, replaceInvalidSequences: true);
        return bytesWritten;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string Decode(ReadOnlySpan<byte> bytes, BitStringEncoding encoding)
    {
        if (bytes.IsEmpty)
            return string.Empty;
        return encoding == BitStringEncoding.UTF8
            ? Encoding.UTF8.GetString(bytes)
            : Encoding.ASCII.GetString(bytes);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ReadOnlySpan<char> GetChars(string value, bool stopAtNull)
    {
        ReadOnlySpan<char> chars = value.AsSpan();
        if (stopAtNull)
        {
            int terminator = chars.IndexOf('\0');
            if (terminator >= 0)
                chars = chars[..terminator];
        }
        return chars;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int GetTruncatedUtf8ByteCount(ReadOnlySpan<char> chars, int maxBytes)
    {
        int total = 0;
        int i = 0;
        while (i < chars.Length)
        {
            char c = chars[i];
            int charBytes;
            int step = 1;
            if (c <= 0x7F)
            {
                charBytes = 1;
            }
            else if (c <= 0x7FF)
            {
                charBytes = 2;
            }
            else if (char.IsHighSurrogate(c) && i + 1 < chars.Length && char.IsLowSurrogate(chars[i + 1]))
            {
                charBytes = 4;
                step = 2;
            }
            else
            {
                // BMP >= 0x800 or unpaired surrogate (replaced with U+FFFD = 3 bytes)
                charBytes = 3;
            }

            if (total + charBytes > maxBytes)
                break;

            total += charBytes;
            i += step;
        }
        return total;
    }
}
