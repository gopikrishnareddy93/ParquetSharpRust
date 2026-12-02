using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace ParquetSharpRust.Interop;

[StructLayout(LayoutKind.Auto)]
internal struct NativeMemoryPressure
{
    internal const long MinPressureThresholdBytes = 16L * 1024 * 1024;
    internal const long PressureStepBytes = 64L * 1024 * 1024;

    private long _currentRowGroupBytes;
    private long _registeredPressureBytes;

    internal long CurrentRowGroupBytes => Volatile.Read(ref _currentRowGroupBytes);

    internal long RegisteredMemoryPressureBytes => Volatile.Read(ref _registeredPressureBytes);

    internal static long ComputeTargetPressure(long currentRowGroupBytes)
    {
        if (currentRowGroupBytes < MinPressureThresholdBytes)
        {
            return 0;
        }

        return checked(((currentRowGroupBytes + PressureStepBytes - 1) / PressureStepBytes) * PressureStepBytes);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void RecordBytes(long bytes)
    {
        if (bytes <= 0)
        {
            return;
        }

        var current = _currentRowGroupBytes + bytes;
        _currentRowGroupBytes = current;
        if (current < MinPressureThresholdBytes || current <= _registeredPressureBytes)
        {
            return;
        }

        ExpandPressureSlow(current);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ExpandPressureSlow(long current)
    {
        var target = ComputeTargetPressure(current);
        var registered = Volatile.Read(ref _registeredPressureBytes);
        if (target <= registered)
        {
            return;
        }

        var delta = target - registered;
        GC.AddMemoryPressure(delta);
        Volatile.Write(ref _registeredPressureBytes, target);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ResetRowGroup()
    {
        _currentRowGroupBytes = 0;
    }

    internal void ReleaseAll()
    {
        _currentRowGroupBytes = 0;
        var registered = Interlocked.Exchange(ref _registeredPressureBytes, 0);
        if (registered > 0)
        {
            GC.RemoveMemoryPressure(registered);
        }
    }
}
