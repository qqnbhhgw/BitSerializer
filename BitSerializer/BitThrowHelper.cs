#nullable enable

using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace BitSerializer;

/// <summary>
/// Out-of-line throw helpers to keep generated hot paths small and inlineable.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class BitThrowHelper
{
    [DoesNotReturn]
    [StackTraceHidden]
    public static void ThrowArgumentException(string message)
        => throw new ArgumentException(message);

    [DoesNotReturn]
    [StackTraceHidden]
    public static void ThrowArgumentException(string message, string paramName)
        => throw new ArgumentException(message, paramName);

    [DoesNotReturn]
    [StackTraceHidden]
    public static void ThrowNeedMoreData(string message)
        => throw new BitSerializationNeedMoreDataException(message);

    [DoesNotReturn]
    [StackTraceHidden]
    public static void ThrowCapacity(string memberName, int requiredCount)
        => throw new BitSerializationCapacityException(memberName, requiredCount);

    [DoesNotReturn]
    [StackTraceHidden]
    public static void ThrowCapacity(string memberName, int requiredCount, string reason)
        => throw new BitSerializationCapacityException(memberName, requiredCount, reason);

    [DoesNotReturn]
    [StackTraceHidden]
    public static void ThrowInvalidData(string message)
        => throw new System.IO.InvalidDataException(message);

    [DoesNotReturn]
    [StackTraceHidden]
    public static void ThrowInvalidOperation(string message)
        => throw new InvalidOperationException(message);
}
